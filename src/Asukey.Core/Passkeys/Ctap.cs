using System.Security.Cryptography;
using System.Text;
using Asukey.Core.Crypto;
using Asukey.Core.Model;

namespace Asukey.Core.Passkeys;

/// <summary>
/// Lecteur CBOR (RFC 8949) limité à ce qu'utilise CTAP2 : entiers, octets, textes, tableaux, tables, booléens, null.
/// Rend des objets .NET : long, byte[], string, List&lt;object?&gt;, Dictionary&lt;object, object?&gt;, bool, null.
/// </summary>
public static class CborReader
{
    private const int MaxDepth = 16, MaxItems = 10_000;

    public static object? Decode(ReadOnlySpan<byte> data) => Decode(data, out _);

    public static object? Decode(ReadOnlySpan<byte> data, out int consumed)
    {
        var pos = 0; var budget = MaxItems;
        var v = Read(data, ref pos, 0, ref budget);
        consumed = pos;
        return v;
    }

    private static ulong Arg(ReadOnlySpan<byte> d, ref int p, int info)
    {
        if (info < 24) return (ulong)info;
        var n = info switch { 24 => 1, 25 => 2, 26 => 4, 27 => 8, _ => throw new PasskeyException("CBOR") };
        if (p + n > d.Length) throw new PasskeyException("CBOR");
        ulong v = 0;
        for (var i = 0; i < n; i++) v = (v << 8) | d[p++];
        return v;
    }

    private static object? Read(ReadOnlySpan<byte> d, ref int p, int depth, ref int budget)
    {
        if (depth > MaxDepth || --budget < 0 || p >= d.Length) throw new PasskeyException("CBOR");
        var b = d[p++];
        int major = b >> 5, info = b & 31;
        switch (major)
        {
            case 0:
            case 1:
                {
                    // Entiers au-delà de ±2^63 : refusés (CTAP n'en utilise jamais), sans dépassement de capacité.
                    var n = Arg(d, ref p, info);
                    if (n > long.MaxValue) throw new PasskeyException("CBOR");
                    return major == 0 ? (long)n : -1 - (long)n;
                }
            case 2:
            case 3:
                {
                    var len = Arg(d, ref p, info);
                    if (len > (ulong)(d.Length - p)) throw new PasskeyException("CBOR");
                    var bytes = d.Slice(p, (int)len).ToArray(); p += (int)len;
                    return major == 2 ? bytes : Encoding.UTF8.GetString(bytes);
                }
            case 4:
                {
                    var n = Arg(d, ref p, info);
                    if (n > (ulong)(d.Length - p)) throw new PasskeyException("CBOR");
                    var list = new List<object?>((int)n);
                    for (ulong i = 0; i < n; i++) list.Add(Read(d, ref p, depth + 1, ref budget));
                    return list;
                }
            case 5:
                {
                    var n = Arg(d, ref p, info);
                    if (n > (ulong)(d.Length - p)) throw new PasskeyException("CBOR");
                    var map = new Dictionary<object, object?>((int)n);
                    for (ulong i = 0; i < n; i++)
                    {
                        var k = Read(d, ref p, depth + 1, ref budget) ?? throw new PasskeyException("CBOR");
                        map[k] = Read(d, ref p, depth + 1, ref budget);
                    }
                    return map;
                }
            case 6: Arg(d, ref p, info); return Read(d, ref p, depth + 1, ref budget); // étiquette ignorée
            case 7:
                return info switch
                {
                    20 => false, 21 => true, 22 or 23 => null,
                    _ => throw new PasskeyException("CBOR"),
                };
            default: throw new PasskeyException("CBOR");
        }
    }

