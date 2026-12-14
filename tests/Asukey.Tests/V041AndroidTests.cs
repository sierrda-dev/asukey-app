using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Passkeys;

namespace Asukey.Tests;

/// <summary>0.4.1 Android : authentificateur « empreinte fournie » du gestionnaire d'identifiants d'Android.</summary>
public static class V041AndroidTests
{
    [Test("Android : clé d'accès créée avec CreateRaw, signature vérifiable, même format que Windows")]
    public static void RawPasskey()
    {
        var made = Authenticator.CreateRaw("Exemple.fr", "Exemple", "dXNlcg", "erc", "Erc");
        Assert.Equal("exemple.fr", made.Record.RpId, "rpId normalisé");
        Assert.Equal(-7, made.Record.Alg, "ES256");
        // authData : empreinte du rpId, drapeaux UP|UV|BE|BS|AT, puis l'identifiant de la clé.
        Assert.True(made.AuthenticatorData.AsSpan(0, 32).SequenceEqual(SHA256.HashData(Encoding.UTF8.GetBytes("exemple.fr"))), "empreinte rpId");
        Assert.Equal((byte)0x5D, made.AuthenticatorData[32], "drapeaux de création");
        var credId = Enc.UnB64Url(made.Record.Id);
        Assert.True(made.AuthenticatorData.AsSpan(55, credId.Length).SequenceEqual(credId), "identifiant dans authData");

        // Connexion avec une empreinte fournie par le navigateur.
        var clientJson = Authenticator.ClientDataJson("webauthn.get", "Y2hhbA", "https://login.exemple.fr");
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(clientJson));
        var (ad, sig) = Authenticator.AssertRaw(made.Record, "exemple.fr", hash);
        Assert.Equal((byte)0x1D, ad[32], "drapeaux de connexion");
        using var pub = ECDsa.Create(); pub.ImportSubjectPublicKeyInfo(made.PublicKey, out _);
        byte[] rawSigned = [.. ad, .. hash];
        Assert.True(pub.VerifyData(rawSigned, sig, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence), "signature");

        // La même clé fonctionne avec l'authentificateur de Windows (données client complètes).
        var cd = Enc.B64Url(Encoding.UTF8.GetBytes(clientJson));
        var a = Authenticator.Assert(made.Record, "https://login.exemple.fr", "exemple.fr", cd);
        byte[] signed = [.. Enc.UnB64Url(a.AuthenticatorData), .. SHA256.HashData(Enc.UnB64Url(a.ClientDataJSON))];
        Assert.True(pub.VerifyData(signed, Enc.UnB64Url(a.Signature), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence), "compatibilité Windows");

        Assert.Throws<PasskeyException>(() => Authenticator.AssertRaw(made.Record, "autre.fr", hash), "autre site");
        Assert.Throws<PasskeyException>(() => Authenticator.AssertRaw(made.Record, "exemple.fr", new byte[16]), "empreinte invalide");
        Assert.Throws<PasskeyException>(() => Authenticator.CreateRaw("fr", null, "dXNlcg", null, null), "rpId trop large");
    }

    [Test("Android : données client d'une app native (origine apk-key-hash et nom du paquet)")]
    public static void AppClientData()
    {
        var json = JsonNode.Parse(Authenticator.ClientDataJson("webauthn.create", "Y2hhbA", "android:apk-key-hash:abc", "com.exemple.app"))!;
        Assert.Equal("webauthn.create", (string?)json["type"], "type");
        Assert.Equal("android:apk-key-hash:abc", (string?)json["origin"], "origine");
        Assert.Equal("com.exemple.app", (string?)json["androidPackageName"], "paquet");
        Assert.True(JsonNode.Parse(Authenticator.ClientDataJson("webauthn.get", "x", "https://a.fr"))!["androidPackageName"] == null, "pas de paquet pour une page web");
    }
}
