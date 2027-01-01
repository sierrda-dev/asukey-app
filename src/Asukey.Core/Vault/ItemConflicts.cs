using System.Text.Json;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Json;
using Asukey.Core.Model;

namespace Asukey.Core.Vault;

/// <summary>
/// Conflits de synchronisation (1.0.2) : deux appareils ont modifié la même fiche sans se voir. La plus récente reste la
/// fiche, l'autre est gardée dans « conflicts » jusqu'au choix de l'utilisateur. Travaille sur le JSON, pour suivre les
/// mêmes règles dans le coffre personnel, les coffres partagés et les apps Apple (ItemConflicts.swift) : tous les appareils
/// doivent arriver au même résultat.
///
/// Une version est « connue » de la fiche, donc sans conflit, si la fiche en descend : sa date est dans « versions » ou
/// « conflicts », ou son contenu est celui de la fiche ou d'une de ses versions (archiver ou ignorer une alerte change la
/// date sans créer de version).
/// </summary>
internal static class ItemConflicts
{
    public const int MaxVersions = 20, MaxConflicts = 10;

    /// <summary>Ce qui n'est pas du contenu saisi : dates, état de rangement, historiques.</summary>
    private static readonly HashSet<string> NotContent =
        ["id", "vaultId", "created", "updated", "by", "versions", "conflicts", "history", "pwChanged", "fav", "archived", "deletedAt", "ignore", "pending"];

    public static long Time(JsonNode? n) => n is JsonValue v ? (v.TryGetValue<long>(out var l) ? l : v.TryGetValue<double>(out var d) ? (long)d : 0) : 0;

    private static IEnumerable<JsonObject> List(JsonObject item, string key) =>
        (item[key] as JsonArray)?.OfType<JsonObject>().Where(e => e["item"] is JsonObject) ?? [];

    /// <summary>Contenu comparable : valeurs vides retirées (une app écrit « notes: "" », une autre rien).</summary>
    public static string Content(JsonObject item)
    {
        var o = new JsonObject();
        foreach (var (k, v) in item) if (!NotContent.Contains(k) && Prune(v) is { } p) o[k] = p;
        return Canon.Of(o);
    }

    private static JsonNode? Prune(JsonNode? n)
    {
        switch (n)
        {
            case JsonObject o:
                var r = new JsonObject();
                foreach (var (k, v) in o) if (Prune(v) is { } p) r[k] = p;
                return r.Count > 0 ? r : null;
            case JsonArray a:
                var l = new JsonArray();
                foreach (var v in a) if (Prune(v) is { } p) l.Add(p);
                return l.Count > 0 ? l : null;
            case JsonValue v when v.TryGetValue<string>(out var s): return s.Length > 0 ? n.DeepClone() : null;
            case JsonValue v when v.TryGetValue<bool>(out var b): return b ? n.DeepClone() : null;
            default: return n?.DeepClone();
        }
    }

    private static string? PendingValue(JsonObject item) => (item["pending"] as JsonObject)?["v"] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    private static bool HasPassword(JsonObject item, string password)
    {
        static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        return PendingValue(item) == password || Str((item["fields"] as JsonObject)?["password"]) == password
            || ((item["history"] as JsonArray)?.OfType<JsonObject>().Any(h => Str(h["v"]) == password) ?? false);
    }

    private static bool Known(JsonObject winner, long t, JsonObject item)
    {
        var versions = List(winner, "versions").ToList();
        if (versions.Concat(List(winner, "conflicts")).Any(e => Time(e["t"]) == t)) return true;
        // Historique plein : une version plus ancienne que tout ce qu'il contient en est sortie.
        if (versions.Count >= MaxVersions && versions.Min(e => Time(e["t"])) > t) return true;
        var content = Content(item);
        if (Content(winner) == content) return true;
        // Nouveau mot de passe choisi ici, peut-être déjà posé sur le site : l'autre appareil ne l'a pas.
        if (PendingValue(item) is { } next && !HasPassword(winner, next)) return false;
        return versions.Any(e => Content((JsonObject)e["item"]!) == content);
    }