    // Accès typés aux tables CTAP (clés entières ou textes).
    public static object? Get(this Dictionary<object, object?> m, object key)
    {
        if (key is int i) key = (long)i;
        return m.TryGetValue(key, out var v) ? v : null;
    }
    public static byte[]? Bytes(this Dictionary<object, object?> m, object key) => m.Get(key) as byte[];
    public static string? Text(this Dictionary<object, object?> m, object key) => m.Get(key) as string;
    public static Dictionary<object, object?>? Map(this Dictionary<object, object?> m, object key) => m.Get(key) as Dictionary<object, object?>;
    public static List<object?>? Array(this Dictionary<object, object?> m, object key) => m.Get(key) as List<object?>;
}

/// <summary>Descripteur de passkey dans une liste d'exclusion ou d'autorisation.</summary>
public sealed record CredentialDescriptor(byte[] Id, string Type);

/// <summary>Requête authenticatorMakeCredential (CTAP2, commande 0x01) transmise par Windows.</summary>
public sealed record MakeCredentialRequest(
    byte[] ClientDataHash, string RpId, string? RpName, byte[] UserId, string? UserName, string? UserDisplayName,
    IReadOnlyList<int> Algorithms, IReadOnlyList<CredentialDescriptor> Exclude, bool ResidentKey, bool UserVerification);

/// <summary>Requête authenticatorGetAssertion (CTAP2, commande 0x02) transmise par Windows.</summary>
public sealed record GetAssertionRequest(
    string RpId, byte[] ClientDataHash, IReadOnlyList<CredentialDescriptor> Allow, bool UserPresence, bool UserVerification);

/// <summary>Passkey créée pour Windows : à enregistrer dans le coffre, puis à renvoyer sous forme d'attestation.</summary>
public sealed record PlatformCredential(PasskeyRecord Record, byte[] CredentialId, byte[] AuthenticatorData, byte[] AttestationObject);

/// <summary>Assertion signée pour Windows.</summary>
public sealed record PlatformAssertion(byte[] CredentialId, byte[] AuthenticatorData, byte[] Signature, byte[] UserId, string UserName, string UserDisplayName);

/// <summary>
/// Protocole CTAP2 entre Windows 11 et asukey quand asukey est le gestionnaire de passkeys de Windows (0.1.8).
/// Windows a déjà vérifié l'origine du site et calculé le haché des données client : asukey reçoit l'identifiant du
/// site (rpId) et ce haché, crée ou retrouve la passkey, et signe. Les passkeys sont les mêmes que celles de
/// l'extension (ES256, clé privée chiffrée dans le coffre), donc utilisables des deux côtés.
/// </summary>
public static class Ctap
{
    public const byte CmdMakeCredential = 0x01, CmdGetAssertion = 0x02;
    private const byte UP = 0x01, UV = 0x04, BE = 0x08, BS = 0x10, AT = 0x40;

    /// <summary>Corps CBOR de la requête : avec ou sans l'octet de commande CTAP en tête.</summary>
    private static Dictionary<object, object?> Body(ReadOnlySpan<byte> request, byte command)
    {
        if (request.Length == 0) throw new PasskeyException("CBOR");
        if (request[0] == command) request = request[1..];
        if (request.Length == 0 || request[0] >> 5 != 5) throw new PasskeyException("CBOR"); // une table CBOR est attendue
        return CborReader.Decode(request, out var used) is Dictionary<object, object?> m && used == request.Length ? m : throw new PasskeyException("CBOR");
    }

    private static List<CredentialDescriptor> Descriptors(List<object?>? list)
    {
        var r = new List<CredentialDescriptor>();
        foreach (var x in list ?? [])
            if (x is Dictionary<object, object?> d && d.Bytes("id") is { Length: > 0 and <= 1024 } id)
                r.Add(new CredentialDescriptor(id, d.Text("type") ?? "public-key"));
        return r;
    }

    private static bool Option(Dictionary<object, object?>? options, string name, bool fallback)
        => options?.Get(name) is bool b ? b : fallback;

