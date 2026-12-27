using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Asukey.Core.Json;
using Asukey.Core.Model;

namespace Asukey.Core.Vault;

/// <summary>
/// Synchronisation du coffre personnel entre appareils (0.1.1), sans serveur : le fichier du coffre est placé dans
/// un dossier synchronisé (OneDrive, Dropbox, Google Drive, NAS). Avant chaque écriture, et toutes les quelques
/// secondes, Coffre regarde si un autre appareil a modifié le fichier ; si oui, il fusionne élément par élément
/// (le plus récent gagne, les suppressions laissent une « pierre tombale »). Les copies en conflit créées par
/// OneDrive ou Dropbox sont fusionnées puis renommées. Le contenu reste chiffré avec la même clé des données :
/// tous les appareils utilisent le même mot de passe maître (et la même clé secrète, le cas échéant).
/// </summary>
public sealed partial class VaultSession
{
    private (DateTime Time, long Length) _disk;
    private long _seenUpdated;
    private string? _seenWrap;

    /// <summary>État du fichier tel que nous l'avons lu ou écrit en dernier.</summary>
    private void Synced()
    {
        _disk = DiskStamp(); _seenUpdated = Data.Updated; _seenWrap = _wrap.ToJsonString();
        if (_seenChecked && SeenKey is { } key) SeenStore?.Put(key, Data.Updated);
    }

    /* ================= Protection contre le retour en arrière (0.1.5) =================
     * Le chiffrement empêche de modifier le fichier, pas de le remplacer par une ancienne copie (dossier synchronisé
     * compromis, ancienne version restaurée par OneDrive…). Chaque appareil retient la date de la version la plus
     * récente qu'il a vue de chaque coffre ; un fichier plus ancien n'est ouvert qu'après confirmation. Comme cette
     * date est à l'intérieur des données chiffrées, elle ne peut pas être falsifiée sans la clé. */

    /// <summary>Où cet appareil retient la dernière version vue de chaque coffre (réglages de l'application).</summary>
    public static IVaultSeenStore? SeenStore { get; set; }
    private bool _seenChecked;
    /// <summary>Identité stable du coffre (date de création, chiffrée dans les données).</summary>
    public string? SeenKey => Data.Created > 0 ? "c" + Data.Created.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;

    private void CheckRollback(bool allowOlder, byte[]? kek, byte[]? pt)
    {
        var last = SeenStore != null && SeenKey is { } key ? SeenStore.Get(key) : 0;
        if (!allowOlder && last > 0 && Data.Updated < last)
        {
            if (kek != null) CryptographicOperations.ZeroMemory(kek);
            if (pt != null) CryptographicOperations.ZeroMemory(pt);
            var fileUpdated = Data.Updated;
            Dispose();
            throw new VaultRollbackException(fileUpdated, last);
        }
        _seenChecked = true;
    }

    /// <summary>Copies en conflit fusionnées lors de la dernière synchronisation (pour l'affichage).</summary>
    public int MergedConflicts { get; private set; }

    private (DateTime, long) DiskStamp()
    {
        try { var f = new FileInfo(FilePath); return f.Exists ? (f.LastWriteTimeUtc, f.Length) : default; }
        catch (IOException) { return default; }
    }

    internal void Tomb(string id)
    {
        (Data.Tombs ??= [])[id] = Clock.Now();
    }

    /// <summary>
    /// À appeler régulièrement (l'application le fait toutes les 5 secondes) : fusionne les changements faits
    /// sur un autre appareil et les copies en conflit. Renvoie vrai si des données ont changé.
    /// </summary>
    public bool SyncFromDisk() => WithWriteLock(() =>
    {
        var changed = MergeIfChangedOnDisk();
        if (MergeConflictCopies()) changed = true;
        if (changed)
        {
            var json = JsonSerializer.SerializeToUtf8Bytes(Data, Canon.Options);
            try { VaultFile.WriteAtomic(FilePath, VaultFile.Encrypt(json, _dek, _salt, _kdf, _wrap, _recovery)); }
            finally { CryptographicOperations.ZeroMemory(json); }
            Synced();
            Changed?.Invoke();
        }
        return changed;
    });

