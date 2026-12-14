using System.Security.Cryptography;
using System.Text;
using Asukey.Core.Crypto;
using Asukey.Core.Model;
using Asukey.Core.Passkeys;

namespace Asukey.Tests;

/// <summary>0.1.8 : asukey gestionnaire de passkeys de Windows 11 (protocole CTAP2, partie testable du cœur).</summary>
public static class V018PasskeyTests
{
    private static List<KeyValuePair<object, object>> M(params (object K, object V)[] kv) => [.. kv.Select(x => new KeyValuePair<object, object>(x.K, x.V))];

    internal static byte[] MakeRequest(string rpId, byte[] hash, byte[] userId, string user = "camille@nebula.example", bool withCommand = true, object? exclude = null)
    {
        var body = Cbor.Encode(M(
            (1, hash),
            (2, M(("id", rpId), ("name", "Nébula"))),
            (3, M(("id", userId), ("name", user), ("displayName", "Camille Martin"))),
            (4, new List<object> { M(("alg", -7), ("type", "public-key")), M(("alg", -257), ("type", "public-key")) }),
            (5, exclude ?? new List<object>()),
            (7, M(("rk", true), ("uv", true)))));
        return withCommand ? [Ctap.CmdMakeCredential, .. body] : body;
    }

    internal static byte[] AssertRequest(string rpId, byte[] hash, params byte[][] allow)
        => [Ctap.CmdGetAssertion, .. Cbor.Encode(M(
            (1, rpId), (2, hash),
            (3, allow.Select(a => (object)M(("id", a), ("type", "public-key"))).ToList()),
            (5, M(("up", true), ("uv", true)))))];

