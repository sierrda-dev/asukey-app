using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Json;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Sharing;

namespace Asukey.Core.Vault;

/// <summary>Coffre (personnel ou partagé) tel que l'interface le voit.</summary>
public sealed record VaultView(string Id, string Name, string Color, bool Shared, string Role, string Status, string? OwnerName, bool IsOwner, string? Path, string Icon = "")
{
    /// <summary>Icône à afficher : celle choisie, sinon <see cref="VaultLook.Letter"/>, la première lettre du nom (1.0.1).</summary>
    public string IconKey => VaultLook.IsIcon(Icon) ? Icon : VaultLook.Letter;

    /// <summary>Première lettre ou premier chiffre du nom, en majuscule ; vide si le nom n'en a pas.</summary>
    public string Initial => Name.EnumerateRunes().FirstOrDefault(System.Text.Rune.IsLetterOrDigit) is { Value: > 0 } r ? System.Text.Rune.ToUpperInvariant(r).ToString() : "";
}

/// <summary>
/// Coffre ouvert. Détient la clé en mémoire (effacée par Dispose) et toutes les opérations :
/// éléments, historique, corbeille, pièces jointes, clé de récupération, journal d'audit, coffres partagés.
/// </summary>
public sealed partial class VaultSession : IDisposable
{
    public string FilePath { get; private set; }
    public VaultData Data { get; private set; }
    public Policy Policy { get; }
    public SharedVaults Shared { get; }
    public bool MustChangePassword { get; private set; }
    public int MigratedExamples { get; private set; }
    /// <summary>Nom d'appareil noté dans le journal (défini avant l'ouverture par l'application ou la CLI).</summary>
    public static string DefaultDevice { get; set; } = Environment.MachineName;
    public string Device { get; set; } = DefaultDevice;
    public event Action? Changed;

    private readonly byte[] _dek;      // clé des données (stable)
    private byte[] _salt;
    private Kdf _kdf;
    private JsonObject _wrap;          // DEK chiffrée par la clé dérivée du mot de passe
    private JsonObject? _recovery;     // DEK chiffrée par la clé de récupération
    private bool _disposed;

    private VaultSession(string path, VaultData data, byte[] dek, byte[] salt, Kdf kdf, JsonObject wrap, JsonObject? recovery, Policy policy)
    {
        FilePath = Path.GetFullPath(path); Data = data; _dek = dek; _salt = salt; _kdf = kdf; _wrap = wrap; _recovery = recovery; Policy = policy;
        Shared = new SharedVaults(this);
        Synced();
    }

    public bool HasRecovery => _recovery != null;

    /* ================= Clé secrète de l'appareil (0.0.7) ================= */
    /// <summary>
    /// Où sont rangées les clés secrètes sur cet appareil (l'application Windows les protège par DPAPI).
    /// Sans elle, le fichier du coffre et le mot de passe ne suffisent pas : un fichier volé est inexploitable.
    /// </summary>
    public static ISecretKeyStore SecretKeys { get; set; } = new MemorySecretKeyStore();
    private string? _secretKey;
    public bool HasSecretKey => _secretKey != null;
    public string? SecretKeyId => _wrap["sk"]?.GetValue<string>();
    /// <summary>Clé secrète formatée, pour le kit d'urgence (à n'afficher qu'après confirmation du mot de passe).</summary>
    public string? SecretKeyForKit => _secretKey == null ? null : SecretKey.Format(_secretKey);

    /// <summary>Clé de chiffrement du coffre = HKDF(Argon2id(mot de passe), clé secrète). Sans clé secrète : Argon2id seul.</summary>
    internal static byte[] Combine(byte[] passwordKey, string? secretKey)
    {
        if (secretKey == null) return passwordKey;
        var k = HKDF.DeriveKey(HashAlgorithmName.SHA256, passwordKey, 32, Encoding.ASCII.GetBytes(SecretKey.Normalize(secretKey)), "coffre-secret-key-v1"u8.ToArray());
        CryptographicOperations.ZeroMemory(passwordKey);
        return k;
    }

    private static string? ResolveSecretKey(JsonObject? wrap, string? provided)
    {
        if (wrap?["sk"]?.GetValue<string>() is not { } id) return null;
        if (provided != null)
        {
            if (SecretKey.IdOf(provided) != id) throw new VaultException("SECRET_KEY_WRONG", "Cette clé secrète ne correspond pas à ce coffre");
            return SecretKey.Normalize(provided);
        }
        return SecretKeys.Get(id) ?? throw new VaultException("SECRET_KEY", "La clé secrète de ce coffre n'est pas sur cet appareil : saisis-la depuis ton kit d'urgence");
    }

    private JsonObject WrapWith(byte[] kek, string saltB64)
    {
        var w = VaultFile.WrapDek(_dek, kek, saltB64);
        if (_secretKey != null) w["sk"] = SecretKey.IdOf(_secretKey);
        return w;
    }

