using System.Text.Json;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Json;
using Asukey.Core.Model;
using Asukey.Core.Vault;

namespace Asukey.Core.Sharing;

/// <summary>Un coffre partagé chargé en mémoire.</summary>
public sealed class SharedVault
{
    private VaultRef _ref;
    private readonly VaultSession _session;

    internal SharedVault(VaultSession session, VaultRef r) { _session = session; _ref = r; }

    /// <summary>
    /// Référence actuelle de ce coffre dans les données du coffre principal. Une fusion remplace ces références :
    /// elle est donc relue par identifiant, pour que révision, clé et arrêt du partage portent sur le bon objet.
    /// </summary>
    public VaultRef Ref
    {
        get
        {
            var cur = _ref;
            if (cur.Share is not { } prev) return cur;
            VaultRef? now;
            try { now = _session.Data.Vaults.Find(v => v.Id == cur.Id); }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or NullReferenceException) { return cur; }
            if (now == null || ReferenceEquals(now, cur) || now.Share is not { } next) return cur;
            // Ne jamais reculer la révision retenue, ni perdre l'emplacement trouvé sur cet appareil.
            if (next.OwnerSpub == prev.OwnerSpub && prev.Rev > next.Rev)
            {
                next.Rev = prev.Rev; next.KeyId = prev.KeyId; next.Key = prev.Key; next.Role = prev.Role;
            }
            if (!string.Equals(next.Path, prev.Path, StringComparison.Ordinal) && !File.Exists(next.Path) && File.Exists(prev.Path)) next.Path = prev.Path;
            _ref = now;
            return now;
        }
    }
    public SharedState? State { get; set; }
    public string Role { get; set; } = "viewer";
    public string Status { get; set; } = "loading"; // ok, missing, revoked, invalid
    public string? Error { get; set; }
    public DateTime Mtime { get; set; }
    public long Size { get; set; }
    public long LastSync { get; set; }
    public bool Dirty { get; set; }
    /// <summary>Dernière recherche du fichier introuvable (0.1.5.2).</summary>
    public long LastLocate { get; set; }
}

/// <summary>Changement venu d'un autre membre ; <paramref name="Joined"/> : une personne invitée vient de rejoindre le coffre.</summary>
public sealed record SyncChange(string VaultName, string By, bool Joined = false);
public sealed record JoinPreview(string Token, string VaultId, string Name, string Color, string Owner, string OwnerFingerprint, string Role, int Count, int Members, string Path);

/// <summary>
/// Coffres partagés : chargement, écriture fusionnée, synchronisation par surveillance des fichiers,
/// fusion des copies en conflit (OneDrive, Dropbox) et gestion des membres. Équivalent de shared-store.js.
/// </summary>
public sealed partial class SharedVaults(VaultSession session) : IDisposable
{
    public const string Extension = ".coffre-partage";
    private readonly Dictionary<string, SharedVault> _map = [];
    private readonly Dictionary<string, (SharedState st, string path)> _pending = [];
    private readonly object _gate = new();
    /// <summary>Éléments déjà lus des coffres partagés, jusqu'au prochain changement de fichier ou de contenu.</summary>
    private List<VaultItem>? _itemCache;
    private Identity Me => session.Data.Identity!;

    public SharedVault? Get(string vaultId) { lock (_gate) return _map.GetValueOrDefault(vaultId); }
    public IReadOnlyCollection<SharedVault> All { get { lock (_gate) return _map.Values.ToList(); } }

    /// <summary>Après une fusion : chaque coffre partagé reprend sa référence actuelle.</summary>
    internal void Rebind() { lock (_gate) foreach (var sv in _map.Values) _ = sv.Ref; }

    private static ShareCrypto.Pin PinOf(VaultRef r) => new(r.Share!.OwnerSpub, r.Share.Rev, r.Share.Key, r.Share.KeyId);

