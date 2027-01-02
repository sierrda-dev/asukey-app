using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace Asukey.Core.Sync;

/// <summary>Fichier ou dossier d'un service cloud. <see cref="Rev"/> change à chaque modification (eTag, version, empreinte).</summary>
public sealed record CloudItem(string Id, string Name, bool IsFolder, string Rev, DateTime Modified, long Size);

/// <summary>La version distante a changé depuis la dernière lecture : fusionner puis réessayer.</summary>
public sealed class CloudConflictException() : Exception("Le fichier a été modifié par un autre appareil");

/// <summary>Erreur d'un service cloud (refus, compte déconnecté, quota…).</summary>
public sealed class CloudException(string message, bool reconnect = false) : Exception(message)
{
    /// <summary>Vrai si l'autorisation a été retirée ou a expiré : il faut se reconnecter au compte.</summary>
    public bool Reconnect { get; } = reconnect;
}

/// <summary>Jetons d'accès d'un compte (gardés chiffrés par Windows sur l'appareil, jamais dans le coffre).</summary>
public sealed class CloudToken
{
    public string Access { get; set; } = "";
    public string? Refresh { get; set; }
    public DateTime ExpiresUtc { get; set; } = DateTime.MaxValue;
    // WebDAV (0.3.1) : adresse du serveur et identifiant ; Access porte alors le mot de passe d'application.
    public string? Server { get; set; }
    public string? User { get; set; }

    public string ToJson() => new JsonObject
    {
        ["access"] = Access, ["refresh"] = Refresh, ["expires"] = ExpiresUtc == DateTime.MaxValue ? null : ExpiresUtc.ToString("O", CultureInfo.InvariantCulture),
        ["server"] = Server, ["user"] = User,
    }.ToJsonString();

    public static CloudToken FromJson(string json)
    {
        var o = JsonNode.Parse(json)!.AsObject();
        return new CloudToken
        {
            Access = o["access"]?.GetValue<string>() ?? "", Refresh = o["refresh"]?.GetValue<string>(),
            ExpiresUtc = o["expires"]?.GetValue<string>() is { } e ? DateTime.Parse(e, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind) : DateTime.MaxValue,
            Server = o["server"]?.GetValue<string>(), User = o["user"]?.GetValue<string>(),
        };
    }
}

/// <summary>Accès à un service cloud : parcourir les dossiers, lire et écrire un fichier.</summary>
public interface ICloudStore
{
    string Provider { get; }
    /// <summary>Nom du compte (e-mail ou nom affiché).</summary>
    Task<string> AccountAsync(CancellationToken ct = default);
    /// <summary>Contenu d'un dossier (null : dossier racine).</summary>
    Task<IReadOnlyList<CloudItem>> ListAsync(string? folderId, CancellationToken ct = default);
    Task<CloudItem> CreateFolderAsync(string? parentId, string name, CancellationToken ct = default);
    /// <summary>État d'un fichier ; null s'il a été supprimé.</summary>
    Task<CloudItem?> StatAsync(string fileId, CancellationToken ct = default);
    Task<byte[]> DownloadAsync(string fileId, CancellationToken ct = default);
    /// <summary>
    /// Crée ou remplace un fichier. Avec <paramref name="expectedRev"/>, lève <see cref="CloudConflictException"/> si le
    /// fichier distant a changé entre-temps (un autre appareil a écrit).
    /// </summary>
    Task<CloudItem> UploadAsync(string? folderId, string name, string? fileId, byte[] content, string? expectedRev, CancellationToken ct = default);
}

/// <summary>Base commune : jeton porteur, renouvellement automatique, erreurs lisibles.</summary>
public abstract class CloudStoreBase(HttpClient http, CloudToken token) : ICloudStore
{
    protected HttpClient Http { get; } = http;
    public CloudToken Token { get; } = token;
    /// <summary>Le jeton a été renouvelé : à enregistrer.</summary>
    public event Action<CloudToken>? TokenChanged;
    public abstract string Provider { get; }

    protected abstract Task<CloudToken?> RefreshAsync(CancellationToken ct);

