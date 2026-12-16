using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Asukey.Core.Crypto;

namespace Asukey.Core.Ssh;

public sealed class SshException(string message) : Exception(message);

/// <summary>Clé SSH en mémoire (Ed25519, ECDSA P-256 ou RSA). Formats OpenSSH (clé publique et « openssh-key-v1 »).</summary>
public sealed class SshKey
{
    public required string Type { get; init; }          // ssh-ed25519 | ecdsa-sha2-nistp256 | ssh-rsa
    public required byte[] PublicBlob { get; init; }
    public string Comment { get; set; } = "";
    internal byte[]? EdSeed { get; init; }
    internal ECParameters? Ec { get; init; }
    internal RSAParameters? Rsa { get; init; }

    public string PublicKeyLine => $"{Type} {Convert.ToBase64String(PublicBlob)}{(Comment.Length > 0 ? " " + Comment : "")}";
    public string Fingerprint => "SHA256:" + Convert.ToBase64String(SHA256.HashData(PublicBlob)).TrimEnd('=');
    public string Label => Type switch { "ssh-ed25519" => "Ed25519", "ecdsa-sha2-nistp256" => "ECDSA P-256", _ => $"RSA {(Rsa?.Modulus?.Length ?? 0) * 8}" };

    /* ---------- Génération ---------- */
    public static SshKey Generate(string type = "ed25519", string comment = "")
    {
        switch (type)
        {
            case "ed25519":
                {
                    var seed = Enc.Random(32);
                    return FromEd25519(seed, comment);
                }
            case "ecdsa":
                {
                    using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                    return FromEc(ec.ExportParameters(true), comment);
                }
            case "rsa":
                {
                    using var rsa = RSA.Create(4096);
                    return FromRsa(rsa.ExportParameters(true), comment);
                }
            default: throw new SshException("Type de clé inconnu");
        }
    }

    private static SshKey FromEd25519(byte[] seed, string comment)
    {
        var pub = Curve25519.Ed25519PublicKey(seed);
        var w = new SshWriter(); w.String("ssh-ed25519"); w.String(pub);
        return new SshKey { Type = "ssh-ed25519", PublicBlob = w.ToArray(), EdSeed = seed, Comment = comment };
    }

    private static SshKey FromEc(ECParameters p, string comment)
    {
        var w = new SshWriter(); w.String("ecdsa-sha2-nistp256"); w.String("nistp256"); w.String(EcPoint(p));
        return new SshKey { Type = "ecdsa-sha2-nistp256", PublicBlob = w.ToArray(), Ec = p, Comment = comment };
    }

    private static SshKey FromRsa(RSAParameters p, string comment)
    {
        var w = new SshWriter(); w.String("ssh-rsa"); w.MPInt(p.Exponent!); w.MPInt(p.Modulus!);
        return new SshKey { Type = "ssh-rsa", PublicBlob = w.ToArray(), Rsa = p, Comment = comment };
    }

    private static byte[] EcPoint(ECParameters p) => [0x04, .. p.Q.X!, .. p.Q.Y!];

    /* ---------- Signature (protocole SSH) ---------- */
    public const uint RsaSha256 = 2, RsaSha512 = 4;

    public byte[] Sign(byte[] data, uint flags = 0)
    {
        var w = new SshWriter();
        switch (Type)
        {
            case "ssh-ed25519":
                w.String("ssh-ed25519"); w.String(Curve25519.Ed25519Sign(EdSeed!, data)); break;
            case "ecdsa-sha2-nistp256":
                {
                    using var ec = ECDsa.Create(Ec!.Value);
                    var sig = ec.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
                    var inner = new SshWriter(); inner.MPInt(sig[..32]); inner.MPInt(sig[32..]);
                    w.String("ecdsa-sha2-nistp256"); w.String(inner.ToArray()); break;
                }
            case "ssh-rsa":
                {
                    using var rsa = RSA.Create(Rsa!.Value);
                    var (name, hash) = (flags & RsaSha512) != 0 ? ("rsa-sha2-512", HashAlgorithmName.SHA512)
                        : (flags & RsaSha256) != 0 ? ("rsa-sha2-256", HashAlgorithmName.SHA256)
                        : throw new SshException("Signature RSA-SHA1 refusée (obsolète)");
                    w.String(name); w.String(rsa.SignData(data, hash, RSASignaturePadding.Pkcs1)); break;
                }
            default: throw new SshException("Type de clé inconnu");
        }
        return w.ToArray();
    }

    /* ---------- Format OpenSSH (non chiffré : la clé est stockée dans le coffre chiffré) ---------- */
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("openssh-key-v1\0");

