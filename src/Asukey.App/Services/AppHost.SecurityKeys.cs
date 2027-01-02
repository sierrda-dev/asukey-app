using System.Security.Cryptography;
using Asukey.Core.Crypto;
using Asukey.Core.Model;
using Asukey.Core.Passkeys;
using Asukey.Core.Tools;
using Asukey.Core.Vault;

namespace Asukey.App.Services;

/// <summary>
/// Clés de sécurité FIDO2 (0.4.1) et alias e-mail (0.4.1), côté application. La cryptographie est dans le cœur
/// (SecurityKeyUnlock, EmailAliases) ; ici, le lien avec la fenêtre, les réglages et le journal du coffre.
/// </summary>
public sealed partial class AppHost
{
    /// <summary>Clés de sécurité enregistrées pour le coffre de cet écran.</summary>
    public List<SecurityKeyEntry> SecurityKeysForVault => SecurityKeyUnlock.For(Settings.SecurityKeys, Session?.FilePath ?? Settings.VaultPath);

    /// <summary>Même règle que Windows Hello : mot de passe maître redemandé tous les N jours (stratégie).</summary>
    public bool SecurityKeyAllowedNow =>
        SecurityKeysForVault.Count > 0 && Clock.Now() - Settings.HelloPasswordCheckedAt < TimeSpan.FromDays(Policy.HelloPasswordMaxAgeDays ?? 14).TotalMilliseconds;

    /// <summary>
    /// Enregistre une clé de sécurité pour le coffre ouvert : Windows demande la clé (code PIN, toucher) deux fois,
    /// pour la créer puis vérifier qu'elle renvoie bien son secret.
    /// </summary>
    public async Task<SecurityKeyEntry> AddSecurityKeyAsync(string name)
    {
        var s = Session ?? throw new InvalidOperationException("Coffre verrouillé");
        if (!SecurityKeyClient.IsAvailable) throw new SecurityKeyException("NOT_SUPPORTED", Asukey.Core.L10n.Strings.T("Cette version de Windows ne gère pas le déverrouillage par clé de sécurité."));
        var existing = SecurityKeysForVault.Select(k => Enc.UnB64(k.CredentialId)).ToList();
        var salt = SecurityKeyUnlock.NewSalt();
        var user = s.Data.Profile?.Email is { Length: > 0 } mail ? mail : s.Data.Profile?.FullName is { Length: > 0 } n ? n : "asukey";
        var hwnd = _window.Hwnd;
        var (id, prf) = await Task.Run(() => SecurityKeyClient.Register(hwnd, user, salt, existing));
        // Verrouillage pendant l'attente : ne pas envelopper une clé nulle ni écrire après Dispose.
        if (!ReferenceEquals(Session, s)) throw new InvalidOperationException("Coffre verrouillé");
        var dek = s.ExportKeyForWrapping();
        try
        {
            var entry = SecurityKeyUnlock.Wrap(dek, id, salt, prf, name.Trim().Length > 0 ? name.Trim() : Asukey.Core.L10n.Strings.T("Clé de sécurité"), s.FilePath);
            lock (Settings.SyncRoot)
            {
                Settings.SecurityKeys.RemoveAll(k => k.CredentialId == entry.CredentialId);
                Settings.SecurityKeys.Add(entry);
                Settings.HelloPasswordCheckedAt = Clock.Now();
            }
            SaveSettings();
            s.Log("security_key_add", detail: entry.Name);
            await s.SaveAsync();
            return entry;
        }
        finally { CryptographicOperations.ZeroMemory(dek); CryptographicOperations.ZeroMemory(prf); }
    }

    public void RemoveSecurityKey(SecurityKeyEntry entry)
    {
        lock (Settings.SyncRoot)
            Settings.SecurityKeys.RemoveAll(k => k.CredentialId == entry.CredentialId && string.Equals(k.Vault, entry.Vault, StringComparison.OrdinalIgnoreCase));
        SaveSettings();
        Session?.Log("security_key_remove", detail: entry.Name);
        // La clé physique garde l'identifiant (non découvrable, sans effet) : sans l'enveloppe, il n'ouvre plus rien.
    }