    public static MakeCredentialRequest ParseMakeCredential(ReadOnlySpan<byte> request)
    {
        var m = Body(request, CmdMakeCredential);
        var hash = m.Bytes(1) is { Length: 32 } h ? h : throw new PasskeyException("CLIENT_DATA");
        var rp = m.Map(2) ?? throw new PasskeyException("RPID");
        var rpId = rp.Text("id") is { Length: > 0 } id ? id.ToLowerInvariant() : throw new PasskeyException("RPID");
        var user = m.Map(3) ?? throw new PasskeyException("USER");
        var userId = user.Bytes("id") is { Length: > 0 and <= 64 } uid ? uid : throw new PasskeyException("USER");
        var algs = new List<int>();
        foreach (var x in m.Array(4) ?? [])
            if (x is Dictionary<object, object?> p && p.Text("type") == "public-key" && p.Get("alg") is long a && a is >= int.MinValue and <= int.MaxValue)
                algs.Add((int)a);
        var options = m.Map(7);
        return new MakeCredentialRequest(hash, rpId, rp.Text("name"), userId, user.Text("name"), user.Text("displayName"),
            algs, Descriptors(m.Array(5)), Option(options, "rk", false), Option(options, "uv", false));
    }

    public static GetAssertionRequest ParseGetAssertion(ReadOnlySpan<byte> request)
    {
        var m = Body(request, CmdGetAssertion);
        var rpId = m.Text(1) is { Length: > 0 } id ? id.ToLowerInvariant() : throw new PasskeyException("RPID");
        var hash = m.Bytes(2) is { Length: 32 } h ? h : throw new PasskeyException("CLIENT_DATA");
        var options = m.Map(5);
        return new GetAssertionRequest(rpId, hash, Descriptors(m.Array(3)), Option(options, "up", true), Option(options, "uv", false));
    }

    /// <summary>
    /// Identifiant de site acceptable : un nom de domaine (pas une adresse IP, pas un suffixe public comme « co.uk »),
    /// ou localhost. Windows a déjà vérifié qu'il correspond à la page ; asukey refuse en plus ce qui n'a pas de sens.
    /// </summary>
    public static void CheckRpId(string rpId)
    {
        if (rpId.Length is 0 or > 253 || rpId.Any(c => char.IsWhiteSpace(c) || c is '/' or ':' or '@')) throw new PasskeyException("RPID");
        if (rpId == "localhost") return;
        if (!rpId.Contains('.', StringComparison.Ordinal) || System.Net.IPAddress.TryParse(rpId, out _)) throw new PasskeyException("RPID");
        if (Bridge.PublicSuffixList.IsPublicSuffix(rpId)) throw new PasskeyException("RPID");
    }

    /// <summary>authenticatorGetInfo d'asukey, transmis à Windows à l'enregistrement du gestionnaire de passkeys.</summary>
    public static byte[] AuthenticatorInfo() => Cbor.Encode(new List<KeyValuePair<object, object>>
    {
        new(1, new List<object> { "FIDO_2_0", "FIDO_2_1" }),
        new(3, Authenticator.Aaguid),
        new(4, new List<KeyValuePair<object, object>> { new("rk", true), new("up", true), new("uv", true) }),
        new(9, new List<object> { "internal", "hybrid" }),
        new(10, new List<object> { new List<KeyValuePair<object, object>> { new("alg", -7), new("type", "public-key") } }),
    });

    private static byte[] AuthData(string rpId, byte flags, byte[]? attested = null)
        => [.. SHA256.HashData(Encoding.UTF8.GetBytes(rpId)), flags, 0, 0, 0, 0, .. attested ?? []];