    private static bool UpdatePin(VaultRef r, SharedState st, string role)
    {
        var k = Enc.B64(st.Key);
        var changed = r.Share!.Rev != st.Rev || r.Share.KeyId != st.KeyId || r.Share.Role != role || r.Share.Key != k;
        r.Share.Rev = st.Rev; r.Share.KeyId = st.KeyId; r.Share.Key = k; r.Share.Role = role;
        r.Name = st.Payload["meta"]?["name"]?.GetValue<string>() ?? r.Name;
        r.Color = st.Payload["meta"]?["color"]?.GetValue<string>() ?? r.Color;
        return changed;
    }

    /// <summary>Oublie un coffre partagé localement (Mode voyage), sans toucher au fichier partagé.</summary>
    internal void Forget(string vaultId) { lock (_gate) { _map.Remove(vaultId); _itemCache = null; } }

    private void InvalidateItems() => _itemCache = null;

    /* ---------- Chargement ---------- */
    public void LoadAll() => session.WithWriteLock(() =>
    {
        lock (_gate) foreach (var r in session.Data.Vaults.Where(v => v.Share != null)) LoadOne(r);
    });

    internal void Reload() { lock (_gate) { _map.Clear(); InvalidateItems(); foreach (var r in session.Data.Vaults.Where(v => v.Share != null)) LoadOne(r); } }

    private (bool pinChanged, bool changedItems, string? writer) LoadOne(VaultRef r)
    {
        if (!_map.TryGetValue(r.Id, out var sv)) { sv = new SharedVault(session, r) { Role = r.Share!.Role }; _map[r.Id] = sv; }
        var located = false;
        if (!File.Exists(r.Share!.Path) && Locate(r) is { } found) { r.Share.Path = found; located = true; } // 0.1.5.2
        var fi = new FileInfo(r.Share!.Path);
        if (!fi.Exists) { sv.Status = "missing"; InvalidateItems(); return (false, false, null); }
        if (r.Share.Hint == null && HintFor(fi.FullName) is { } hint) { r.Share.Hint = hint; located = true; }
        SharedState st;
        try
        {
            var text = File.ReadAllText(fi.FullName);
            try { st = ShareCrypto.Decode(text, Me, PinOf(r)); if (r.Share.Pending == true) { r.Share.Pending = null; r.Share.InviteId = null; located = true; } }
            // Rejoint par invitation, pas encore ajouté par le propriétaire : lecture avec la clé de l'invitation.
            catch (ShareException e) when (e.Code == "REVOKED" && r.Share.Pending == true) { st = ShareCrypto.Decode(text, Me, PinOf(r), guest: true); }
        }
        catch (ShareException e)
        {
            // Invité pas encore ajouté et clé de l'invitation périmée : on attend le propriétaire (0.1.5.2).
            sv.Status = e.Code == "REVOKED" ? (r.Share.Pending == true ? "waiting" : "revoked") : "invalid"; sv.Error = e.Code; sv.Mtime = fi.LastWriteTimeUtc; sv.Size = fi.Length;
            if (e.Code == "REVOKED") sv.State = null;
            InvalidateItems();
            return (located, false, null);
        }
        catch (Exception e) when (SaveErrors.IsFileProblem(e)) { sv.Status = "missing"; InvalidateItems(); return (false, false, null); }
        var before = sv.State?.Payload["items"]?.ToJsonString();
        if (sv.State != null)
        {
            st.Payload = ShareCrypto.Merge(st.Payload, sv.State.Payload); // conserver les modifications locales non écrites
            if (sv.State.Rev > st.Rev && sv.State.OwnerId == Me.Id) { st.Access = sv.State.Access; st.AccessSig = sv.State.AccessSig; st.Key = sv.State.Key; }
        }
        sv.State = st; sv.Role = st.Role; sv.Status = "ok"; sv.Error = null; sv.LastSync = Clock.Now(); sv.Mtime = fi.LastWriteTimeUtc; sv.Size = fi.Length;
        if (st.Role is "viewer" or "pending") sv.Dirty = false;
        var changed = before != null && before != st.Payload["items"]?.ToJsonString();
        // En attente : on garde le rôle de l'invitation dans la référence (la clé reste celle de l'invitation).
        var pinChanged = st.Role == "pending" ? false : UpdatePin(r, st, st.Role);
        InvalidateItems();
        return (pinChanged || located, changed, st.WriterId == Me.Id ? null : st.WriterName);
    }