    public string ToOpenSsh()
    {
        var check = BinaryPrimitives.ReadUInt32BigEndian(Enc.Random(4));
        var p = new SshWriter(); p.UInt32(check); p.UInt32(check); p.String(Type);
        switch (Type)
        {
            case "ssh-ed25519":
                {
                    var pub = Curve25519.Ed25519PublicKey(EdSeed!);
                    p.String(pub); p.String([.. EdSeed!, .. pub]); break;
                }
            case "ecdsa-sha2-nistp256":
                p.String("nistp256"); p.String(EcPoint(Ec!.Value)); p.MPInt(Ec.Value.D!); break;
            default:
                {
                    var r = Rsa!.Value;
                    p.MPInt(r.Modulus!); p.MPInt(r.Exponent!); p.MPInt(r.D!); p.MPInt(r.InverseQ!); p.MPInt(r.P!); p.MPInt(r.Q!); break;
                }
        }
        p.String(Comment);
        for (byte i = 1; p.Length % 8 != 0; i++) p.Byte(i);
        var w = new SshWriter(); w.Raw(Magic); w.String("none"); w.String("none"); w.String([]); w.UInt32(1); w.String(PublicBlob); w.String(p.ToArray());
        var b64 = Convert.ToBase64String(w.ToArray());
        var sb = new StringBuilder("-----BEGIN OPENSSH PRIVATE KEY-----\n");
        for (var i = 0; i < b64.Length; i += 70) sb.Append(b64.AsSpan(i, Math.Min(70, b64.Length - i))).Append('\n');
        return sb.Append("-----END OPENSSH PRIVATE KEY-----\n").ToString();
    }

    public static SshKey Parse(string pem)
    {
        var text = pem.Trim();
        if (!text.StartsWith("-----BEGIN OPENSSH PRIVATE KEY-----", StringComparison.Ordinal))
        {
            if (text.Contains("BEGIN RSA PRIVATE KEY", StringComparison.Ordinal) || text.Contains("BEGIN PRIVATE KEY", StringComparison.Ordinal) || text.Contains("BEGIN EC PRIVATE KEY", StringComparison.Ordinal))
                return ParsePem(text);
            throw new SshException("Format de clé privée non reconnu");
        }
        var body = string.Concat(text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("-----", StringComparison.Ordinal)));
        var r = new SshReader(Convert.FromBase64String(body));
        if (!r.Raw(Magic.Length).SequenceEqual(Magic)) throw new SshException("Clé OpenSSH invalide");
        var cipher = r.Str(); r.Str(); r.Bytes();
        if (cipher != "none") throw new SshException("Cette clé est protégée par une phrase de passe : retire-la d'abord (ssh-keygen -p -N \"\" -f clé) puis importe-la, asukey la chiffrera");
        if (r.UInt32() != 1) throw new SshException("Fichier à plusieurs clés non pris en charge");
        r.Bytes();
        var p = new SshReader(r.Bytes());
        if (p.UInt32() != p.UInt32()) throw new SshException("Clé OpenSSH corrompue");
        var type = p.Str();
        SshKey key;
        switch (type)
        {
            case "ssh-ed25519":
                {
                    p.Bytes(); var priv = p.Bytes();
                    if (priv.Length < 32) throw new SshException("Clé OpenSSH ed25519 trop courte");
                    key = FromEd25519(priv[..32], "");
                    break;
                }
            case "ecdsa-sha2-nistp256":
                {
                    p.Str(); var q = p.Bytes(); var d = Fixed(p.Bytes(), 32);
                    if (q.Length < 65 || q[0] != 0x04) throw new SshException("Point ECDSA OpenSSH invalide");
                    key = FromEc(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = q[1..33], Y = q[33..65] }, D = d }, "");
                    break;
                }
            case "ssh-rsa":
                {
                    var n = Unsigned(p.Bytes()); var e = Unsigned(p.Bytes()); var d = Unsigned(p.Bytes()); var iqmp = Unsigned(p.Bytes()); var pp = Unsigned(p.Bytes()); var qq = Unsigned(p.Bytes());
                    key = FromRsa(RsaParams(n, e, d, pp, qq, iqmp), "");
                    break;
                }
            default: throw new SshException($"Type de clé « {type} » non pris en charge");
        }
        key.Comment = p.Str();
        return key;
    }

    private static SshKey ParsePem(string pem)
    {
        if (pem.Contains("ENCRYPTED", StringComparison.Ordinal)) throw new SshException("Clé chiffrée : retire la phrase de passe avant l'import");
        try
        {
            using var rsa = RSA.Create(); rsa.ImportFromPem(pem);
            return FromRsa(rsa.ExportParameters(true), "");
        }
        catch (Exception e) when (e is CryptographicException or ArgumentException)
        {
            try
            {
                using var ec = ECDsa.Create(); ec.ImportFromPem(pem);
                var prm = ec.ExportParameters(true);
                if (prm.Curve.Oid.Value != ECCurve.NamedCurves.nistP256.Oid.Value) throw new SshException("Seule la courbe P-256 est prise en charge");
                return FromEc(prm, "");
            }
            catch (Exception e2) when (e2 is CryptographicException or ArgumentException)
            {
                throw new SshException("Clé PEM non reconnue");
            }
        }
    }

    private static RSAParameters RsaParams(byte[] n, byte[] e, byte[] d, byte[] p, byte[] q, byte[] iqmp)
    {
        var half = (n.Length + 1) / 2;
        var bd = new BigInteger(d, true, true);
        var dp = BigInteger.Remainder(bd, new BigInteger(p, true, true) - 1).ToByteArray(true, true);
        var dq = BigInteger.Remainder(bd, new BigInteger(q, true, true) - 1).ToByteArray(true, true);
        return new RSAParameters { Modulus = n, Exponent = e, D = Fixed(d, n.Length), P = Fixed(p, half), Q = Fixed(q, half), DP = Fixed(dp, half), DQ = Fixed(dq, half), InverseQ = Fixed(iqmp, half) };
    }

    private static byte[] Unsigned(byte[] b) { var i = 0; while (i < b.Length - 1 && b[i] == 0) i++; return b[i..]; }
    private static byte[] Fixed(byte[] b, int len)
    {
        b = Unsigned(b);
        if (b.Length > len) throw new SshException("Clé invalide");
        var r = new byte[len]; b.CopyTo(r, len - b.Length); return r;
    }

    /// <summary>Vérifie une signature SSH (utile aux tests et à l'affichage).</summary>
    public static bool Verify(byte[] publicBlob, byte[] data, byte[] signature)
    {
        var pr = new SshReader(publicBlob); var type = pr.Str();
        var sr = new SshReader(signature); var algo = sr.Str(); var sig = sr.Bytes();
        switch (type)
        {
            case "ssh-ed25519": return algo == type && Curve25519.Ed25519Verify(pr.Bytes(), data, sig);
            case "ecdsa-sha2-nistp256":
                {
                    pr.Str(); var q = pr.Bytes();
                    using var ec = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = q[1..33], Y = q[33..65] } });
                    var ir = new SshReader(sig); byte[] rs = [.. Fixed(ir.Bytes(), 32), .. Fixed(ir.Bytes(), 32)];
                    return ec.VerifyData(data, rs, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
                }
            case "ssh-rsa":
                {
                    var e = Unsigned(pr.Bytes()); var n = Unsigned(pr.Bytes());
                    using var rsa = RSA.Create(new RSAParameters { Modulus = n, Exponent = e });
                    var h = algo switch { "rsa-sha2-256" => HashAlgorithmName.SHA256, "rsa-sha2-512" => HashAlgorithmName.SHA512, _ => default };
                    return h != default && rsa.VerifyData(data, sig, h, RSASignaturePadding.Pkcs1);
                }
            default: return false;
        }
    }
}

