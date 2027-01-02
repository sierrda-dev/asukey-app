using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;

namespace Asukey.Core.Sync;

/* =============================== Dropbox (0.3.1) =============================== */

/// <summary>
/// Dropbox, API v2, application « App folder » : asukey ne voit que son dossier Applications/asukey, jamais le reste du
/// Dropbox. Les identifiants sont ceux de Dropbox (« id:… ») ; la version est la « rev » du fichier.
/// </summary>
public sealed class DropboxStore(HttpClient http, CloudToken token) : CloudStoreBase(http, token)
{
    public const string Api = "https://api.dropboxapi.com/2/";
    public const string Content = "https://content.dropboxapi.com/2/";
    public const string AuthUrl = "https://www.dropbox.com/oauth2/authorize";
    public const string TokenUrl = "https://api.dropboxapi.com/oauth2/token";
    public override string Provider => "Dropbox";

    protected override Task<CloudToken?> RefreshAsync(CancellationToken ct) => TokenRequestAsync(Http, TokenUrl, new()
    {
        ["client_id"] = CloudApps.DropboxAppKey, ["grant_type"] = "refresh_token", ["refresh_token"] = Token.Refresh!,
    }, ct);

    private static CloudItem Item(JsonNode n) => new(n["id"]?.GetValue<string>() ?? "", n["name"]?.GetValue<string>() ?? "", n[".tag"]?.GetValue<string>() == "folder",
        n["rev"]?.GetValue<string>() ?? "", Date(n["server_modified"]?.GetValue<string>()), n["size"]?.GetValue<long>() ?? 0);

    /// <summary>Chemin Dropbox d'un enfant : « id:abc/nom » sous un dossier, « /nom » à la racine du dossier d'app.</summary>
    internal static string Child(string? folderId, string name) => (folderId ?? "") + "/" + name;

    private static HttpRequestMessage Rpc(string route, JsonNode? body) => new(HttpMethod.Post, Api + route)
    {
        // users/get_current_account n'accepte pas de corps du tout (ni « null ») : aucun contenu dans ce cas.
        Content = body == null ? null : new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
    };

    /// <summary>Appel RPC ; une erreur 409 rend le résumé d'erreur de Dropbox (« path/not_found/… ») au lieu de lever.</summary>
    private async Task<(JsonObject? Ok, string? Error)> CallAsync(string route, JsonNode? body, CancellationToken ct)
    {
        using var r = await SendAsync(() => Rpc(route, body), ct);
        var text = await r.Content.ReadAsStringAsync(ct);
        if (r.StatusCode == HttpStatusCode.Conflict)
            return (null, JsonNode.Parse(text)?["error_summary"]?.GetValue<string>() ?? "conflict");
        if (!r.IsSuccessStatusCode) throw new CloudException($"Dropbox : {(int)r.StatusCode} {Short(text)}");
        return (JsonNode.Parse(text)?.AsObject() ?? throw new CloudException("Dropbox : réponse vide"), null);
    }

    public override async Task<string> AccountAsync(CancellationToken ct = default)
    {
        var (o, _) = await CallAsync("users/get_current_account", null, ct);
        return o?["email"]?.GetValue<string>() ?? o?["name"]?["display_name"]?.GetValue<string>() ?? "Dropbox";
    }

    public override async Task<IReadOnlyList<CloudItem>> ListAsync(string? folderId, CancellationToken ct = default)
    {
        var list = new List<CloudItem>();
        var (o, err) = await CallAsync("files/list_folder", new JsonObject { ["path"] = folderId ?? "", ["limit"] = 500 }, ct);
        if (o == null) throw new CloudException("Dropbox : dossier introuvable (" + err + ")");
        while (true)
        {
            foreach (var n in o["entries"]?.AsArray() ?? []) if (n?[".tag"]?.GetValue<string>() is "file" or "folder") list.Add(Item(n!));
            if (o["has_more"]?.GetValue<bool>() != true) break;
            var cursor = o["cursor"]!.GetValue<string>();
            (o, err) = await CallAsync("files/list_folder/continue", new JsonObject { ["cursor"] = cursor }, ct);
            if (o == null) throw new CloudException("Dropbox : " + err);
        }
        return list;
    }

