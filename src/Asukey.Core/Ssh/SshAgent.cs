using System.Buffers.Binary;
using System.IO.Pipes;
using System.Net.Sockets;

namespace Asukey.Core.Ssh;

public enum SshApproval { Deny, AllowOnce, AllowTemporary }

/// <summary>
/// Agent SSH (protocole draft-miller-ssh-agent) : liste des clés et signature. Ajout/suppression de clés
/// par des tiers refusés : seules les clés du coffre sont servies, et chaque usage peut demander une approbation.
/// Sous Windows : canal nommé \\.\pipe\openssh-ssh-agent (celui d'OpenSSH pour Windows), réservé à l'utilisateur courant.
/// </summary>
public sealed class SshAgent
{
    private const byte Failure = 5, Success = 6, RequestIdentities = 11, IdentitiesAnswer = 12, SignRequest = 13, SignResponse = 14;
    private const int MaxMessage = 256 * 1024;
    public const string WindowsPipeName = "openssh-ssh-agent";

    private readonly Func<IReadOnlyList<SshKey>> _keys;
    private readonly Func<SshKey, string, Task<SshApproval>>? _approve;
    /// <summary>Programme qui n'a pas pu être identifié : chaque usage redemande.</summary>
    public const string Unknown = "pipe";
    private readonly Dictionary<string, DateTimeOffset> _temporaryAllow = new(StringComparer.Ordinal);
    private readonly Lock _allowLock = new();

    public TimeSpan TemporaryDuration { get; set; } = TimeSpan.FromMinutes(10);

    public SshAgent(Func<IReadOnlyList<SshKey>> keys, Func<SshKey, string, Task<bool>>? approve = null)
    {
        _keys = keys;
        _approve = approve == null ? null : async (k, c) => await approve(k, c).ConfigureAwait(false) ? SshApproval.AllowOnce : SshApproval.Deny;
    }

    public SshAgent(Func<IReadOnlyList<SshKey>> keys, Func<SshKey, string, Task<SshApproval>>? approve)
    {
        _keys = keys;
        _approve = approve;
    }

    public event Action<SshKey, bool>? Used;

    public void ClearApprovals() { lock (_allowLock) _temporaryAllow.Clear(); }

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
            try { reply = await Process(msg, client, ct).ConfigureAwait(false); }
            catch (SshException) { reply = [Failure]; }
            var outBuf = new byte[4 + reply.Length];
            BinaryPrimitives.WriteUInt32BigEndian(outBuf, (uint)reply.Length);
            reply.CopyTo(outBuf, 4);
            await stream.WriteAsync(outBuf, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
    }

    private async Task<byte[]> Process(byte[] msg, string client, CancellationToken ct)
    {
        var r = new SshReader(msg);
        switch (r.Byte())
        {
            case RequestIdentities:
                {
                    var list = _keys();
                    var w = new SshWriter(); w.Byte(IdentitiesAnswer); w.UInt32((uint)list.Count);
                    foreach (var k in list) { w.String(k.PublicBlob); w.String(k.Comment); }
                    return w.ToArray();
                }
            case SignRequest:
                {
                    var blob = r.Bytes(); var data = r.Bytes(); var flags = r.UInt32();
                    var key = _keys().FirstOrDefault(k => k.PublicBlob.AsSpan().SequenceEqual(blob));
                    if (key == null) return [Failure];
                    var ok = await AuthorizeAsync(key, client).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested(); // verrouillé pendant la question : rien n'est signé
                    Used?.Invoke(key, ok);
                    if (!ok) return [Failure];
                    var w = new SshWriter(); w.Byte(SignResponse); w.String(key.Sign(data, flags));
                    return w.ToArray();
                }
            default:
                return [Failure]; // ajout/suppression/verrouillage/extensions : non pris en charge
        }
    }

    private async Task<bool> AuthorizeAsync(SshKey key, string client)
    {
        if (_approve == null) return true;
        var cacheKey = key.Fingerprint + "|" + client;
        var now = DateTimeOffset.UtcNow;
        lock (_allowLock)
        {
            if (_temporaryAllow.TryGetValue(cacheKey, out var until))
            {
                if (until > now) return true;
                _temporaryAllow.Remove(cacheKey);
            }
        }
        var decision = await _approve(key, client).ConfigureAwait(false);
        if (decision == SshApproval.AllowTemporary)
        {
            if (client is not ("" or Unknown)) lock (_allowLock) _temporaryAllow[cacheKey] = DateTimeOffset.UtcNow + TemporaryDuration;
            return true;
        }
        return decision == SshApproval.AllowOnce;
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
    public Task ServeNamedPipeAsync(string name, CancellationToken ct) => ServeNamedPipeAsync(name, ct, null);

    /// <summary>Sert sur un canal nommé avec identification optionnelle du processus client Windows.</summary>
    public async Task ServeNamedPipeAsync(string name, CancellationToken ct, Func<NamedPipeServerStream, string>? identifyClient)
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
                    var client = Unknown;
                    if (identifyClient != null)
                    {
                        try { var resolved = identifyClient(pipe); if (!string.IsNullOrWhiteSpace(resolved)) client = resolved; }
                        catch (Exception) { }
                    }
                    try { await HandleAsync(pipe, client, ct).ConfigureAwait(false); } catch (IOException) { } catch (OperationCanceledException) { }
                }
            }, ct);
        }
    }
}
