using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Asukey.Core.Tools;

/// <summary>
/// Description de la dernière version publiée (version.json sur le site de Coffre, 0.1.2) :
/// numéro, date, nouveautés, adresse du fichier .appinstaller et page de téléchargement.
/// </summary>
public sealed record UpdateInfo(string Version, string Date, IReadOnlyList<string> Notes, string AppInstaller, string Download, string MinimumVersion)
{
    /// <summary>
    /// Adresse de l'installateur (asukey-&lt;version&gt;-setup.exe), seul fichier Windows de la version GitHub.
    /// asukey le télécharge, vérifie son empreinte (<see cref="Sha256"/>) et installe le paquet qu'il contient.
    /// Une ancienne annonce qui n'a que le zip n'est plus lue pour la mise à jour.
    /// </summary>
    public string? Setup { get; init; }
    /// <summary>Lien du dmg de la version Mac, s'il est publié (0.1.5).</summary>
    public string? Mac { get; init; }
    /// <summary>Empreinte SHA-256 de chaque fichier publié, par nom de fichier (0.1.5, couverte par la signature).</summary>
    public IReadOnlyDictionary<string, string> Sha256 { get; init; } = new Dictionary<string, string>();
    /// <summary>Vrai si version.json porte une signature valide de l'éditeur (toujours exigée dans une version publiée).</summary>
    public bool Signed { get; init; }

    /// <summary>Site des mises à jour (GitHub Pages).</summary>
    public const string BaseUrl = "https://sierrda-dev.github.io/asukey";
    public const string ManifestUrl = BaseUrl + "/version.json";
    public const string ReleasesUrl = "https://github.com/sierrda-dev/asukey/releases/latest";
    public const string ChangelogUrl = "https://github.com/sierrda-dev/asukey/blob/main/CHANGELOG.md";