    /* ---------- Éléments ---------- */
    public IEnumerable<VaultItem> AllItems()
    {
        List<VaultItem> snapshot;
        lock (_gate)
        {
            _itemCache ??= BuildItems();
            foreach (var it in _itemCache) it.Fav = session.Data.SharedFavs.Contains(it.Id);
            snapshot = [.. _itemCache];
        }
        foreach (var it in snapshot) yield return it;
    }

    private List<VaultItem> BuildItems()
    {
        var list = new List<VaultItem>();
        foreach (var v in _map.Values.Where(v => v.State != null && v.Status != "revoked"))
        {
            if (v.State!.Payload["items"] is not JsonArray items) continue;
            foreach (var n in items)
            {
                if (ReadItem(n, v.Ref.Id) is { } it) list.Add(it);
            }
        }
        return list;
    }

    private static VaultItem? ReadItem(JsonNode? n, string vaultId)
    {
        VaultItem? it;
        try { it = n.Deserialize<VaultItem>(Canon.Options); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NotSupportedException) { return null; }
        if (it == null || string.IsNullOrEmpty(it.Id)) return null;
        VaultSession.SanitizeItem(it);
        it.VaultId = vaultId;
        return it;
    }

    private static long Time(JsonNode? n) => n is JsonValue v ? (v.TryGetValue<long>(out var l) ? l : v.TryGetValue<double>(out var d) ? (long)d : 0) : 0;

    internal void PutItem(VaultItem item)
    {
        lock (_gate)
        {
            var sv = _map[item.VaultId];
            if (sv.State == null || sv.Role is "viewer" or "pending") throw new VaultException("READ_ONLY");
            // Retour dans un coffre partagé quitté auparavant : daté après la tombe, sinon la fusion l'efface.
            var tomb = Time(sv.State.Payload["tombs"]?[item.Id]);
            if (tomb > 0 && item.Updated <= tomb) item.Updated = tomb + 1;
            var node = JsonSerializer.SerializeToNode(item, Canon.Options)!.AsObject();
            node.Remove("fav");
            Edit(sv, st =>
            {
                var items = (JsonArray)st.Payload["items"]!;
                var idx = -1;
                for (var i = 0; i < items.Count; i++) if (items[i]!["id"]!.GetValue<string>() == item.Id) { idx = i; break; }
                if (idx >= 0) items[idx] = node; else items.Add(node);
            });
        }
    }

    internal void RemoveItem(string vaultId, string itemId, bool tombstone)
    {
        lock (_gate)
        {
            var sv = _map[vaultId];
            if (sv.State == null || sv.Role is "viewer" or "pending") throw new VaultException("READ_ONLY");
            Edit(sv, st =>
            {
                var items = (JsonArray)st.Payload["items"]!;
                var node = items.FirstOrDefault(n => n!["id"]!.GetValue<string>() == itemId);
                if (node != null) items.Remove(node);
                if (tombstone) ((JsonObject)st.Payload["tombs"]!)[itemId] = Math.Max(Clock.Now(), Time(node?["updated"]));
            });
        }
    }

    internal void SetMeta(string vaultId, string name, string color) => session.WithWriteLock(() =>
    {
        lock (_gate)
        {
            var sv = _map[vaultId];
            if (sv.State == null || sv.Role is "viewer" or "pending") throw new VaultException("READ_ONLY");
            Edit(sv, st => st.Payload["meta"] = new JsonObject { ["name"] = name, ["color"] = color, ["updated"] = Clock.Now() });
        }
        session.Save();
    });

