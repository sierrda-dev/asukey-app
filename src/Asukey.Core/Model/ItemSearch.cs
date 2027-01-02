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

    /// <summary>
    /// Recherche tolérante aux fautes de frappe (uniquement si un mot fait au moins 4 lettres) :
    /// distance de Damerau-Levenshtein <= 1 (4–6 lettres) ou <= 2 (>= 7 lettres) sur les jetons du texte indexé.
    /// </summary>
    public bool MatchesFuzzy(VaultItem it, string? query)
    {
        var terms = Terms(query);
        if (terms.Length == 0) return true;
        var folded = TextOf(it);
        if (Contains(folded, terms)) return true;
        var tokens = TokensOf(folded);
        foreach (var t in terms)
        {
            if (folded.Contains(t, StringComparison.Ordinal)) continue;
            if (t.Length < 4) return false;
            var maxDist = t.Length >= 7 ? 2 : 1;
            var hit = false;
            foreach (var tok in tokens)
            {
                if (Math.Abs(tok.Length - t.Length) > maxDist) continue;
                if (Distance(t, tok, maxDist) <= maxDist) { hit = true; break; }
            }
            if (!hit) return false;
        }
        return true;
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
        var url = it.Field("url");
        if (Bridge.AppMatch.TryAppProcess(url, out var appName)) Add(appName);
        else Add(Watchtower.HostOf(url)); // le nom du site, pas « https:// » qui trouverait tout
        foreach (var c in it.Custom)
            if (PlainCustom.Contains(c.Type)) Add(c.Type == "url" ? (Bridge.AppMatch.TryAppProcess(c.Value, out var customApp) ? customApp : Watchtower.HostOf(c.Value) is { Length: > 0 } h ? h : c.Value) : c.Value);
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

    private static string[] TokensOf(string folded) =>
        folded.Split(['\n', '\r', ' ', '\t', '.', '/', ':', '-', '_', '@', '(', ')', '·'], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Distance de Damerau-Levenshtein bornée (retourne maxDist + 1 si dépassé).</summary>
    internal static int Distance(string a, string b, int maxDist)
    {
        if (Math.Abs(a.Length - b.Length) > maxDist) return maxDist + 1;
        var n = a.Length; var m = b.Length;
        if (n == 0) return m; if (m == 0) return n;
        var d = new int[n + 1, m + 1];
        for (var i = 0; i <= n; i++) d[i, 0] = i;
        for (var j = 0; j <= m; j++) d[0, j] = j;
        for (var i = 1; i <= n; i++)
        {
            var rowMin = int.MaxValue;
            for (var j = 1; j <= m; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                var v = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                    v = Math.Min(v, d[i - 2, j - 2] + 1);
                d[i, j] = v;
                if (v < rowMin) rowMin = v;
            }
            if (rowMin > maxDist) return maxDist + 1;
        }
        return d[n, m];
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