    /// <summary>Demande une des clés enregistrées et renvoie la clé des données (à effacer après usage).</summary>
    public async Task<byte[]> UnlockWithSecurityKeyAsync()
    {
        var keys = SecurityKeysForVault;
        var hwnd = _window.Hwnd;
        var (id, prf) = await Task.Run(() => SecurityKeyClient.Assert(hwnd, keys.Select(k => (Enc.UnB64(k.CredentialId), Enc.UnB64(k.Salt))).ToList()));
        try
        {
            var idB64 = Enc.B64(id);
            var entry = keys.FirstOrDefault(k => k.CredentialId == idB64) ?? throw new SecurityKeyException("UNKNOWN_KEY", Asukey.Core.L10n.Strings.T("Cette clé de sécurité n'est pas enregistrée pour ce coffre."));
            var dek = SecurityKeyUnlock.Unwrap(entry, prf);
            entry.LastUsed = Clock.Now(); SaveSettings();
            return dek;
        }
        finally { CryptographicOperations.ZeroMemory(prf); }
    }

    /// <summary>Vérifie qu'une clé enregistrée répond bien avec hmac-secret et déchiffre la clé du coffre ouvert.</summary>
    public async Task VerifySecurityKeyAsync(SecurityKeyEntry entry)
    {
        var s = Session ?? throw new InvalidOperationException("Coffre verrouillé");
        var hwnd = _window.Hwnd;
        var (id, prf) = await Task.Run(() => SecurityKeyClient.Assert(hwnd, [(Enc.UnB64(entry.CredentialId), Enc.UnB64(entry.Salt))]));
        byte[]? dek = null;
        try
        {
            if (Enc.B64(id) != entry.CredentialId)
                throw new SecurityKeyException("UNKNOWN_KEY", Asukey.Core.L10n.Strings.T("Cette clé ne correspond pas à celle sélectionnée."));
            dek = SecurityKeyUnlock.Unwrap(entry, prf);
            if (!ReferenceEquals(Session, s)) throw new OperationCanceledException(); // verrouillé pendant le test
            entry.LastUsed = Clock.Now(); SaveSettings();
            s.Log("security_key_test", detail: entry.Name);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(prf);
            if (dek != null) CryptographicOperations.ZeroMemory(dek);
        }
    }

    /// <summary>Fuites déjà trouvées, gardées dans le coffre ; ignorées ici si la vérification est désactivée sur cet appareil.</summary>
    public Asukey.Core.Model.BreachCache? SavedBreaches => Settings.BreachCheck ? Session?.Data.Breaches : null;

    /* ---------------- Alias e-mail ---------------- */
    private static readonly HttpClient AliasHttp = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) }) { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>Jeton du service d'alias, déchiffré à la demande (stocké chiffré par Windows dans les réglages).</summary>
    internal string AliasToken
    {
        get
        {
            if (Settings.AliasToken.Length == 0) return "";
            try { return DpapiSecretKeyStore.UnprotectText(Settings.AliasToken); }
            catch (Exception e) when (e is FormatException or System.ComponentModel.Win32Exception) { Diagnostics.Log("Alias : jeton illisible"); return ""; }
        }
        set { Settings.AliasToken = value.Trim().Length == 0 ? "" : DpapiSecretKeyStore.ProtectText(value.Trim()); SaveSettings(); }
    }

    /// <summary>Crée un alias chez le service réglé, pour ce site (nom d'hôte ou adresse). Coffre ouvert exigé.</summary>
    public async Task<string> CreateEmailAliasAsync(string site)
    {
        if (Session == null) throw new AliasException("LOCKED", Asukey.Core.L10n.Strings.T("Déverrouille asukey pour créer un alias."));
        var alias = await EmailAliases.CreateAsync(AliasHttp, Settings.AliasService, AliasToken, site, Settings.AliasDomain, Settings.AliasServer).ConfigureAwait(false);
        _ui.TryEnqueue(() => Session?.Log("alias_create", detail: EmailAliases.SiteOf(site)));
        return alias;
    }
}