    /* ---------- Écriture ---------- */

    /// <summary>Applique une modification et l'écrit ; si l'écriture échoue, l'état d'avant revient et l'erreur remonte.</summary>
    private void Edit(SharedVault sv, Action<SharedState> change)
    {
        var st = sv.State!;
        var before = new SharedState { VaultId = st.VaultId, Owner = st.Owner, Access = st.Access, AccessSig = st.AccessSig, Key = st.Key, Payload = (JsonObject)st.Payload.DeepClone(), Role = st.Role, WriterId = st.WriterId, WriterName = st.WriterName };
        var (role, dirty) = (sv.Role, sv.Dirty);
        try { change(st); Write(sv); }
        catch (Exception e)
        {
            SaveErrors.MarkReverted(e);
            if (sv.Status != "revoked") { sv.State = before; sv.Role = role; sv.Dirty = dirty; }
            throw;
        }
        finally { InvalidateItems(); }
    }

    private void Write(SharedVault sv)
    {
        var r = sv.Ref;
        if (sv.State == null) return;
        if (!File.Exists(r.Share!.Path))
        {
            sv.Status = "missing";
            throw new VaultWriteRefusedException("SHARED_MISSING", "Le fichier du coffre partagé est introuvable : la modification n'est pas enregistrée.");
        }
        try
        {
            var disk = ReadForWrite(r);
            if (disk.VaultId != r.Id) throw new ShareException("INVALID");
            sv.State.Payload = ShareCrypto.Merge(disk.Payload, sv.State.Payload);
            if (disk.Rev >= sv.State.Rev) { sv.State.Owner = disk.Owner; sv.State.Access = disk.Access; sv.State.AccessSig = disk.AccessSig; sv.State.Key = disk.Key; }
            sv.Role = disk.Role;
        }
        catch (ShareException e)
        {
            if (e.Code == "REVOKED") { sv.Status = "revoked"; sv.State = null; sv.Dirty = false; throw new VaultException("READ_ONLY", "Ce coffre est en lecture seule"); }
            if (e.Code != "ROLLBACK")
            {
                var bad = new FileInfo(r.Share.Path);
                sv.Status = "invalid"; sv.Error = e.Code; sv.Mtime = bad.LastWriteTimeUtc; sv.Size = bad.Length;
                throw new VaultWriteRefusedException("SHARED_INVALID", "Le fichier du coffre partagé ne peut pas être lu : asukey ne l'écrase pas.", e);
            }
        }
        if (sv.Role is "viewer" or "pending") { sv.Dirty = false; throw new VaultException("READ_ONLY", "Ce coffre est en lecture seule"); }
        VaultFile.WriteAtomic(r.Share.Path, ShareCrypto.Encode(sv.State, Me), backup: false);
        var fi = new FileInfo(r.Share.Path);
        sv.Mtime = fi.LastWriteTimeUtc; sv.Size = fi.Length; sv.Dirty = false; sv.Status = "ok"; sv.Error = null; sv.LastSync = Clock.Now();
        UpdatePin(r, sv.State, sv.Role);
        InvalidateItems();
    }