    /// <summary>Active la clé secrète : renvoie la clé à imprimer (kit d'urgence) ; elle est aussi rangée sur cet appareil.</summary>
    public async Task<string> EnableSecretKeyAsync(string password)
    {
        if (!await VerifyPasswordAsync(password)) throw new VaultException("PASSWORD");
        var sk = SecretKey.New();
        var salt = Enc.Random(16);
        var kdf = Kdf.Target;
        var pk = await Task.Run(() => kdf.Derive(password, salt));
        await Task.Run(() => WithWriteLock(() =>
        {
            var id = SecretKey.IdOf(sk);
            var key = SecretKey.Normalize(sk);
            // Rangée avant l'écriture : le fichier ne doit jamais exiger une clé absente de cet appareil.
            SecretKeys.Put(id, key);
            try
            {
                SaveKeysOrRevert(() =>
                {
                    _secretKey = key;
                    var kek = Combine(pk, _secretKey);
                    _wrap = WrapWith(kek, Enc.B64(salt));
                    CryptographicOperations.ZeroMemory(kek);
                    _salt = salt; _kdf = kdf;
                    Log("secret_key_enable");
                });
            }
            catch { if (SecretKeyId != id) SecretKeys.Remove(id); throw; }
        })).ConfigureAwait(false);
        return SecretKey.Format(sk);
    }

