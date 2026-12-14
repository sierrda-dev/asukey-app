using System.Globalization;
using System.Text;

namespace Asukey.Core.Bridge;

/// <summary>Site enregistré auquel une page ressemble sans en être une (0.4.0).</summary>
/// <param name="Site">Domaine enregistré (« paypal.com »).</param>
/// <param name="Title">Titre de l'élément du coffre.</param>
/// <param name="Reason">« lookalike » (lettres trompeuses), « typo » (une lettre de différence) ou « inside » (nom repris dans une autre adresse).</param>
public sealed record LookalikeHit(string Site, string Title, string Reason);

/// <summary>
/// Alerte de site trompeur (0.4.0). Quand une page demande un mot de passe et qu'aucun élément du coffre ne lui
/// correspond, on regarde si son adresse imite celle d'un site enregistré : lettres d'un autre alphabet ou chiffres
/// qui ressemblent à des lettres (« pаypal », « paypa1 »), une lettre de plus, de moins ou inversée (« gooogle »),
/// ou le nom d'un site enregistré glissé dans une autre adresse (« paypal-securite.com », « paypal.com.verif.io »).
/// Tout se fait sur cet ordinateur, à partir des adresses du coffre ; rien n'est envoyé.
/// </summary>
public static class Lookalike
{
    /// <summary>Noms plus courts que cela (« ovh », « free ») : trop de faux positifs, ignorés.</summary>
    private const int MinLabel = 5;

    /// <summary>Caractères qui ressemblent à des lettres latines (cyrillique, grec, chiffres…), ramenés à cette lettre.</summary>
    private static readonly Dictionary<char, char> Confusables = new()
    {
        // Cyrillique
        ['а'] = 'a', ['в'] = 'b', ['е'] = 'e', ['ё'] = 'e', ['һ'] = 'h', ['і'] = 'l', ['ї'] = 'l', ['ј'] = 'j', ['к'] = 'k',
        ['ӏ'] = 'l', ['о'] = 'o', ['р'] = 'p', ['ԛ'] = 'q', ['ѕ'] = 's', ['с'] = 'c', ['т'] = 't', ['у'] = 'y', ['ү'] = 'y',
        ['х'] = 'x', ['ԁ'] = 'd', ['ԝ'] = 'w', ['ɡ'] = 'g', ['ո'] = 'n', ['ս'] = 'u',
        // Grec
        ['α'] = 'a', ['β'] = 'b', ['ε'] = 'e', ['ι'] = 'l', ['κ'] = 'k', ['ν'] = 'v', ['ο'] = 'o', ['ρ'] = 'p', ['τ'] = 't',
        ['υ'] = 'u', ['χ'] = 'x', ['ω'] = 'w',
        // Latin étendu et chiffres
        ['ı'] = 'l', ['ł'] = 'l', ['ƚ'] = 'l', ['ɩ'] = 'l', ['i'] = 'l', ['1'] = 'l', ['!'] = 'l', ['|'] = 'l',
        ['0'] = 'o', ['3'] = 'e', ['5'] = 's', ['@'] = 'a', ['$'] = 's',
    };

    /// <summary>
    /// Cherche un site enregistré que <paramref name="pageHost"/> imite. Rien si la page correspond à l'un des sites
    /// enregistrés (même domaine), si c'est une adresse locale, ou si aucune ressemblance n'est trouvée.
    /// </summary>
    public static LookalikeHit? Check(string pageHost, IEnumerable<(string Host, string Title)> saved)
    {
        var page = Ascii(AutofillRules.Normalize(pageHost));
        if (page.Length == 0 || !page.Contains('.', StringComparison.Ordinal) || page == "localhost" || System.Net.IPAddress.TryParse(page, out _)) return null;
        var pageSite = AutofillRules.SiteOf(page);
        var pageLabel = FirstLabel(pageSite);
        var pageSkeleton = Skeleton(Unicode(pageLabel));
        // Ce qui précède le domaine : « paypal.com.verif » dans « paypal.com.verif.io ».
        var prefix = page.Length > pageSite.Length ? page[..(page.Length - pageSite.Length - 1)] : "";

        var sites = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (host, title) in saved)
        {
            var h = Ascii(AutofillRules.Normalize(host));
            if (h.Length == 0) continue;
            var site = AutofillRules.SiteOf(h);
            if (site == pageSite) return null; // la page est un site connu du coffre
            sites.TryAdd(site, title);
        }

        LookalikeHit? typo = null, inside = null;
        foreach (var (site, title) in sites)
        {
            var label = FirstLabel(site);
            if (label.Length < MinLabel || label == pageLabel) continue; // même nom, autre extension (amazon.fr / amazon.de) : courant et légitime
            if (Skeleton(Unicode(label)) == pageSkeleton) return new LookalikeHit(site, title, "lookalike");
            if (inside == null && (pageLabel.Split('-').Contains(label, StringComparer.Ordinal)
                || prefix.Split('.', '-').Contains(label, StringComparer.Ordinal)))
                inside = new LookalikeHit(site, title, "inside");
            if (typo == null && pageLabel.Length >= MinLabel && Distance(label, pageLabel) == 1)
                typo = new LookalikeHit(site, title, "typo");
        }
        return inside ?? typo;
    }

    /// <summary>Premier élément du domaine enregistrable : « paypal » pour « paypal.co.uk ».</summary>
    private static string FirstLabel(string site)
    {
        var i = site.IndexOf('.', StringComparison.Ordinal);
        return i > 0 ? site[..i] : site;
    }

    /// <summary>Forme ASCII (punycode) d'un nom écrit en Unicode ; inchangé s'il est illisible.</summary>
    internal static string Ascii(string host)
    {
        if (host.All(char.IsAscii)) return host;
        try { return new IdnMapping().GetAscii(host); }
        catch (ArgumentException) { return host; }
    }

    /// <summary>Forme Unicode d'un nom punycode (« xn--… ») ; inchangé s'il est illisible.</summary>
    internal static string Unicode(string label)
    {
        if (!label.Contains("xn--", StringComparison.Ordinal)) return label;
        try { return new IdnMapping().GetUnicode(label); }
        catch (ArgumentException) { return label; }
    }

    /// <summary>Forme visuelle simplifiée : sans accents, lettres trompeuses ramenées à la lettre imitée, « rn » → « m ».</summary>
    internal static string Skeleton(string s)
    {
        var d = s.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(Confusables.TryGetValue(c, out var r) ? r : c);
        }
        return sb.ToString().Replace("rn", "m", StringComparison.Ordinal).Replace("vv", "w", StringComparison.Ordinal);
    }

    /// <summary>Distance d'édition avec inversion de deux lettres voisines (« gogole » → « google » = 1).</summary>
    internal static int Distance(string a, string b)
    {
        if (Math.Abs(a.Length - b.Length) > 1) return 2;
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }
}
