using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net.Sockets;

namespace Asukey.Core.Ssh;

/// <summary>
/// Agent SSH (protocole draft-miller-ssh-agent) : liste des clés et signature. Ajout/suppression de clés
/// par des tiers refusés : seules les clés du coffre sont servies, et chaque usage peut demander une approbation.
/// Sous Windows : canal nommé \\.\pipe\openssh-ssh-agent (celui d'OpenSSH pour Windows), réservé à l'utilisateur courant.
/// </summary>
public sealed class SshAgent(Func<IReadOnlyList<SshKey>> keys, Func<SshKey, string, Task<bool>>? approve = null)
{
    private const byte Failure = 5, Success = 6, RequestIdentities = 11, IdentitiesAnswer = 12, SignRequest = 13, SignResponse = 14;
    private const int MaxMessage = 256 * 1024;
    public const string WindowsPipeName = "openssh-ssh-agent";

    public event Action<SshKey, bool>? Used;

    public async Task HandleAsync(Stream stream, string client = "", CancellationToken ct = default)
    {
        var lenBuf = new byte[4];
        while (!ct.IsCancellationRequested)
        {
            if (!await ReadExactly(stream, lenBuf, ct).ConfigureAwait(false)) return;
            var len = BinaryPrimitives.ReadUInt32BigEndian(lenBuf);
            if (len == 0 || len > MaxMessage) return;
            var msg = new byte[len];
            if (!await ReadExactly(stream, msg, ct).ConfigureAwait(false)) return;
            byte[] reply;
            try { reply = await Process(msg, client).ConfigureAwait(false); }
            catch (SshException) { reply = [Failure]; }
            var outBuf = new byte[4 + reply.Length];
            BinaryPrimitives.WriteUInt32BigEndian(outBuf, (uint)reply.Length);
            reply.CopyTo(outBuf, 4);
            await stream.WriteAsync(outBuf, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
    }

    private async Task<byte[]> Process(byte[] msg, string client)
    {
        var r = new SshReader(msg);
        switch (r.Byte())
        {
            case RequestIdentities:
                {
                    var list = keys();
                    var w = new SshWriter(); w.Byte(IdentitiesAnswer); w.UInt32((uint)list.Count);
                    foreach (var k in list) { w.String(k.PublicBlob); w.String(k.Comment); }
                    return w.ToArray();
                }
            case SignRequest:
                {
                    var blob = r.Bytes(); var data = r.Bytes(); var flags = r.UInt32();
                    var key = keys().FirstOrDefault(k => k.PublicBlob.AsSpan().SequenceEqual(blob));
                    if (key == null) return [Failure];
                    var ok = approve == null || await approve(key, client).ConfigureAwait(false);
                    Used?.Invoke(key, ok);
                    if (!ok) return [Failure];
                    var w = new SshWriter(); w.Byte(SignResponse); w.String(key.Sign(data, flags));
                    return w.ToArray();
                }
            default:
                return [Failure]; // ajout/suppression/verrouillage/extensions : non pris en charge
        }
    }

    private static async Task<bool> ReadExactly(Stream s, byte[] buf, CancellationToken ct)
    {
        var read = 0;
        while (read < buf.Length)
        {
            var n = await s.ReadAsync(buf.AsMemory(read), ct).ConfigureAwait(false);
            if (n == 0) return false;
            read += n;
        }
        return true;
    }

    /// <summary>Sert sur un socket Unix (Linux/macOS, ou AF_UNIX sous Windows 10+).</summary>
    public async Task ServeUnixAsync(string path, CancellationToken ct)
    {
        if (File.Exists(path)) File.Delete(path);
        using var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        listener.Bind(new UnixDomainSocketEndPoint(path));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        listener.Listen(16);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var sock = await listener.AcceptAsync(ct).ConfigureAwait(false);
                _ = Task.Run(async () =>
                {
                    using var ns = new NetworkStream(sock, true);
                    try { await HandleAsync(ns, "unix", ct).ConfigureAwait(false); } catch (IOException) { } catch (OperationCanceledException) { }
                }, ct);
            }
        }
        catch (OperationCanceledException) { }
        finally { try { File.Delete(path); } catch (IOException) { } }
    }

    /// <summary>Sert sur un canal nommé réservé à l'utilisateur courant (Windows : openssh-ssh-agent).</summary>
    public async Task ServeNamedPipeAsync(string name, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            try { await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { await pipe.DisposeAsync().ConfigureAwait(false); return; }
            _ = Task.Run(async () =>
            {
                await using (pipe.ConfigureAwait(false))
                {
                    try { await HandleAsync(pipe, "pipe", ct).ConfigureAwait(false); } catch (IOException) { } catch (OperationCanceledException) { }
                }
            }, ct);
        }
    }
}