    /// <summary>
    /// Fusionne un autre exemplaire du même coffre (par exemple téléchargé d'un service cloud, 0.1.5.1) puis enregistre
    /// si des données ont changé. Lève SYNC_OTHER si le fichier appartient à un autre coffre.
    /// </summary>
    public bool MergeFrom(string path) => WithWriteLock(() =>
    {
        if (!MergeFile(path, adoptKeys: true)) return false;
        var json = JsonSerializer.SerializeToUtf8Bytes(Data, Canon.Options);
        try { VaultFile.WriteAtomic(FilePath, VaultFile.Encrypt(json, _dek, _salt, _kdf, _wrap, _recovery)); }
        finally { CryptographicOperations.ZeroMemory(json); }
        Synced();
        Changed?.Invoke();
        return true;
    });

    /// <summary>Empreinte stable de ce coffre, tirée de la clé des données : sert à rattacher une liaison cloud à un seul coffre.</summary>
    internal string CloudIdentity() => WithWriteLock(() =>
        Convert.ToHexStringLower(HMACSHA256.HashData(_dek, "asukey-cloud-vault"u8).AsSpan(0, 16)));

    /// <summary>Vrai si ce fichier de coffre a été chiffré avec la clé des données de cette session.</summary>
    internal bool Owns(byte[] file, bool legacy = false) => WithWriteLock(() =>
    {
        try
        {
            var f = VaultFile.Parse(System.Text.Encoding.UTF8.GetString(file));
            if (f.Version != 3) return legacy;
            CryptographicOperations.ZeroMemory(f.Decrypt(_dek));
            return true;
        }
        catch (VaultException) { return false; }
    });

    /// <summary>Même fusion que <see cref="MergeFrom"/>, hors du fil appelant.</summary>
    public Task<bool> MergeFromAsync(string path) => Task.Run(() => MergeFrom(path));

    internal void MergeDiskChanges() => MergeIfChangedOnDisk();

    /// <summary>Le fichier a changé depuis notre dernière lecture/écriture : on le relit et on fusionne.</summary>
    private bool MergeIfChangedOnDisk()
    {
        var now = DiskStamp();
        if (now == default || now == _disk) return false;
        try
        {
            if (!MergeFile(FilePath, adoptKeys: true)) { _disk = now; return false; }
            _disk = now;
            return true;
        }
        catch (Exception e) when (e is IOException or VaultException or JsonException or CryptographicException or FormatException)
        {
            // Fichier en cours d'écriture par l'outil de synchronisation, ou d'un autre coffre : on réessaiera.
            return false;
        }
    }

    /// <summary>Fusionne un fichier de coffre (même clé des données) dans la session. Faux s'il n'apporte rien.</summary>
    private bool MergeFile(string path, bool adoptKeys)
    {
        var f = VaultFile.Parse(File.ReadAllText(path));
        if (f.Version != 3) return false;
        byte[] pt;
        try { pt = f.Decrypt(_dek); }
        catch (VaultException) { throw new VaultException("SYNC_OTHER", "Le fichier synchronisé appartient à un autre coffre"); }
        VaultData remote;
        try { remote = Sanitize(JsonSerializer.Deserialize<VaultData>(pt, Canon.Options) ?? throw new VaultException("FORMAT")); }
        finally { CryptographicOperations.ZeroMemory(pt); }
        // Mot de passe changé sur l'autre appareil : sa clé enveloppée diffère de celle que nous avions lue.
        var keys = false;
        // Seulement si le fichier est plus récent que notre dernière lecture : une ancienne copie remise à sa place
        // (avec un ancien mot de passe) ne doit jamais remplacer l'enveloppe actuelle (0.1.5).
        if (adoptKeys && f.Wrap != null && _seenWrap != null && remote.Updated > _seenUpdated && f.Wrap.ToJsonString() != _seenWrap && _wrap.ToJsonString() == _seenWrap)
        {
            _wrap = f.Wrap; _salt = f.Salt; _kdf = f.Kdf; _recovery = f.Recovery ?? _recovery; keys = true;
        }
        var changed = Merge(Data, remote, remote.Updated > _seenUpdated) | keys;
        Shared.Rebind();
        return changed;
    }

