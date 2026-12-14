using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Windows.Security.Credentials;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;

namespace Asukey.App.Services;

/// <summary>
/// Déverrouillage par Windows Hello (visage, empreinte, code PIN) :
/// 1. une clé Hello « Coffre » (TPM) signe un défi aléatoire ; la signature RSA PKCS#1 v1.5 est déterministe ;
/// 2. SHA-256(signature) chiffre la clé des données (AES-256-GCM) ;
/// 3. l'ensemble est en plus protégé par DPAPI (compte Windows de l'utilisateur, cet appareil uniquement).
/// Sans présence de l'utilisateur devant Windows Hello, la clé ne peut pas être reconstituée.
/// </summary>
public static class WindowsHello
{
    private const string KeyName = "Coffre"; // « Coffre » : nom d'avant asukey, gardé exprès (données existantes) — ne pas renommer.
    private static readonly byte[] Aad = Enc.Utf8("coffre-hello-v1");

    public static async Task<bool> IsAvailableAsync()
    {
        try { return await KeyCredentialManager.IsSupportedAsync(); }
        catch (Exception e) when (e is COMException or UnauthorizedAccessException) { return false; }
    }

    private static async Task<byte[]> SignAsync(KeyCredential cred, byte[] challenge)
    {
        var r = await cred.RequestSignAsync(CryptographicBuffer.CreateFromByteArray(challenge));
        if (r.Status != KeyCredentialStatus.Success) throw new OperationCanceledException(r.Status.ToString());
        CryptographicBuffer.CopyToByteArray(r.Result, out byte[] sig);
        return SHA256.HashData(sig);
    }

    /// <summary>Crée la clé Hello et renvoie le blob à conserver dans les réglages.</summary>
    public static async Task<string> EnrollAsync(byte[] dataKey)
    {
        var created = await KeyCredentialManager.RequestCreateAsync(KeyName, KeyCredentialCreationOption.ReplaceExisting);
        if (created.Status != KeyCredentialStatus.Success) throw new OperationCanceledException(created.Status.ToString());
        var challenge = Enc.Random(32);
        var key = await SignAsync(created.Credential, challenge);
        // Vérifie que la signature est bien déterministe avant de s'y fier.
        var again = await SignAsync(created.Credential, challenge);
        if (!CryptographicOperations.FixedTimeEquals(key, again)) throw new NotSupportedException("Signature Windows Hello non déterministe");
        var iv = Enc.Random(12); var ct = new byte[dataKey.Length]; var tag = new byte[16];
        using (var gcm = new AesGcm(key, 16)) gcm.Encrypt(iv, dataKey, ct, tag, Aad);
        CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(again);
        var json = new JsonObject { ["v"] = 1, ["c"] = Enc.B64(challenge), ["iv"] = Enc.B64(iv), ["ct"] = Enc.B64([.. ct, .. tag]) }.ToJsonString();
        var provider = new DataProtectionProvider("LOCAL=user");
        var prot = await provider.ProtectAsync(CryptographicBuffer.ConvertStringToBinary(json, BinaryStringEncoding.Utf8));
        CryptographicBuffer.CopyToByteArray(prot, out byte[] blob);
        return Convert.ToBase64String(blob);
    }

    /// <summary>Demande Windows Hello et renvoie la clé des données (à effacer après usage).</summary>
    public static async Task<byte[]> UnlockAsync(string blob)
    {
        var provider = new DataProtectionProvider();
        var plain = await provider.UnprotectAsync(CryptographicBuffer.CreateFromByteArray(Convert.FromBase64String(blob)));
        var o = JsonNode.Parse(CryptographicBuffer.ConvertBinaryToString(BinaryStringEncoding.Utf8, plain))!.AsObject();
        var opened = await KeyCredentialManager.OpenAsync(KeyName);
        if (opened.Status != KeyCredentialStatus.Success) throw new InvalidOperationException(opened.Status.ToString());
        var key = await SignAsync(opened.Credential, Enc.UnB64(o["c"]!.GetValue<string>()));
        var all = Enc.UnB64(o["ct"]!.GetValue<string>());
        var dek = new byte[all.Length - 16];
        try
        {
            using var gcm = new AesGcm(key, 16);
            gcm.Decrypt(Enc.UnB64(o["iv"]!.GetValue<string>()), all.AsSpan(0, dek.Length), all.AsSpan(dek.Length), dek, Aad);
            return dek;
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public static async Task RemoveAsync()
    {
        try { await KeyCredentialManager.DeleteAsync(KeyName); } catch (Exception e) when (e is COMException or FileNotFoundException) { }
    }
}
