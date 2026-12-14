using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Asukey.Core.Tools;

/// <summary>
/// Logos des sites (0.1.6) : l'icône d'un site enregistré dans un identifiant est téléchargée directement depuis ce
/// site (jamais par un service tiers), puis gardée sur cet ordinateur. Seul le nom du site est demandé : aucune
/// donnée du coffre ne quitte l'ordinateur. Les adresses locales (localhost, adresses IP, noms sans domaine) sont
/// ignorées, pour ne jamais interroger le réseau de l'entreprise ou de la maison.
/// </summary>
public static partial class SiteIcons
{
    public const int MaxBytes = 512 * 1024;
    /// <summary>Un site sans logo utilisable n'est réessayé qu'au bout de sept jours ; un logo est rafraîchi au bout de 60 jours.</summary>
    public static readonly TimeSpan RetryMissing = TimeSpan.FromDays(7), Refresh = TimeSpan.FromDays(60);

    private static readonly string[] LocalSuffixes = [".local", ".lan", ".home", ".internal", ".localhost", ".corp", ".example", ".test", ".invalid", ".home.arpa", ".intranet", ".private"];

    /// <summary>Vrai si ce nom de site peut être interrogé (domaine public, pas d'adresse IP ni de nom local).</summary>
    public static bool IsPublicHost(string host)
    {
        if (string.IsNullOrEmpty(host) || host.Length > 253 || !host.Contains('.', StringComparison.Ordinal)) return false;
        if (IPAddress.TryParse(host.Trim('[', ']'), out _)) return false;
        // Noms locaux, et noms réservés qui n'existent pas sur Internet (RFC 2606 et 6761 : .example, .test, .invalid…), 0.1.7.
        if (LocalSuffixes.Any(s => host.EndsWith(s, StringComparison.OrdinalIgnoreCase))) return false;
        try { host = new System.Globalization.IdnMapping().GetAscii(host); } catch (ArgumentException) { return false; } // sites aux noms accentués
        return HostChars().IsMatch(host);
    }