    /// <summary>
    /// Fusion élément par élément. Le plus récent gagne ; une pierre tombale plus récente que l'élément le supprime.
    /// Le Mode voyage n'est jamais fusionné (un appareil en voyage ne doit pas récupérer les coffres retirés).
    /// </summary>
    internal static bool Merge(VaultData local, VaultData remote, bool remoteNewer)
    {
        if (local.Travel != null || remote.Travel != null) return false;
        var before = JsonSerializer.Serialize(local, Canon.Options);
        var tombs = new Dictionary<string, long>(local.Tombs ?? []);
        foreach (var (id, t) in remote.Tombs ?? []) tombs[id] = Math.Max(tombs.GetValueOrDefault(id), t);
        var limit = Clock.Now() - 180L * 86_400_000;
        foreach (var id in tombs.Where(kv => kv.Value < limit).Select(kv => kv.Key).ToList()) tombs.Remove(id);

        // Éléments
        var map = local.Items.ToDictionary(i => i.Id);
        var order = local.Items.Select(i => i.Id).ToList();
        foreach (var it in remote.Items)
        {
            if (!map.TryGetValue(it.Id, out var cur)) { map[it.Id] = it; order.Add(it.Id); }
            else if (it.Updated > cur.Updated) map[it.Id] = it;
        }
        local.Items = order.Select(id => map[id]).Where(i => !(tombs.TryGetValue(i.Id, out var t) && t >= i.Updated)).ToList();

        // Coffres (noms, couleurs) : ceux de l'appareil le plus récemment modifié l'emportent.
        var newer = remoteNewer;
        var vaults = local.Vaults.ToDictionary(v => v.Id);
        var vorder = local.Vaults.Select(v => v.Id).ToList();
        foreach (var v in remote.Vaults)
        {
            if (!vaults.ContainsKey(v.Id)) { vaults[v.Id] = v; vorder.Add(v.Id); }
            else if (newer) vaults[v.Id] = v;
        }
        local.Vaults = vorder.Select(id => vaults[id]).Where(v => !tombs.ContainsKey(v.Id)).ToList();
        if (local.Vaults.Count == 0) local.Vaults = remote.Vaults.Count > 0 ? remote.Vaults : local.Vaults;

        if (newer)
        {
            if (remote.Profile != null && (local.Profile == null || remote.Profile.Updated >= local.Profile.Updated)) local.Profile = remote.Profile;
            local.SharedFavs = remote.SharedFavs;
        }
        local.Identity ??= remote.Identity;

        // Journal, envois, brouillons : réunion sans doublons.
        local.Audit = local.Audit.Concat(remote.Audit).DistinctBy(a => (a.T, a.A, a.Id, a.Dev)).OrderBy(a => a.T).TakeLast(2000).ToList();
        if (remote.Sends != null) local.Sends = (local.Sends ?? []).Concat(remote.Sends).DistinctBy(x => x.Id).OrderBy(x => x.Created).ToList();
        if (remote.Drafts != null)
            local.Drafts = (local.Drafts ?? []).Concat(remote.Drafts).GroupBy(d => d.Id).Select(g => g.MaxBy(d => d.Updated)!).Where(d => local.Items.All(i => i.Id != d.Id || i.Updated < d.Updated)).TakeLast(20).ToList();
        // Invitations (0.1.5.2) : réunion ; une invitation acceptée ou annulée sur un appareil l'est partout.
        if (remote.Invites != null)
            local.Invites = (local.Invites ?? []).Concat(remote.Invites).GroupBy(x => x.Id)
                .Select(g => g.OrderByDescending(x => x.AcceptedAt ?? 0).ThenByDescending(x => x.Cancelled == true).First()).ToList();
        local.Tombs = tombs.Count > 0 ? tombs : null;
        local.Updated = Math.Max(local.Updated, remote.Updated);
        return JsonSerializer.Serialize(local, Canon.Options) != before;
    }

