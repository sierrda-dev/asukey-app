using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;

namespace Asukey.Core.Sync;

public sealed class DirectException(string code, string? message = null) : Exception(message ?? code) { public string Code { get; } = code; }

/// <summary>À quoi sert la connexion : synchroniser deux exemplaires du même coffre, ou donner le coffre à un nouvel appareil.</summary>
public enum DirectMode : byte { Sync = 1, Pair = 2 }

/// <summary>
/// Liaison chiffrée entre deux appareils du réseau local (1.0.2, protocole décrit dans docs/SYNCHRO-DIRECTE.md, identique
/// dans DirectChannel.swift). Les deux côtés prouvent qu'ils ont la même clé (tirée de la clé du coffre, ou du code affiché
/// pour un nouvel appareil), puis chiffrent avec des clés X25519 jetables : une écoute du réseau ne donne rien, même si la
/// clé fuit plus tard. Ce qui passe dedans est le fichier du coffre, déjà chiffré.
/// </summary>
public sealed class DirectChannel : IDisposable
{
    private const string Protocol = "asukey-direct-1";
    public const int ClientHello = 82, ServerHello = 80, MaxFrame = 1 << 20;
    private const int MaxMessage = 4 << 20;

    private readonly Stream _stream;
    private readonly AesGcm _send, _receive;
    private ulong _sent, _received;
    public DirectMode Mode { get; }

    private DirectChannel(Stream stream, DirectMode mode, byte[] send, byte[] receive)
    {
        (_stream, Mode) = (stream, mode);
        _send = new AesGcm(send, 16); _receive = new AesGcm(receive, 16);
        CryptographicOperations.ZeroMemory(send); CryptographicOperations.ZeroMemory(receive);
    }

    /// <summary>Clé de la synchronisation, la même pour tous les appareils qui ont ce coffre ouvert.</summary>
    public static byte[] SyncKey(ReadOnlySpan<byte> dataKey) => Derive(dataKey, " sync");
    /// <summary>Clé d'un code d'association affiché à l'écran.</summary>
    public static byte[] PairKey(string code) => Derive(Encoding.ASCII.GetBytes(code), " pair");