    /// <summary>Version de Coffre en cours (celle de Directory.Build.props), ex. « 0.1.3 ».</summary>
    /// Quatrième chiffre pour les correctifs (0.1.5.1) : affiché seulement s'il n'est pas nul.
    public static string Current => typeof(UpdateInfo).Assembly.GetName().Version is { } v
        ? v.Revision > 0 ? $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}" : $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";

    public static UpdateInfo Parse(string json)
    {
        JsonObject o;
        try { o = JsonNode.Parse(json)?.AsObject() ?? throw new FormatException("version.json vide"); }
        catch (JsonException e) { throw new FormatException("version.json illisible : " + e.Message, e); }
        var v = o["version"]?.GetValue<string>() ?? throw new FormatException("version.json : numéro de version absent");
        if (Parts(v) == null) throw new FormatException("version.json : numéro de version invalide « " + v + " »");
        var notes = o["notes"] is JsonArray a ? a.Select(n => n?.GetValue<string>() ?? "").Where(n => n.Length > 0).Take(12).ToList() : [];
        string Url(string key, string fallback)
        {
            var u = o[key]?.GetValue<string>() ?? fallback;
            // Uniquement HTTPS : un fichier modifié ne doit pas pouvoir rediriger vers autre chose.
            return Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri.ToString() : fallback;
        }
        var sums = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (o["sha256"] is JsonObject h)
            foreach (var (name, value) in h)
                if (value is JsonValue jv && jv.TryGetValue<string>(out var hex) && hex.Length == 64) sums[name] = hex.ToLowerInvariant();
        return new UpdateInfo(v, o["date"]?.GetValue<string>() ?? "", notes,
            Url("appinstaller", BaseUrl + "/Coffre.appinstaller"), Url("download", ReleasesUrl), o["minimum"]?.GetValue<string>() ?? "")
        {
            Mac = o["mac"] is not null ? Url("mac", "") is { Length: > 0 } m ? m : null : null,
            Setup = o["setup"] is not null ? Url("setup", "") is { Length: > 0 } s ? s : null : null,
            Sha256 = sums,
        };
    }

    /// <summary>
    /// Nouveautés d'une version lues dans le journal livré avec l'application (docs/CHANGELOG.md, 1.0.1) : mêmes points
    /// et même mise en forme que ceux que tools/release.ps1 écrit dans version.json. Aucune connexion au site.
    /// </summary>
    public static IReadOnlyList<string> ChangelogNotes(string changelog, string version)
    {
        var notes = new List<string>();
        var heading = "## " + version;
        var inside = false;
        foreach (var raw in changelog.TrimStart('\uFEFF').Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                if (inside) break;
                inside = line.StartsWith(heading, StringComparison.Ordinal)
                    && (line.Length == heading.Length || char.IsWhiteSpace(line[heading.Length]));
                continue;
            }
            if (!inside || !line.StartsWith("- ", StringComparison.Ordinal)) continue;
            var text = line[2..].Replace("**", "").Replace("`", "").Trim();
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\[([^\]]+)\]\((https://[^\s)]+)\)", "$1 ($2)");
            if (text.Length > 0) notes.Add(text);
            if (notes.Count == 12) break;
        }
        return notes;
    }

    /// <summary>Vrai si <paramref name="candidate"/> est plus récente que <paramref name="current"/> (0.1.10 &gt; 0.1.9).</summary>
    public static bool IsNewer(string candidate, string current)
    {
        var a = Parts(candidate); var b = Parts(current);
        if (a == null || b == null) return false;
        for (var i = 0; i < 4; i++) if (a[i] != b[i]) return a[i] > b[i];
        return false;
    }

    private static int[]? Parts(string v)
    {
        var p = v.Trim().TrimStart('v', 'V').Split('-', '+')[0].Split('.');
        if (p.Length is < 2 or > 4) return null;
        var r = new int[4];
        for (var i = 0; i < p.Length; i++) if (!int.TryParse(p[i], NumberStyles.None, CultureInfo.InvariantCulture, out r[i])) return null;
        return r;
    }

    public const string SignatureUrl = BaseUrl + "/version.sig";

    /// <summary>
    /// Télécharge version.json et sa signature version.sig (10 secondes au plus), puis vérifie la signature
    /// (0.1.5). Lève <see cref="UpdateSignatureException"/> si elle manque ou ne correspond pas.
    /// </summary>
    public static async Task<UpdateInfo> FetchAsync(HttpClient http, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        // Paramètre anti-cache : GitHub Pages garde les fichiers 10 minutes en cache.
        var bust = "?t=" + DateTime.UtcNow.Ticks / TimeSpan.TicksPerMinute;
        var bytes = await http.GetByteArrayAsync(new Uri(ManifestUrl + bust), cts.Token);
        string? sig = null;
        if (ReleaseKey.Configured)
        {
            try { sig = (await http.GetStringAsync(new Uri(SignatureUrl + bust), cts.Token)).Trim(); }
            catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { sig = null; }
        }
        return FromSigned(bytes, sig);
    }

    private static byte[] LineEndings(byte[] data, bool crlf)
    {
        var lf = new List<byte>(data.Length);
        for (var i = 0; i < data.Length; i++) if (!(data[i] == '\r' && i + 1 < data.Length && data[i + 1] == '\n')) lf.Add(data[i]);
        if (!crlf) return [.. lf];
        var r = new List<byte>(lf.Count + 64);
        foreach (var b in lf) { if (b == '\n') r.Add((byte)'\r'); r.Add(b); }
        return [.. r];
    }

    /// <summary>Vérifie la signature (si la clé de l'éditeur est intégrée) puis lit version.json.</summary>
    public static UpdateInfo FromSigned(byte[] manifest, string? signatureB64, string? publicKey = null)
    {
        var configured = publicKey != null || ReleaseKey.Configured;
        var signed = false;
        if (configured)
        {
            byte[] sig;
            try { sig = Convert.FromBase64String(signatureB64 ?? ""); }
            catch (FormatException) { sig = []; }
            if (sig.Length == 0) throw new UpdateSignatureException("version.json n'est pas signé");
            // Octets exacts ; sinon mêmes octets aux fins de ligne près (un outil de synchronisation comme Git peut les
            // convertir). Sans danger : la signature reste exigée sur ce contenu (correctif 0.1.5.1).
            if (!ReleaseKey.Verify(manifest, sig, publicKey) && !ReleaseKey.Verify(LineEndings(manifest, crlf: true), sig, publicKey)
                && !ReleaseKey.Verify(LineEndings(manifest, crlf: false), sig, publicKey))
                throw new UpdateSignatureException("La signature de version.json ne correspond pas à l'éditeur d'asukey");
            signed = true;
        }
        var text = System.Text.Encoding.UTF8.GetString(manifest).TrimStart('\uFEFF');
        return Parse(text) with { Signed = signed };
    }
}
