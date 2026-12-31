using Asukey.Core.Model;

namespace Asukey.Core.Settings;

/// <summary>
/// Page d'accueil (1.0.1, comme sur iPhone et iPad) : l'ordre des rubriques, celles qui sont masquées ou repliées, les champs
/// épinglés, et les éléments ouverts sur cet ordinateur. Rien que des identifiants tirés au hasard : ni titre, ni valeur.
/// </summary>
public sealed class HomeLayout
{
    public const string Pinned = "pinned", Favorites = "favorites", Recent = "recent", Frequent = "frequent", Created = "created";
    public static readonly IReadOnlyList<string> All = [Pinned, Favorites, Recent, Frequent, Created];

    private const int MaxRecent = 200, MaxUsage = 300, KeptUsage = 200;

    public List<string> Order { get; set; } = [.. All];
    public List<string> Hidden { get; set; } = [Created];
    public List<string> Folded { get; set; } = [];
    /// <summary>Champs épinglés, « élément|champ », dans l'ordre choisi.</summary>
    public List<string> Pins { get; set; } = [];
    /// <summary>Favoris rangés à la main sur l'accueil ; les autres suivent, par ordre alphabétique.</summary>
    public List<string> FavoriteOrder { get; set; } = [];
    public List<string> RecentItems { get; set; } = [];
    public Dictionary<string, int> Usage { get; set; } = [];
    /// <summary>« Connecte ton navigateur » : fermé une première fois. Il peut revenir une fois si aucun remplissage n'a eu lieu.</summary>
    public bool TipClosed { get; set; }
    /// <summary>Le conseil fermé est déjà revenu une fois : le refermer le laisse de côté.</summary>
    public bool TipReturned { get; set; }
    /// <summary>Le conseil revenu est encore à l'écran : un nouvel affichage de l'accueil le laisse visible.</summary>
    public bool TipReturnOpen { get; set; }
    private bool _tipHushed; // fermé depuis le démarrage : pas enregistré, pour qu'il puisse revenir la fois suivante

    /// <summary>
    /// Conseil d'accueil tant qu'aucun navigateur n'est associé. Fermé, il disparaît tout de suite ; il revient une seule fois,
    /// à un prochain démarrage d'asukey, si le premier remplissage n'a jamais eu lieu, et reste jusqu'à sa fermeture.
    /// </summary>
    public bool ShowBrowserTip(bool unpaired, bool firstFill) =>
        unpaired && !_tipHushed && (!TipClosed || TipReturnOpen || (!firstFill && !TipReturned));

    /// <summary>Ferme le conseil. S'il était déjà revenu, il ne reparaît plus.</summary>
    public void CloseBrowserTip()
    {
        _tipHushed = true;
        TipReturnOpen = false;
        if (TipClosed) TipReturned = true;
        TipClosed = true;
    }

    /// <summary>Le conseil fermé vient d'être réaffiché : la prochaine fermeture est définitive.</summary>
    public void NoteBrowserTipShown()
    {
        if (!TipClosed) return;
        TipReturned = true;
        TipReturnOpen = true;
    }

    /// <summary>Fichier modifié à la main ou version future : seules les rubriques connues restent, une rubrique ajoutée plus tard va à la fin.</summary>
    public HomeLayout Clean()
    {
        List<string> Known(List<string>? list) => (list ?? []).Where(All.Contains).Distinct().ToList();
        Order = Known(Order); Order.AddRange(All.Except(Order).ToList());
        Hidden = Known(Hidden); Folded = Known(Folded);
        Pins = (Pins ?? []).Where(p => p?.Contains('|') == true).Distinct().ToList();
        FavoriteOrder = (FavoriteOrder ?? []).Where(id => id != null).Distinct().ToList();
        RecentItems = (RecentItems ?? []).Where(id => id != null).Distinct().Take(MaxRecent).ToList();
        Usage ??= [];
        return this;
    }

    public IEnumerable<string> Visible => Order.Where(s => !Hidden.Contains(s));

    /// <summary>Affiche ou masque une rubrique, la replie ou la déplie.</summary>
    public static void Flip(List<string> list, string section) { if (!list.Remove(section)) list.Add(section); }