    public override async Task<CloudItem> CreateFolderAsync(string? parentId, string name, CancellationToken ct = default)
    {
        var (o, err) = await CallAsync("files/create_folder_v2", new JsonObject { ["path"] = Child(parentId, name), ["autorename"] = false }, ct);
        if (o?["metadata"] is { } m) return Item(m) with { IsFolder = true };
        if (err != null && err.Contains("conflict", StringComparison.Ordinal)) // existe déjà : on le reprend
            return (await ListAsync(parentId, ct)).First(i => i.IsFolder && string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));
        throw new CloudException("Dropbox : dossier non créé (" + err + ")");
    }

    public override async Task<CloudItem?> StatAsync(string fileId, CancellationToken ct = default)
    {
        var (o, err) = await CallAsync("files/get_metadata", new JsonObject { ["path"] = fileId }, ct);
        if (o == null)
        {
            if (err != null && err.Contains("not_found", StringComparison.Ordinal)) return null;
            throw new CloudException("Dropbox : " + err);
        }
        return o[".tag"]?.GetValue<string>() == "deleted" ? null : Item(o);
    }

    public override async Task<byte[]> DownloadAsync(string fileId, CancellationToken ct = default)
    {
        using var r = await SendAsync(() =>
        {
            var m = new HttpRequestMessage(HttpMethod.Post, Content + "files/download");
            m.Headers.TryAddWithoutValidation("Dropbox-API-Arg", Arg(new JsonObject { ["path"] = fileId }));
            return m;
        }, ct);
        if (!r.IsSuccessStatusCode) throw new CloudException($"Dropbox : téléchargement impossible ({(int)r.StatusCode})");
        return await r.Content.ReadAsByteArrayAsync(ct);
    }

    public override async Task<CloudItem> UploadAsync(string? folderId, string name, string? fileId, byte[] content, string? expectedRev, CancellationToken ct = default)
    {
        // Envoi en une fois (jusqu'à 150 Mo, bien au-delà d'un coffre). Avec une version attendue, Dropbox refuse
        // l'écriture si le fichier a changé entre-temps (mode « update »).
        JsonNode mode = expectedRev != null && fileId != null ? new JsonObject { [".tag"] = "update", ["update"] = expectedRev } : JsonValue.Create("overwrite")!;
        var arg = Arg(new JsonObject { ["path"] = fileId ?? Child(folderId, name), ["mode"] = mode, ["autorename"] = false, ["mute"] = true });
        using var r = await SendAsync(() =>
        {
            var m = new HttpRequestMessage(HttpMethod.Post, Content + "files/upload") { Content = new ByteArrayContent(content) };
            m.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            m.Headers.TryAddWithoutValidation("Dropbox-API-Arg", arg);
            return m;
        }, ct);
        var text = await r.Content.ReadAsStringAsync(ct);
        if (r.StatusCode == HttpStatusCode.Conflict)
        {
            var summary = JsonNode.Parse(text)?["error_summary"]?.GetValue<string>() ?? "";
            if (summary.Contains("conflict", StringComparison.Ordinal)) throw new CloudConflictException();
            throw new CloudException("Dropbox : envoi impossible (" + summary + ")");
        }
        if (!r.IsSuccessStatusCode) throw new CloudException($"Dropbox : envoi impossible ({(int)r.StatusCode}) {Short(text)}");
        return Item(JsonNode.Parse(text)!);
    }

    /// <summary>
    /// Argument dans l'en-tête Dropbox-API-Arg : ASCII seulement. Le JSON de .NET échappe déjà les accents en \uXXXX ;
    /// on vérifie quand même qu'il ne reste aucun caractère hors ASCII.
    /// </summary>
    internal static string Arg(JsonObject o)
    {
        var s = o.ToJsonString();
        if (s.All(c => c < 0x80)) return s;
        var b = new StringBuilder(s.Length + 16);
        foreach (var c in s) b.Append(c < 0x80 ? c.ToString() : "\\u" + ((int)c).ToString("x4", CultureInfo.InvariantCulture));
        return b.ToString();
    }
}

/* =============================== WebDAV (0.3.1) =============================== */

/// <summary>
/// N'importe quel serveur WebDAV (Nextcloud, ownCloud, kDrive, pCloud, Koofr, Synology, QNAP…) : adresse, identifiant et
/// mot de passe d'application, gardés chiffrés par Windows comme les jetons des autres services. Les identifiants des
/// fichiers sont leurs adresses complètes ; la version est l'ETag.
/// </summary>
public sealed class WebDavStore(HttpClient http, CloudToken token) : CloudStoreBase(http, token)
{
    private static readonly XNamespace Dav = "DAV:";
    private static readonly HttpMethod Propfind = new("PROPFIND");
    private static readonly HttpMethod Mkcol = new("MKCOL");
    private const string PropBody = "<?xml version=\"1.0\" encoding=\"utf-8\"?><d:propfind xmlns:d=\"DAV:\"><d:prop><d:resourcetype/><d:getetag/><d:getlastmodified/><d:getcontentlength/><d:displayname/></d:prop></d:propfind>";
    public override string Provider => "WebDAV";