    /// <summary>Clé publique ES256 lue dans les données d'authentification (clé COSE).</summary>
    private static (byte[] CredId, ECDsa Key) Attested(byte[] authData)
    {
        var len = (authData[53] << 8) | authData[54];
        var credId = authData.AsSpan(55, len).ToArray();
        var cose = (Dictionary<object, object?>)CborReader.Decode(authData.AsSpan(55 + len))!;
        Assert.Equal(2L, cose.Get(1), "kty EC2");
        Assert.Equal(-7L, cose.Get(3), "alg ES256");
        var key = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = cose.Bytes(-2), Y = cose.Bytes(-3) } });
        return (credId, key);
    }

    [Test("Passkeys Windows : lecture des requêtes CTAP2 (avec ou sans octet de commande)")]
    public static void ParseRequests()
    {
        var hash = SHA256.HashData("client"u8);
        foreach (var withCmd in new[] { true, false })
        {
            var r = Ctap.ParseMakeCredential(MakeRequest("Nebula.example", hash, [1, 2, 3], withCommand: withCmd));
            Assert.Equal("nebula.example", r.RpId, "rpId en minuscules");
            Assert.Equal("Nébula", r.RpName, "nom du site");
            Assert.Bytes(new byte[] { 1, 2, 3 }, r.UserId, "identifiant de l'utilisateur");
            Assert.Equal("camille@nebula.example", r.UserName, "nom d'utilisateur");
            Assert.True(r.Algorithms.SequenceEqual([-7, -257]), "algorithmes");
            Assert.True(r.ResidentKey && r.UserVerification, "options rk et uv");
        }
        var a = Ctap.ParseGetAssertion(AssertRequest("nebula.example", hash, [9, 9]));
        Assert.Equal("nebula.example", a.RpId, "rpId");
        Assert.Equal(1, a.Allow.Count, "liste d'autorisation");
        Assert.True(a.UserPresence && a.UserVerification, "options");
        Assert.Throws<PasskeyException>(() => Ctap.ParseGetAssertion([Ctap.CmdGetAssertion, .. Cbor.Encode(M((1, "x.example"), (2, new byte[31])))]), "haché de 31 octets refusé");
        Assert.Throws<PasskeyException>(() => Ctap.ParseMakeCredential([Ctap.CmdMakeCredential]), "requête vide");
    }

    [Test("Passkeys Windows : création puis signature vérifiable, et utilisable par l'extension")]
    public static void CreateAndAssert()
    {
        var hash = SHA256.HashData("create"u8);
        var req = Ctap.ParseMakeCredential(MakeRequest("nebula.example", hash, Encoding.UTF8.GetBytes("user-42")));
        var c = Ctap.MakeCredential(req, userVerified: true);
        Assert.Bytes(SHA256.HashData("nebula.example"u8), c.AuthenticatorData.AsSpan(0, 32).ToArray(), "haché du rpId");
        Assert.Equal(0x5D, c.AuthenticatorData[32] & 0x5D, "drapeaux UP, UV, BE, BS, AT");
        Assert.Bytes(Authenticator.Aaguid, c.AuthenticatorData.AsSpan(37, 16).ToArray(), "AAGUID d'asukey");
        var (credId, key) = Attested(c.AuthenticatorData);
        Assert.Bytes(c.CredentialId, credId, "identifiant de la passkey");
        var att = (Dictionary<object, object?>)CborReader.Decode(c.AttestationObject)!;
        Assert.Equal("none", att.Text("fmt"), "attestation « none »");
        Assert.Bytes(c.AuthenticatorData, att.Bytes("authData")!, "authData dans l'attestation");
        Assert.Equal(Enc.B64Url(Encoding.UTF8.GetBytes("user-42")), c.Record.UserId, "identifiant utilisateur rangé comme l'extension");

        var hash2 = SHA256.HashData("get"u8);
        var a = Ctap.GetAssertion(c.Record, Ctap.ParseGetAssertion(AssertRequest("nebula.example", hash2, credId)), userVerified: true);
        Assert.True(key.VerifyData((byte[])[.. a.AuthenticatorData, .. hash2], a.Signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence), "signature valide");
        Assert.Equal(0x1D, a.AuthenticatorData[32], "drapeaux UP, UV, BE, BS");
        Assert.Bytes(Encoding.UTF8.GetBytes("user-42"), a.UserId, "identifiant de l'utilisateur rendu");

        // La même passkey sert à l'extension (WebAuthn par le navigateur).
        var cd = Enc.B64Url(Encoding.UTF8.GetBytes("""{"type":"webauthn.get","challenge":"abc","origin":"https://nebula.example"}"""));
        var ext = Authenticator.Assert(c.Record, "https://nebula.example", "nebula.example", cd);
        Assert.True(key.VerifyData((byte[])[.. Enc.UnB64Url(ext.AuthenticatorData), .. SHA256.HashData(Enc.UnB64Url(cd))], Enc.UnB64Url(ext.Signature), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence), "extension : signature valide");

        Assert.Throws<PasskeyException>(() => Ctap.GetAssertion(c.Record, Ctap.ParseGetAssertion(AssertRequest("autre.example", hash2)), true), "autre site refusé");
        var noEs256 = Ctap.ParseMakeCredential([Ctap.CmdMakeCredential, .. Cbor.Encode(M((1, hash), (2, M(("id", "nebula.example"))), (3, M(("id", new byte[] { 1 }))), (4, new List<object> { M(("alg", -257), ("type", "public-key")) })))]);
        Assert.Throws<PasskeyException>(() => Ctap.MakeCredential(noEs256, true), "algorithme non pris en charge");
        foreach (var bad in new[] { "co.uk", "github.io", "192.168.1.1", "intranet", "a b.example" })
            Assert.Throws<PasskeyException>(() => Ctap.CheckRpId(bad), "rpId refusé : " + bad);
        Ctap.CheckRpId("localhost"); Ctap.CheckRpId("moi.github.io");
    }

    [Test("Passkeys Windows : réponses CTAP2 et authenticatorGetInfo bien formés")]
    public static void Responses()
    {
        var c = Ctap.MakeCredential(Ctap.ParseMakeCredential(MakeRequest("nebula.example", new byte[32], [7])), false);
        Assert.Equal(0, c.AuthenticatorData[32] & 0x04, "UV absent si non vérifié");
        var mc = Ctap.EncodeMakeCredentialResponse(c);
        Assert.Equal((byte)0, mc[0], "CTAP2_OK");
        var mm = (Dictionary<object, object?>)CborReader.Decode(mc.AsSpan(1))!;
        Assert.Equal("none", mm.Text(1), "fmt");
        Assert.Bytes(c.AuthenticatorData, mm.Bytes(2)!, "authData");
        var a = Ctap.GetAssertion(c.Record, Ctap.ParseGetAssertion(AssertRequest("nebula.example", new byte[32])), true);
        var ga = (Dictionary<object, object?>)CborReader.Decode(Ctap.EncodeGetAssertionResponse(a).AsSpan(1))!;
        Assert.Bytes(c.CredentialId, ga.Map(1)!.Bytes("id")!, "identifiant de la passkey");
        Assert.Bytes(new byte[] { 7 }, ga.Map(4)!.Bytes("id")!, "identifiant de l'utilisateur");
        var info = (Dictionary<object, object?>)CborReader.Decode(Ctap.AuthenticatorInfo())!;
        Assert.Bytes(Authenticator.Aaguid, info.Bytes(3)!, "AAGUID");
        Assert.True(info.Map(4)!.Get("rk") is true && info.Map(4)!.Get("uv") is true, "rk et uv");
        Assert.Equal(-7L, ((Dictionary<object, object?>)info.Array(10)![0]!).Get("alg"), "ES256");
    }

    [Test("Passkeys Windows : CBOR malformé ou aléatoire refusé proprement")]
    public static void MalformedCbor()
    {
        var rnd = new Random(42);
        for (var i = 0; i < 3000; i++)
        {
            var b = new byte[rnd.Next(0, 80)]; rnd.NextBytes(b);
            if (b.Length > 0 && i % 3 == 0) b[0] = Ctap.CmdGetAssertion;
            try { Ctap.ParseGetAssertion(b); } catch (PasskeyException) { }
            try { Ctap.ParseMakeCredential(b); } catch (PasskeyException) { }
        }
        // Tronqué, profondeur excessive, longueur annoncée énorme.
        var ok = MakeRequest("nebula.example", new byte[32], [1]);
        for (var n = 1; n < ok.Length; n++) Assert.Throws<PasskeyException>(() => Ctap.ParseMakeCredential(ok.AsSpan(0, n).ToArray()), "tronqué à " + n);
        Assert.Throws<PasskeyException>(() => CborReader.Decode(Enumerable.Repeat((byte)0x81, 100).Append((byte)0).ToArray()), "imbrication excessive");
        Assert.Throws<PasskeyException>(() => CborReader.Decode([0x5B, 0x7F, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF]), "longueur énorme");
    }

    [Test("Passkeys Windows : signature des requêtes de Windows vérifiée (ECDSA et RSA-PSS)")]
    public static void RequestSignature()
    {
        var request = MakeRequest("nebula.example", new byte[32], [1]);
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var blob = PluginRequestSignature.EcBlob(ec);
        var sig = ec.SignHash(SHA256.HashData(request), DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        Assert.True(PluginRequestSignature.Verify(blob, request, sig), "ECDSA valide");
        Assert.False(PluginRequestSignature.Verify(blob, [.. request, 0], sig), "requête modifiée refusée");
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.False(PluginRequestSignature.Verify(PluginRequestSignature.EcBlob(other), request, sig), "autre clé refusée");
        using var rsa = RSA.Create(2048);
        var rsig = rsa.SignHash(SHA256.HashData(request), HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
        Assert.True(PluginRequestSignature.Verify(PluginRequestSignature.RsaBlob(rsa), request, rsig), "RSA-PSS valide");
        Assert.False(PluginRequestSignature.Verify(PluginRequestSignature.RsaBlob(rsa), request, sig), "mauvaise signature refusée");
        Assert.False(PluginRequestSignature.Verify(new byte[5], request, sig), "clé illisible refusée");
        Assert.False(PluginRequestSignature.Verify(blob, request, []), "signature vide refusée");
    }

    [Test("Passkeys : rangement commun à l'extension et à Windows")]
    public static async Task StoreShared()
    {
        var path = Path.Combine(Tmp.Dir(), "c.vault");
        using var s = Asukey.Core.Vault.VaultSession.Create(path, Tmp.Pw, new Profile { FirstName = "T" });
        var login = s.NewItem(Categories.Login); login.Title = "Nébula"; login.Fields["url"] = "https://www.nebula.example"; login.Fields["username"] = "camille@nebula.example"; s.Upsert(login);
        var c = Ctap.MakeCredential(Ctap.ParseMakeCredential(MakeRequest("nebula.example", new byte[32], [5])), true);
        var item = PasskeyStore.Save(s, c.Record);
        Assert.Equal(login.Id, item.Id, "rangée dans l'identifiant existant du même compte");
        var other = Ctap.MakeCredential(Ctap.ParseMakeCredential(MakeRequest("nebula.example", new byte[32], [6], user: "alex")), true);
        Assert.False(PasskeyStore.Save(s, other.Record).Id == login.Id, "autre compte : nouvel identifiant");
        Assert.Equal(2, PasskeyStore.Find(s, "nebula.example").Count, "deux passkeys pour le site");
        Assert.Equal(1, PasskeyStore.Find(s, "nebula.example", [c.Record.Id]).Count, "liste d'autorisation");
        Assert.True(PasskeyStore.AnyExists(s, [other.Record.Id]), "exclusion détectée");
        Assert.True(PasskeyStore.ById(s, c.Record.Id)?.Item.Id == login.Id, "recherche par identifiant");
        var del = s.Items.First(i => i.Id == login.Id).Clone(); del.DeletedAt = Clock.Now(); s.Upsert(del);
        Assert.Equal(1, PasskeyStore.Find(s, "nebula.example").Count, "élément supprimé ignoré");
        Assert.Equal(1, PasskeyStore.All(s).Count, "cache de Windows : passkeys utilisables seulement");
        await Task.CompletedTask;
    }
}