internal sealed class SshWriter
{
    private readonly MemoryStream _ms = new();
    public int Length => (int)_ms.Length;
    public void Byte(byte b) => _ms.WriteByte(b);
    public void Raw(ReadOnlySpan<byte> b) => _ms.Write(b);
    public void UInt32(uint v) { Span<byte> b = stackalloc byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); _ms.Write(b); }
    public void String(ReadOnlySpan<byte> b) { UInt32((uint)b.Length); _ms.Write(b); }
    public void String(string s) => String(Encoding.UTF8.GetBytes(s));
    public void MPInt(byte[] unsignedBigEndian)
    {
        var i = 0; while (i < unsignedBigEndian.Length && unsignedBigEndian[i] == 0) i++;
        var v = unsignedBigEndian.AsSpan(i);
        if (v.Length > 0 && (v[0] & 0x80) != 0) { UInt32((uint)v.Length + 1); _ms.WriteByte(0); _ms.Write(v); }
        else String(v);
    }
    public byte[] ToArray() => _ms.ToArray();
}

internal sealed class SshReader(byte[] data)
{
    private int _pos;
    public bool End => _pos >= data.Length;
    public byte Byte() => _pos < data.Length ? data[_pos++] : throw new SshException("Message SSH tronqué");
    public byte[] Raw(int n)
    {
        if (n < 0 || _pos + n > data.Length) throw new SshException("Message SSH tronqué");
        var r = data[_pos..(_pos + n)]; _pos += n; return r;
    }
    public uint UInt32() => BinaryPrimitives.ReadUInt32BigEndian(Raw(4));
    public byte[] Bytes() { var n = UInt32(); return n > 1 << 24 ? throw new SshException("Message SSH trop long") : Raw((int)n); }
    public string Str() => Encoding.UTF8.GetString(Bytes());
}