    /// <summary>Adresse de base, toujours terminée par « / ».</summary>
    private Uri Base => new(Normalize(Token.Server ?? throw new CloudException("WebDAV : adresse du serveur manquante", reconnect: true)));

    /// <summary>
    /// Adresse acceptée : https, ou http seulement vers ce PC ou le réseau local (NAS) — sinon le mot de passe circulerait
    /// en clair sur Internet. Retourne null si elle est valide, sinon la raison.
    /// </summary>
    public static string? Check(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http")) return "address";
        if (u.Scheme == "http" && !IsLocal(u)) return "http";
        return null;
    }

    public static string Normalize(string url) { url = url.Trim(); return url.EndsWith('/') ? url : url + "/"; }

    private static bool IsLocal(Uri u)
    {
        if (u.IsLoopback || u.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || !u.Host.Contains('.')) return true;
        if (!IPAddress.TryParse(u.Host.Trim('[', ']'), out var ip)) return false;
        if (ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal) return true;
        var b = ip.GetAddressBytes();
        return b.Length == 4 && (b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254));
    }

    protected override Task<CloudToken?> RefreshAsync(CancellationToken ct) => Task.FromResult<CloudToken?>(null); // pas de jeton à renouveler

    protected override void Authorize(HttpRequestMessage req) =>
        req.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes((Token.User ?? "") + ":" + Token.Access)));

    private Uri Target(string? id)
    {
        if (id == null) return Base;
        var u = new Uri(id);
        if (!string.Equals(u.Scheme, Base.Scheme, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(u.Host, Base.Host, StringComparison.OrdinalIgnoreCase)
            || u.Port != Base.Port)
            throw new CloudException("WebDAV : adresse hors origine refusée");
        return u;
    }

    private HttpRequestMessage Find(Uri url, int depth)
    {
        var m = new HttpRequestMessage(Propfind, url) { Content = new StringContent(PropBody, Encoding.UTF8, "application/xml") };
        m.Headers.TryAddWithoutValidation("Depth", depth.ToString(CultureInfo.InvariantCulture));
        return m;
    }

    /// <summary>Lit une réponse 207 Multi-Status : une entrée par fichier ou dossier, avec son adresse complète.</summary>
    internal static List<CloudItem> Parse(string xml, Uri requestUrl)
    {
        var list = new List<CloudItem>();
        foreach (var resp in XDocument.Parse(xml).Descendants(Dav + "response"))
        {
            var href = resp.Element(Dav + "href")?.Value.Trim();
            if (string.IsNullOrEmpty(href)) continue;
            var url = new Uri(requestUrl, href);
            // Même origine uniquement : un href hors schéma/hôte/port ferait suivre l'auth Basic ailleurs (SSRF).
            if (!string.Equals(url.Scheme, requestUrl.Scheme, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(url.Host, requestUrl.Host, StringComparison.OrdinalIgnoreCase)
                || url.Port != requestUrl.Port) continue;
            var prop = resp.Elements(Dav + "propstat")
                .Where(ps => ps.Element(Dav + "status")?.Value.Contains(" 200", StringComparison.Ordinal) != false)
                .Select(ps => ps.Element(Dav + "prop")).FirstOrDefault(p => p != null);
            var folder = prop?.Element(Dav + "resourcetype")?.Element(Dav + "collection") != null;
            var path = Uri.UnescapeDataString(url.AbsolutePath).TrimEnd('/');
            var name = prop?.Element(Dav + "displayname")?.Value is { Length: > 0 } dn ? dn : path[(path.LastIndexOf('/') + 1)..];
            var etag = prop?.Element(Dav + "getetag")?.Value ?? "";
            var modified = DateTime.TryParse(prop?.Element(Dav + "getlastmodified")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : DateTime.MinValue;
            var size = long.TryParse(prop?.Element(Dav + "getcontentlength")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l) ? l : 0;
            list.Add(new CloudItem(url.AbsoluteUri, name, folder, etag, modified, size));
        }
        return list;
    }

    private static bool Same(Uri a, Uri b) => string.Equals(Uri.UnescapeDataString(a.AbsolutePath).TrimEnd('/'), Uri.UnescapeDataString(b.AbsolutePath).TrimEnd('/'), StringComparison.Ordinal);

    private async Task<List<CloudItem>?> PropfindAsync(Uri url, int depth, CancellationToken ct)
    {
        using var r = await SendAsync(() => Find(url, depth), ct);
        if (r.StatusCode == HttpStatusCode.NotFound) return null;
        var text = await r.Content.ReadAsStringAsync(ct);
        if ((int)r.StatusCode != 207 && !r.IsSuccessStatusCode) throw new CloudException($"WebDAV : {(int)r.StatusCode} {Short(text)}");
        try { return Parse(text, url); }
        catch (System.Xml.XmlException) { throw new CloudException("WebDAV : réponse illisible. Vérifie l'adresse du serveur."); }
    }

    public override async Task<string> AccountAsync(CancellationToken ct = default)
    {
        // Sert aussi de test de connexion : le dossier de départ doit exister et le mot de passe être accepté.
        if (await PropfindAsync(Base, 0, ct) == null) throw new CloudException("WebDAV : dossier introuvable à cette adresse");
        return (Token.User ?? "") + "@" + Base.Host;
    }

    public override async Task<IReadOnlyList<CloudItem>> ListAsync(string? folderId, CancellationToken ct = default)
    {
        var url = Target(folderId);
        var all = await PropfindAsync(url, 1, ct) ?? throw new CloudException("WebDAV : dossier introuvable");
        return all.Where(i => !Same(new Uri(i.Id), url)).ToList(); // la première entrée est le dossier lui-même
    }

    public override async Task<CloudItem> CreateFolderAsync(string? parentId, string name, CancellationToken ct = default)
    {
        var url = new Uri(Target(parentId), Uri.EscapeDataString(name) + "/");
        using (var r = await SendAsync(() => new HttpRequestMessage(Mkcol, url), ct))
        {
            // 405 : le dossier existe déjà, on le reprend.
            if (!r.IsSuccessStatusCode && r.StatusCode != HttpStatusCode.MethodNotAllowed)
                throw new CloudException($"WebDAV : dossier non créé ({(int)r.StatusCode})");
        }
        return (await PropfindAsync(url, 0, ct))?.FirstOrDefault() ?? new CloudItem(url.AbsoluteUri, name, true, "", DateTime.UtcNow, 0);
    }

    public override async Task<CloudItem?> StatAsync(string fileId, CancellationToken ct = default) =>
        (await PropfindAsync(Target(fileId), 0, ct))?.FirstOrDefault();

    public override async Task<byte[]> DownloadAsync(string fileId, CancellationToken ct = default)
    {
        using var r = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, Target(fileId)), ct);
        if (!r.IsSuccessStatusCode) throw new CloudException($"WebDAV : téléchargement impossible ({(int)r.StatusCode})");
        return await r.Content.ReadAsByteArrayAsync(ct);
    }

    public override async Task<CloudItem> UploadAsync(string? folderId, string name, string? fileId, byte[] content, string? expectedRev, CancellationToken ct = default)
    {
        var url = fileId != null ? Target(fileId) : new Uri(Target(folderId), Uri.EscapeDataString(name));
        // ETag faible (W/"…") : If-Match le refuserait toujours ; contrôle juste avant l'envoi, comme pour Google Drive.
        var weak = expectedRev?.StartsWith("W/", StringComparison.Ordinal) == true;
        if (weak && fileId != null && await StatAsync(fileId, ct) is { } now && now.Rev != expectedRev) throw new CloudConflictException();
        using (var r = await SendAsync(() =>
        {
            var m = new HttpRequestMessage(HttpMethod.Put, url) { Content = new ByteArrayContent(content) };
            m.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            // Écriture conditionnelle : refusée (412) si un autre appareil a modifié le fichier depuis la dernière lecture.
            if (expectedRev is { Length: > 0 } && !weak) m.Headers.TryAddWithoutValidation("If-Match", expectedRev);
            return m;
        }, ct))
        {
            if (r.StatusCode == HttpStatusCode.PreconditionFailed) throw new CloudConflictException();
            if (!r.IsSuccessStatusCode) throw new CloudException($"WebDAV : envoi impossible ({(int)r.StatusCode})");
        }
        return await StatAsync(url.AbsoluteUri, ct) ?? throw new CloudException("WebDAV : fichier envoyé introuvable");
    }
}
