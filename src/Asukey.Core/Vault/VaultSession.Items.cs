using System.Text.Json;
using Asukey.Core.Crypto;
using Asukey.Core.Json;
using Asukey.Core.Model;
using Asukey.Core.Security;

namespace Asukey.Core.Vault;

/// <summary>Coffre ouvert : éléments, brouillons, versions, corbeille (découpé de VaultSession.cs en 0.1.8).</summary>
public sealed partial class VaultSession
{
    /* ================= Éléments ================= */
    /// <summary>Tous les éléments (personnels et partagés). Les éléments partagés sont des copies.</summary>
    public IEnumerable<VaultItem> Items
    {
        get
        {
            foreach (var it in Data.Items) yield return it;
            foreach (var it in Shared.AllItems()) yield return it;
        }
    }

    public VaultItem? Get(string id) => Items.FirstOrDefault(i => i.Id == id);

    public VaultItem NewItem(string category, string? vaultId = null)
    {
        var vid = vaultId ?? Data.Vaults.First(v => v.Share == null).Id;
        var now = Clock.Now();
        return new VaultItem { Id = Enc.Id(), VaultId = vid, Category = category, Created = now, Updated = now };
    }

    /// <summary>Crée ou met à jour un élément : historique des mots de passe, versions précédentes, journal.</summary>
    public void Upsert(VaultItem item) => WithWriteLock(() => UpsertLocked(item));

    /// <param name="settling">Règlement d'un conflit : la fiche dit elle-même quels conflits restent.</param>
    private void UpsertLocked(VaultItem item, bool settling = false)
    {
        if (!CanEdit(item.VaultId)) throw new VaultException("READ_ONLY", "Ce coffre est en lecture seule");
        var old = Get(item.Id);
        // Toujours après la version remplacée, même si l'horloge d'un autre appareil avance (sinon la fusion la ferait revenir).
        var now = Math.Max(Clock.Now(), (old?.Updated ?? 0) + 1);
        item.Title = string.IsNullOrWhiteSpace(item.Title) ? (Watchtower.HostOf(item.Field("url")) is { Length: > 0 } h ? h : "Sans titre") : Trim(item.Title, 300);
        foreach (var k in item.Fields.Where(kv => string.IsNullOrEmpty(kv.Value)).Select(kv => kv.Key).ToList()) item.Fields.Remove(k);
        item.Custom.RemoveAll(c => string.IsNullOrEmpty(c.Value) && string.IsNullOrEmpty(c.Label));
        if (old != null && !CanEdit(old.VaultId)) throw new VaultException("READ_ONLY");
        if (old == null)
        {
            item.Created = item.Created == 0 ? now : item.Created;
            if (item.Fields.ContainsKey("password")) item.PwChanged = now;
        }
        else
        {
            var oldPw = old.Field("password");
            if (oldPw.Length > 0 && oldPw != item.Field("password"))
            {
                item.History.Add(new HistoryEntry { V = oldPw, T = now });
                if (item.History.Count > 20) item.History.RemoveRange(0, item.History.Count - 20);
                item.PwChanged = now;
                item.Pending = null; // mot de passe changé, par le parcours ou autrement : plus rien en attente
            }
            var previous = Snapshot(old);
            var meanwhile = !settling && ItemConflicts.EditedMeanwhile(old, item);
            if (meanwhile) item.Versions = ItemConflicts.Union(item.Versions, old.Versions, ItemConflicts.MaxVersions);
            if (!settling && (meanwhile || old.Conflicts != null))
            {
                // Conflits arrivés pendant la saisie : l'éditeur ne les connaît pas, ils restent à régler.
                item.Conflicts = ItemConflicts.Union(item.Conflicts, old.Conflicts, ItemConflicts.MaxConflicts);
                if (meanwhile) item.Conflicts = ItemConflicts.Union(item.Conflicts, [previous], ItemConflicts.MaxConflicts);
            }
            if (!meanwhile)
            {
                previous.Item.Remove("pending"); // revenir à une version ne ressuscite pas un changement en cours
                item.Versions ??= [];
                item.Versions.Add(previous);
                if (item.Versions.Count > ItemConflicts.MaxVersions) item.Versions.RemoveRange(0, item.Versions.Count - ItemConflicts.MaxVersions);
            }
        }
        item.Updated = now;
        item.By = Data.Identity?.Name;
        // Déplacement entre coffres : la destination est écrite avant que la source soit retirée.
        if (old != null && old.VaultId != item.VaultId && (IsShared(old.VaultId) || IsShared(item.VaultId)))
        {
            MoveBetweenStores(old, item);
            return;
        }
        PutInStore(item);
        Data.Drafts?.RemoveAll(d => d.Id == item.Id);
        if (Data.Drafts?.Count == 0) Data.Drafts = null;
        Log(old == null ? "create" : "update", item);
        SaveCore();
    }