    /// <summary>Crée une passkey ES256 (P-256). <paramref name="userVerified"/> : Windows Hello ou mot de passe maître.</summary>
    public static PlatformCredential MakeCredential(MakeCredentialRequest req, bool userVerified)
    {
        CheckRpId(req.RpId);
        if (req.Algorithms.Count > 0 && !req.Algorithms.Contains(-7)) throw new PasskeyException("ALGORITHM");
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var q = ec.ExportParameters(false).Q;
        var coseKey = Cbor.Encode(new List<KeyValuePair<object, object>> { new(1, 2), new(3, -7), new(-1, 1), new(-2, q.X!), new(-3, q.Y!) });
        var credId = Enc.Random(32);
        byte[] attested = [.. Authenticator.Aaguid, (byte)(credId.Length >> 8), (byte)credId.Length, .. credId, .. coseKey];
        var flags = (byte)(UP | BE | BS | AT | (userVerified ? UV : 0));
        var ad = AuthData(req.RpId, flags, attested);
        var att = Cbor.Encode(new List<KeyValuePair<object, object>> { new("fmt", "none"), new("attStmt", new List<KeyValuePair<object, object>>()), new("authData", ad) });
        var rec = new PasskeyRecord
        {
            Id = Enc.B64Url(credId), RpId = req.RpId, RpName = Cut(req.RpName ?? req.RpId, 120), UserId = Enc.B64Url(req.UserId),
            UserName = Cut(req.UserName ?? "", 200), UserDisplayName = Cut(req.UserDisplayName ?? "", 200),
            PrivateKey = Enc.B64(ec.ExportPkcs8PrivateKey()), Alg = -7, Created = Clock.Now(),
        };
        return new PlatformCredential(rec, credId, ad, att);
    }

    /// <summary>Signe une assertion pour la passkey <paramref name="rec"/>.</summary>
    public static PlatformAssertion GetAssertion(PasskeyRecord rec, GetAssertionRequest req, bool userVerified)
    {
        if (!string.Equals(rec.RpId, req.RpId, StringComparison.Ordinal)) throw new PasskeyException("RPID");
        var flags = (byte)((req.UserPresence ? UP : 0) | BE | BS | (userVerified ? UV : 0));
        var ad = AuthData(req.RpId, flags);
        using var ec = ECDsa.Create();
        ec.ImportPkcs8PrivateKey(Enc.UnB64(rec.PrivateKey), out _);
        var sig = ec.SignData([.. ad, .. req.ClientDataHash], HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return new PlatformAssertion(Enc.UnB64Url(rec.Id), ad, sig, Enc.UnB64Url(rec.UserId), rec.UserName, rec.UserDisplayName);
    }

    /// <summary>
    /// Réponse authenticatorMakeCredential encodée par asukey (octet d'état CTAP2_OK puis table CBOR), utilisée si
    /// Windows ne propose pas son propre encodeur.
    /// </summary>
    public static byte[] EncodeMakeCredentialResponse(PlatformCredential c) =>
        [0x00, .. Cbor.Encode(new List<KeyValuePair<object, object>>
        {
            new(1, "none"), new(2, c.AuthenticatorData), new(3, new List<KeyValuePair<object, object>>()),
        })];

    /// <summary>Réponse authenticatorGetAssertion (octet d'état CTAP2_OK puis table CBOR).</summary>
    public static byte[] EncodeGetAssertionResponse(PlatformAssertion a)
    {
        var user = new List<KeyValuePair<object, object>> { new("id", a.UserId) };
        if (a.UserName.Length > 0) user.Add(new("name", a.UserName));
        if (a.UserDisplayName.Length > 0) user.Add(new("displayName", a.UserDisplayName));
        return [0x00, .. Cbor.Encode(new List<KeyValuePair<object, object>>
        {
            new(1, new List<KeyValuePair<object, object>> { new("id", a.CredentialId), new("type", "public-key") }),
            new(2, a.AuthenticatorData), new(3, a.Signature), new(4, user),
        })];
    }

    private static string Cut(string s, int n) => s.Length > n ? s[..n] : s;
}

/// <summary>
/// Vérifie que la requête vient bien de Windows (0.1.8) : chaque demande de passkey est signée par une clé que Windows
/// remet à asukey (WebAuthNPluginGetOperationSigningPublicKey). Format de la clé : BCRYPT_ECCPUBLIC_BLOB ou
/// BCRYPT_RSAPUBLIC_BLOB ; signature sur le SHA-256 de la requête (ECDSA brut r‖s, ou RSA-PSS de sel 32 octets).
/// </summary>
public static class PluginRequestSignature
{
    private const uint EcdsaP256 = 0x31534345, EcdsaP384 = 0x33534345, EcdsaP521 = 0x35534345; // ECS1, ECS3, ECS5
    private const uint EcdhP256 = 0x314B4345, EcdhP384 = 0x334B4345, EcdhP521 = 0x354B4345;     // ECK1, ECK3, ECK5
    private const uint RsaPublic = 0x31415352;                                                    // RSA1