    [GeneratedRegex(@"[-_ ]|\(\d+\)", RegexOptions.CultureInvariant)]
    private static partial Regex ConflictMarker();

    /// <summary>
    /// Copies en conflit du fichier (« Coffre-PC-NAME.vault », « Coffre (1).vault », « Coffre-conflict… ») dans le
    /// même dossier : fusionnées, puis renommées en « .fusionne » pour ne pas l'être deux fois.
    /// </summary>
    private bool MergeConflictCopies()
    {
        var dir = Path.GetDirectoryName(FilePath)!;
        var stem = Path.GetFileNameWithoutExtension(FilePath);
        var merged = false;
        IEnumerable<string> candidates;
        try { candidates = Directory.EnumerateFiles(dir, stem + "*.vault").Where(f => !string.Equals(Path.GetFullPath(f), FilePath, StringComparison.OrdinalIgnoreCase)).ToList(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        foreach (var f in candidates)
        {
            var rest = Path.GetFileNameWithoutExtension(f)[stem.Length..];
            if (rest.Length == 0 || !ConflictMarker().IsMatch(rest[..Math.Min(rest.Length, 4)])) continue;
            try
            {
                if (MergeFile(f, adoptKeys: false)) merged = true;
                File.Move(f, f + ".fusionne-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture), overwrite: true);
                MergedConflicts++;
                Log("sync_conflict", detail: Path.GetFileName(f));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or VaultException or JsonException or CryptographicException or FormatException) { }
        }
        return merged;
    }

    /// <summary>
    /// Déplace le fichier du coffre (et ses pièces jointes) dans un dossier synchronisé. L'ancien fichier est gardé
    /// sous le nom « .vault.deplace » jusqu'à ce que tu le supprimes. À faire coffre verrouillé. Renvoie le nouveau chemin.
    /// </summary>
    public static string MoveVaultTo(string currentPath, string folder)
    {
        var target = Path.Combine(folder, Path.GetFileName(currentPath));
        if (string.Equals(Path.GetFullPath(target), Path.GetFullPath(currentPath), StringComparison.OrdinalIgnoreCase)) return currentPath;
        if (File.Exists(target)) throw new VaultException("EXISTS", "Un coffre du même nom existe déjà dans ce dossier : ouvre-le avec « Ouvrir un autre coffre… », ou choisis un autre dossier");
        File.Copy(currentPath, target);
        VaultFile.Parse(File.ReadAllText(target)); // copie lisible
        var pj = currentPath + ".pj";
        if (Directory.Exists(pj))
        {
            foreach (var f in Directory.EnumerateFiles(pj, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(target + ".pj", Path.GetRelativePath(pj, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(f, dest, overwrite: true);
            }
        }
        File.Move(currentPath, currentPath + ".deplace", overwrite: true);
        return target;
    }
}

/// <summary>Dernière version vue de chaque coffre sur cet appareil (date « updated » des données, en ms).</summary>
public interface IVaultSeenStore
{
    long Get(string vaultKey);
    /// <summary>Retient <paramref name="updated"/> s'il est plus récent que la valeur connue.</summary>
    void Put(string vaultKey, long updated);
}

/// <summary>Le fichier est plus ancien que la dernière version de ce coffre vue sur cet appareil.</summary>
public sealed class VaultRollbackException(long fileUpdated, long lastSeen)
    : VaultException("ROLLBACK", "Ce fichier est une version plus ancienne du coffre que celle déjà vue sur cet appareil")
{
    public long FileUpdated { get; } = fileUpdated;
    public long LastSeen { get; } = lastSeen;
}

/// <summary>Magasin en mémoire (tests, ligne de commande).</summary>
public sealed class MemorySeenStore : IVaultSeenStore
{
    private readonly Dictionary<string, long> _seen = [];
    public long Get(string vaultKey) { lock (_seen) return _seen.GetValueOrDefault(vaultKey); }
    public void Put(string vaultKey, long updated) { lock (_seen) { if (updated > _seen.GetValueOrDefault(vaultKey)) _seen[vaultKey] = updated; } }
}