    public static JsonObject Entry(JsonObject item)
    {
        var snap = (JsonObject)item.DeepClone();
        snap.Remove("versions"); snap.Remove("conflicts");
        var e = new JsonObject { ["t"] = Time(item["updated"]), ["item"] = snap };
        if (item["by"] is { } by) e["by"] = by.DeepClone();
        return e;
    }

    private static JsonArray Join(JsonObject a, JsonObject b, string key, int max, Func<long, bool>? skip = null) =>
        new([.. List(a, key).Concat(List(b, key)).Where(e => skip?.Invoke(Time(e["t"])) != true)
            .DistinctBy(e => Time(e["t"])).OrderBy(e => Time(e["t"])).TakeLast(max).Select(e => (JsonNode)e.DeepClone())]);

    /// <summary>
    /// Fusionne deux états du même élément. Renvoie l'un des deux s'il suffit, sinon une copie du plus récent qui garde
    /// l'autre version dans « conflicts ».
    /// </summary>
    public static JsonObject Merge(JsonObject a, JsonObject b)
    {
        var (ta, tb) = (Time(a["updated"]), Time(b["updated"]));
        var (winner, loser) = tb > ta ? (b, a) : (a, b);
        var missing = List(loser, "conflicts").Where(e => !Known(winner, Time(e["t"]), (JsonObject)e["item"]!)).ToList();
        if (ta != tb && !Known(winner, Time(loser["updated"]), loser)) missing.Add(Entry(loser));
        return missing.Count == 0 ? winner : Keep(winner, loser, missing);
    }

    private static JsonObject Keep(JsonObject winner, JsonObject loser, List<JsonObject> missing)
    {
        var result = (JsonObject)winner.DeepClone();
        var extra = new JsonObject { ["conflicts"] = new JsonArray([.. missing.Select(e => (JsonNode)e.DeepClone())]) };
        result["conflicts"] = Join(result, extra, "conflicts", MaxConflicts);
        // Les versions de l'autre branche suivent : un troisième appareil resté sur l'une d'elles n'est pas un conflit de plus.
        var kept = List(result, "conflicts").Select(e => Time(e["t"])).Append(Time(winner["updated"])).ToHashSet();
        result["versions"] = Join(result, loser, "versions", MaxVersions, kept.Contains);
        return result;
    }

    /// <summary>
    /// Fiche ouverte dans l'éditeur pendant qu'un autre appareil la modifiait : <paramref name="current"/> n'a pas été vue
    /// par l'utilisateur, il ne faut pas la ranger en silence dans l'historique.
    /// </summary>
    public static bool EditedMeanwhile(VaultItem current, VaultItem edited)
    {
        if (current.Updated <= edited.Updated || current.Versions == null) return false;
        var seen = current.Versions.Where(v => v.T >= edited.Updated).MinBy(v => v.T);
        if (seen == null) return false;
        var now = Content(Node(current));
        return now != Content(Node(edited)) && now != Content(seen.Item);
    }

    public static JsonObject Node(VaultItem it) => JsonSerializer.SerializeToNode(it, Canon.Options)!.AsObject();

    public static List<ItemVersion> Union(IEnumerable<ItemVersion>? a, IEnumerable<ItemVersion>? b, int max) =>
        [.. (a ?? []).Concat(b ?? []).DistinctBy(v => v.T).OrderBy(v => v.T).TakeLast(max)];

    /// <summary>Fusion pour le coffre personnel : ne passe par le JSON que si les deux états diffèrent.</summary>
    public static VaultItem Merge(VaultItem local, VaultItem remote)
    {
        if (local.Updated == remote.Updated && local.Conflicts == null && remote.Conflicts == null) return local;
        JsonObject l = Node(local), r = Node(remote);
        var m = Merge(l, r);
        return ReferenceEquals(m, l) ? local : ReferenceEquals(m, r) ? remote
            : VaultSession.SanitizeItem(m.Deserialize<VaultItem>(Canon.Options)!);
    }
}

