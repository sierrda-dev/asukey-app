using System.Security.Cryptography;

namespace Asukey.Core.Crypto;

/// <summary>
/// X25519 (RFC 7748) et Ed25519 (RFC 8032), portage en C# de TweetNaCl (domaine public).
/// Arithmétique en temps constant sur 16 limbs de 16 bits. Validé contre OpenSSL/Node (voir les tests).
/// </summary>
public static class Curve25519
{
    private static long[] Gf(params long[] init) { var r = new long[16]; for (var i = 0; i < init.Length; i++) r[i] = init[i]; return r; }

    private static readonly long[] Gf0 = Gf();
    private static readonly long[] Gf1 = Gf(1);
    private static readonly long[] C121665 = Gf(0xDB41, 1);
    private static readonly long[] D = Gf(0x78a3, 0x1359, 0x4dca, 0x75eb, 0xd8ab, 0x4141, 0x0a4d, 0x0070, 0xe898, 0x7779, 0x4079, 0x8cc7, 0xfe73, 0x2b6f, 0x6cee, 0x5203);
    private static readonly long[] D2 = Gf(0xf159, 0x26b2, 0x9b94, 0xebd6, 0xb156, 0x8283, 0x149a, 0x00e0, 0xd130, 0xeef3, 0x80f2, 0x198e, 0xfce7, 0x56df, 0xd9dc, 0x2406);
    private static readonly long[] X = Gf(0xd51a, 0x8f25, 0x2d60, 0xc956, 0xa7b2, 0x9525, 0xc760, 0x692c, 0xdc5c, 0xfdd6, 0xe231, 0xc0a4, 0x53fe, 0xcd6e, 0x36d3, 0x2169);
    private static readonly long[] Y = Gf(0x6658, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666, 0x6666);
    private static readonly long[] I = Gf(0xa0b0, 0x4a0e, 0x1b27, 0xc4ee, 0xe478, 0xad2f, 0x1806, 0x2f43, 0xd7a7, 0x3dfb, 0x0099, 0x2b4d, 0xdf0b, 0x4fc1, 0x2480, 0x2b83);
    private static readonly long[] L = [0xed, 0xd3, 0xf5, 0x5c, 0x1a, 0x63, 0x12, 0x58, 0xd6, 0x9c, 0xf7, 0xa2, 0xde, 0xf9, 0xde, 0x14, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x10];

    /* ---------------- Arithmétique dans GF(2^255 - 19) ---------------- */
    private static void Set(long[] r, long[] a) { Array.Copy(a, r, 16); }

    private static void Car(long[] o)
    {
        for (var i = 0; i < 16; i++)
        {
            o[i] += 1L << 16;
            var c = o[i] >> 16;
            if (i < 15) o[i + 1] += c - 1; else o[0] += c - 1 + 37 * (c - 1);
            o[i] -= c << 16;
        }
    }

    private static void Sel(long[] p, long[] q, int b)
    {
        var c = ~(long)(b - 1);
        for (var i = 0; i < 16; i++) { var t = c & (p[i] ^ q[i]); p[i] ^= t; q[i] ^= t; }
    }

    private static void Pack(byte[] o, int off, long[] n)
    {
        var m = new long[16]; var t = new long[16];
        Set(t, n); Car(t); Car(t); Car(t);
        for (var j = 0; j < 2; j++)
        {
            m[0] = t[0] - 0xffed;
            for (var i = 1; i < 15; i++) { m[i] = t[i] - 0xffff - ((m[i - 1] >> 16) & 1); m[i - 1] &= 0xffff; }
            m[15] = t[15] - 0x7fff - ((m[14] >> 16) & 1);
            var b = (int)((m[15] >> 16) & 1);
            m[14] &= 0xffff;
            Sel(t, m, 1 - b);
        }
        for (var i = 0; i < 16; i++) { o[off + 2 * i] = (byte)(t[i] & 0xff); o[off + 2 * i + 1] = (byte)(t[i] >> 8); }
    }

    private static bool Neq(long[] a, long[] b)
    {
        var c = new byte[32]; var d = new byte[32];
        Pack(c, 0, a); Pack(d, 0, b);
        return !CryptographicOperations.FixedTimeEquals(c, d);
    }

    private static int Par(long[] a) { var d = new byte[32]; Pack(d, 0, a); return d[0] & 1; }

    private static void Unpack(long[] o, ReadOnlySpan<byte> n)
    {
        for (var i = 0; i < 16; i++) o[i] = n[2 * i] + ((long)n[2 * i + 1] << 8);
        o[15] &= 0x7fff;
    }

    private static void A(long[] o, long[] a, long[] b) { for (var i = 0; i < 16; i++) o[i] = a[i] + b[i]; }
    private static void Z(long[] o, long[] a, long[] b) { for (var i = 0; i < 16; i++) o[i] = a[i] - b[i]; }

    private static void M(long[] o, long[] a, long[] b)
    {
        var t = new long[31];
        for (var i = 0; i < 16; i++) for (var j = 0; j < 16; j++) t[i + j] += a[i] * b[j];
        for (var i = 0; i < 15; i++) t[i] += 38 * t[i + 16];
        Array.Copy(t, o, 16);
        Car(o); Car(o);
    }

