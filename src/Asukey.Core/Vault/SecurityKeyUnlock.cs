using System.Security.Cryptography;
using System.Text;
using Asukey.Core.Crypto;

namespace Asukey.Core.Vault;

/// <summary>
/// Clé de sécurité FIDO2 enregistrée sur cet appareil pour déverrouiller un coffre (0.4.1). Ne contient aucun secret
/// exploitable seul : la clé des données y est chiffrée par une clé que seule la clé physique peut recalculer.
/// </summary>
public sealed class SecurityKeyEntry
{
    /// <summary>Identifiant de l'identifiant WebAuthn créé sur la clé (base64), à présenter à chaque déverrouillage.</summary>
    public string CredentialId { get; set; } = "";
    /// <summary>Nom donné par l'utilisateur (« YubiKey bleue »).</summary>
    public string Name { get; set; } = "";
    /// <summary>Sel envoyé à l'extension PRF / hmac-secret (base64, 32 octets).</summary>
    public string Salt { get; set; } = "";
    public string Iv { get; set; } = "";
    /// <summary>Clé des données chiffrée (AES-256-GCM, étiquette de 16 octets à la fin), base64.</summary>
    public string Ct { get; set; } = "";
    /// <summary>Chemin complet du coffre que cette clé ouvre.</summary>
    public string Vault { get; set; } = "";
    public long Created { get; set; }
    public long LastUsed { get; set; }
}

/// <summary>
/// Déverrouillage par clé de sécurité FIDO2 (YubiKey, Titan, Feitian…) avec l'extension WebAuthn PRF (hmac-secret) :
/// 1. à l'enregistrement, un identifiant non découvrable est créé sur la clé pour « asukey.com » ;
/// 2. à chaque déverrouillage, la clé calcule HMAC(secret interne, sel) après le code PIN de la clé et un toucher :
///    32 octets toujours identiques pour ce sel, impossibles à obtenir sans la clé ;
/// 3. HKDF-SHA256(sortie PRF, sel, « asukey-fido2-v1 ») chiffre la clé des données (AES-256-GCM), l'identifiant de
///    la clé étant lié en données authentifiées.
/// Le mot de passe maître ne change rien à cette enveloppe : la clé des données est stable (voir VaultFile).
/// La partie WebAuthn (webauthn.dll) est dans l'application ; ici, seulement la cryptographie, testable partout.
/// </summary>
public static class SecurityKeyUnlock
{
    public const string RpId = "asukey.com";
    public const string RpName = "asukey";
    private const string Info = "asukey-fido2-v1";
    public const int PrfLength = 32;

    /// <summary>Nouveau sel aléatoire pour une clé à enregistrer.</summary>
    public static byte[] NewSalt() => Enc.Random(32);

    private static byte[] Kek(byte[] prf, byte[] salt)
    {
        if (prf.Length != PrfLength) throw new VaultException("SECURITY_KEY", L10n.Strings.T("Réponse de la clé de sécurité invalide."));
        return HKDF.DeriveKey(HashAlgorithmName.SHA256, prf, 32, salt, Encoding.ASCII.GetBytes(Info));
    }

    private static byte[] Aad(string credentialIdB64) => Encoding.UTF8.GetBytes(Info + "|" + credentialIdB64);

    /// <summary>Enveloppe la clé des données avec la sortie PRF de la clé de sécurité.</summary>
    public static SecurityKeyEntry Wrap(byte[] dataKey, byte[] credentialId, byte[] salt, byte[] prf, string name, string vaultPath)
    {
        var id = Enc.B64(credentialId);
        var kek = Kek(prf, salt);
        try
        {
            var iv = Enc.Random(12); var ct = new byte[dataKey.Length]; var tag = new byte[16];
            using (var gcm = new AesGcm(kek, 16)) gcm.Encrypt(iv, dataKey, ct, tag, Aad(id));
            return new SecurityKeyEntry
            {
                CredentialId = id, Name = name.Trim(), Salt = Enc.B64(salt), Iv = Enc.B64(iv), Ct = Enc.B64([.. ct, .. tag]),
                Vault = Path.GetFullPath(vaultPath), Created = Model.Clock.Now(),
            };
        }
        finally { CryptographicOperations.ZeroMemory(kek); }
    }

    /// <summary>Retrouve la clé des données ; lève SECURITY_KEY si la réponse ne correspond pas (autre clé, fichier modifié).</summary>
    public static byte[] Unwrap(SecurityKeyEntry e, byte[] prf)
    {
        byte[] salt, iv, all;
        try { salt = Enc.UnB64(e.Salt); iv = Enc.UnB64(e.Iv); all = Enc.UnB64(e.Ct); }
        catch (FormatException) { throw new VaultException("SECURITY_KEY", L10n.Strings.T("Clé de sécurité mal enregistrée : enregistre-la à nouveau.")); }
        if (iv.Length != 12 || all.Length < 17) throw new VaultException("SECURITY_KEY", L10n.Strings.T("Clé de sécurité mal enregistrée : enregistre-la à nouveau."));
        var kek = Kek(prf, salt);
        var dek = new byte[all.Length - 16];
        try
        {
            using var gcm = new AesGcm(kek, 16);
            gcm.Decrypt(iv, all.AsSpan(0, dek.Length), all.AsSpan(dek.Length), dek, Aad(e.CredentialId));
            return dek;
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(dek);
            throw new VaultException("SECURITY_KEY", L10n.Strings.T("Cette clé de sécurité n'ouvre pas ce coffre."));
        }
        finally { CryptographicOperations.ZeroMemory(kek); }
    }

    /// <summary>Clés enregistrées pour ce coffre (chemin comparé sans tenir compte de la casse, comme Windows).</summary>
    public static List<SecurityKeyEntry> For(IEnumerable<SecurityKeyEntry> all, string vaultPath)
    {
        string full;
        try { full = Path.GetFullPath(vaultPath); } catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return []; }
        return all.Where(k => string.Equals(k.Vault, full, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>
    /// Données client WebAuthn (JSON) : asukey n'a pas de serveur, le défi ne sert qu'à la forme ; la sécurité vient
    /// de la sortie PRF, pas de la signature.
    /// </summary>
    public static byte[] ClientData(string type) =>
        Encoding.UTF8.GetBytes("{\"type\":\"" + type + "\",\"challenge\":\"" + Enc.B64Url(Enc.Random(32)) + "\",\"origin\":\"https://" + RpId + "\",\"crossOrigin\":false}");
}