    public async Task DisableSecretKeyAsync(string password)
    {
        if (!await VerifyPasswordAsync(password)) throw new VaultException("PASSWORD");
        var salt = Enc.Random(16);
        var kdf = Kdf.Target;
        var pk = await Task.Run(() => kdf.Derive(password, salt));
        await Task.Run(() => WithWriteLock(() =>
        {
            string? id = null;
            SaveKeysOrRevert(() =>
            {
                id = SecretKeyId;
                _secretKey = null;
                _wrap = WrapWith(pk, Enc.B64(salt));
                CryptographicOperations.ZeroMemory(pk);
                _salt = salt; _kdf = kdf;
                Log("secret_key_disable");
            });
            if (id != null) SecretKeys.Remove(id); // seulement une fois le fichier écrit sans elle
        })).ConfigureAwait(false);
    }
    /// <summary>Copie de la clé des données, pour l'envelopper avec Windows Hello. À effacer après usage.</summary>
    public byte[] ExportKeyForWrapping()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return (byte[])_dek.Clone();
    }

    /* ================= Ouverture et création ================= */
    /// <summary>Emplacement d'un nouveau coffre : <paramref name="path"/> s'il est libre, sinon un nom voisin libre.</summary>
    public static string FreePath(string path)
    {
        static bool Taken(string p) => File.Exists(p) || Directory.Exists(p) || File.Exists(p + ".bak") || Directory.Exists(p + ".pj");
        if (!Taken(path)) return path;
        var dir = Path.GetDirectoryName(path) ?? "";
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 2; ; i++)
        {
            var next = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!Taken(next)) return next;
        }
    }

    public static VaultSession Create(string path, string password, Profile? profile, Policy? policy = null)
    {
        policy ??= Policy.Default;
        policy.CheckMasterPassword(password);
        if (File.Exists(path)) throw new VaultException("EXISTS", "Un coffre existe déjà à cet emplacement");
        var salt = Enc.Random(16);
        var kdf = Kdf.Target;
        var kek = kdf.Derive(password, salt);
        var dek = Enc.Random(32);
        var wrap = VaultFile.WrapDek(dek, kek, Enc.B64(salt));
        CryptographicOperations.ZeroMemory(kek);
        var now = Clock.Now();
        if (profile != null) { profile.Created = profile.Created == 0 ? now : profile.Created; profile.Updated = now; profile.Photo = CleanPhoto(profile.Photo); }
        var name = profile?.FullName is { Length: > 0 } n ? n : Environment.UserName;
        var data = new VaultData
        {
            Version = 2, Created = now, Updated = now, Profile = profile,
            Identity = ShareCrypto.NewIdentity(name),
            Vaults = [new VaultRef { Id = Enc.Id(), Name = "Personnel", Color = "#1a6ef5" }],
            Migrations = new JsonObject { ["v21"] = now, ["v004"] = now },
        };
        var s = new VaultSession(path, data, dek, salt, kdf, wrap, null, policy) { _seenChecked = true };
        s.WithWriteLock(() => { s.Log("create"); s.SaveCore(); });
        return s;
    }

    /// <param name="allowOlder">Ouvrir même si le fichier est plus ancien que la dernière version vue sur cet appareil
    /// (après confirmation : sauvegarde restaurée volontairement).</param>
    public static async Task<VaultSession> OpenAsync(string path, string password, Policy? policy = null, string? secretKey = null, bool allowOlder = false)
    {
        var f = VaultFile.Parse(await ReadAsync(path).ConfigureAwait(false));
        var sk = ResolveSecretKey(f.Wrap, secretKey);
        var kek = Combine(await Task.Run(() => f.Kdf.Derive(password, f.Salt)).ConfigureAwait(false), sk);
        try
        {
            // Déchiffrement, lecture JSON, AfterOpen et Save : hors du fil appelant (l'interface Windows).
            return await Task.Run(() => FinishPasswordOpen(path, password, f, kek, sk, secretKey, policy, allowOlder)).ConfigureAwait(false);
        }
        finally { CryptographicOperations.ZeroMemory(kek); }
    }

    /// <summary>Après la clé dérivée : déchiffre, lit le modèle, journalise et enregistre.</summary>
    private static VaultSession FinishPasswordOpen(string path, string password, VaultFile f, byte[] kek, string? sk, string? secretKey, Policy? policy, bool allowOlder)
    {
        byte[] dek, pt;
        try { dek = f.DataKeyFromPasswordKey(kek); pt = f.Decrypt(dek); }
        catch { CryptographicOperations.ZeroMemory(kek); throw; }
        VaultSession s;
        if (f.Version == 3)
        {
            s = new VaultSession(path, Deserialize(pt), dek, f.Salt, f.Kdf, f.Wrap!, f.Recovery, policy ?? Policy.Default) { _secretKey = sk };
            s.CheckRollback(allowOlder, kek, pt);
            if (sk != null && secretKey != null) SecretKeys.Put(SecretKey.IdOf(sk), sk); // clé saisie : mémorisée sur cet appareil
            // Coffre protégé par un réglage plus faible que celui de cet appareil (0.1.5) : ré-enveloppé avec le même
            // mot de passe. La clé des données ne change pas : Windows Hello, la clé de récupération et les autres
            // appareils (qui adoptent la nouvelle enveloppe) continuent de fonctionner.
            var target = Kdf.Target;
            if (f.Kdf.IsWeakerThan(target))
            {
                var salt = Enc.Random(16);
                var nk = Combine(target.Derive(password, salt), sk);
                s._wrap = s.WrapWith(nk, Enc.B64(salt));
                CryptographicOperations.ZeroMemory(nk);
                s._salt = salt; s._kdf = target;
                s.Log("kdf_upgrade", detail: $"{f.Kdf.Memory / 1024} → {target.Memory / 1024} Mio");
            }
        }
        else
        {
            // Ancien format (Electron) : nouvelle clé des données, et Argon2id si le coffre utilisait scrypt.
            CryptographicOperations.ZeroMemory(dek);
            var salt = f.Salt; var kdf = f.Kdf;
            byte[]? derived = null;
            try
            {
                if (f.Kdf.Name != "argon2id")
                {
                    CryptographicOperations.ZeroMemory(kek);
                    salt = Enc.Random(16); kdf = Kdf.Target;
                    derived = kdf.Derive(password, salt);
                    kek = derived;
                }
                var newDek = Enc.Random(32);
                s = new VaultSession(path, Deserialize(pt), newDek, salt, kdf, VaultFile.WrapDek(newDek, kek, Enc.B64(salt)), null, policy ?? Policy.Default);
                s.CheckRollback(allowOlder, kek, pt);
                s.Log("upgrade_format", detail: "v" + f.Version + " → v3");
            }
            finally { if (derived != null) CryptographicOperations.ZeroMemory(derived); }
        }
        CryptographicOperations.ZeroMemory(pt);
        s.AfterOpen("unlock");
        return s;
    }

    /// <summary>Ouvre avec la clé des données (déverrouillage Windows Hello, ou clé de sécurité FIDO2 depuis la 0.4.1).</summary>
    public static VaultSession OpenWithKey(string path, byte[] dataKey, Policy? policy = null, bool allowOlder = false, string audit = "unlock_hello")
    {
        var f = VaultFile.Parse(File.ReadAllText(path));
        if (f.Version != 3) throw new VaultException("STALE");
        byte[] pt;
        try { pt = f.Decrypt(dataKey); } catch (VaultException) { throw new VaultException("STALE"); }
        var s = new VaultSession(path, Deserialize(pt), (byte[])dataKey.Clone(), f.Salt, f.Kdf, f.Wrap!, f.Recovery, policy ?? Policy.Default)
        { _secretKey = f.Wrap?["sk"]?.GetValue<string>() is { } skId ? SecretKeys.Get(skId) : null };
        s.CheckRollback(allowOlder, null, pt);
        CryptographicOperations.ZeroMemory(pt);
        s.AfterOpen(audit);
        return s;
    }

    /// <summary>Même ouverture que <see cref="OpenWithKey"/>, hors du fil appelant (lecture, déchiffrement, enregistrement).</summary>
    public static Task<VaultSession> OpenWithKeyAsync(string path, byte[] dataKey, Policy? policy = null, bool allowOlder = false, string audit = "unlock_hello")
        => Task.Run(() => OpenWithKey(path, dataKey, policy, allowOlder, audit));

    /// <summary>Même ouverture que <see cref="OpenWithRecovery"/>, hors du fil appelant.</summary>
    public static Task<VaultSession> OpenWithRecoveryAsync(string path, string recoveryCode, Policy? policy = null, bool allowOlder = false)
        => Task.Run(() => OpenWithRecovery(path, recoveryCode, policy, allowOlder));

    /// <summary>Ouvre le coffre avec la clé de récupération du kit d'urgence ; un nouveau mot de passe maître devra être choisi.</summary>
    public static VaultSession OpenWithRecovery(string path, string recoveryCode, Policy? policy = null, bool allowOlder = false)
    {
        var f = VaultFile.Parse(File.ReadAllText(path));
        if (f.Recovery == null || f.Version != 3) throw new VaultException("NO_RECOVERY", "Aucune clé de récupération n'a été créée pour ce coffre");
        var dek = Recovery.Unwrap(f.Recovery, recoveryCode);
        var pt = f.Decrypt(dek);
        // Récupération : la clé secrète n'est plus exigée (le kit d'urgence la remplace) ; elle est désactivée au nouveau mot de passe.
        var s = new VaultSession(path, Deserialize(pt), dek, f.Salt, f.Kdf, f.Wrap!, f.Recovery, policy ?? Policy.Default) { MustChangePassword = true };
        s.CheckRollback(allowOlder, null, pt);
        CryptographicOperations.ZeroMemory(pt);
        s.AfterOpen("unlock_recovery");
        return s;
    }

    private static async Task<string> ReadAsync(string path)
    {
        try { return await File.ReadAllTextAsync(path).ConfigureAwait(false); }
        catch (FileNotFoundException) { throw new VaultException("MISSING", "Fichier du coffre introuvable"); }
        catch (DirectoryNotFoundException) { throw new VaultException("MISSING", "Fichier du coffre introuvable"); }
    }

    /// <summary>Données déchiffrées → modèle. Un contenu malformé lève VaultException("FORMAT") (0.1.5).</summary>
    private static VaultData Deserialize(byte[] pt)
    {
        // Texte UTF-8 invalide (contenu endommagé) : refusé tout de suite. Sinon le coffre s'ouvrirait, puis son
        // enregistrement échouerait sur une donnée inconnue impossible à réécrire (0.1.6).
        if (!System.Text.Unicode.Utf8.IsValid(pt)) throw new VaultException("FORMAT", "Contenu du coffre illisible");
        try { return Sanitize(JsonSerializer.Deserialize<VaultData>(pt, Canon.Options) ?? throw new VaultException("FORMAT")); }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException) { throw new VaultException("FORMAT", "Contenu du coffre illisible"); }
    }

    /// <summary>
    /// Valeurs nulles là où le modèle attend une liste ou un texte (fichier écrit par un outil tiers, endommagé ou
    /// piégé) : retirées ou remplacées par la valeur par défaut, pour que le reste de l'application n'ait jamais à
    /// s'en soucier (0.1.5, trouvé par les tests de robustesse).
    /// </summary>
    internal static VaultData Sanitize(VaultData d)
    {
#pragma warning disable CS8601, CS8602 // contrôles volontaires de valeurs déclarées non nulles
        static List<T> Clean<T>(List<T>? l) where T : class { l ??= []; l.RemoveAll(x => x is null); return l; }
        d.Vaults = Clean(d.Vaults);
        d.Vaults.RemoveAll(v => string.IsNullOrEmpty(v.Id));
        foreach (var v in d.Vaults) { v.Name ??= ""; v.Color ??= "#1a6ef5"; }
        d.Items = Clean(d.Items);
        d.Items.RemoveAll(i => string.IsNullOrEmpty(i.Id));
        foreach (var it in d.Items) SanitizeItem(it);
        if (d.Drafts != null) { Clean(d.Drafts); d.Drafts.RemoveAll(i => string.IsNullOrEmpty(i.Id)); foreach (var it in d.Drafts) SanitizeItem(it); }
        d.SharedFavs = Clean(d.SharedFavs);
        d.Audit = Clean(d.Audit);
        if (d.Sends != null) Clean(d.Sends);
        if (d.Emergency != null) Clean(d.Emergency);
        if (d.Profile is { } p) { p.FirstName ??= ""; p.LastName ??= ""; p.Phone ??= ""; }
        return d;
#pragma warning restore CS8601, CS8602
    }

    /// <summary>Même nettoyage pour un élément, venu du coffre principal, d'un coffre partagé ou d'une ancienne version.</summary>
    internal static VaultItem SanitizeItem(VaultItem it)
    {
#pragma warning disable CS8601, CS8602 // contrôles volontaires de valeurs déclarées non nulles
        static List<T> Clean<T>(List<T>? l) where T : class { l ??= []; l.RemoveAll(x => x is null); return l; }
        it.VaultId ??= ""; it.Category ??= Categories.Login; it.Title ??= ""; it.Notes ??= "";
        it.Tags = Clean(it.Tags);
        it.Fields ??= [];
        foreach (var k in it.Fields.Where(kv => kv.Value is null).Select(kv => kv.Key).ToList()) it.Fields.Remove(k);
        it.Custom = Clean(it.Custom);
        foreach (var c in it.Custom) { c.Id ??= Enc.Id(); c.Label ??= ""; c.Type ??= "text"; c.Value ??= ""; }
        it.History = Clean(it.History);
        foreach (var h in it.History) h.V ??= "";
        if (it.Passkeys != null) Clean(it.Passkeys);
        if (it.Attachments != null)
        {
            Clean(it.Attachments);
            foreach (var a in it.Attachments) { a.Id ??= ""; a.Name ??= ""; a.Mime ??= "application/octet-stream"; a.Key ??= ""; }
        }
        if (it.Versions != null) { Clean(it.Versions); it.Versions.RemoveAll(v => v.Item is null); }
        if (it.Conflicts != null) { Clean(it.Conflicts); it.Conflicts.RemoveAll(v => v.Item is null); if (it.Conflicts.Count == 0) it.Conflicts = null; }
        if (it.Ignore != null) Clean(it.Ignore);
        if (string.IsNullOrEmpty(it.Pending?.V)) it.Pending = null;
        return it;
#pragma warning restore CS8601, CS8602
    }

    private void AfterOpen(string action)
    {
        WithWriteLock(() =>
        {
            var d = Data;
            d.Vaults ??= []; d.Items ??= []; d.SharedFavs ??= []; d.Audit ??= [];
            if (d.Vaults.Count == 0) d.Vaults.Add(new VaultRef { Id = Enc.Id(), Name = "Personnel" });
            d.Identity ??= ShareCrypto.NewIdentity(d.Profile?.FullName is { Length: > 0 } n ? n : Environment.UserName);
            d.Migrations ??= [];
            if (d.Migrations["v21"] == null)
            {
                // 2.1 / 0.0.4 : plus d'e-mail dans le profil, et les éléments d'exemple vont à la corbeille.
                if (d.Profile?.Extra != null) d.Profile.Extra.Remove("email");
                var now = Clock.Now();
                foreach (var it in d.Items.Where(i => i.Tags.Contains("exemple") && i.Notes.Contains("Exemple : tu peux le modifier ou le supprimer", StringComparison.Ordinal) && i.DeletedAt == null))
                { it.DeletedAt = now; it.Updated = now; MigratedExamples++; }
                d.Migrations["v21"] = now;
            }
            d.Migrations["v004"] ??= Clock.Now();
            // Corbeille : effacement définitif après 30 jours.
            var lim = Clock.Now() - 30L * 86_400_000;
            foreach (var gone in d.Items.Where(i => i.DeletedAt is { } t && t < lim).ToList()) Tomb(gone.Id);
            d.Items.RemoveAll(i => i.DeletedAt is { } t && t < lim);
            Shared.LoadAll();
            Log(action);
            SaveCore();
        });
    }

    /* ================= Enregistrement ================= */
    private readonly object _saveLock = new();

    /// <summary>
    /// Modifications en mémoire, écriture et fusion : une seule file. Un clic, le pont navigateur, une passkey
    /// et la surveillance du fichier ne peuvent plus se croiser sur <see cref="Data"/>. Réentrant, pour qu'un
    /// abonné de <see cref="Changed"/> puisse rappeler le coffre sur le même fil. Les abonnés Windows de
    /// <see cref="Changed"/> ne font que renvoyer le travail vers l'interface : ils n'attendent pas la fenêtre
    /// pendant que ce verrou est tenu. L'ordre avec les coffres partagés est ce verrou, puis leur verrou interne.
    /// </summary>
    internal void WithWriteLock(Action work)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_saveLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            work();
        }
    }

    internal T WithWriteLock<T>(Func<T> work)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        lock (_saveLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return work();
        }
    }

    public void Save() => WithWriteLock(SaveCore);

    /// <summary>Même enregistrement que <see cref="Save"/>, hors du fil appelant. L'écriture atomique est conservée.</summary>
    public Task SaveAsync() => Task.Run(Save);

    /// <summary>
    /// Une modification est en mémoire mais pas encore dans le fichier (1.0.1) : la dernière écriture a échoué (fichier pris,
    /// disque plein, accès refusé). L'application réessaie jusqu'à ce que ce soit écrit.
    /// </summary>
    public bool Unsaved { get; private set; }

    private int _batch;       // sous _saveLock
    private bool _batchDirty; // sous _saveLock

    /// <summary>
    /// Plusieurs modifications, une seule écriture (1.0.1) : actions groupées, déplacement ou tag sur une sélection. Si l'une
    /// échoue, celles déjà faites sont tout de même enregistrées.
    /// </summary>
    public void Batch(Action work) => WithWriteLock(() =>
    {
        _batch++;
        try { work(); }
        finally
        {
            if (--_batch == 0 && _batchDirty) { _batchDirty = false; SaveCore(); }
        }
    });

    private void SaveCore()
    {
        if (_batch > 0) { _batchDirty = true; return; }
        WriteNow();
        Changed?.Invoke();
    }

    /// <summary>Écrit tout de suite le coffre principal, même pendant un <see cref="Batch"/>.</summary>
    private void WriteNow()
    {
        Unsaved = true;
        MergeIfChangedOnDisk(); // un autre appareil a écrit depuis notre dernière lecture (0.1.1)
        Data.Updated = Math.Max(Clock.Now(), Data.Updated + 1);
        var json = JsonSerializer.SerializeToUtf8Bytes(Data, Canon.Options);
        try { VaultFile.WriteAtomic(FilePath, VaultFile.Encrypt(json, _dek, _salt, _kdf, _wrap, _recovery)); }
        finally { CryptographicOperations.ZeroMemory(json); }
        Unsaved = false;
        _batchDirty = false;
        Synced();
    }

    /// <summary>
    /// Modification qui n'a de sens qu'une fois écrite : si l'écriture échoue, <paramref name="undo"/> remet l'état d'avant
    /// et l'erreur remonte. À appeler sous le verrou d'écriture.
    /// </summary>
    internal void SaveOrRevert(Action change, Action undo)
    {
        try { MergeIfChangedOnDisk(); }
        catch (Exception e) { SaveErrors.MarkReverted(e); throw; }
        var (unsaved, disk, dirty) = (Unsaved, _disk, _batchDirty);
        var keys = (_wrap, _salt, _kdf, _recovery, _secretKey, MustChangePassword);
        var audit = Data.Audit.LastOrDefault();
        try { change(); WriteNow(); }
        catch (Exception e)
        {
            SaveErrors.MarkReverted(e);
            undo();
            (_wrap, _salt, _kdf, _recovery, _secretKey, MustChangePassword) = keys;
            var last = audit == null ? -1 : Data.Audit.LastIndexOf(audit);
            if (audit == null) Data.Audit.Clear();
            else if (last >= 0) Data.Audit.RemoveRange(last + 1, Data.Audit.Count - last - 1);
            (Unsaved, _disk, _batchDirty) = (unsaved, disk, dirty);
            Shared.Rebind();
            throw;
        }
        Changed?.Invoke();
    }

    private void SaveKeysOrRevert(Action change) => SaveOrRevert(change, () => { });

    public async Task ChangePasswordAsync(string? current, string next)
    {
        Policy.CheckMasterPassword(next);
        if (!MustChangePassword)
        {
            if (!await VerifyPasswordAsync(current ?? "")) throw new VaultException("PASSWORD");
        }
        // Après une récupération sans la clé secrète, celle-ci est retirée (le kit d'urgence en crée une nouvelle si besoin).
        var salt = Enc.Random(16);
        var kdf = Kdf.Target;
        var secret = _secretKey;
        var nk = Combine(await Task.Run(() => kdf.Derive(next, salt)), secret);
        await Task.Run(() => WithWriteLock(() =>
        {
            try
            {
                SaveKeysOrRevert(() =>
                {
                    if (_secretKey != secret) throw new VaultException("CHANGED", "La clé secrète de ce coffre vient de changer sur un autre appareil. Réessaie.");
                    if (!MustChangePassword && SecretKeyId != null && _secretKey == null)
                        throw new VaultException("SECRET_KEY", "La clé secrète de ce coffre n'est pas sur cet appareil : saisis-la depuis ton kit d'urgence");
                    _wrap = WrapWith(nk, Enc.B64(salt));
                    _salt = salt; _kdf = kdf;
                    MustChangePassword = false;
                    Log("password_change");
                });
            }
            finally { CryptographicOperations.ZeroMemory(nk); }
        })).ConfigureAwait(false);
    }

    /// <summary>Vérifie le mot de passe maître sans changer l'état (pour les actions sensibles).</summary>
    public async Task<bool> VerifyPasswordAsync(string password)
    {
        if (SecretKeyId != null && _secretKey == null)
            throw new VaultException("SECRET_KEY", "La clé secrète de ce coffre n'est pas sur cet appareil : verrouille puis déverrouille avec ton mot de passe et ta clé secrète");
        var kek = Combine(await Task.Run(() => _kdf.Derive(password, _salt)), SecretKeyId != null ? _secretKey : null);
        try { var d = VaultFile.UnwrapDek(_wrap, kek, Enc.B64(_salt)); CryptographicOperations.ZeroMemory(d); return true; }
        catch (VaultException) { return false; }
        finally { CryptographicOperations.ZeroMemory(kek); }
    }

    /// <summary>Crée (ou remplace) la clé de récupération et renvoie le code à imprimer dans le kit d'urgence.</summary>
    public string SetupRecovery()
    {
        var code = Recovery.NewCode();
        WithWriteLock(() =>
        {
            List<string>? retired = null;
            SaveOrRevert(() =>
            {
                retired = Data.RetiredRecovery;
                RetireRecovery(_recovery);
                _recovery = Recovery.Wrap(_dek, code);
                Log("recovery_setup");
            }, () => Data.RetiredRecovery = retired);
        });
        return code;
    }

    /* ================= Coffres ================= */
    public IReadOnlyList<VaultView> Vaults => Data.Vaults.Select(v =>
    {
        if (v.Share == null) return new VaultView(v.Id, v.Name, v.Color, false, "owner", "ok", null, true, null, v.Icon ?? "");
        var sv = Shared.Get(v.Id);
        var meta = sv?.State?.Payload["meta"] as JsonObject;
        return new VaultView(v.Id, meta?["name"]?.GetValue<string>() ?? v.Name, meta?["color"]?.GetValue<string>() ?? v.Color, true,
            sv?.Role ?? v.Share.Role, sv?.Status ?? "missing", sv?.State?.Owner["name"]?.GetValue<string>(), v.Share.OwnerId == Data.Identity!.Id, v.Share.Path, v.Icon ?? "");
    }).ToList();

    public VaultRef AddVault(string name, string color) => WithWriteLock(() =>
    {
        var v = new VaultRef { Id = Enc.Id(), Name = Trim(name, 80), Color = ValidColor(color) };
        Data.Vaults.Add(v); Log("vault_create", detail: v.Name); SaveCore();
        return v;
    });

    public void RenameVault(string id, string name, string color) => WithWriteLock(() =>
    {
        var v = Data.Vaults.First(x => x.Id == id);
        if (v.Share != null) { Shared.SetMeta(id, Trim(name, 80), ValidColor(color)); return; }
        v.Name = Trim(name, 80); v.Color = ValidColor(color); SaveCore();
    });

    /// <summary>
    /// Couleur et icône d'un coffre (0.2.0). La couleur d'un coffre partagé est commune (seul le propriétaire la
    /// change) ; l'icône est propre à chaque utilisateur.
    /// </summary>
    /// <summary>Couleur et icône. Sans icône (<c>null</c>), celle du coffre reste, même si cette version ne sait pas la dessiner.</summary>
    public void SetVaultLook(string id, string color, string? icon) => WithWriteLock(() =>
    {
        if (icon is not null and not VaultLook.Letter && !VaultLook.IsIcon(icon)) throw new VaultException("BAD_ICON", "Icône inconnue");
        var v = Data.Vaults.First(x => x.Id == id);
        if (icon != null) v.Icon = icon == VaultLook.Letter ? null : icon;
        if (v.Share == null) v.Color = ValidColor(color);
        else if (v.Share.OwnerId == Data.Identity!.Id) Shared.SetMeta(id, Vaults.First(x => x.Id == id).Name, ValidColor(color));
        SaveCore();
    });

    /// <summary>
    /// Donne une autre couleur aux coffres personnels qui en ont une déjà prise (1.0.1). Les coffres de
    /// <paramref name="settled"/> gardent la leur, comme les coffres partagés, dont la couleur est celle de tous les membres.
    /// </summary>
    public bool SpreadColors(IReadOnlyCollection<string> settled) => WithWriteLock(() =>
    {
        var used = Vaults.Where(v => v.Shared || settled.Contains(v.Id)).Select(v => v.Color).ToList();
        var changed = false;
        foreach (var v in Data.Vaults.Where(v => v.Share == null && !settled.Contains(v.Id)))
        {
            if (used.Exists(c => VaultColors.LookSame(c, v.Color))) { v.Color = VaultColors.Distinct(VaultLook.Colors, used); changed = true; }
            used.Add(v.Color);
        }
        if (changed) SaveCore();
        return changed;
    });

    /// <summary>Mode voyage : le coffre reste-t-il sur l'appareil pendant un voyage ?</summary>
    public bool IsSafeForTravel(string id) => Data.Vaults.FirstOrDefault(x => x.Id == id)?.SafeForTravel == true;

    public void SetSafeForTravel(string id, bool safe) => WithWriteLock(() =>
    {
        if (Data.Travel != null) throw new VaultException("TRAVEL_ON", "Désactive le Mode voyage avant de changer ce réglage");
        var v = Data.Vaults.First(x => x.Id == id);
        v.SafeForTravel = safe ? true : null;
        Log("travel_safe", null, v.Name + (safe ? " +" : " -"));
        SaveCore();
    });

    public void DeleteVault(string id) => WithWriteLock(() =>
    {
        var v = Data.Vaults.First(x => x.Id == id);
        if (v.Share != null) throw new VaultException("SHARED", "Quitte ou arrête le partage de ce coffre d'abord");
        if (Data.Vaults.Count(x => x.Share == null) < 2) throw new VaultException("LAST", "Il faut garder au moins un coffre personnel");
        var target = Data.Vaults.First(x => x.Id != id && x.Share == null);
        var now = Clock.Now();
        foreach (var it in Data.Items.Where(i => i.VaultId == id)) { it.VaultId = target.Id; it.DeletedAt ??= now; it.Updated = now; }
        Data.Vaults.Remove(v); Tomb(v.Id); Log("vault_delete", detail: v.Name); SaveCore();
    });

    public bool CanEdit(string vaultId)
    {
        var v = Data.Vaults.FirstOrDefault(x => x.Id == vaultId);
        if (v == null) return false;
        if (v.Share == null) return true;
        var sv = Shared.Get(vaultId);
        return sv != null && sv.Role is not ("viewer" or "pending") && sv.Status is not ("revoked" or "waiting" or "missing" or "invalid") && sv.State != null;
    }

    public static string? CleanPhoto(string? photo)
        => photo != null && photo.Length < 400_000 && System.Text.RegularExpressions.Regex.IsMatch(photo, "^data:image/(jpeg|png|webp);base64,[A-Za-z0-9+/=]+$") ? photo : null;

    internal static string Trim(string? s, int max) { s = (s ?? "").Trim(); return s.Length > max ? s[..max] : s; }
    internal static string ValidColor(string? c) => c != null && System.Text.RegularExpressions.Regex.IsMatch(c, "^#[0-9a-fA-F]{6}$") ? c : "#1a6ef5";

    public void Dispose()
    {
        lock (_saveLock)
        {
            if (_disposed) return;
            _disposed = true;
            CryptographicOperations.ZeroMemory(_dek);
        }
        Shared.Dispose();
    }
}