    private static void S(long[] o, long[] a) => M(o, a, a);

    private static void Inv(long[] o, long[] i)
    {
        var c = new long[16]; Set(c, i);
        for (var a = 253; a >= 0; a--) { S(c, c); if (a != 2 && a != 4) M(c, c, i); }
        Set(o, c);
    }

    private static void Pow2523(long[] o, long[] i)
    {
        var c = new long[16]; Set(c, i);
        for (var a = 250; a >= 0; a--) { S(c, c); if (a != 1) M(c, c, i); }
        Set(o, c);
    }

    /* ---------------- X25519 ---------------- */
    public static byte[] ScalarMult(ReadOnlySpan<byte> scalar, ReadOnlySpan<byte> point)
    {
        if (scalar.Length != 32 || point.Length != 32) throw new ArgumentException("Clé X25519 invalide");
        var z = scalar.ToArray();
        z[31] = (byte)((z[31] & 127) | 64); z[0] &= 248;
        var x = new long[16]; Unpack(x, point);
        var a = new long[16]; var b = new long[16]; var c = new long[16]; var d = new long[16]; var e = new long[16]; var f = new long[16];
        Set(b, x); a[0] = d[0] = 1;
        for (var i = 254; i >= 0; --i)
        {
            var r = (z[i >> 3] >> (i & 7)) & 1;
            Sel(a, b, r); Sel(c, d, r);
            A(e, a, c); Z(a, a, c); A(c, b, d); Z(b, b, d); S(d, e); S(f, a); M(a, c, a); M(c, b, e);
            A(e, a, c); Z(a, a, c); S(b, a); Z(c, d, f); M(a, c, C121665); A(a, a, d); M(c, c, a); M(a, d, f); M(d, b, x); S(b, e);
            Sel(a, b, r); Sel(c, d, r);
        }
        Inv(c, c); M(a, a, c);
        var q = new byte[32]; Pack(q, 0, a);
        CryptographicOperations.ZeroMemory(z);
        return q;
    }