    /// <summary>Autorisation de chaque requête : jeton porteur (OAuth) ; WebDAV la remplace par l'authentification Basic.</summary>
    protected virtual void Authorize(HttpRequestMessage req) => req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token.Access);

    private async Task EnsureFreshAsync(CancellationToken ct)
    {
        if (Token.Refresh == null || DateTime.UtcNow < Token.ExpiresUtc.AddMinutes(-2)) return;
        await RenewAsync(ct);
    }

    private async Task RenewAsync(CancellationToken ct)
    {
        var t = await RefreshAsync(ct) ?? throw new CloudException("Connexion expirée : reconnecte ton compte", reconnect: true);
        Token.Access = t.Access; Token.ExpiresUtc = t.ExpiresUtc;
        if (t.Refresh != null) Token.Refresh = t.Refresh;
        TokenChanged?.Invoke(Token);
    }

    /// <summary>Envoie la requête avec le jeton ; renouvelle le jeton et réessaie une fois après un 401.</summary>
    protected async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> make, CancellationToken ct, bool auth = true)
    {
        await EnsureFreshAsync(ct);
        for (var attempt = 0; ; attempt++)
        {
            var req = make();
            if (auth) Authorize(req);
            var r = await Http.SendAsync(req, ct);
            if (r.StatusCode == HttpStatusCode.Unauthorized && attempt == 0 && auth && Token.Refresh != null) { r.Dispose(); await RenewAsync(ct); continue; }
            if (r.StatusCode == HttpStatusCode.Unauthorized) { r.Dispose(); throw new CloudException("Connexion refusée par " + Provider + " : reconnecte ton compte", reconnect: true); }
            return r;
        }
    }

    protected async Task<JsonObject> JsonAsync(Func<HttpRequestMessage> make, CancellationToken ct)
    {
        using var r = await SendAsync(make, ct);
        var text = await r.Content.ReadAsStringAsync(ct);
        if (!r.IsSuccessStatusCode) throw new CloudException($"{Provider} : {(int)r.StatusCode} {Short(text)}");
        return JsonNode.Parse(text)?.AsObject() ?? throw new CloudException(Provider + " : réponse vide");
    }

    protected static string Short(string s) => s.Length > 200 ? s[..200] + "…" : s;
    protected static string Esc(string s) => Uri.EscapeDataString(s);
    protected static DateTime Date(string? s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d : DateTime.MinValue;

    public abstract Task<string> AccountAsync(CancellationToken ct = default);
    public abstract Task<IReadOnlyList<CloudItem>> ListAsync(string? folderId, CancellationToken ct = default);
    public abstract Task<CloudItem> CreateFolderAsync(string? parentId, string name, CancellationToken ct = default);
    public abstract Task<CloudItem?> StatAsync(string fileId, CancellationToken ct = default);
    public abstract Task<byte[]> DownloadAsync(string fileId, CancellationToken ct = default);
    public abstract Task<CloudItem> UploadAsync(string? folderId, string name, string? fileId, byte[] content, string? expectedRev, CancellationToken ct = default);

    /// <summary>Échange d'un code d'autorisation ou renouvellement (formulaire OAuth 2.0).</summary>
    protected static async Task<CloudToken?> TokenRequestAsync(HttpClient http, string url, Dictionary<string, string> form, CancellationToken ct)
    {
        using var r = await http.PostAsync(new Uri(url), new FormUrlEncodedContent(form), ct);
        var text = await r.Content.ReadAsStringAsync(ct);
        if (!r.IsSuccessStatusCode) return null;
        var o = JsonNode.Parse(text)!.AsObject();
        var access = o["access_token"]?.GetValue<string>();
        if (access == null) return null;
        var expires = o["expires_in"] is JsonValue v && v.TryGetValue<int>(out var s) ? DateTime.UtcNow.AddSeconds(s) : DateTime.MaxValue;
        return new CloudToken { Access = access, Refresh = o["refresh_token"]?.GetValue<string>(), ExpiresUtc = expires };
    }
}

/* =============================== OneDrive (Microsoft Graph) =============================== */

public sealed class OneDriveStore(HttpClient http, CloudToken token) : CloudStoreBase(http, token)
{
    public const string Api = "https://graph.microsoft.com/v1.0/me/drive/";
    public const string AuthUrl = "https://login.microsoftonline.com/common/oauth2/v2.0/authorize";
    public const string TokenUrl = "https://login.microsoftonline.com/common/oauth2/v2.0/token";
    public const string Scope = "Files.ReadWrite offline_access";
    private const string Select = "$select=id,name,folder,file,eTag,lastModifiedDateTime,size";
    public override string Provider => "OneDrive";

    protected override Task<CloudToken?> RefreshAsync(CancellationToken ct) => TokenRequestAsync(Http, TokenUrl, new()
    {
        ["client_id"] = CloudApps.OneDriveClientId, ["grant_type"] = "refresh_token", ["refresh_token"] = Token.Refresh!, ["scope"] = Scope,
    }, ct);