public sealed partial class VaultSession
{
    private static ItemVersion Snapshot(VaultItem it)
    {
        var e = ItemConflicts.Entry(ItemConflicts.Node(it));
        return new ItemVersion { T = it.Updated, By = it.By, Item = e["item"]!.DeepClone().AsObject() };
    }

    private (VaultItem Item, ItemVersion Other) Conflict(string itemId, long t)
    {
        var it = Get(itemId) ?? throw new VaultException("NOT_FOUND");
        if (!CanEdit(it.VaultId)) throw new VaultException("READ_ONLY", "Ce coffre est en lecture seule");
        return (it, it.Conflicts?.FirstOrDefault(c => c.T == t) ?? throw new VaultException("NOT_FOUND"));
    }

    /// <summary>L'autre version telle qu'elle était, pour l'afficher.</summary>
    public static VaultItem ConflictItem(ItemVersion v)
    {
        try { return SanitizeItem(v.Item.Deserialize<VaultItem>(Canon.Options) ?? throw new VaultException("INVALID")); }
        catch (JsonException) { throw new VaultException("INVALID"); }
    }

    /// <summary>L'autre version quitte les conflits pour l'historique : rien n'est effacé.</summary>
    private static void Settle(VaultItem it, ItemVersion other)
    {
        it.Conflicts!.RemoveAll(c => c.T == other.T);
        if (it.Conflicts.Count == 0) it.Conflicts = null;
        var snap = other.Item.DeepClone().AsObject(); snap.Remove("pending");
        it.Versions = ItemConflicts.Union(it.Versions, [new ItemVersion { T = other.T, By = other.By, Item = snap }], ItemConflicts.MaxVersions);
    }

    /// <summary>Conflit réglé : la fiche reste telle qu'elle est.</summary>
    public void KeepCurrentVersion(string itemId, long t) => WithWriteLock(() =>
    {
        var (_, other) = Conflict(itemId, t);
        Mutate(itemId, x => { Settle(x, other); x.Updated++; }, "conflict_resolve");
    });

    /// <summary>Conflit réglé : l'autre version devient la fiche ; celle d'avant rejoint l'historique.</summary>
    public void UseOtherVersion(string itemId, long t) => WithWriteLock(() =>
    {
        var (it, other) = Conflict(itemId, t);
        var back = ConflictItem(other);
        var settled = it.Clone();
        Settle(settled, other);
        back.Id = it.Id; back.VaultId = it.VaultId; back.Created = it.Created; back.Updated = it.Updated;
        back.Versions = settled.Versions; back.Conflicts = settled.Conflicts;
        back.Fav = it.Fav; back.Archived = it.Archived; back.DeletedAt = it.DeletedAt; back.Ignore = it.Ignore;
        UpsertLocked(back, settling: true);
    });

    /// <summary>
    /// Conflit réglé : l'autre version devient une deuxième fiche nommée <paramref name="title"/>. Les pièces jointes restent
    /// à la première, et une clé d'accès n'est pas copiée si elle y est déjà. Renvoie l'identifiant de la nouvelle fiche.
    /// </summary>
    public string KeepBothVersions(string itemId, long t, string title) => WithWriteLock(() =>
    {
        var (it, other) = Conflict(itemId, t);
        var copy = ConflictItem(other);
        copy.Id = Enc.Id(); copy.VaultId = it.VaultId; copy.Title = title; copy.Created = 0;
        copy.Versions = null; copy.Conflicts = null; copy.Attachments = null; copy.DeletedAt = null; copy.Archived = null; copy.Fav = false;
        var mine = (it.Passkeys ?? []).Select(p => p.Id).ToHashSet();
        copy.Passkeys?.RemoveAll(p => mine.Contains(p.Id));
        if (copy.Passkeys?.Count == 0) copy.Passkeys = null;
        Batch(() => { UpsertLocked(copy); KeepCurrentVersion(itemId, t); });
        return copy.Id;
    });
}
