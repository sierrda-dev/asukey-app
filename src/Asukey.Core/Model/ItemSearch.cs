using System.Globalization;
using System.Text;
using Asukey.Core.Security;

namespace Asukey.Core.Model;

/// <summary>
/// Recherche d'éléments commune à toutes les apps (0.4.2) : mêmes champs fouillés et mêmes règles sur Windows et
/// Android. Sans majuscules ni accents (« ecole » trouve « École », « oeuvre » trouve « Œuvre ») ; plusieurs mots
/// doivent tous se trouver, dans n'importe quel champ (« box famille »). Jamais de champ secret (mot de passe,
/// code 2FA, numéro de carte, champ personnalisé « secret »).
/// </summary>
/// <param name="categoryLabel">Nom affiché d'une catégorie, dans la langue de l'app, pour que « carte » trouve les cartes bancaires.</param>
public sealed class ItemSearch(Func<string, string>? categoryLabel = null)
{
    /// <summary>Champs visibles cherchés, en plus du titre, des tags, des notes et du site.</summary>
    private static readonly string[] PlainFields = ["username", "email", "signin", "ssid", "bank", "firstName", "lastName"];

    /// <summary>Types de champs personnalisés cherchés (les autres peuvent être secrets).</summary>
    private static readonly string[] PlainCustom = ["text", "url", "email", "phone"];

    private readonly Dictionary<string, (long Updated, string Text)> _cache = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    /// <summary>Texte cherché d'un élément, déjà replié (minuscules, sans accents), préparé une fois par version de l'élément.</summary>
    public string TextOf(VaultItem it)
    {
        lock (_gate)
        {
            if (_cache.TryGetValue(it.Id, out var c) && c.Updated == it.Updated) return c.Text;
            var text = Fold(RawText(it, categoryLabel));
            _cache[it.Id] = (it.Updated, text);
            return text;
        }
    }

    /// <summary>L'élément correspond à la recherche (vide : tout correspond).</summary>
    public bool Matches(VaultItem it, string? query)
    {
        var terms = Terms(query);
        return terms.Length == 0 || Contains(TextOf(it), terms);
    }

    /// <summary>Oublie les textes préparés (changement de langue, verrouillage).</summary>
    public void Clear() { lock (_gate) _cache.Clear(); }

    /// <summary>Texte brut cherché : titre, champs visibles, site, champs personnalisés non secrets, tags, notes, catégorie.</summary>
    public static string RawText(VaultItem it, Func<string, string>? categoryLabel = null)
    {
        var b = new StringBuilder();
        void Add(string? s) { if (!string.IsNullOrWhiteSpace(s)) b.Append(s).Append('\n'); }
        Add(it.Title);
        foreach (var f in PlainFields) Add(it.Field(f));
        Add(Watchtower.HostOf(it.Field("url"))); // le nom du site, pas « https:// » qui trouverait tout
        foreach (var c in it.Custom)
            if (PlainCustom.Contains(c.Type)) Add(c.Type == "url" ? Watchtower.HostOf(c.Value) is { Length: > 0 } h ? h : c.Value : c.Value);
        foreach (var t in it.Tags) Add(t);
        Add(it.Notes);
        if (categoryLabel != null) Add(categoryLabel(it.Category));
        return b.ToString();
    }

    /// <summary>Mots de la recherche, repliés. Vide si la recherche est vide.</summary>
    public static string[] Terms(string? query) =>
        string.IsNullOrWhiteSpace(query) ? [] : Fold(query).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Tous les mots se trouvent dans le texte (déjà replié).</summary>
    public static bool Contains(string folded, string[] terms)
    {
        foreach (var t in terms) if (!folded.Contains(t, StringComparison.Ordinal)) return false;
        return true;
    }

    /// <summary>Minuscules sans accents, ligatures dépliées (œ → oe, æ → ae, ß → ss).</summary>
    public static string Fold(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var d = s.Normalize(NormalizationForm.FormD);
        var b = new StringBuilder(d.Length);
        foreach (var ch in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            switch (char.ToLowerInvariant(ch))
            {
                case 'œ': b.Append("oe"); break;
                case 'æ': b.Append("ae"); break;
                case 'ß': b.Append("ss"); break;
                case var l: b.Append(l); break;
            }
        }
        return b.ToString();
    }
}