    private static CloudItem Item(JsonNode n) => new(n["id"]!.GetValue<string>(), n["name"]?.GetValue<string>() ?? "", n["folder"] != null,
        n["eTag"]?.GetValue<string>() ?? "", Date(n["lastModifiedDateTime"]?.GetValue<string>()), n["size"]?.GetValue<long>() ?? 0);

    private static string Node(string? id) => "items/" + Esc(id ?? "root");

    public override async Task<string> AccountAsync(CancellationToken ct = default)
    {
        var o = await JsonAsync(() => new HttpRequestMessage(HttpMethod.Get, Api + "?$select=owner"), ct);
        var u = o["owner"]?["user"];
        return u?["email"]?.GetValue<string>() ?? u?["displayName"]?.GetValue<string>() ?? "OneDrive";
    }

    public override async Task<IReadOnlyList<CloudItem>> ListAsync(string? folderId, CancellationToken ct = default)
    {
        var list = new List<CloudItem>();
        var url = Api + Node(folderId) + "/children?" + Select + "&$top=200";
        while (url != null)
        {
            var u = url;
            var o = await JsonAsync(() => new HttpRequestMessage(HttpMethod.Get, u), ct);
            foreach (var n in o["value"]?.AsArray() ?? []) list.Add(Item(n!));
            var next = o["@odata.nextLink"]?.GetValue<string>();
            url = next != null && Uri.TryCreate(next, UriKind.Absolute, out var nu)
                && nu.Scheme == Uri.UriSchemeHttps && nu.Host.Equals("graph.microsoft.com", StringComparison.OrdinalIgnoreCase)
                ? next : null;
        }
        return list;
    }

    public override async Task<CloudItem> CreateFolderAsync(string? parentId, string name, CancellationToken ct = default)
    {
        var body = new JsonObject { ["name"] = name, ["folder"] = new JsonObject(), ["@microsoft.graph.conflictBehavior"] = "fail" }.ToJsonString();
        using var r = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, Api + Node(parentId) + "/children") { Content = new StringContent(body, Encoding.UTF8, "application/json") }, ct);
        var text = await r.Content.ReadAsStringAsync(ct);
        if (r.StatusCode == HttpStatusCode.Conflict) // existe déjà : on le reprend
            return (await ListAsync(parentId, ct)).First(i => i.IsFolder && string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));
        if (!r.IsSuccessStatusCode) throw new CloudException($"OneDrive : {(int)r.StatusCode} {Short(text)}");
        return Item(JsonNode.Parse(text)!);
    }

    public override async Task<CloudItem?> StatAsync(string fileId, CancellationToken ct = default)
    {
        using var r = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, Api + Node(fileId) + "?" + Select), ct);
        if (r.StatusCode == HttpStatusCode.NotFound) return null;
        var text = await r.Content.ReadAsStringAsync(ct);
        if (!r.IsSuccessStatusCode) throw new CloudException($"OneDrive : {(int)r.StatusCode} {Short(text)}");
        return Item(JsonNode.Parse(text)!);
    }

    public override async Task<byte[]> DownloadAsync(string fileId, CancellationToken ct = default)
    {
        using var r = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, Api + Node(fileId) + "/content"), ct);
        if (!r.IsSuccessStatusCode) throw new CloudException($"OneDrive : téléchargement impossible ({(int)r.StatusCode})");
        return await r.Content.ReadAsByteArrayAsync(ct);
    }

    public override async Task<CloudItem> UploadAsync(string? folderId, string name, string? fileId, byte[] content, string? expectedRev, CancellationToken ct = default)
    {
        // Petits fichiers : un envoi ; au-delà de 4 Mo, session d'envoi par morceaux (exigé par OneDrive).
        var target = fileId != null ? Node(fileId) : Node(folderId) + ":/" + Esc(name) + ":";
        if (content.Length <= 4_000_000)
        {
            using var r = await SendAsync(() =>
            {
                var m = new HttpRequestMessage(HttpMethod.Put, Api + target + "/content") { Content = new ByteArrayContent(content) };
                if (expectedRev != null) m.Headers.TryAddWithoutValidation("If-Match", expectedRev);
                return m;
            }, ct);
            var text = await r.Content.ReadAsStringAsync(ct);
            if (r.StatusCode == HttpStatusCode.PreconditionFailed) throw new CloudConflictException();
            if (!r.IsSuccessStatusCode) throw new CloudException($"OneDrive : envoi impossible ({(int)r.StatusCode}) {Short(text)}");
            return Item(JsonNode.Parse(text)!);
        }
        var body = new JsonObject { ["item"] = new JsonObject { ["@microsoft.graph.conflictBehavior"] = "replace" } }.ToJsonString();
        var session = await JsonAsync(() =>
        {
            var m = new HttpRequestMessage(HttpMethod.Post, Api + target + "/createUploadSession") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (expectedRev != null) m.Headers.TryAddWithoutValidation("If-Match", expectedRev);
            return m;
        }, ct).ConfigureAwait(false);
        var uploadUrl = session["uploadUrl"]?.GetValue<string>() ?? throw new CloudException("OneDrive : session d'envoi refusée");
        const int chunk = 320 * 1024 * 20; // multiple de 320 Kio, comme l'exige OneDrive
        JsonNode? last = null;
        for (var pos = 0; pos < content.Length; pos += chunk)
        {
            var len = Math.Min(chunk, content.Length - pos);
            var part = new ByteArrayContent(content, pos, len);
            part.Headers.ContentRange = new ContentRangeHeaderValue(pos, pos + len - 1, content.Length);
            using var r = await Http.PutAsync(new Uri(uploadUrl), part, ct); // l'adresse de session porte déjà l'autorisation
            var text = await r.Content.ReadAsStringAsync(ct);
            if (r.StatusCode == HttpStatusCode.PreconditionFailed) throw new CloudConflictException();
            if (!r.IsSuccessStatusCode) throw new CloudException($"OneDrive : envoi impossible ({(int)r.StatusCode}) {Short(text)}");
            if (r.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created) last = JsonNode.Parse(text);
        }
        return Item(last ?? throw new CloudException("OneDrive : envoi incomplet"));
    }
}

