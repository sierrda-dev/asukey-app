using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace Asukey.Core.Crypto;

/// <summary>scrypt (RFC 7914) — uniquement pour lire les anciens coffres (format v1).</summary>
public static class Scrypt
{
    public static byte[] Derive(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, int n, int r, int p, int dkLen)
    {
        if (n < 2 || (n & (n - 1)) != 0) throw new ArgumentException("N doit être une puissance de 2");
        var blockSize = 128 * r;
        var b = Rfc2898DeriveBytes.Pbkdf2(password, salt, 1, HashAlgorithmName.SHA256, p * blockSize);
        var xy = new uint[64 * r];
        var v = new uint[32 * r * n];
        for (var i = 0; i < p; i++) RoMix(b.AsSpan(i * blockSize, blockSize), r, n, v, xy);
        var dk = Rfc2898DeriveBytes.Pbkdf2(password, b, 1, HashAlgorithmName.SHA256, dkLen);
        CryptographicOperations.ZeroMemory(b);
        Array.Clear(v);
        return dk;
    }

    private static void RoMix(Span<byte> block, int r, int n, uint[] v, uint[] xy)
    {
        var words = 32 * r;
        var x = new uint[words];
        for (var k = 0; k < words; k++) x[k] = BinaryPrimitives.ReadUInt32LittleEndian(block[(k * 4)..]);
        for (var i = 0; i < n; i++) { Array.Copy(x, 0, v, i * words, words); BlockMix(x, r, xy); }
        for (var i = 0; i < n; i++)
        {
            var j = (int)(x[(2 * r - 1) * 16] & (uint)(n - 1));
            for (var k = 0; k < words; k++) x[k] ^= v[j * words + k];
            BlockMix(x, r, xy);
        }
        for (var k = 0; k < words; k++) BinaryPrimitives.WriteUInt32LittleEndian(block[(k * 4)..], x[k]);
    }

    private static void BlockMix(uint[] b, int r, uint[] y)
    {
        var x = new uint[16];
        Array.Copy(b, (2 * r - 1) * 16, x, 0, 16);
        for (var i = 0; i < 2 * r; i++)
        {
            for (var k = 0; k < 16; k++) x[k] ^= b[i * 16 + k];
            Salsa208(x);
            Array.Copy(x, 0, y, i * 16, 16);
        }
        for (var i = 0; i < r; i++)
        {
            Array.Copy(y, (2 * i) * 16, b, i * 16, 16);
            Array.Copy(y, (2 * i + 1) * 16, b, (r + i) * 16, 16);
        }
    }

    private static void Salsa208(uint[] b)
    {
        var x = (uint[])b.Clone();
        for (var i = 0; i < 8; i += 2)
        {
            x[4] ^= BitOperations.RotateLeft(x[0] + x[12], 7); x[8] ^= BitOperations.RotateLeft(x[4] + x[0], 9);
            x[12] ^= BitOperations.RotateLeft(x[8] + x[4], 13); x[0] ^= BitOperations.RotateLeft(x[12] + x[8], 18);
            x[9] ^= BitOperations.RotateLeft(x[5] + x[1], 7); x[13] ^= BitOperations.RotateLeft(x[9] + x[5], 9);
            x[1] ^= BitOperations.RotateLeft(x[13] + x[9], 13); x[5] ^= BitOperations.RotateLeft(x[1] + x[13], 18);
            x[14] ^= BitOperations.RotateLeft(x[10] + x[6], 7); x[2] ^= BitOperations.RotateLeft(x[14] + x[10], 9);
            x[6] ^= BitOperations.RotateLeft(x[2] + x[14], 13); x[10] ^= BitOperations.RotateLeft(x[6] + x[2], 18);
            x[3] ^= BitOperations.RotateLeft(x[15] + x[11], 7); x[7] ^= BitOperations.RotateLeft(x[3] + x[15], 9);
            x[11] ^= BitOperations.RotateLeft(x[7] + x[3], 13); x[15] ^= BitOperations.RotateLeft(x[11] + x[7], 18);
            x[1] ^= BitOperations.RotateLeft(x[0] + x[3], 7); x[2] ^= BitOperations.RotateLeft(x[1] + x[0], 9);
            x[3] ^= BitOperations.RotateLeft(x[2] + x[1], 13); x[0] ^= BitOperations.RotateLeft(x[3] + x[2], 18);
            x[6] ^= BitOperations.RotateLeft(x[5] + x[4], 7); x[7] ^= BitOperations.RotateLeft(x[6] + x[5], 9);
            x[4] ^= BitOperations.RotateLeft(x[7] + x[6], 13); x[5] ^= BitOperations.RotateLeft(x[4] + x[7], 18);
            x[11] ^= BitOperations.RotateLeft(x[10] + x[9], 7); x[8] ^= BitOperations.RotateLeft(x[11] + x[10], 9);
            x[9] ^= BitOperations.RotateLeft(x[8] + x[11], 13); x[10] ^= BitOperations.RotateLeft(x[9] + x[8], 18);
            x[12] ^= BitOperations.RotateLeft(x[15] + x[14], 7); x[13] ^= BitOperations.RotateLeft(x[12] + x[15], 9);
            x[14] ^= BitOperations.RotateLeft(x[13] + x[12], 13); x[15] ^= BitOperations.RotateLeft(x[14] + x[13], 18);
        }
        for (var i = 0; i < 16; i++) b[i] += x[i];
    }
}

