using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Model;

namespace Asukey.Core.Passkeys;

/// <summary>
/// Variante « empreinte fournie » de l'authentificateur (Android, 0.4.1) : le gestionnaire d'identifiants d'Android
/// (Credential Manager) transmet soit l'empreinte SHA-256 des données client déjà calculée par le navigateur, soit
/// rien, et c'est alors au gestionnaire de mots de passe d'écrire ces données client lui-même. Mêmes clés, mêmes
/// enregistrements et même format que <see cref="Create"/> et <see cref="Assert"/> : une clé d'accès créée sur le
/// téléphone sert telle quelle sur Windows, et inversement.
/// </summary>
public static partial class Authenticator
{
    public sealed record RawCreate(PasskeyRecord Record, byte[] AuthenticatorData, byte[] AttestationObject, byte[] PublicKey);

    /// <summary>Crée une clé d'accès ES256 pour <paramref name="rpId"/> (déjà vérifié par l'appelant).</summary>
    public static RawCreate CreateRaw(string rpId, string? rpName, string userId, string? userName, string? userDisplayName)
    {
        rpId = (rpId ?? "").Trim().ToLowerInvariant();
        if (rpId.Length == 0 || (rpId != "localhost" && !rpId.Contains('.', StringComparison.Ordinal))) throw new PasskeyException("RPID");
        if (string.IsNullOrEmpty(userId)) throw new PasskeyException("USER");
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var q = ec.ExportParameters(false).Q;
        var coseKey = Cbor.Encode(new List<KeyValuePair<object, object>> { new(1, 2), new(3, -7), new(-1, 1), new(-2, q.X!), new(-3, q.Y!) });
        var credId = Enc.Random(32);
        byte[] attested = [.. Aaguid, (byte)(credId.Length >> 8), (byte)credId.Length, .. credId, .. coseKey];
        var ad = AuthData(rpId, (byte)(UP | UV | BE | BS | AT), attested);
        var att = Cbor.Encode(new List<KeyValuePair<object, object>> { new("fmt", "none"), new("attStmt", new List<KeyValuePair<object, object>>()), new("authData", ad) });
        var rec = new PasskeyRecord
        {
            Id = Enc.B64Url(credId), RpId = rpId, RpName = Cut(rpName ?? rpId, 120), UserId = userId,
            UserName = Cut(userName ?? "", 200), UserDisplayName = Cut(userDisplayName ?? "", 200),
            PrivateKey = Enc.B64(ec.ExportPkcs8PrivateKey()), Alg = -7, Created = Clock.Now(),
        };
        return new RawCreate(rec, ad, att, ec.ExportSubjectPublicKeyInfo());
    }

    /// <summary>Signe une connexion : données d'authentificateur et signature DER sur (authData ‖ empreinte des données client).</summary>
    public static (byte[] AuthenticatorData, byte[] Signature) AssertRaw(PasskeyRecord rec, string rpId, byte[] clientDataHash)
    {
        rpId = (rpId ?? "").Trim().ToLowerInvariant();
        if (rec.RpId != rpId) throw new PasskeyException("RPID");
        if (clientDataHash is not { Length: 32 }) throw new PasskeyException("CLIENT_DATA");
        var ad = AuthData(rpId, (byte)(UP | UV | BE | BS));
        using var ec = ECDsa.Create();
        ec.ImportPkcs8PrivateKey(Enc.UnB64(rec.PrivateKey), out _);
        var sig = ec.SignData([.. ad, .. clientDataHash], HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return (ad, sig);
    }

    /// <summary>
    /// Données client WebAuthn, quand l'appelant ne les fournit pas (application Android native) : type, défi, origine
    /// (« android:apk-key-hash:… ») et nom du paquet, comme les écrit Android.
    /// </summary>
    public static string ClientDataJson(string type, string challengeB64Url, string origin, string? androidPackageName = null)
    {
        var o = new JsonObject { ["type"] = type, ["challenge"] = challengeB64Url, ["origin"] = origin, ["crossOrigin"] = false };
        if (!string.IsNullOrEmpty(androidPackageName)) o["androidPackageName"] = androidPackageName;
        return o.ToJsonString();
    }
}