/* =============================== Google Drive =============================== */

/// <summary>
/// Google Drive avec l'autorisation minimale « drive.file » : Coffre ne voit que les dossiers et fichiers qu'il a créés
/// lui-même (sur n'importe lequel de tes appareils), jamais le reste de ton Drive.
/// </summary>
public sealed class GoogleDriveStore(HttpClient http, CloudToken token) : CloudStoreBase(http, token)
{
    public const string Api = "https://www.googleapis.com/drive/v3/";
    public const string Upload = "https://www.googleapis.com/upload/drive/v3/files";
    public const string AuthUrl = "https://accounts.google.com/o/oauth2/v2/auth";
    public const string TokenUrl = "https://oauth2.googleapis.com/token";
    public const string Scope = "https://www.googleapis.com/auth/drive.file";
    private const string Fields = "id,name,mimeType,modifiedTime,version,size,trashed";
    private const string FolderMime = "application/vnd.google-apps.folder";
    public override string Provider => "Google Drive";

    protected override Task<CloudToken?> RefreshAsync(CancellationToken ct) => TokenRequestAsync(Http, TokenUrl, new()
    {
        ["client_id"] = CloudApps.GoogleClientId, ["client_secret"] = CloudApps.GoogleClientSecret, ["grant_type"] = "refresh_token", ["refresh_token"] = Token.Refresh!,
    }, ct);

    private static CloudItem Item(JsonNode n) => new(n["id"]!.GetValue<string>(), n["name"]?.GetValue<string>() ?? "", n["mimeType"]?.GetValue<string>() == FolderMime,
        n["version"]?.GetValue<string>() ?? "", Date(n["modifiedTime"]?.GetValue<string>()),
        n["size"]?.GetValue<string>() is { } s && long.TryParse(s, CultureInfo.InvariantCulture, out var l) ? l : 0);

    public override async Task<string> AccountAsync(CancellationToken ct = default)
    {
        var o = await JsonAsync(() => new HttpRequestMessage(HttpMethod.Get, Api + "about?fields=user(displayName,emailAddress)"), ct);
        return o["user"]?["emailAddress"]?.GetValue<string>() ?? o["user"]?["displayName"]?.GetValue<string>() ?? "Google Drive";
    }

    public override async Task<IReadOnlyList<CloudItem>> ListAsync(string? folderId, CancellationToken ct = default)
    {
        var list = new List<CloudItem>();
        string? page = null;
        do
        {
            var q = Esc($"'{(folderId ?? "root").Replace("'", "\\'", StringComparison.Ordinal)}' in parents and trashed = false");
            var url = Api + $"files?q={q}&fields=nextPageToken,files({Fields})&pageSize=200&spaces=drive" + (page != null ? "&pageToken=" + Esc(page) : "");
            var o = await JsonAsync(() => new HttpRequestMessage(HttpMethod.Get, url), ct);
            foreach (var n in o["files"]?.AsArray() ?? []) list.Add(Item(n!));
            page = o["nextPageToken"]?.GetValue<string>();
        } while (page != null);
        return list;
    }

