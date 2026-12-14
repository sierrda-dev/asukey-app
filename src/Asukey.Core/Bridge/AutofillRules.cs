using Asukey.Core.Model;

namespace Asukey.Core.Bridge;

/// <summary>
/// Comportement du remplissage automatique pour chaque adresse d'un élément (0.1.4) :
/// tout le site (par défaut), cet hôte seulement, ou jamais.
/// </summary>
public static class AutofillRules
{
    public const string Site = "", Host = "host", Never = "never";

    public static string Normalize(string host)
    {
        var h = host.Trim().TrimEnd('.').ToLowerInvariant();
        return h.StartsWith("www.", StringComparison.Ordinal) ? h[4..] : h;
    }

    /// <summary>
    /// Domaine enregistrable selon la liste officielle des suffixes publics (0.1.6.1) : « login.idlesteam.com » →
    /// « idlesteam.com », « a.myshopify.com » → « a.myshopify.com ». Un suffixe public seul, une IP ou un nom sans
    /// point restent tels quels (ils ne correspondent alors qu'à eux-mêmes).
    /// </summary>
    public static string SiteOf(string host)
    {
        var h = Normalize(host);
        return PublicSuffixList.RegistrableDomain(h) ?? h;
    }

    public static bool HostMatches(string pageHost, string savedHost, string? mode)
    {
        var page = Normalize(pageHost); var saved = Normalize(savedHost);
        if (saved.Length == 0 || page.Length == 0) return false;
        return mode switch
        {
            Never => false,
            Host => page == saved,
            _ => page == saved || SiteOf(page) == SiteOf(saved),
        };
    }

    /// <summary>Adresses de l'élément avec leur comportement.</summary>
    public static IEnumerable<(string Url, string? Mode)> Urls(VaultItem it)
    {
        if (it.Field("url") is { Length: > 0 } u) yield return (u, it.UrlMatch);
        foreach (var c in it.Custom) if (c.Type == "url" && c.Value.Length > 0) yield return (c.Value, c.Match);
    }
}