    private static byte[] Derive(ReadOnlySpan<byte> secret, string use)
    {
        var key = new byte[32];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, key, [], Encoding.ASCII.GetBytes(Protocol + use));
        return key;
    }

    private static byte[] Mac(byte[] key, char side, ReadOnlySpan<byte> data) => HMACSHA256.HashData(key, (byte[])[(byte)side, .. data]);

    private static (byte[] ToServer, byte[] ToClient) Keys(byte[] key, byte[] priv, ReadOnlySpan<byte> peer, byte[] client, byte[] server)
    {
        var shared = Curve25519.X25519SharedSecret(priv, peer);
        if (shared.All(b => b == 0)) throw new DirectException("HANDSHAKE");
        var info = (byte[])[.. Encoding.ASCII.GetBytes(Protocol + " keys"), .. SHA256.HashData([.. client, .. server])];
        var both = HKDF.DeriveKey(HashAlgorithmName.SHA256, shared, 64, key, info);
        CryptographicOperations.ZeroMemory(shared); CryptographicOperations.ZeroMemory(priv);
        var r = (both[..32], both[32..]);
        CryptographicOperations.ZeroMemory(both);
        return r;
    }

    internal static byte[] BuildClientHello(byte[] key, DirectMode mode, byte[] priv, byte[] nonce)
    {
        var head = (byte[])[1, (byte)mode, .. Curve25519.X25519PublicKey(priv), .. nonce];
        return [.. head, .. Mac(key, 'C', head)];
    }

    internal static byte[] BuildServerHello(byte[] key, byte[] priv, byte[] nonce, byte[] client)
    {
        var head = (byte[])[.. Curve25519.X25519PublicKey(priv), .. nonce];
        return [.. head, .. Mac(key, 'S', [.. head, .. client])];
    }

    /// <summary>Ouvre la liaison. Lève HANDSHAKE si l'autre côté n'a pas la même clé.</summary>
    public static async Task<DirectChannel> ConnectAsync(Stream stream, DirectMode mode, byte[] key, CancellationToken ct)
    {
        var priv = Enc.Random(32);
        var hello = BuildClientHello(key, mode, priv, Enc.Random(16));
        await stream.WriteAsync(hello, ct); await stream.FlushAsync(ct);
        var reply = new byte[ServerHello];
        try { await stream.ReadExactlyAsync(reply, ct); }
        catch (EndOfStreamException) { throw new DirectException("HANDSHAKE"); }
        if (!CryptographicOperations.FixedTimeEquals(reply.AsSpan(48), Mac(key, 'S', [.. reply.AsSpan(0, 48), .. hello]))) throw new DirectException("HANDSHAKE");
        var (toServer, toClient) = Keys(key, priv, reply.AsSpan(0, 32), hello, reply);
        return new DirectChannel(stream, mode, toServer, toClient);
    }

    /// <summary>Répond à un appareil. <paramref name="keyFor"/> donne la clé attendue, null si ce mode n'est pas accepté en ce moment.</summary>
    public static async Task<DirectChannel> AcceptAsync(Stream stream, Func<DirectMode, byte[]?> keyFor, CancellationToken ct)
    {
        var hello = new byte[ClientHello];
        try { await stream.ReadExactlyAsync(hello, ct); }
        catch (EndOfStreamException) { throw new DirectException("HANDSHAKE"); }
        var mode = (DirectMode)hello[1];
        if (hello[0] != 1 || mode is not (DirectMode.Sync or DirectMode.Pair) || keyFor(mode) is not { } key
            || !CryptographicOperations.FixedTimeEquals(hello.AsSpan(50), Mac(key, 'C', hello.AsSpan(0, 50)))) throw new DirectException("HANDSHAKE");
        var priv = Enc.Random(32);
        var reply = BuildServerHello(key, priv, Enc.Random(16), hello);
        var (toServer, toClient) = Keys(key, priv, hello.AsSpan(2, 32), hello, reply);
        await stream.WriteAsync(reply, ct); await stream.FlushAsync(ct);
        return new DirectChannel(stream, mode, toClient, toServer);
    }

    private static byte[] Nonce(ulong n) { var b = new byte[12]; BinaryPrimitives.WriteUInt64BigEndian(b.AsSpan(4), n); return b; }

    /// <summary>Un bloc : longueur, puis AES-256-GCM avec un compteur ; un bloc retiré, rejoué ou déplacé est refusé.</summary>
    private async Task SendFrameAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        var frame = new byte[4 + data.Length + 16];
        BinaryPrimitives.WriteUInt32BigEndian(frame, (uint)(data.Length + 16));
        _send.Encrypt(Nonce(_sent++), data.Span, frame.AsSpan(4, data.Length), frame.AsSpan(4 + data.Length, 16));
        await _stream.WriteAsync(frame, ct);
    }

    private async Task<byte[]> ReceiveFrameAsync(int max, CancellationToken ct)
    {
        var size = new byte[4];
        try
        {
            await _stream.ReadExactlyAsync(size, ct);
            var n = BinaryPrimitives.ReadUInt32BigEndian(size);
            if (n < 16 || n > max + 16) throw new DirectException("PROTOCOL");
            var sealed_ = new byte[n];
            await _stream.ReadExactlyAsync(sealed_, ct);
            var plain = new byte[n - 16];
            _receive.Decrypt(Nonce(_received++), sealed_.AsSpan(0, plain.Length), sealed_.AsSpan(plain.Length), plain);
            return plain;
        }
        catch (EndOfStreamException) { throw new DirectException("CLOSED"); }
        catch (CryptographicException) { throw new DirectException("PROTOCOL"); }
    }

    public async Task SendAsync(JsonObject message, CancellationToken ct)
    {
        await SendFrameAsync(Encoding.UTF8.GetBytes(message.ToJsonString()), ct);
        await _stream.FlushAsync(ct);
    }

    public async Task<JsonObject> ReceiveAsync(string op, CancellationToken ct)
    {
        var o = await ReceiveAnyAsync(ct);
        return Op(o) == op ? o : throw new DirectException("PROTOCOL");
    }

    public async Task<JsonObject> ReceiveAnyAsync(CancellationToken ct)
    {
        var bytes = await ReceiveFrameAsync(MaxMessage, ct);
        try { return JsonNode.Parse(bytes) as JsonObject ?? throw new DirectException("PROTOCOL"); }
        catch (System.Text.Json.JsonException) { throw new DirectException("PROTOCOL"); }
    }

    public static string Op(JsonObject o) => Text(o, "op") ?? "";
    public static string? Text(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    public static long Number(JsonObject o, string key) => o[key] is JsonValue v ? (v.TryGetValue<long>(out var l) ? l : v.TryGetValue<double>(out var d) ? (long)d : -1) : -1;

    /// <summary>Contenu annoncé par un message qui porte sa taille, envoyé par blocs d'un mégaoctet au plus.</summary>
    public async Task SendBlobAsync(Stream source, long size, CancellationToken ct)
    {
        var buffer = new byte[MaxFrame];
        for (var left = size; left > 0;)
        {
            var n = (int)Math.Min(left, MaxFrame);
            await source.ReadExactlyAsync(buffer.AsMemory(0, n), ct);
            await SendFrameAsync(buffer.AsMemory(0, n), ct);
            left -= n;
        }
        await _stream.FlushAsync(ct);
    }

    public async Task ReceiveBlobAsync(Stream target, long size, long max, CancellationToken ct)
    {
        if (size < 0 || size > max) throw new DirectException("PROTOCOL");
        for (var left = size; left > 0;)
        {
            var b = await ReceiveFrameAsync(MaxFrame, ct);
            if (b.Length == 0 || b.Length > left) throw new DirectException("PROTOCOL");
            await target.WriteAsync(b, ct);
            left -= b.Length;
        }
    }

    public void Dispose() { _send.Dispose(); _receive.Dispose(); _stream.Dispose(); }
}