/// <summary>ChaCha20 (RFC 8439) brut, utilisé pour lire les bases KeePass (KDBX 4).</summary>
public sealed class ChaCha20
{
    private readonly uint[] _state = new uint[16];
    private readonly byte[] _block = new byte[64];
    private int _pos = 64;

    public ChaCha20(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, uint counter = 0)
    {
        if (key.Length != 32 || nonce.Length != 12) throw new ArgumentException("Clé ou nonce ChaCha20 invalide");
        _state[0] = 0x61707865; _state[1] = 0x3320646e; _state[2] = 0x79622d32; _state[3] = 0x6b206574;
        for (var i = 0; i < 8; i++) _state[4 + i] = BinaryPrimitives.ReadUInt32LittleEndian(key[(i * 4)..]);
        _state[12] = counter;
        for (var i = 0; i < 3; i++) _state[13 + i] = BinaryPrimitives.ReadUInt32LittleEndian(nonce[(i * 4)..]);
    }

    public void Transform(Span<byte> data)
    {
        for (var i = 0; i < data.Length; i++)
        {
            if (_pos == 64) { NextBlock(); _pos = 0; }
            data[i] ^= _block[_pos++];
        }
    }

    private void NextBlock()
    {
        var x = (uint[])_state.Clone();
        for (var i = 0; i < 10; i++)
        {
            Q(x, 0, 4, 8, 12); Q(x, 1, 5, 9, 13); Q(x, 2, 6, 10, 14); Q(x, 3, 7, 11, 15);
            Q(x, 0, 5, 10, 15); Q(x, 1, 6, 11, 12); Q(x, 2, 7, 8, 13); Q(x, 3, 4, 9, 14);
        }
        for (var i = 0; i < 16; i++) BinaryPrimitives.WriteUInt32LittleEndian(_block.AsSpan(i * 4), x[i] + _state[i]);
        _state[12]++;
    }

    private static void Q(uint[] x, int a, int b, int c, int d)
    {
        x[a] += x[b]; x[d] = BitOperations.RotateLeft(x[d] ^ x[a], 16);
        x[c] += x[d]; x[b] = BitOperations.RotateLeft(x[b] ^ x[c], 12);
        x[a] += x[b]; x[d] = BitOperations.RotateLeft(x[d] ^ x[a], 8);
        x[c] += x[d]; x[b] = BitOperations.RotateLeft(x[b] ^ x[c], 7);
    }
}

/// <summary>Encodages et utilitaires.</summary>
public static class Enc
{
    public static string B64(ReadOnlySpan<byte> b) => Convert.ToBase64String(b);
    public static byte[] UnB64(string? s) => string.IsNullOrEmpty(s) ? [] : Convert.FromBase64String(s);
    public static string B64Url(ReadOnlySpan<byte> b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public static byte[] UnB64Url(string? s)
    {
        if (string.IsNullOrEmpty(s)) return [];
        var t = s.Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(t.PadRight(t.Length + (4 - t.Length % 4) % 4, '='));
    }
    public static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);
    public static string Hex(ReadOnlySpan<byte> b) => Convert.ToHexString(b);
    public static byte[] Random(int n) => RandomNumberGenerator.GetBytes(n);
    public static string Id() => B64Url(Random(9));
}

/// <summary>Enveloppes DER (SPKI / PKCS#8) identiques à celles produites par Node.js / OpenSSL.</summary>
public static class Der
{
    private static readonly byte[] X25519Spki = Convert.FromHexString("302a300506032b656e032100");
    private static readonly byte[] Ed25519Spki = Convert.FromHexString("302a300506032b6570032100");
    private static readonly byte[] X25519Pkcs8 = Convert.FromHexString("302e020100300506032b656e04220420");
    private static readonly byte[] Ed25519Pkcs8 = Convert.FromHexString("302e020100300506032b657004220420");

    public static byte[] SpkiX25519(ReadOnlySpan<byte> raw) => [.. X25519Spki, .. raw];
    public static byte[] SpkiEd25519(ReadOnlySpan<byte> raw) => [.. Ed25519Spki, .. raw];
    public static byte[] Pkcs8X25519(ReadOnlySpan<byte> raw) => [.. X25519Pkcs8, .. raw];
    public static byte[] Pkcs8Ed25519(ReadOnlySpan<byte> raw) => [.. Ed25519Pkcs8, .. raw];

    public static byte[] RawX25519Public(ReadOnlySpan<byte> der) => Strip(der, X25519Spki);
    public static byte[] RawEd25519Public(ReadOnlySpan<byte> der) => Strip(der, Ed25519Spki);
    public static byte[] RawX25519Private(ReadOnlySpan<byte> der) => Strip(der, X25519Pkcs8);
    public static byte[] RawEd25519Private(ReadOnlySpan<byte> der) => Strip(der, Ed25519Pkcs8);

    private static byte[] Strip(ReadOnlySpan<byte> der, byte[] prefix)
    {
        if (der.Length != prefix.Length + 32 || !der[..prefix.Length].SequenceEqual(prefix)) throw new CryptographicException("Clé DER inattendue");
        return der[prefix.Length..].ToArray();
    }
}