    /// <summary>Relit le fichier partagé avant de l'écrire ; un fichier en cours de synchronisation a droit à quelques essais.</summary>
    private SharedState ReadForWrite(VaultRef r)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { return ShareCrypto.Decode(File.ReadAllText(r.Share!.Path), Me, PinOf(r), guest: r.Share.Pending == true); }
            catch (ShareException e) when (attempt < 3 && e.Code == "FORMAT") { Thread.Sleep(40 * attempt); }
            catch (Exception e) when (attempt < 3 && SaveErrors.IsFileProblem(e)) { Thread.Sleep(40 * attempt); }
        }
    }

    /* ---------- Copies en conflit ---------- */
    private bool MergeConflictCopies(SharedVault sv)
    {
        var file = sv.Ref.Share!.Path;
        var dir = Path.GetDirectoryName(file)!;
        var baseName = Path.GetFileNameWithoutExtension(file);
        if (!Directory.Exists(dir) || sv.State == null) return false;
        var merged = false;
        var copies = new List<string>();
        foreach (var p in Directory.EnumerateFiles(dir, "*" + Extension))
        {
            var n = Path.GetFileName(p);
            if (n == Path.GetFileName(file) || !n.StartsWith(baseName, StringComparison.Ordinal)) continue;
            try
            {
                var text = File.ReadAllText(p);
                if (ShareCrypto.PeekHeader(text)["vaultId"]!.GetValue<string>() != sv.Ref.Id) continue;
                var other = ShareCrypto.Decode(text, Me, new ShareCrypto.Pin(sv.Ref.Share.OwnerSpub));
                sv.State.Payload = ShareCrypto.Merge(sv.State.Payload, other.Payload);
                if (sv.Role is not ("viewer" or "pending")) copies.Add(p);
                merged = true;
            }
            catch (Exception e) when (e is ShareException or IOException or UnauthorizedAccessException) { }
        }
        if (merged) InvalidateItems();
        if (copies.Count > 0)
        {
            // Les copies ne partent qu'une fois leur contenu écrit dans le fichier principal.
            try { Write(sv); }
            catch (Exception e) when (SaveErrors.IsFileProblem(e) || e is VaultException) { return merged; }
            foreach (var p in copies) VaultSession.TryDelete(p);
        }
        return merged;
    }

    /// <summary>À appeler toutes les quelques secondes : relit les fichiers modifiés par les autres membres.</summary>
    public (List<SyncChange> changes, bool any) Tick(bool force = false) => session.WithWriteLock(() => TickLocked(force));

    private (List<SyncChange> changes, bool any) TickLocked(bool force)
    {
        var changes = new List<SyncChange>(); var any = false; var pin = false;
        lock (_gate)
        {
            foreach (var sv in _map.Values.ToList())
            {
                if (!File.Exists(sv.Ref.Share!.Path) && (sv.Status != "missing" || force || Clock.Now() - sv.LastLocate > 60_000))
                {
                    // Fichier introuvable : nouvelle recherche au plus une fois par minute (0.1.5.2).
                    sv.LastLocate = Clock.Now();
                    if (Locate(sv.Ref) is { } found) { sv.Ref.Share.Path = found; pin = true; sv.Mtime = default; }
                }
                var fi = new FileInfo(sv.Ref.Share!.Path);
                if (!fi.Exists) { if (sv.Status != "missing") { sv.Status = "missing"; InvalidateItems(); any = true; } continue; }
                var recheck = sv.Status == "invalid" && Clock.Now() - sv.LastLocate > 60_000;
                if (recheck) sv.LastLocate = Clock.Now();
                if (force || recheck || (sv.Status != "ok" && sv.Status != "invalid") || fi.LastWriteTimeUtc != sv.Mtime || fi.Length != sv.Size)
                {
                    var was = sv.Status;
                    var (p, changed, writer) = LoadOne(sv.Ref);
                    pin |= p;
                    if (changed && writer != null) changes.Add(new SyncChange(sv.State?.Payload["meta"]?["name"]?.GetValue<string>() ?? sv.Ref.Name, writer));
                    if (was != sv.Status || changed || p) any = true;
                }
                if (sv.State != null && sv.Status == "ok" && MergeConflictCopies(sv)) any = true;
                if (sv.Dirty && sv.Status == "ok")
                {
                    try { Write(sv); any = true; }
                    catch (Exception e) when (SaveErrors.IsFileProblem(e) || e is VaultException) { }
                }
                if (sv.State != null && sv.Status == "ok" && sv.State.OwnerId == Me.Id)
                    foreach (var who in ProcessRequests(sv)) { changes.Add(new SyncChange(sv.Ref.Name, who, Joined: true)); any = true; pin = true; }
            }
        }
        if (pin) session.Save();
        return (changes, any);
    }

    /* ---------- Opérations de partage ---------- */
    public string MakeShared(string vaultId, string file) => session.WithWriteLock(() => MakeSharedLocked(vaultId, file));

    private string MakeSharedLocked(string vaultId, string file)
    {
        if (!session.Policy.AllowSharing) throw new VaultException("POLICY", "Le partage est désactivé par la politique de l'organisation");
        if (!file.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)) file += Extension;
        session.MergeDiskChanges();
        var v = session.Data.Vaults.FirstOrDefault(x => x.Id == vaultId && x.Share == null) ?? throw new VaultException("NOT_FOUND");
        if (File.Exists(file) || Directory.Exists(file)) throw new VaultException("EXISTS", "Un fichier porte déjà ce nom : choisis-en un autre.");
        var moving = session.Data.Items.Where(i => i.VaultId == vaultId).ToList();
        var items = new JsonArray();
        foreach (var it in moving)
        {
            var node = JsonSerializer.SerializeToNode(it, Canon.Options)!.AsObject(); node.Remove("fav");
            node["by"] = Me.Name;
            items.Add(node);
        }
        var st = ShareCrypto.NewSharedVault(Me, vaultId, new JsonObject { ["meta"] = new JsonObject { ["name"] = v.Name, ["color"] = v.Color, ["updated"] = Clock.Now() }, ["items"] = items, ["tombs"] = new JsonObject() });
        VaultFile.WriteAtomic(file, ShareCrypto.Encode(st, Me), backup: false);
        // Les pièces jointes suivent le coffre dans le dossier partagé.
        var copy = new VaultSession.AttachmentCopy();
        var favs = session.Data.SharedFavs.ToList();
        try
        {
            copy.Add(session.FilePath + ".pj", file + ".pj", moving.SelectMany(i => i.Attachments ?? []));
            session.SaveItemsOrRevert(() =>
            {
                foreach (var it in moving) if (it.Fav && !session.Data.SharedFavs.Contains(it.Id)) session.Data.SharedFavs.Add(it.Id);
                v.Share = new ShareRef { Path = Path.GetFullPath(file), OwnerId = Me.Id, OwnerSpub = Me.Spub, Rev = st.Rev, KeyId = st.KeyId, Key = Enc.B64(st.Key), Role = "owner", Hint = HintFor(file) };
                // Tombes : sans elles, une fusion sync pourrait ramener les éléments dans le coffre personnel.
                foreach (var it in moving)
                {
                    session.Data.Items.RemoveAll(i => i.Id == it.Id);
                    session.Tomb(it.Id);
                }
                session.Log("share_create", detail: v.Name);
            });
        }
        catch
        {
            v.Share = null;
            session.Data.SharedFavs = favs;
            copy.Undo();
            VaultSession.TryDelete(file);
            throw;
        }
        var fi = new FileInfo(file);
        lock (_gate) { _map[vaultId] = new SharedVault(session, v) { State = st, Role = "owner", Status = "ok", LastSync = Clock.Now(), Mtime = fi.LastWriteTimeUtc, Size = fi.Length }; InvalidateItems(); }
        copy.Commit();
        return file;
    }

    private SharedVault OwnerVault(string vaultId)
    {
        var sv = Get(vaultId);
        if (sv?.State == null) throw new VaultException("NOT_FOUND");
        if (sv.State.OwnerId != Me.Id) throw new ShareException("NOT_OWNER");
        return sv;
    }

    private void EditMembers(string vaultId, Func<List<JsonObject>, List<JsonObject>> change, string action, string? detail, bool rekey = false) => session.WithWriteLock(() =>
    {
        lock (_gate)
        {
            var sv = OwnerVault(vaultId);
            LoadOne(sv.Ref);
            if (sv.State == null) throw new VaultException("NOT_FOUND");
            Edit(sv, st => ShareCrypto.ChangeMembers(st, Me, change, rekey));
        }
        session.Log(action, detail: detail);
        session.Save();
    });

    public SharePerson Invite(string vaultId, string code, string role)
    {
        if (role is not ("editor" or "viewer")) throw new ShareException("ROLE");
        var p = ShareCrypto.ParseShareCode(code);
        if (p.Id == Me.Id) throw new ShareException("SELF");
        EditMembers(vaultId, m =>
        {
            if (m.Any(x => x["id"]!.GetValue<string>() == p.Id)) throw new ShareException("ALREADY");
            m.Add(new JsonObject { ["id"] = p.Id, ["name"] = p.Name, ["xpub"] = p.Xpub, ["spub"] = p.Spub, ["role"] = role });
            return m;
        }, "share_invite", p.Name + " (" + role + ")");
        return p;
    }

    public void SetRole(string vaultId, string memberId, string role)
    {
        if (role is not ("editor" or "viewer")) throw new ShareException("ROLE");
        EditMembers(vaultId, m => { foreach (var x in m) if (x["id"]!.GetValue<string>() == memberId && x["role"]!.GetValue<string>() != "owner") x["role"] = role; return m; }, "share_role", memberId + " → " + role);
    }

    public void RemoveMember(string vaultId, string memberId)
        => EditMembers(vaultId, m => m.Where(x => x["id"]!.GetValue<string>() != memberId || x["role"]!.GetValue<string>() == "owner").ToList(), "share_remove", memberId);

    public JoinPreview PreviewJoin(string file)
    {
        var text = File.ReadAllText(file);
        var vid = ShareCrypto.PeekHeader(text)["vaultId"]!.GetValue<string>();
        if (session.Data.Vaults.Any(v => v.Id == vid)) throw new ShareException("ALREADY");
        SharedState st;
        try { st = ShareCrypto.Decode(text, Me); }
        catch (ShareException e) when (e.Code == "REVOKED") { throw new ShareException("NOT_MEMBER"); }
        var token = Enc.Hex(Enc.Random(12));
        lock (_gate) _pending[token] = (st, Path.GetFullPath(file));
        var meta = st.Payload["meta"]!;
        return new JoinPreview(token, vid, meta["name"]!.GetValue<string>(), meta["color"]!.GetValue<string>(), st.Owner["name"]!.GetValue<string>(),
            ShareCrypto.FingerprintDisplay(st.Owner["spub"]!.GetValue<string>(), st.Owner["xpub"]!.GetValue<string>()), st.Role,
            ((JsonArray)st.Payload["items"]!).Count, st.Members.Count, Path.GetFullPath(file));
    }

    public void Join(string token) => session.WithWriteLock(() =>
    {
        (SharedState st, string path) p;
        lock (_gate) { if (!_pending.Remove(token, out p)) throw new ShareException("EXPIRED"); }
        var meta = p.st.Payload["meta"]!;
        var r = new VaultRef
        {
            Id = p.st.VaultId, Name = meta["name"]!.GetValue<string>(), Color = VaultSession.ValidColor(meta["color"]?.GetValue<string>()),
            Share = new ShareRef { Path = p.path, OwnerId = p.st.OwnerId, OwnerSpub = p.st.Owner["spub"]!.GetValue<string>(), Rev = p.st.Rev, KeyId = p.st.KeyId, Key = Enc.B64(p.st.Key), Role = p.st.Role, Hint = HintFor(p.path) },
        };
        session.Data.Vaults.Add(r);
        lock (_gate) LoadOne(r);
        session.Log("share_join", detail: r.Name);
        session.Save();
    });

    public void Leave(string vaultId) => session.WithWriteLock(() =>
    {
        var v = session.Data.Vaults.FirstOrDefault(x => x.Id == vaultId && x.Share != null) ?? throw new VaultException("NOT_FOUND");
        if (v.Share!.OwnerId == Me.Id) throw new ShareException("OWNER");
        session.Data.Vaults.Remove(v);
        lock (_gate) { _map.Remove(vaultId); InvalidateItems(); }
        session.Log("share_leave", detail: v.Name);
        session.Save();
    });

    public void StopSharing(string vaultId) => session.WithWriteLock(() =>
    {
        OwnerVault(vaultId);
        session.MergeDiskChanges();
        SharedVault sv;
        lock (_gate) { sv = OwnerVault(vaultId); LoadOne(sv.Ref); }
        if (sv.State == null) throw new VaultException("NOT_FOUND");
        var file = sv.Ref.Share!.Path;
        // Fichier présent mais illisible : s'arrêter avec l'état en mémoire perdrait les changements des autres membres.
        if (sv.Status != "ok" && File.Exists(file))
            throw new VaultWriteRefusedException("SHARED_INVALID", "Le fichier du coffre partagé ne peut pas être lu : asukey ne l'écrase pas.");
        var now = Clock.Now();
        var back = new List<VaultItem>();
        foreach (var n in (JsonArray)sv.State.Payload["items"]!)
        {
            if (ReadItem(n, vaultId) is not { } it) continue;
            it.Fav = session.Data.SharedFavs.Contains(it.Id); it.By = null;
            // Daté après la tombe laissée au début du partage : sinon la fusion suivante efface l'élément.
            var tomb = session.Data.Tombs?.GetValueOrDefault(it.Id) ?? 0;
            it.Updated = Math.Max(now, Math.Max(tomb, it.Updated) + 1);
            back.Add(it);
        }
        var r = sv.Ref;
        var (share, name) = (r.Share, r.Name);
        var copy = new VaultSession.AttachmentCopy();
        try
        {
            copy.Add(file + ".pj", session.FilePath + ".pj", back.SelectMany(i => i.Attachments ?? []));
            session.SaveItemsOrRevert(() =>
            {
                session.Data.Items.AddRange(back);
                r.Name = sv.State.Payload["meta"]?["name"]?.GetValue<string>() ?? r.Name;
                r.Share = null;
                session.Log("share_stop", detail: r.Name);
            });
        }
        catch
        {
            r.Share = share; r.Name = name;
            copy.Undo();
            throw;
        }
        lock (_gate) { _map.Remove(vaultId); InvalidateItems(); }
        VaultSession.TryDelete(file);
        copy.Commit();
    });

    public void Relocate(string vaultId, string file) => session.WithWriteLock(() =>
    {
        var v = session.Data.Vaults.FirstOrDefault(x => x.Id == vaultId && x.Share != null) ?? throw new VaultException("NOT_FOUND");
        if (ShareCrypto.PeekHeader(File.ReadAllText(file))["vaultId"]!.GetValue<string>() != vaultId) throw new ShareException("OTHER_VAULT");
        v.Share!.Path = Path.GetFullPath(file);
        v.Share.Hint = HintFor(file) ?? v.Share.Hint;
        lock (_gate) { if (_map.TryGetValue(vaultId, out var sv)) { sv.Mtime = default; sv.Size = -1; } LoadOne(v); }
        session.Save();
    });

    public IReadOnlyList<(string Id, string Name, string Role, string Fingerprint, bool IsMe)> Members(string vaultId)
    {
        var sv = Get(vaultId);
        if (sv?.State == null) return [];
        return sv.State.Members.Select(m => (m!["id"]!.GetValue<string>(), m["name"]!.GetValue<string>(), m["role"]!.GetValue<string>(),
            ShareCrypto.FingerprintDisplay(m["spub"]!.GetValue<string>(), m["xpub"]!.GetValue<string>()), m["id"]!.GetValue<string>() == Me.Id)).ToList();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var sv in _map.Values) if (sv.State != null) System.Security.Cryptography.CryptographicOperations.ZeroMemory(sv.State.Key);
            _map.Clear(); _pending.Clear(); _itemCache = null;
        }
    }
}