    private static readonly byte[] Nine = [9, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    public static byte[] X25519PublicKey(ReadOnlySpan<byte> privateKey) => ScalarMult(privateKey, Nine);

    public static byte[] X25519SharedSecret(ReadOnlySpan<byte> privateKey, ReadOnlySpan<byte> peerPublic)
    {
        var s = ScalarMult(privateKey, peerPublic);
        // Refuse les points de petit ordre (secret nul), comme OpenSSL.
        if (s.All(x => x == 0)) throw new CryptographicException("Point X25519 invalide");
        return s;
    }

    /* ---------------- Ed25519 ---------------- */
    private static long[][] P4() => [new long[16], new long[16], new long[16], new long[16]];

    private static void Add(long[][] p, long[][] q)
    {
        var a = new long[16]; var b = new long[16]; var c = new long[16]; var d = new long[16]; var t = new long[16];
        var e = new long[16]; var f = new long[16]; var g = new long[16]; var h = new long[16];
        Z(a, p[1], p[0]); Z(t, q[1], q[0]); M(a, a, t); A(b, p[0], p[1]); A(t, q[0], q[1]); M(b, b, t);
        M(c, p[3], q[3]); M(c, c, D2); M(d, p[2], q[2]); A(d, d, d);
        Z(e, b, a); Z(f, d, c); A(g, d, c); A(h, b, a);
        M(p[0], e, f); M(p[1], h, g); M(p[2], g, f); M(p[3], e, h);
    }

    private static void CSwap(long[][] p, long[][] q, int b) { for (var i = 0; i < 4; i++) Sel(p[i], q[i], b); }

    private static void PackPoint(byte[] r, int off, long[][] p)
    {
        var tx = new long[16]; var ty = new long[16]; var zi = new long[16];
        Inv(zi, p[2]); M(tx, p[0], zi); M(ty, p[1], zi);
        Pack(r, off, ty);
        r[off + 31] ^= (byte)(Par(tx) << 7);
    }

    private static void ScalarMultPoint(long[][] p, long[][] q, ReadOnlySpan<byte> s)
    {
        Set(p[0], Gf0); Set(p[1], Gf1); Set(p[2], Gf1); Set(p[3], Gf0);
        for (var i = 255; i >= 0; --i)
        {
            var b = (s[i / 8] >> (i & 7)) & 1;
            CSwap(p, q, b); Add(q, p); Add(p, p); CSwap(p, q, b);
        }
    }

    private static void ScalarBase(long[][] p, ReadOnlySpan<byte> s)
    {
        var q = P4();
        Set(q[0], X); Set(q[1], Y); Set(q[2], Gf1); M(q[3], X, Y);
        ScalarMultPoint(p, q, s);
    }

    private static void ModL(byte[] r, int off, long[] x)
    {
        long carry;
        for (var i = 63; i >= 32; --i)
        {
            carry = 0;
            int j;
            for (j = i - 32; j < i - 12; ++j)
            {
                x[j] += carry - 16 * x[i] * L[j - (i - 32)];
                carry = (x[j] + 128) >> 8;
                x[j] -= carry << 8;
            }
            x[j] += carry;
            x[i] = 0;
        }
        carry = 0;
        for (var j = 0; j < 32; j++) { x[j] += carry - (x[31] >> 4) * L[j]; carry = x[j] >> 8; x[j] &= 255; }
        for (var j = 0; j < 32; j++) x[j] -= carry * L[j];
        for (var i = 0; i < 32; i++) { x[i + 1] += x[i] >> 8; r[off + i] = (byte)(x[i] & 255); }
    }

    private static void Reduce(byte[] r)
    {
        var x = new long[64];
        for (var i = 0; i < 64; i++) x[i] = r[i];
        Array.Clear(r);
        ModL(r, 0, x);
    }

    /// <summary>Clé publique Ed25519 à partir de la graine de 32 octets.</summary>
    public static byte[] Ed25519PublicKey(ReadOnlySpan<byte> seed)
    {
        if (seed.Length != 32) throw new ArgumentException("Graine Ed25519 invalide");
        var d = SHA512.HashData(seed);
        d[0] &= 248; d[31] &= 127; d[31] |= 64;
        var p = P4(); ScalarBase(p, d);
        var pk = new byte[32]; PackPoint(pk, 0, p);
        CryptographicOperations.ZeroMemory(d);
        return pk;
    }

    /// <summary>Signature Ed25519 détachée (64 octets), déterministe.</summary>
    public static byte[] Ed25519Sign(ReadOnlySpan<byte> seed, ReadOnlySpan<byte> message)
    {
        var pk = Ed25519PublicKey(seed);
        var d = SHA512.HashData(seed);
        d[0] &= 248; d[31] &= 127; d[31] |= 64;

        var rIn = new byte[32 + message.Length];
        d.AsSpan(32, 32).CopyTo(rIn); message.CopyTo(rIn.AsSpan(32));
        var r = SHA512.HashData(rIn); Reduce(r);
        var p = P4(); ScalarBase(p, r);
        var sig = new byte[64];
        PackPoint(sig, 0, p);

        var hIn = new byte[64 + message.Length];
        sig.AsSpan(0, 32).CopyTo(hIn); pk.CopyTo(hIn, 32); message.CopyTo(hIn.AsSpan(64));
        var h = SHA512.HashData(hIn); Reduce(h);

        var x = new long[64];
        for (var i = 0; i < 32; i++) x[i] = r[i];
        for (var i = 0; i < 32; i++) for (var j = 0; j < 32; j++) x[i + j] += h[i] * (long)d[j];
        ModL(sig, 32, x);
        CryptographicOperations.ZeroMemory(d); CryptographicOperations.ZeroMemory(r);
        return sig;
    }

    private static bool UnpackNeg(long[][] r, ReadOnlySpan<byte> p)
    {
        var t = new long[16]; var chk = new long[16]; var num = new long[16]; var den = new long[16];
        var den2 = new long[16]; var den4 = new long[16]; var den6 = new long[16];
        Set(r[2], Gf1); Unpack(r[1], p); S(num, r[1]); M(den, num, D); Z(num, num, r[2]); A(den, r[2], den);
        S(den2, den); S(den4, den2); M(den6, den4, den2); M(t, den6, num); M(t, t, den);
        Pow2523(t, t); M(t, t, num); M(t, t, den); M(t, t, den); M(r[0], t, den);
        S(chk, r[0]); M(chk, chk, den); if (Neq(chk, num)) M(r[0], r[0], I);
        S(chk, r[0]); M(chk, chk, den); if (Neq(chk, num)) return false;
        if (Par(r[0]) == (p[31] >> 7)) Z(r[0], Gf0, r[0]);
        M(r[3], r[0], r[1]);
        return true;
    }

    // S doit être strictement inférieur à l'ordre du groupe (signatures non malléables, comme OpenSSL).
    private static bool ScalarIsCanonical(ReadOnlySpan<byte> s)
    {
        for (var i = 31; i >= 0; i--)
        {
            if (s[i] < L[i]) return true;
            if (s[i] > L[i]) return false;
        }
        return false;
    }

    public static bool Ed25519Verify(ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> message, ReadOnlySpan<byte> signature)
    {
        if (publicKey.Length != 32 || signature.Length != 64) return false;
        if (!ScalarIsCanonical(signature[32..])) return false;
        var q = P4();
        if (!UnpackNeg(q, publicKey)) return false;
        var hIn = new byte[64 + message.Length];
        signature[..32].CopyTo(hIn); publicKey.CopyTo(hIn.AsSpan(32)); message.CopyTo(hIn.AsSpan(64));
        var h = SHA512.HashData(hIn); Reduce(h);
        var p = P4(); ScalarMultPoint(p, q, h);
        var q2 = P4(); ScalarBase(q2, signature[32..]);
        Add(p, q2);
        var t = new byte[32]; PackPoint(t, 0, p);
        return CryptographicOperations.FixedTimeEquals(signature[..32], t);
    }
}
