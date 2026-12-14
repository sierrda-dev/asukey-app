using System.Text.Json;
using Asukey.Core.Security;

namespace Asukey.Core.Tools;

/// <summary>Site qui accepte les clés d'accès, d'après la liste publique (0.3.1).</summary>
public sealed record PasskeySite(string Domain, string Url, string? Documentation, bool Passwordless, bool Mfa);

/// <summary>
/// Sites qui acceptent les clés d'accès (passkeys), d'après la liste publique et communautaire de 2factorauth
/// (passkeys.2fa.directory, données sous licence CC BY 4.0). La liste entière est téléchargée au plus une fois par
/// semaine et gardée sur cet ordinateur : la même pour tout le monde, elle ne dit rien des sites de l'utilisateur, et
/// la recherche se fait ici. Sans liste (jamais téléchargée, réglage coupé), le petit catalogue intégré suffit.
/// </summary>
public static class PasskeyDirectory
{
    public const string SourceUrl = "https://passkeys-api.2fa.directory/v1/supported.json";
    public const string SiteUrl = "https://passkeys.2fa.directory";
    public const string Attribution = "2factorauth/passkeys (passkeys.2fa.directory), CC BY 4.0";
    public const long MaxBytes = 8 * 1024 * 1024;
    public static readonly TimeSpan RefreshEvery = TimeSpan.FromDays(7);

    private static volatile Dictionary<string, PasskeySite> _sites = new(StringComparer.Ordinal);

    public static int Count => _sites.Values.Distinct().Count();
    public static bool Loaded => _sites.Count > 0;

    /// <summary>Copie locale de la liste, à côté des réglages.</summary>
    public static string CachePath => Path.Combine(Asukey.Core.Settings.AppSettings.Folder, "passkeys-directory.json");

    /// <summary>Lit la copie locale si elle existe ; une copie illisible est ignorée.</summary>
    public static void LoadCache()
    {
        try
        {
            if (File.Exists(CachePath) && new FileInfo(CachePath).Length <= MaxBytes) Load(File.ReadAllText(CachePath));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or FormatException) { }
    }

    /// <summary>La copie locale a-t-elle plus d'une semaine (ou n'existe-t-elle pas) ?</summary>
    public static bool Stale()
    {
        try { return !File.Exists(CachePath) || DateTime.UtcNow - File.GetLastWriteTimeUtc(CachePath) > RefreshEvery; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    /// <summary>Remplace la liste en mémoire et la copie locale par <paramref name="json"/>, s'il se lit correctement.</summary>
    public static int Store(string json)
    {
        var n = Load(json);
        if (n == 0) throw new FormatException("Liste des passkeys vide.");
        var tmp = CachePath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, CachePath, overwrite: true);
        return n;
    }

    /// <summary>Oublie la liste (réglage coupé) : seul le catalogue intégré sert.</summary>
    public static void Clear()
    {
        _sites = new(StringComparer.Ordinal);
        try { if (File.Exists(CachePath)) File.Delete(CachePath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// Lit la liste : un objet dont chaque clé est un domaine (« amazon.com »), avec « url », « additional-domains »,
    /// « passwordless », « mfa » et « documentation » facultatifs. Renvoie le nombre de sites lus.
    /// </summary>
    public static int Load(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
        if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new FormatException("Liste des passkeys illisible.");
        var map = new Dictionary<string, PasskeySite>(StringComparer.Ordinal);
        var count = 0;
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.Object) continue;
            var domain = p.Name.Trim().ToLowerInvariant();
            if (domain.Length == 0 || domain.Length > 253) continue;
            string? Str(string name) => p.Value.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var url = Str("url") is { } u && Https(u) ? u : "https://" + domain;
            var docs = Str("documentation") is { } d && Https(d) ? d : null;
            var site = new PasskeySite(domain, url, docs, Str("passwordless") is not null, Str("mfa") is not null);
            if (!site.Passwordless && !site.Mfa) continue;
            map[domain] = site;
            if (p.Value.TryGetProperty("additional-domains", out var more) && more.ValueKind == JsonValueKind.Array)
                foreach (var m in more.EnumerateArray())
                    if (m.ValueKind == JsonValueKind.String && m.GetString() is { Length: > 0 and <= 253 } extra)
                        map.TryAdd(extra.Trim().ToLowerInvariant(), site);
            count++;
        }
        _sites = map;
        return count;
    }

    private static bool Https(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "https";

    /// <summary>Site de la liste pour une adresse : l'hôte lui-même ou l'un de ses domaines parents (« login.x.com » → « x.com »).</summary>
    public static PasskeySite? ForUrl(string url)
    {
        var sites = _sites;
        if (sites.Count == 0) return null;
        var h = Watchtower.HostOf(url);
        for (var s = h; s.Length > 0; )
        {
            if (sites.TryGetValue(s, out var site)) return site;
            var dot = s.IndexOf('.', StringComparison.Ordinal);
            if (dot < 0 || s.IndexOf('.', dot + 1) < 0) break; // on s'arrête avant « com », « fr »…
            s = s[(dot + 1)..];
        }
        return null;
    }
}