    private void MoveBetweenStores(VaultItem old, VaultItem item)
    {
        var copy = new AttachmentCopy();
        void DropDraft()
        {
            Data.Drafts?.RemoveAll(d => d.Id == item.Id);
            if (Data.Drafts?.Count == 0) Data.Drafts = null;
            Log("update", item);
        }
        try
        {
            copy.Add(AttachmentDir(old.VaultId), AttachmentDir(item.VaultId), item.Attachments);
            if (IsShared(item.VaultId)) Shared.PutItem(item);
            else SaveItemsOrRevert(() => { PutInStore(item); DropDraft(); });
        }
        catch { copy.Undo(); throw; }

        if (IsShared(old.VaultId))
        {
            try { Shared.RemoveItem(old.VaultId, old.Id, tombstone: true); }
            catch
            {
                // La source reste : on retire la copie de destination pour ne pas laisser deux éléments.
                try
                {
                    if (IsShared(item.VaultId)) Shared.RemoveItem(item.VaultId, item.Id, tombstone: true);
                    else SaveItemsOrRevert(() => RemoveFromStore(item, tombstone: true));
                    copy.Undo();
                }
                catch (Exception e) when (SaveErrors.IsFileProblem(e) || e is VaultException or Sharing.ShareException) { }
                throw;
            }
            if (IsShared(item.VaultId)) { DropDraft(); SaveCore(); }
        }
        else
        {
            RemoveFromStore(old, tombstone: true);
            Data.Tombs![old.Id] = Math.Max(Data.Tombs[old.Id], old.Updated);
            DropDraft();
            // Destination déjà écrite : si le coffre principal ne l'est pas, la copie reste en attente et l'origine est gardée.
            WriteNow();
            Changed?.Invoke();
        }
        copy.Commit();
    }

    /// <summary><see cref="SaveOrRevert"/> qui remet les éléments, les coffres, les tombes et les brouillons en cas d'échec.</summary>
    internal void SaveItemsOrRevert(Action change)
    {
        Action undo = () => { };
        SaveOrRevert(() =>
        {
            var (items, vaults, tombs, drafts, travel) = (Data.Items.ToList(), Data.Vaults.ToList(), Data.Tombs?.ToDictionary(), Data.Drafts?.ToList(), Data.Travel);
            undo = () => { Data.Items = items; Data.Vaults = vaults; Data.Tombs = tombs; Data.Drafts = drafts; Data.Travel = travel; };
            change();
        }, () => undo());
    }

    /* ---------- Brouillons (0.0.7) ---------- */
    public IReadOnlyList<VaultItem> Drafts => Data.Drafts ?? [];

    /// <summary>Conserve une saisie interrompue (verrouillage, fermeture) pour la reprendre plus tard.</summary>
    public void SaveDraft(VaultItem draft) => WithWriteLock(() =>
    {
        KeepDraftLocked(draft);
        SaveCore();
    });

    /// <summary>Garde le brouillon en mémoire ; l'enregistrement du verrouillage l'écrit ensuite.</summary>
    public void KeepDraft(VaultItem draft) => WithWriteLock(() => KeepDraftLocked(draft));

    private void KeepDraftLocked(VaultItem draft)
    {
        Data.Drafts ??= [];
        Data.Drafts.RemoveAll(d => d.Id == draft.Id);
        draft.Updated = Clock.Now();
        Data.Drafts.Add(draft);
        if (Data.Drafts.Count > 20) Data.Drafts.RemoveAt(0);
    }

