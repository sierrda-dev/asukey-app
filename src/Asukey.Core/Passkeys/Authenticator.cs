using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Model;

namespace Asukey.Core.Passkeys;

public sealed class PasskeyException(string code) : Exception(code) { public string Code { get; } = code; }

/// <summary>Encodeur CBOR minimal (entiers, octets, textes, tableaux, tables ordonnées).</summary>
public static class Cbor
{
    private static void Head(MemoryStream o, int major, ulong n)
    {
        if (n < 24) o.WriteByte((byte)((major << 5) | (int)n));
        else if (n < 256) { o.WriteByte((byte)((major << 5) | 24)); o.WriteByte((byte)n); }
        else if (n < 65536) { o.WriteByte((byte)((major << 5) | 25)); o.WriteByte((byte)(n >> 8)); o.WriteByte((byte)n); }
        else { o.WriteByte((byte)((major << 5) | 26)); for (var s = 24; s >= 0; s -= 8) o.WriteByte((byte)(n >> s)); }
    }

    public static byte[] Encode(object v) { using var o = new MemoryStream(); Write(o, v); return o.ToArray(); }

    private static void Write(MemoryStream o, object v)
    {
        switch (v)
        {
            case byte[] b: Head(o, 2, (ulong)b.Length); o.Write(b); break;
            case bool f: o.WriteByte(f ? (byte)0xF5 : (byte)0xF4); break;
            case int i: if (i >= 0) Head(o, 0, (ulong)i); else Head(o, 1, (ulong)(-1L - i)); break;
            case string s: var u = Encoding.UTF8.GetBytes(s); Head(o, 3, (ulong)u.Length); o.Write(u); break;
            case IList<object> a: Head(o, 4, (ulong)a.Count); foreach (var x in a) Write(o, x); break;
            case IList<KeyValuePair<object, object>> m: Head(o, 5, (ulong)m.Count); foreach (var (k, x) in m) { Write(o, k); Write(o, x); } break;
            default: throw new ArgumentException("Type CBOR non pris en charge");
        }
    }
}

public sealed record CreateRequest(string Origin, string? RpId, string? RpName, string UserId, string? UserName, string? UserDisplayName, string ClientDataJson);
public sealed record CreateResponse(string Id, string ClientDataJSON, string AttestationObject, string AuthenticatorData, string PublicKey, int PublicKeyAlgorithm, string[] Transports);
public sealed record AssertResponse(string Id, string ClientDataJSON, string AuthenticatorData, string Signature, string UserHandle);

/// <summary>
/// Authentificateur WebAuthn logiciel (passkeys) — ES256 (P-256), attestation « none ».
/// Compatible avec la version Electron : mêmes enregistrements dans les éléments Connexion.
/// </summary>
public static partial class Authenticator
{
    public static readonly byte[] Aaguid = Convert.FromHexString("c0ffe5e0a7b84d2e9f1c3b5d7e9a1c3e");
    private const byte UP = 0x01, UV = 0x04, BE = 0x08, BS = 0x10, AT = 0x40;

    public static string CheckRp(string origin, string? rpId)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var u)) throw new PasskeyException("ORIGIN");
        var host = u.Host.ToLowerInvariant();
        var secure = u.Scheme == "https" || (u.Scheme == "http" && (host == "localhost" || host.EndsWith(".localhost", StringComparison.Ordinal)));
        if (!secure) throw new PasskeyException("INSECURE");
        var rp = (string.IsNullOrEmpty(rpId) ? host : rpId).ToLowerInvariant();
        if (!(host == rp || host.EndsWith("." + rp, StringComparison.Ordinal))) throw new PasskeyException("RPID");
        if (rp != "localhost" && !rp.Contains('.', StringComparison.Ordinal)) throw new PasskeyException("RPID");
        // Comme Ctap.CheckRpId : refuser un suffixe public (« co.uk », « github.io ») comme rpId.
        if (rp != "localhost" && Bridge.PublicSuffixList.IsPublicSuffix(rp)) throw new PasskeyException("RPID");
        return rp;
    }

    private static byte[] CheckClientData(string b64u, string type, string origin)
    {
        var raw = Enc.UnB64Url(b64u);
        try
        {
            var c = JsonNode.Parse(raw)!.AsObject();
            if (c["type"]?.GetValue<string>() != type || c["origin"]?.GetValue<string>() != origin || string.IsNullOrEmpty(c["challenge"]?.GetValue<string>()))
                throw new PasskeyException("CLIENT_DATA");
        }
        catch (Exception e) when (e is not PasskeyException) { throw new PasskeyException("CLIENT_DATA"); }
        return SHA256.HashData(raw);
    }

    private static byte[] AuthData(string rpId, byte flags, byte[]? attested = null)
        => [.. SHA256.HashData(Encoding.UTF8.GetBytes(rpId)), flags, 0, 0, 0, 0, .. attested ?? []];

    public static (PasskeyRecord Record, CreateResponse Response) Create(CreateRequest req)
    {
        var rpId = CheckRp(req.Origin, req.RpId);
        CheckClientData(req.ClientDataJson, "webauthn.create", req.Origin);
        if (string.IsNullOrEmpty(req.UserId)) throw new PasskeyException("USER");
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var q = ec.ExportParameters(false).Q;
        var coseKey = Cbor.Encode(new List<KeyValuePair<object, object>> { new(1, 2), new(3, -7), new(-1, 1), new(-2, q.X!), new(-3, q.Y!) });
        var credId = Enc.Random(32);
        byte[] attested = [.. Aaguid, (byte)(credId.Length >> 8), (byte)credId.Length, .. credId, .. coseKey];
        var ad = AuthData(rpId, (byte)(UP | UV | BE | BS | AT), attested);
        var att = Cbor.Encode(new List<KeyValuePair<object, object>> { new("fmt", "none"), new("attStmt", new List<KeyValuePair<object, object>>()), new("authData", ad) });
        var rec = new PasskeyRecord
        {
            Id = Enc.B64Url(credId), RpId = rpId, RpName = Cut(req.RpName ?? rpId, 120), UserId = req.UserId,
            UserName = Cut(req.UserName ?? "", 200), UserDisplayName = Cut(req.UserDisplayName ?? "", 200),
            PrivateKey = Enc.B64(ec.ExportPkcs8PrivateKey()), Alg = -7, Created = Clock.Now(),
        };
        return (rec, new CreateResponse(rec.Id, req.ClientDataJson, Enc.B64Url(att), Enc.B64Url(ad), Enc.B64Url(ec.ExportSubjectPublicKeyInfo()), -7, ["internal", "hybrid"]));
    }

    public static AssertResponse Assert(PasskeyRecord rec, string origin, string? rpId, string clientDataJson)
    {
        var rp = CheckRp(origin, rpId);
        if (rec.RpId != rp) throw new PasskeyException("RPID");
        var cdHash = CheckClientData(clientDataJson, "webauthn.get", origin);
        var ad = AuthData(rp, (byte)(UP | UV | BE | BS));
        using var ec = ECDsa.Create();
        ec.ImportPkcs8PrivateKey(Enc.UnB64(rec.PrivateKey), out _);
        var sig = ec.SignData([.. ad, .. cdHash], HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return new AssertResponse(rec.Id, clientDataJson, Enc.B64Url(ad), Enc.B64Url(sig), rec.UserId);
    }

    private static string Cut(string s, int n) => s.Length > n ? s[..n] : s;
}