/// <summary>Clé de récupération du kit d'urgence : 25 caractères (≈124 bits), enveloppe AES-256-GCM via HKDF.</summary>
public static class Recovery
{
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    public static string NewCode()
    {
        var chars = new char[25];
        for (var i = 0; i < 25; i++) chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return string.Join('-', Enumerable.Range(0, 5).Select(i => new string(chars, i * 5, 5)));
    }

    public static string Normalize(string code) => new(code.ToUpperInvariant().Where(c => Alphabet.Contains(c)).ToArray());

    private static byte[] DeriveKey(string code, byte[] salt) => HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.ASCII.GetBytes(Normalize(code)), 32, salt, "coffre-recovery-v1"u8.ToArray());

    public static JsonObject Wrap(byte[] vaultKey, string code)
    {
        var salt = Enc.Random(16); var k = DeriveKey(code, salt);
        var iv = Enc.Random(12); var ct = new byte[vaultKey.Length]; var tag = new byte[16];
        using (var g = new AesGcm(k, 16)) g.Encrypt(iv, vaultKey, ct, tag, "coffre-recovery"u8);
        CryptographicOperations.ZeroMemory(k);
        return new JsonObject { ["v"] = 1, ["salt"] = Enc.B64(salt), ["iv"] = Enc.B64(iv), ["tag"] = Enc.B64(tag), ["ct"] = Enc.B64(ct) };
    }

    public static byte[] Unwrap(JsonObject block, string code)
    {
        if (Normalize(code).Length != 25) throw new VaultException("RECOVERY_CODE", "Clé de récupération incomplète");
        var k = DeriveKey(code, Enc.UnB64(block["salt"]!.GetValue<string>()));
        var ct = Enc.UnB64(block["ct"]!.GetValue<string>()); var pt = new byte[ct.Length];
        try
        {
            using var g = new AesGcm(k, 16);
            g.Decrypt(Enc.UnB64(block["iv"]!.GetValue<string>()), ct, Enc.UnB64(block["tag"]!.GetValue<string>()), pt, "coffre-recovery"u8);
            return pt;
        }
        catch (CryptographicException) { throw new VaultException("RECOVERY_CODE", "Clé de récupération incorrecte"); }
        finally { CryptographicOperations.ZeroMemory(k); }
    }
}