    /// <summary>
    /// Tous les fichiers que asukey peut voir sur ce compte, où qu'ils soient (0.4.15). Avec « drive.file », ce sont
    /// les fichiers créés par asukey sur n'importe quel appareil ; leur dossier parent peut, lui, être invisible
    /// (créé avec l'app Google Drive), et le parcours depuis la racine ne les trouverait pas.
    /// </summary>
    public async Task<IReadOnlyList<(CloudItem Item, string? ParentId)>> FilesAsync(string nameSuffix, CancellationToken ct = default)
    {
        var list = new List<(CloudItem, string?)>();
        string? page = null;
        var pages = 0;
        do
        {
            var q = Esc($"trashed = false and mimeType != '{FolderMime}'");
            var url = Api + $"files?q={q}&fields=nextPageToken,files({Fields},parents)&pageSize=200&spaces=drive" + (page != null ? "&pageToken=" + Esc(page) : "");
            var o = await JsonAsync(() => new HttpRequestMessage(HttpMethod.Get, url), ct);
            foreach (var n in o["files"]?.AsArray() ?? [])
            {
                var item = Item(n!);
                if (item.Name.EndsWith(nameSuffix, StringComparison.OrdinalIgnoreCase))
                    list.Add((item, n!["parents"]?.AsArray().FirstOrDefault()?.GetValue<string>()));
            }
            page = o["nextPageToken"]?.GetValue<string>();
        } while (page != null && ++pages < 10);
        return list;
    }

    /// <summary>Nom d'un dossier, ou null s'il n'est pas visible par asukey.</summary>
    public async Task<string?> FolderNameAsync(string folderId, CancellationToken ct = default)
    {
        try { return (await StatAsync(folderId, ct))?.Name; }
        catch (CloudException) { return null; }
    }

    public override async Task<CloudItem> CreateFolderAsync(string? parentId, string name, CancellationToken ct = default)
    {
        var existing = (await ListAsync(parentId, ct)).FirstOrDefault(i => i.IsFolder && string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing != null) return existing;
        var body = new JsonObject { ["name"] = name, ["mimeType"] = FolderMime, ["parents"] = new JsonArray(parentId ?? "root") }.ToJsonString();
        return Item(await JsonAsync(() => new HttpRequestMessage(HttpMethod.Post, Api + "files?fields=" + Fields) { Content = new StringContent(body, Encoding.UTF8, "application/json") }, ct));
    }

    public override async Task<CloudItem?> StatAsync(string fileId, CancellationToken ct = default)
    {
        using var r = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, Api + "files/" + Esc(fileId) + "?fields=" + Fields), ct);
        if (r.StatusCode == HttpStatusCode.NotFound) return null;
        var text = await r.Content.ReadAsStringAsync(ct);
        if (!r.IsSuccessStatusCode) throw new CloudException($"Google Drive : {(int)r.StatusCode} {Short(text)}");
        var n = JsonNode.Parse(text)!;
        return n["trashed"]?.GetValue<bool>() == true ? null : Item(n);
    }

    public override async Task<byte[]> DownloadAsync(string fileId, CancellationToken ct = default)
    {
        using var r = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, Api + "files/" + Esc(fileId) + "?alt=media"), ct);
        if (!r.IsSuccessStatusCode) throw new CloudException($"Google Drive : téléchargement impossible ({(int)r.StatusCode})");
        return await r.Content.ReadAsByteArrayAsync(ct);
    }

    public override async Task<CloudItem> UploadAsync(string? folderId, string name, string? fileId, byte[] content, string? expectedRev, CancellationToken ct = default)
    {
        if (fileId != null)
        {
            // Google Drive ne vérifie pas la version à l'envoi : contrôle juste avant (fenêtre de quelques millisecondes).
            if (expectedRev != null && await StatAsync(fileId, ct) is { } now && now.Rev != expectedRev) throw new CloudConflictException();
            return Item(await JsonAsync(() => new HttpRequestMessage(HttpMethod.Patch, Upload + "/" + Esc(fileId) + "?uploadType=media&fields=" + Fields)
            { Content = new ByteArrayContent(content) }, ct));
        }
        var meta = new JsonObject { ["name"] = name, ["parents"] = new JsonArray(folderId ?? "root") }.ToJsonString();
        return Item(await JsonAsync(() =>
        {
            var multipart = new MultipartContent("related")
            {
                new StringContent(meta, Encoding.UTF8, "application/json"),
                new ByteArrayContent(content) { Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") } },
            };
            return new HttpRequestMessage(HttpMethod.Post, Upload + "?uploadType=multipart&fields=" + Fields) { Content = multipart };
        }, ct));
    }
}

