using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Vault;

namespace Asukey.Core.Passkeys;

/// <summary>
/// Passkeys du coffre (0.1.8) : recherche et enregistrement communs à l'extension de navigateur et au gestionnaire de
/// passkeys de Windows. Une passkey est rangée dans l'identifiant du même site et du même compte s'il existe, sinon
/// dans un nouvel identifiant. Les éléments supprimés ou archivés sont ignorés (les coffres masqués par le mode voyage
/// ne sont pas dans la session).
/// </summary>
public static class PasskeyStore
{
    public sealed record Match(VaultItem Item, PasskeyRecord Passkey);

    public static bool Usable(VaultSession s, VaultItem it) => it.Category == Categories.Login && it.IsActive;

    /// <summary>Passkeys d'un site ; avec une liste d'autorisation non vide, seulement celles qui y figurent.</summary>
    public static List<Match> Find(VaultSession s, string rpId, IEnumerable<string>? allowIds = null)
    {
        var allow = allowIds?.ToHashSet(StringComparer.Ordinal) ?? [];
        var r = new List<Match>();
        foreach (var it in s.Items.Where(i => Usable(s, i)))
            foreach (var p in it.Passkeys ?? [])
                if (p.RpId == rpId && (allow.Count == 0 || allow.Contains(p.Id))) r.Add(new Match(it, p));
        return r;
    }

    /// <summary>Retrouve une passkey par son identifiant (base64url).</summary>
    public static Match? ById(VaultSession s, string id)
    {
        foreach (var it in s.Items.Where(i => Usable(s, i)))
            foreach (var p in it.Passkeys ?? [])
                if (p.Id == id) return new Match(it, p);
        return null;
    }

    /// <summary>Vrai si l'une de ces passkeys (liste d'exclusion du site) est déjà dans le coffre.</summary>
    public static bool AnyExists(VaultSession s, IEnumerable<string> ids)
    {
        var set = ids.ToHashSet(StringComparer.Ordinal);
        return set.Count > 0 && s.Items.Where(i => Usable(s, i)).Any(it => (it.Passkeys ?? []).Any(p => set.Contains(p.Id)));
    }

    /// <summary>Enregistre la passkey (dans <paramref name="vaultId"/> s'il est donné) et renvoie l'élément qui la contient.</summary>
    public static VaultItem Save(VaultSession s, PasskeyRecord rec, string? vaultId = null)
    {
        var existing = s.Items.Where(i => Usable(s, i)).FirstOrDefault(it => s.CanEdit(it.VaultId)
            && (vaultId == null || it.VaultId == vaultId)
            && Watchtower.HostOf(it.Field("url")) is { Length: > 0 } h && (h == rec.RpId || h.EndsWith("." + rec.RpId, StringComparison.Ordinal) || rec.RpId.EndsWith("." + h, StringComparison.Ordinal))
            && (rec.UserName.Length == 0 || it.Field("username") == rec.UserName || it.Field("email") == rec.UserName));
        VaultItem item;
        if (existing != null) { item = existing.Clone(); item.Passkeys = [.. item.Passkeys ?? [], rec]; }
        else
        {
            item = vaultId != null ? s.NewItem(Categories.Login, vaultId) : s.NewItem(Categories.Login);
            item.Title = rec.RpName.Length > 0 ? rec.RpName : rec.RpId;
            if (rec.UserName.Length > 0) item.Fields["username"] = rec.UserName;
            item.Fields["url"] = "https://" + rec.RpId; item.Passkeys = [rec];
        }
        s.Upsert(item);
        return item;
    }

    /// <summary>Toutes les passkeys utilisables, pour le cache de remplissage de Windows.</summary>
    public static List<Match> All(VaultSession s)
        => [.. s.Items.Where(i => Usable(s, i)).SelectMany(it => (it.Passkeys ?? []).Select(p => new Match(it, p)))];
}