    /// <summary>Nom du fichier en cache pour un site (empreinte du nom : le dossier ne liste pas les sites en clair).</summary>
    public static string CacheName(string host) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("asukey-icone|" + host))).ToLowerInvariant()[..32];

    /// <summary>Type d'image reconnu à ses premiers octets (png, ico, jpg, gif, webp, bmp), ou null.</summary>
    public static string? ImageKind(ReadOnlySpan<byte> b)
    {
        if (b.Length < 12) return null;
        if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "png";
        if (b[0] == 0 && b[1] == 0 && (b[2] == 1 || b[2] == 2) && b[3] == 0) return "ico";
        if (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "jpg";
        if (b[0] == 'G' && b[1] == 'I' && b[2] == 'F') return "gif";
        if (b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return "webp";
        if (b[0] == 'B' && b[1] == 'M') return "bmp";
        return null;
    }

    /// <summary>
    /// Icônes déclarées par la page d'accueil (&lt;link rel="icon" | "apple-touch-icon"&gt;), de la meilleure à la moins
    /// bonne : grandes icônes d'abord, « apple-touch-icon » (180 px) en tête à taille égale ; les SVG sont ignorés.
    /// </summary>
    public static List<Uri> ParseIcons(string html, Uri page)
    {
        var found = new List<(Uri Url, int Score)>();
        foreach (Match m in LinkTag().Matches(html))
        {
            var tag = m.Value;
            var rel = Attr(tag, "rel")?.ToLowerInvariant() ?? "";
            if (!rel.Contains("icon", StringComparison.Ordinal) || rel.Contains("mask-icon", StringComparison.Ordinal)) continue;
            var href = Attr(tag, "href");
            if (string.IsNullOrWhiteSpace(href) || href.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) continue;
            if (!Uri.TryCreate(page, WebUtility.HtmlDecode(href.Trim()), out var url) || url.Scheme != Uri.UriSchemeHttps) continue;
            var type = Attr(tag, "type") ?? "";
            if (url.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) || type.Contains("svg", StringComparison.OrdinalIgnoreCase)) continue;
            var size = 0;
            if (Attr(tag, "sizes") is { } sizes)
                foreach (var s in sizes.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    if (s.Split('x', 'X') is [var w, _] && int.TryParse(w, out var n)) size = Math.Max(size, n);
            if (size == 0) size = rel.Contains("apple-touch-icon", StringComparison.Ordinal) ? 180 : 32;
            // Au-delà de 256 px, rien à gagner pour une tuile : les très grandes images passent après.
            var score = size > 256 ? 256 - (size - 256) / 8 : size;
            if (rel.Contains("apple-touch-icon", StringComparison.Ordinal)) score += 1;
            found.Add((url, score));
        }
        return found.OrderByDescending(f => f.Score).Select(f => f.Url).Distinct().ToList();
    }

    private static string? Attr(string tag, string name)
    {
        var m = Regex.Match(tag, @"\b" + name + @"\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase);
        return m.Success ? (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Success ? m.Groups[2].Value : m.Groups[3].Value) : null;
    }

    /// <summary>
    /// Télécharge le logo d'un site : icônes annoncées par sa page d'accueil, puis /apple-touch-icon.png, puis /favicon.ico.
    /// Renvoie les octets de la première image valable (512 Kio au plus), ou null.
    /// </summary>
    public static async Task<byte[]?> FetchAsync(string host, HttpClient http, CancellationToken ct = default)
    {
        if (!IsPublicHost(host)) return null;
        var home = new Uri("https://" + host + "/");
        var candidates = new List<Uri>();
        try
        {
            using var resp = await http.GetAsync(home, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode && (resp.Content.Headers.ContentType?.MediaType ?? "text/html").Contains("html", StringComparison.OrdinalIgnoreCase))
            {
                var page = resp.RequestMessage?.RequestUri ?? home;
                var html = await ReadTextAsync(resp, 400 * 1024, ct).ConfigureAwait(false);
                var head = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase) is var end and > 0 ? html[..end] : html;
                candidates.AddRange(ParseIcons(head, page));
                if (page.Host != home.Host) { candidates.Add(new Uri(page, "/apple-touch-icon.png")); candidates.Add(new Uri(page, "/favicon.ico")); }
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UriFormatException or InvalidOperationException) { }
        candidates.Add(new Uri(home, "/apple-touch-icon.png"));
        candidates.Add(new Uri(home, "/favicon.ico"));
        foreach (var url in candidates.Distinct().Take(6))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var resp = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode || resp.Content.Headers.ContentLength > MaxBytes) continue;
                var bytes = await ReadBytesAsync(resp, MaxBytes, ct).ConfigureAwait(false);
                if (bytes != null && ImageKind(bytes) != null) return bytes;
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UriFormatException or InvalidOperationException) { }
        }
        return null;
    }

    private static async Task<byte[]?> ReadBytesAsync(HttpResponseMessage resp, int max, CancellationToken ct)
    {
        await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buf = new byte[16 * 1024];
        int n;
        while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + n > max) return null;
            ms.Write(buf, 0, n);
        }
        return ms.ToArray();
    }

    private static async Task<string> ReadTextAsync(HttpResponseMessage resp, int max, CancellationToken ct)
    {
        await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buf = new byte[max];
        var total = 0;
        int n;
        while (total < max && (n = await s.ReadAsync(buf.AsMemory(total, max - total), ct).ConfigureAwait(false)) > 0) total += n;
        return Encoding.UTF8.GetString(buf, 0, total);
    }

    /* ---------- Cache sur disque ---------- */

    /// <summary>Logo en cache (et vrai s'il est encore récent), ou « absent » connu (Missing), ou rien.</summary>
    public static (byte[]? Bytes, bool Missing, bool Fresh) ReadCache(string folder, string host)
    {
        var name = CacheName(host);
        var img = Path.Combine(folder, name + ".img");
        var none = Path.Combine(folder, name + ".none");
        try
        {
            if (File.Exists(img)) return (File.ReadAllBytes(img), false, DateTime.UtcNow - File.GetLastWriteTimeUtc(img) < Refresh);
            if (File.Exists(none)) return (null, true, DateTime.UtcNow - File.GetLastWriteTimeUtc(none) < RetryMissing);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return (null, false, false);
    }

    public static void WriteCache(string folder, string host, byte[]? bytes)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var name = CacheName(host);
            var img = Path.Combine(folder, name + ".img");
            var none = Path.Combine(folder, name + ".none");
            if (bytes != null) { File.WriteAllBytes(img, bytes); File.Delete(none); }
            else if (!File.Exists(img)) File.WriteAllBytes(none, []);
            else File.SetLastWriteTimeUtc(img, DateTime.UtcNow); // échec passager : on garde l'ancien logo
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Efface tous les logos gardés (option désactivée, ou « Effacer les logos »).</summary>
    public static void ClearCache(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [GeneratedRegex(@"<link\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex LinkTag();

    [GeneratedRegex(@"^[a-z0-9]([a-z0-9-]*[a-z0-9])?(\.[a-z0-9]([a-z0-9-]*[a-z0-9])?)+$")]
    private static partial Regex HostChars();
}