    /// <summary>Déplace une rubrique (ou un champ épinglé) d'un cran ; faux si elle est déjà au bout.</summary>
    public static bool Move(List<string> list, string what, int by)
    {
        var from = list.IndexOf(what);
        if (from < 0 || from + by < 0 || from + by >= list.Count) return false;
        list.RemoveAt(from); list.Insert(from + by, what);
        return true;
    }

    /// <summary>Range les clés affichées dans leur nouvel ordre, sans déplacer celles qui ne sont pas à l'écran (champ d'un élément archivé, sixième favori).</summary>
    public static void Arrange(List<string> list, IReadOnlyList<string> shown)
    {
        var moved = shown.Where(list.Contains).Distinct().ToList();
        var next = 0;
        for (var i = 0; i < list.Count && next < moved.Count; i++)
            if (moved.Contains(list[i])) list[i] = moved[next++];
    }

    public void ArrangeFavorites(IEnumerable<VaultItem> all, IReadOnlyList<string> shown)
    {
        FavoriteOrder = Items(Favorites, all, int.MaxValue).Select(i => i.Id).ToList();
        Arrange(FavoriteOrder, shown);
    }

    /* ---------- Éléments ouverts ---------- */

    public void Viewed(string id)
    {
        RecentItems.Remove(id); RecentItems.Insert(0, id);
        if (RecentItems.Count > MaxRecent) RecentItems.RemoveRange(MaxRecent, RecentItems.Count - MaxRecent);
        Usage[id] = Usage.GetValueOrDefault(id) + 1;
        if (Usage.Count > MaxUsage) Usage = Usage.OrderByDescending(u => u.Value).Take(KeptUsage).ToDictionary();
    }

    public void ForgetViewed() { RecentItems.Clear(); Usage.Clear(); }

    /// <summary>Éléments d'une rubrique, dans son ordre, sans les archives ni la corbeille.</summary>
    public List<VaultItem> Items(string section, IEnumerable<VaultItem> all, int most)
    {
        var active = all.Where(i => i.IsActive).ToList();
        IEnumerable<VaultItem> Known(IEnumerable<string> ids)
        {
            var byId = active.ToDictionary(i => i.Id);
            return ids.Select(id => byId.GetValueOrDefault(id)).OfType<VaultItem>();
        }
        return (section switch
        {
            Favorites => active.Where(i => i.Fav).OrderBy(i => FavoriteOrder.IndexOf(i.Id) is >= 0 and var at ? at : int.MaxValue).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase),
            Recent => Known(RecentItems),
            Frequent => Known(Usage.Where(u => u.Value >= 2).OrderByDescending(u => u.Value).Select(u => u.Key)), // ouverts au moins deux fois
            Created => active.OrderByDescending(i => i.Created),
            _ => [],
        }).Take(most).ToList();
    }

    /* ---------- Champs épinglés ---------- */

    public static string PinOf(string item, string field) => item + "|" + field;

    public bool IsPinned(string item, string field) => Pins.Contains(PinOf(item, field));

    /// <summary>Épingle ou retire un champ ; vrai s'il est maintenant épinglé.</summary>
    public bool TogglePin(string item, string field)
    {
        var pin = PinOf(item, field);
        if (Pins.Remove(pin)) return false;
        Pins.Add(pin);
        return true;
    }

    /// <summary>Champs épinglés encore valables : élément actif et champ rempli. <c>Field</c> : clé du champ, ou identifiant d'un champ personnalisé.</summary>
    public List<(VaultItem Item, string Field, string Value, CustomField? Custom)> PinnedFields(IEnumerable<VaultItem> all)
    {
        var list = new List<(VaultItem, string, string, CustomField?)>();
        if (Pins.Count == 0) return list;
        var byId = all.Where(i => i.IsActive).ToDictionary(i => i.Id);
        foreach (var pin in Pins)
        {
            var cut = pin.IndexOf('|');
            if (cut <= 0 || !byId.TryGetValue(pin[..cut], out var it)) continue;
            var field = pin[(cut + 1)..];
            if (it.Field(field) is { Length: > 0 } value) list.Add((it, field, value, null));
            else if (it.Custom.FirstOrDefault(c => c.Id == field) is { Value.Length: > 0 } custom) list.Add((it, field, custom.Value, custom));
        }
        return list;
    }
}