    public void DiscardDraft(string id) => WithWriteLock(() =>
    {
        if (Data.Drafts == null || Data.Drafts.RemoveAll(d => d.Id == id) == 0) return;
        if (Data.Drafts.Count == 0) Data.Drafts = null;
        SaveCore();
    });

    public void RestoreVersion(string itemId, int index) => WithWriteLock(() =>
    {
        var it = Get(itemId) ?? throw new VaultException("NOT_FOUND");
        var v = it.Versions?[index] ?? throw new VaultException("NOT_FOUND");
        VaultItem restored;
        try { restored = SanitizeItem(v.Item.Deserialize<VaultItem>(Canon.Options) ?? throw new VaultException("NOT_FOUND")); }
        catch (JsonException) { throw new VaultException("INVALID"); }
        restored.Id = it.Id;
        restored.Versions = it.Versions;
        restored.Conflicts = it.Conflicts;
        restored.Updated = it.Updated;
        restored.VaultId = it.VaultId;
        UpsertLocked(restored);
    });

    public void SetFavorite(string id, bool fav) => WithWriteLock(() =>
    {
        var it = Get(id) ?? throw new VaultException("NOT_FOUND");
        if (IsShared(it.VaultId))
        {
            Data.SharedFavs.Remove(id);
            if (fav) Data.SharedFavs.Add(id);
            SaveCore(); return;
        }
        it.Fav = fav; SaveCore();
    });

    public void Trash(string id) => Mutate(id, it => it.DeletedAt = Clock.Now(), "delete");
    public void Restore(string id) => Mutate(id, it => { it.DeletedAt = null; it.Archived = null; }, "restore");
    public void Archive(string id, bool archived) => Mutate(id, it => it.Archived = archived ? true : null, archived ? "archive" : "unarchive");

    public void Purge(string id) => WithWriteLock(() =>
    {
        var it = Get(id) ?? throw new VaultException("NOT_FOUND");
        if (!CanEdit(it.VaultId)) throw new VaultException("READ_ONLY");
        foreach (var a in it.Attachments ?? []) DeleteAttachmentFile(it.VaultId, a.Id);
        RemoveFromStore(it, tombstone: true);
        Log("purge", it);
        SaveCore();
    });

    private void Mutate(string id, Action<VaultItem> change, string action, bool touch = true) => WithWriteLock(() =>
    {
        var it = Get(id) ?? throw new VaultException("NOT_FOUND");
        if (!CanEdit(it.VaultId)) throw new VaultException("READ_ONLY");
        change(it);
        if (touch) it.Updated = Math.Max(Clock.Now(), it.Updated);
        PutInStore(it);
        Log(action, it);
        SaveCore();
    });

    internal bool IsShared(string vaultId) => Data.Vaults.Any(v => v.Id == vaultId && v.Share != null);

    private void PutInStore(VaultItem item)
    {
        if (IsShared(item.VaultId)) { Shared.PutItem(item); if (Data.Items.RemoveAll(x => x.Id == item.Id) > 0) Tomb(item.Id); return; }
        // Élément vivant dans un coffre personnel : daté après la tombe laissée par un déplacement, puis la tombe part (sinon Merge l'efface).
        if (Data.Tombs?.TryGetValue(item.Id, out var tomb) == true && item.Updated <= tomb) item.Updated = tomb + 1;
        var i = Data.Items.FindIndex(x => x.Id == item.Id);
        if (i >= 0) Data.Items[i] = item; else Data.Items.Add(item);
        Data.Tombs?.Remove(item.Id);
        if (Data.Tombs?.Count == 0) Data.Tombs = null;
    }

    private void RemoveFromStore(VaultItem item, bool tombstone)
    {
        if (IsShared(item.VaultId)) Shared.RemoveItem(item.VaultId, item.Id, tombstone);
        else { Data.Items.RemoveAll(x => x.Id == item.Id); if (tombstone) Tomb(item.Id); }
    }

    /// <summary>Clé des données, pour les archives du Mode voyage (interne au cœur).</summary>
    internal byte[] DataKey => _dek;
}
