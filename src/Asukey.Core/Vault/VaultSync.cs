using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Asukey.Core.Json;
using Asukey.Core.Model;

namespace Asukey.Core.Vault;

/// <summary>
/// Synchronisation du coffre personnel entre appareils (0.1.1), sans serveur : le fichier du coffre est placé dans
/// un dossier synchronisé (OneDrive, Dropbox, Google Drive, NAS). Avant chaque écriture, et toutes les quelques
/// secondes, Coffre regarde si un autre appareil a modifié le fichier ; si oui, il fusionne élément par élément
/// (le plus récent gagne, l'autre version est gardée en cas de conflit, les suppressions laissent une « pierre tombale »). Les copies en conflit créées par
/// OneDrive ou Dropbox sont fusionnées puis renommées. Le contenu reste chiffré avec la même clé des données :
/// tous les appareils utilisent le même mot de passe maître (et la même clé secrète, le cas échéant).
/// </summary>
public sealed partial class VaultSession
{
    private (DateTime Time, long Length) _disk;
    private long _seenUpdated;
    private string? _seenWrap;
    private string? _seenRecovery;

    /// <summary>État du fichier tel que nous l'avons lu ou écrit en dernier.</summary>
    private void Synced()
    {
        _disk = DiskStamp(); _seenUpdated = Data.Updated; _seenWrap = _wrap.ToJsonString(); _seenRecovery = _recovery?.ToJsonString();
        // Un conflit avec la copie cloud reste posé tant que l'utilisateur n'a pas choisi : une écriture locale ne le règle pas.
        TravelConflict = _cloudConflict != null; _refusedSince = 0;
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
        bool changed;
        // Fichier illisible, étranger ou dans un autre état de Mode voyage : rien n'est écrit, on réessaiera.
        try { changed = MergeIfChangedOnDisk(); }
        catch (VaultWriteRefusedException) { return false; }
        if (MergeConflictCopies()) changed = true;
        if (changed) WriteMerged();
        return changed;
    });

    private void WriteMerged()
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(Data, Canon.Options);
        try { VaultFile.WriteAtomic(FilePath, VaultFile.Encrypt(json, _dek, _salt, _kdf, _wrap, _recovery)); }
        catch { Unsaved = true; throw; }
        finally { CryptographicOperations.ZeroMemory(json); }
        Unsaved = false;
        Synced();
        Changed?.Invoke();
    }

    /// <summary>Le fichier (ou sa copie cloud) et cette session ne sont pas dans le même état de Mode voyage : l'écriture est refusée.</summary>
    public bool TravelConflict { get; private set; }
    private string? _cloudConflict;

    /// <summary>Choix de l'utilisateur après un <see cref="TravelConflict"/> : reprend l'état de l'autre appareil.</summary>
    public void AdoptDisk() => WithWriteLock(() =>
    {
        var cloud = _cloudConflict;
        var f = VaultFile.Parse(cloud ?? File.ReadAllText(FilePath));
        if (f.Version != 3) throw new VaultException("FORMAT");
        var pt = f.Decrypt(_dek);
        VaultData remote;
        try { remote = Deserialize(pt); }
        finally { CryptographicOperations.ZeroMemory(pt); }
        AdoptKeys(f, remote);
        remote.RetiredRecovery = Data.RetiredRecovery ?? remote.RetiredRecovery;
        Data = remote;
        Shared.Reload();
        if (cloud != null) { WriteResolved(); return; }
        Unsaved = false;
        Synced();
        Changed?.Invoke();
    });

    /// <summary>Autre choix après un <see cref="TravelConflict"/> : garde l'état de cet appareil et l'écrit à la place de l'autre.</summary>
    public void KeepOverTravelConflict() => WithWriteLock(() =>
    {
        if (!TravelConflict) return;
        var cloud = _cloudConflict;
        var f = VaultFile.Parse(cloud ?? File.ReadAllText(FilePath));
        if (f.Version != 3) throw new VaultException("FORMAT");
        var pt = f.Decrypt(_dek);
        VaultData remote;
        try { remote = Deserialize(pt); }
        finally { CryptographicOperations.ZeroMemory(pt); }
        AdoptKeys(f, remote);
        Data.Updated = Math.Max(Data.Updated, remote.Updated);
        if (cloud != null) { WriteResolved(); return; }
        var previous = _disk;
        _disk = DiskStamp();
        try { WriteNow(); }
        catch { _disk = previous; throw; }
        Changed?.Invoke();
    });

    private void WriteResolved()
    {
        var cloud = _cloudConflict;
        _cloudConflict = null;
        try { WriteNow(); }
        catch { _cloudConflict = cloud; TravelConflict = true; throw; }
        Changed?.Invoke();
    }

    private void AdoptKeys(VaultFile f, VaultData remote)
    {
        if (remote.Updated <= _seenUpdated || f.Wrap == null) return;
        if (f.Wrap.ToJsonString() != _seenWrap && _wrap.ToJsonString() == _seenWrap) AdoptWrap(f);
        AdoptRecovery(f, remote);
    }

    private static string? RecoveryId(JsonObject? r) => r?["salt"] is JsonValue v && v.TryGetValue<string>(out var salt) && salt.Length > 0 ? salt : null;

    private void RetireRecovery(JsonObject? r)
    {
        if (RecoveryId(r) is { } id) Data.RetiredRecovery = [.. (Data.RetiredRecovery ?? []).Where(x => x != id).Append(id).TakeLast(20)];
    }

    private static long LastRecoverySetup(VaultData d) => d.Audit.Where(a => a.A == "recovery_setup").Select(a => a.T).DefaultIfEmpty(0).Max();

    /// <summary>
    /// Nouveau kit d'urgence créé ailleurs : repris si cette session n'a pas changé le sien. Une clé déjà remplacée, ou
    /// venue d'un appareil qui n'a pas vu la dernière création, est ignorée et la clé actuelle réécrite. Vrai s'il faut écrire.
    /// </summary>
    private bool AdoptRecovery(VaultFile f, VaultData remote)
    {
        if (_recovery?.ToJsonString() != _seenRecovery) return false;
        var retired = (remote.RetiredRecovery ?? []).Concat(Data.RetiredRecovery ?? []).Where(x => !string.IsNullOrEmpty(x)).Distinct().TakeLast(20).ToList();
        if (retired.Count > 0) Data.RetiredRecovery = retired;
        if (f.Recovery is not { } r) return _recovery != null;
        if (r.ToJsonString() == _seenRecovery) return false;
        var mine = LastRecoverySetup(Data);
        var trimmed = remote.Audit.Count >= 2000 && remote.Audit.Min(a => a.T) > mine;
        if (RecoveryId(r) is not { } id || retired.Contains(id) || (!trimmed && LastRecoverySetup(remote) < mine)) return _recovery != null;
        RetireRecovery(_recovery);
        _recovery = r;
        return true;
    }

    /// <summary>
    /// Fusionne un autre exemplaire du même coffre (par exemple téléchargé d'un service cloud, 0.1.5.1) puis enregistre
    /// si des données ont changé. Lève SYNC_OTHER si le fichier appartient à un autre coffre.
    /// </summary>
    public bool MergeFrom(string path) => MergeFromText(() => File.ReadAllText(path));

    /// <summary>Même fusion, pour un exemplaire reçu directement d'un autre appareil (1.0.2).</summary>
    internal bool MergeFromBytes(byte[] file) => MergeFromText(() => System.Text.Encoding.UTF8.GetString(file));

    private bool MergeFromText(Func<string> read) => WithWriteLock(() =>
    {
        var local = MergeIfChangedOnDisk();
        bool remote;
        try { remote = MergeText(read(), adoptKeys: true, disk: false); }
        catch { if (local) Unsaved = true; throw; }
        if (!local && !remote) return false;
        WriteMerged();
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

    /* ================= Synchronisation directe (1.0.2) ================= */

    /// <summary>Clé qui prouve à un autre appareil que celui-ci a le même coffre ouvert. Voir <see cref="Sync.DirectChannel"/>.</summary>
    internal byte[] DirectKey() => WithWriteLock(() => Sync.DirectChannel.SyncKey(_dek));

    /// <summary>
    /// Le coffre chiffré tel qu'il est maintenant, même si son fichier attend d'être écrit, et l'empreinte de ses dates :
    /// deux appareils qui ont la même n'ont rien à s'envoyer.
    /// </summary>
    internal (byte[] File, string Digest) DirectSnapshot() => WithWriteLock(() =>
    {
        try { MergeIfChangedOnDisk(); } catch (VaultWriteRefusedException) { } // l'état en mémoire reste bon à envoyer
        var json = JsonSerializer.SerializeToUtf8Bytes(Data, Canon.Options);
        try { return (System.Text.Encoding.UTF8.GetBytes(VaultFile.Encrypt(json, _dek, _salt, _kdf, _wrap, _recovery)), DirectDigest()); }
        finally { CryptographicOperations.ZeroMemory(json); }
    });

    private string DirectDigest()
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var lines = new List<string> { "u|" + Data.Updated.ToString(inv) };
        foreach (var i in Data.Items) lines.Add(string.Create(inv, $"i|{i.Id}|{i.Updated}|{string.Join(',', (i.Conflicts ?? []).Select(c => c.T.ToString(inv)))}"));
        foreach (var (id, t) in Data.Tombs ?? []) lines.Add(string.Create(inv, $"t|{id}|{t}"));
        foreach (var v in Data.Vaults) lines.Add("v|" + v.Id);
        lines.Sort(StringComparer.Ordinal);
        return Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('\n', lines))));
    }

    /// <summary>Pièces jointes des coffres personnels ; celles d'un coffre partagé restent à côté de son propre fichier.</summary>
    internal List<string> PersonalAttachments() => WithWriteLock(() =>
        Data.Items.SelectMany(i => i.Attachments ?? []).Select(a => a.Id).Where(IsAttachmentId).Distinct().ToList());

    internal List<string> MissingAttachments() => [.. PersonalAttachments().Where(id => !File.Exists(Path.Combine(FilePath + ".pj", id + ".bin")))];

    /// <summary>Même fusion que <see cref="MergeFrom"/>, hors du fil appelant.</summary>
    public Task<bool> MergeFromAsync(string path) => Task.Run(() => MergeFrom(path));

    internal void MergeDiskChanges() => MergeIfChangedOnDisk();

    /// <summary>
    /// Le fichier a changé depuis notre dernière lecture/écriture : on le relit et on fusionne. S'il ne peut pas être lu,
    /// appartient à un autre coffre ou n'est pas dans le même état de Mode voyage, l'écriture est refusée.
    /// </summary>
    private bool MergeIfChangedOnDisk()
    {
        for (var attempt = 1; ; attempt++)
        {
            var now = DiskStamp();
            if (now == default || now == _disk) { _refusedSince = 0; return false; }
            bool changed;
            try { changed = MergeFile(FilePath, adoptKeys: true, disk: true); }
            catch (VaultWriteRefusedException) { _refusedSince = 0; throw; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or VaultException or JsonException or CryptographicException or FormatException or NotSupportedException or InvalidOperationException or ArgumentException)
            {
                // Fichier en cours d'écriture par l'outil de synchronisation : quelques essais, puis on refuse de l'écraser.
                if (attempt < 3) { Thread.Sleep(40 * attempt); continue; }
                if (_refusedSince == 0) _refusedSince = Clock.Now();
                if (e is VaultException { Code: "SYNC_OTHER" })
                    throw new VaultWriteRefusedException("SYNC_OTHER", "Un autre coffre a pris la place de ce fichier : asukey ne l'écrase pas.", e);
                throw new VaultWriteRefusedException("UNREADABLE", "Le fichier du coffre a changé et ne peut pas être lu : asukey ne l'écrase pas.", e);
            }
            _disk = now;
            _refusedSince = 0;
            return changed;
        }
    }

    private long _refusedSince;

    /// <summary>Vrai quand le fichier reste illisible ou étranger depuis au moins 30 secondes alors qu'une modification attend.</summary>
    public bool WriteBlocked => Unsaved && _refusedSince != 0 && Clock.Now() - _refusedSince >= 30_000;

    /// <summary>
    /// Choix de l'utilisateur après un <see cref="WriteBlocked"/> : garde une copie du fichier illisible à côté, puis écrit
    /// l'état de cet appareil. Si le fichier est redevenu lisible entre-temps, il est fusionné normalement.
    /// </summary>
    public string? SetAsideAndSave() => WithWriteLock(() =>
    {
        try { WriteNow(); Changed?.Invoke(); return null; }
        catch (VaultWriteRefusedException e) when (e.Code is "UNREADABLE" or "SYNC_OTHER") { }
        var stamp = DiskStamp();
        var aside = FreePath(FilePath + ".mis-de-cote");
        File.Copy(FilePath, aside);
        var previous = _disk;
        _disk = stamp;
        try { WriteNow(); }
        catch { _disk = previous; throw; }
        Changed?.Invoke();
        return aside;
    });

    private void AdoptWrap(VaultFile f)
    {
        _wrap = f.Wrap!; _salt = f.Salt; _kdf = f.Kdf;
        // Clé secrète activée ou retirée sur l'autre appareil : la session suit. Après une récupération, elle reste retirée.
        if (MustChangePassword) return;
        var id = SecretKeyId;
        if (id == null) _secretKey = null;
        else if (_secretKey == null || SecretKey.IdOf(_secretKey) != id) _secretKey = SecretKeys.Get(id);
    }

    private static bool SameTravel(VaultData a, VaultData b) => (a.Travel?.ArchiveId) == (b.Travel?.ArchiveId) && (a.Travel == null) == (b.Travel == null);

    /// <summary>Fusionne un fichier de coffre (même clé des données) dans la session. Faux s'il n'apporte rien.</summary>
    private bool MergeFile(string path, bool adoptKeys, bool disk = false) => MergeText(File.ReadAllText(path), adoptKeys, disk);

    private bool MergeText(string text, bool adoptKeys, bool disk)
    {
        var f = VaultFile.Parse(text);
        if (f.Version != 3)
        {
            if (disk) throw new VaultException("FORMAT");
            return false;
        }
        byte[] pt;
        try { pt = f.Decrypt(_dek); }
        catch (VaultException) { throw new VaultException("SYNC_OTHER", "Le fichier synchronisé appartient à un autre coffre"); }
        VaultData remote;
        try { remote = Sanitize(JsonSerializer.Deserialize<VaultData>(pt, Canon.Options) ?? throw new VaultException("FORMAT")); }
        finally { CryptographicOperations.ZeroMemory(pt); }
        var newer = remote.Updated > _seenUpdated;
        // Mode voyage activé ou désactivé ailleurs : écrire écraserait l'un des deux états. Une copie plus ancienne
        // venue du cloud est l'état d'avant le changement fait ici.
        var cloudCopy = !disk && adoptKeys;
        if (!SameTravel(Data, remote) && (disk || (cloudCopy && (newer || _cloudConflict != null))))
        {
            TravelConflict = true; _cloudConflict = disk ? null : text;
            throw new VaultWriteRefusedException("TRAVEL_CONFLICT", "Le Mode voyage a changé sur un autre appareil : asukey n'écrase pas ce fichier.");
        }
        if (cloudCopy && _cloudConflict != null) { _cloudConflict = null; TravelConflict = false; }
        // Mot de passe changé sur l'autre appareil : sa clé enveloppée diffère de celle que nous avions lue.
        var keys = false;
        // Seulement si le fichier est plus récent que notre dernière lecture : une ancienne copie remise à sa place
        // (avec un ancien mot de passe) ne doit jamais remplacer l'enveloppe actuelle (0.1.5).
        if (adoptKeys && f.Wrap != null && _seenWrap != null && newer && f.Wrap.ToJsonString() != _seenWrap && _wrap.ToJsonString() == _seenWrap)
        {
            AdoptWrap(f); keys = true;
        }
        if (adoptKeys && !newer && remote.RetiredRecovery is { Count: > 0 } seen)
        {
            var all = seen.Concat(Data.RetiredRecovery ?? []).Where(x => !string.IsNullOrEmpty(x)).Distinct().TakeLast(20).ToList();
            if (all.Count > 0) Data.RetiredRecovery = all;
        }
        if (adoptKeys && newer && AdoptRecovery(f, remote)) keys = true;
        var changed = Merge(Data, remote, newer) | keys;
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
            else map[it.Id] = ItemConflicts.Merge(cur, it);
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
        if (remote.Breaches != null && (local.Breaches == null || remote.Breaches.CheckedAt > local.Breaches.CheckedAt))
            local.Breaches = remote.Breaches;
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