    public static bool Verify(ReadOnlySpan<byte> keyBlob, ReadOnlySpan<byte> request, ReadOnlySpan<byte> signature)
    {
        if (keyBlob.Length < 8 || signature.Length == 0) return false;
        var hash = SHA256.HashData(request);
        var magic = BitConverter.ToUInt32(keyBlob[..4]);
        try
        {
            if (magic == RsaPublic)
            {
                if (keyBlob.Length < 24) return false;
                var bits = BitConverter.ToInt32(keyBlob[4..8]);
                int cbExp = BitConverter.ToInt32(keyBlob[8..12]), cbMod = BitConverter.ToInt32(keyBlob[12..16]);
                if (bits <= 0 || cbExp <= 0 || cbMod <= 0 || 24 + (long)cbExp + cbMod > keyBlob.Length) return false;
                using var rsa = RSA.Create();
                rsa.ImportParameters(new RSAParameters { Exponent = keyBlob.Slice(24, cbExp).ToArray(), Modulus = keyBlob.Slice(24 + cbExp, cbMod).ToArray() });
                return rsa.VerifyHash(hash, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
            }
            var curve = magic switch
            {
                EcdsaP256 or EcdhP256 => ECCurve.NamedCurves.nistP256,
                EcdsaP384 or EcdhP384 => ECCurve.NamedCurves.nistP384,
                EcdsaP521 or EcdhP521 => ECCurve.NamedCurves.nistP521,
                _ => (ECCurve?)null,
            };
            if (curve is not { } c) return false;
            var cb = BitConverter.ToInt32(keyBlob[4..8]);
            if (cb <= 0 || 8 + 2L * cb != keyBlob.Length) return false;
            using var ec = ECDsa.Create(new ECParameters { Curve = c, Q = new ECPoint { X = keyBlob.Slice(8, cb).ToArray(), Y = keyBlob.Slice(8 + cb, cb).ToArray() } });
            return ec.VerifyHash(hash, signature, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)
                || ec.VerifyHash(hash, signature, DSASignatureFormat.Rfc3279DerSequence);
        }
        catch (CryptographicException) { return false; }
    }

    /// <summary>Clé publique au format BCRYPT_ECCPUBLIC_BLOB (P-256), pour les tests.</summary>
    public static byte[] EcBlob(ECDsa key)
    {
        var q = key.ExportParameters(false).Q;
        return [.. BitConverter.GetBytes(EcdsaP256), .. BitConverter.GetBytes(q.X!.Length), .. q.X, .. q.Y!];
    }

    /// <summary>Clé publique au format BCRYPT_RSAPUBLIC_BLOB, pour les tests.</summary>
    public static byte[] RsaBlob(RSA key)
    {
        var p = key.ExportParameters(false);
        return [.. BitConverter.GetBytes(RsaPublic), .. BitConverter.GetBytes(p.Modulus!.Length * 8), .. BitConverter.GetBytes(p.Exponent!.Length),
            .. BitConverter.GetBytes(p.Modulus.Length), .. BitConverter.GetBytes(0), .. BitConverter.GetBytes(0), .. p.Exponent, .. p.Modulus];
    }
}
