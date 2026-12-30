using System.Globalization;
using Asukey.Core.Model;

namespace Asukey.Core.Settings;

/// <summary>Ordre de la liste (1.0.1) : cinq critères, chacun dans les deux sens.</summary>
public static class ItemSort
{
    public const string Title = "title", Created = "created", Updated = "updated", Frequent = "frequent", Recent = "recent";
    public static readonly IReadOnlyList<string> All = [Title, Created, Updated, Frequent, Recent];

    /// <summary>
    /// Trie <paramref name="items"/>. L'ordre habituel va de A à Z, du plus récent au plus ancien ou du plus utilisé au moins
    /// utilisé ; <paramref name="reverse"/> l'inverse. Les éléments jamais ouverts sur cet ordinateur restent à la fin, par
    /// titre, dans les deux sens : ils n'ont pas d'ordre à inverser.
    /// </summary>
    public static List<VaultItem> Apply(IEnumerable<VaultItem> items, string sort, bool reverse, HomeLayout seen, CultureInfo culture)
    {
        var names = StringComparer.Create(culture, true);
        if (sort is Created or Updated)
        {
            long When(VaultItem i) => sort == Created ? i.Created : i.Updated;
            return (reverse ? items.OrderBy(When) : items.OrderByDescending(When)).ThenBy(i => i.Title, names).ToList();
        }
        if (sort is Frequent or Recent)
        {
            var at = sort == Recent ? seen.RecentItems.Select((id, n) => (id, rank: -n)).ToDictionary(x => x.id, x => x.rank) : seen.Usage;
            var known = items.ToLookup(i => at.ContainsKey(i.Id));
            var opened = reverse ? known[true].OrderBy(i => at[i.Id]) : known[true].OrderByDescending(i => at[i.Id]);
            return [.. opened.ThenBy(i => i.Title, names), .. known[false].OrderBy(i => i.Title, names)];
        }
        return (reverse ? items.OrderByDescending(i => i.Title, names) : items.OrderBy(i => i.Title, names)).ToList();
    }

    /// <summary>Déjà ouvert sur cet ordinateur : sépare la liste en deux groupes pour les tris par usage.</summary>
    public static bool Opened(VaultItem it, string sort, HomeLayout seen) => sort == Recent ? seen.RecentItems.Contains(it.Id) : seen.Usage.ContainsKey(it.Id);
}
