using System.Net;
using System.Reflection;
using System.Text.Json;
using Asukey.Core.Bridge;

namespace Asukey.Core.Tools;

/// <summary>
/// Page « changer le mot de passe » d'un site (0.4.0), pour passer d'une alerte de la Sentinelle à l'action en un clic.
/// D'abord la liste publique de plus de 900 sites (apple/password-manager-resources, licence MIT), intégrée à asukey ;
/// sinon l'adresse standard /.well-known/change-password du site (norme du W3C), vérifiée seulement quand tu cliques ;
/// à défaut, la page d'accueil du site.
/// </summary>
public static class ChangePasswordPage
{
    /// <summary>Ressource que la norme interdit d'exister : si elle répond 200, le site répond 200 à tout.</summary>
    private const string Probe = "/.well-known/resource-that-should-not-exist-whose-status-code-should-not-be-200";

    private static readonly Lazy<Dictionary<string, string>> Known = new(Load);

    public static int KnownCount => Known.Value.Count;

    private static Dictionary<string, string> Load()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Asukey.Core.Tools.change-password-urls.json");
        if (s == null) return map;
        using var doc = JsonDocument.Parse(s);
        foreach (var p in doc.RootElement.EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() is { } url
                && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps)
                map[p.Name.Trim().ToLowerInvariant()] = u.AbsoluteUri;
        return map;
    }

    /// <summary>Hôte https d'une adresse enregistrée (« www. » retiré), ou vide.</summary>
    private static string HostOf(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        var raw = url.Contains("://", StringComparison.Ordinal) ? url : "https://" + url;
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "http")) return "";
        return AutofillRules.Normalize(u.IdnHost);
    }

    /// <summary>Page connue pour ce site (ou l'un de ses domaines parents), sans rien demander au réseau.</summary>
    public static string? KnownFor(string? url)
    {
        var h = HostOf(url);
        if (h.Length == 0) return null;
        var site = AutofillRules.SiteOf(h);
        while (true)
        {
            if (Known.Value.TryGetValue(h, out var page)) return page;
            if (h == site) return null;
            var dot = h.IndexOf('.', StringComparison.Ordinal);
            if (dot < 0) return null;
            h = h[(dot + 1)..];
        }
    }

    /// <summary>Le site a-t-il une adresse à ouvrir (https ou http, avec un nom) ?</summary>
    public static bool CanOpen(string? url) => HostOf(url).Length > 0;

    /// <summary>
    /// Adresse à ouvrir : page connue, sinon /.well-known/change-password si le site la gère vraiment (la ressource
    /// de contrôle ne doit pas répondre 200), sinon la page d'accueil. Les erreurs de réseau mènent à la page d'accueil.
    /// <paramref name="http"/> doit refuser le réseau local (PublicNetwork) et ne pas envoyer de cookie.
    /// </summary>
    public static async Task<string?> ResolveAsync(string? url, HttpClient http, CancellationToken ct = default)
    {
        var host = HostOf(url);
        if (host.Length == 0) return null;
        if (KnownFor(url) is { } known) return known;
        var home = "https://" + host + "/";
        if (IPAddress.TryParse(host.Trim('[', ']'), out _) || !host.Contains('.', StringComparison.Ordinal)) return home;
        try
        {
            using var wk = await http.GetAsync(new Uri(home + ".well-known/change-password"), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!wk.IsSuccessStatusCode) return home;
            var target = wk.RequestMessage?.RequestUri;
            using var probe = await http.GetAsync(new Uri(home.TrimEnd('/') + Probe), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (probe.IsSuccessStatusCode) return home;
            return target != null && target.Scheme == Uri.UriSchemeHttps ? target.AbsoluteUri : home;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or OperationCanceledException or InvalidOperationException) { return home; }
    }
}
