using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Asukey.Core.Model;
using Asukey.Core.Sync;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>Service cloud en mémoire : versions, contrôle de version, dossiers.</summary>
internal sealed class MemoryCloud : ICloudStore
{
    private readonly Dictionary<string, (string Name, string? Parent, bool Folder, byte[] Data, int Version)> _items = [];
    private int _next;
    public string Provider => "Mémoire";
    public int Uploads { get; private set; }
    public Task<string> AccountAsync(CancellationToken ct = default) => Task.FromResult("moi@exemple.fr");
    private CloudItem Item(string id) { var x = _items[id]; return new CloudItem(id, x.Name, x.Folder, "v" + x.Version, DateTime.UtcNow, x.Data.Length); }
    public Task<IReadOnlyList<CloudItem>> ListAsync(string? folderId, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<CloudItem>>([.. _items.Where(i => i.Value.Parent == folderId).Select(i => Item(i.Key))]);
    public Task<CloudItem> CreateFolderAsync(string? parentId, string name, CancellationToken ct = default)
    {
        var e = _items.FirstOrDefault(i => i.Value.Folder && i.Value.Parent == parentId && i.Value.Name == name);
        if (e.Key != null) return Task.FromResult(Item(e.Key));
        var id = "d" + ++_next; _items[id] = (name, parentId, true, [], 1); return Task.FromResult(Item(id));
    }
    public Task<CloudItem?> StatAsync(string fileId, CancellationToken ct = default) => Task.FromResult(_items.ContainsKey(fileId) ? Item(fileId) : null);
    public Task<byte[]> DownloadAsync(string fileId, CancellationToken ct = default) => Task.FromResult(_items[fileId].Data);
    public Task<CloudItem> UploadAsync(string? folderId, string name, string? fileId, byte[] content, string? expectedRev, CancellationToken ct = default)
    {
        Uploads++;
        if (fileId == null) { var same = _items.FirstOrDefault(i => !i.Value.Folder && i.Value.Parent == folderId && i.Value.Name == name); fileId = same.Key; }
        if (fileId != null && _items.TryGetValue(fileId, out var cur))
        {
            if (expectedRev != null && "v" + cur.Version != expectedRev) throw new CloudConflictException();
            _items[fileId] = (cur.Name, cur.Parent, false, content, cur.Version + 1);
        }
        else { fileId = "f" + ++_next; _items[fileId] = (name, folderId, false, content, 1); }
        return Task.FromResult(Item(fileId));
    }
    public void Delete(string id) => _items.Remove(id);
}

public static class V0151CloudTests
{
    private static CloudLink Link(string folder) => new() { Provider = "onedrive", FolderId = folder, FileName = "Coffre.vault" };

    [Test("Synchro cloud directe : deux appareils, modifications des deux côtés fusionnées")]
    public static async Task TwoDevices()
    {
        var cloud = new MemoryCloud();
        var folder = (await cloud.CreateFolderAsync(null, "Coffre")).Id;
        var pathA = Path.Combine(Tmp.Dir(), "Coffre.vault"); var pathB = Path.Combine(Tmp.Dir(), "Coffre.vault");
        using var a = VaultSession.Create(pathA, Tmp.Pw, new Profile { FirstName = "A" });
        var it = a.NewItem(Categories.Login); it.Title = "Depuis A"; a.Upsert(it);
        var syncA = new CloudSync(cloud, Link(folder));
        var r = await syncA.SyncAsync(a);
        Assert.True(r.Uploaded && syncA.Link.FileId != null, "premier envoi");

        // Appareil B : retrouve le coffre dans le dossier, le télécharge, l'ouvre avec le même mot de passe.
        var syncB = new CloudSync(cloud, Link(folder));
        var found = await syncB.FindExistingAsync();
        Assert.True(found != null, "coffre trouvé dans le dossier");
        await syncB.DownloadToAsync(found!, pathB);
        using var b = await VaultSession.OpenAsync(pathB, Tmp.Pw);
        Assert.Equal("Depuis A", b.Items.Single(i => i.IsActive).Title, "même contenu");

        var itB = b.NewItem(Categories.Note); itB.Title = "Depuis B"; b.Upsert(itB);
        await syncB.SyncAsync(b); // B envoie
        var itA2 = a.NewItem(Categories.Note); itA2.Title = "Encore A"; a.Upsert(itA2);
        var rA = await syncA.SyncAsync(a); // A : télécharge, fusionne, renvoie
        Assert.True(rA.Downloaded && rA.Uploaded, "A fusionne puis renvoie");
        Assert.Equal(3, a.Items.Count(i => i.IsActive), "A voit les éléments de B");
        await syncB.SyncAsync(b);
        Assert.Equal(3, b.Items.Count(i => i.IsActive), "B voit les éléments de A");
        var uploads = cloud.Uploads;
        await syncA.SyncAsync(a); await syncB.SyncAsync(b);
        Assert.Equal(uploads, cloud.Uploads, "plus rien à envoyer : pas d'aller-retour sans fin");
    }

    [Test("Synchro cloud directe : conflit de version, fusion puis nouvel envoi")]
    public static async Task Conflict()
    {
        var cloud = new MemoryCloud();
        var folder = (await cloud.CreateFolderAsync(null, "Coffre")).Id;
        var pathA = Path.Combine(Tmp.Dir(), "Coffre.vault"); var pathB = Path.Combine(Tmp.Dir(), "Coffre.vault");
        using var a = VaultSession.Create(pathA, Tmp.Pw, null);
        var syncA = new CloudSync(cloud, Link(folder)); await syncA.SyncAsync(a);
        var syncB = new CloudSync(cloud, Link(folder)); await syncB.DownloadToAsync((await syncB.FindExistingAsync())!, pathB);
        using var b = await VaultSession.OpenAsync(pathB, Tmp.Pw);
        var x = a.NewItem(Categories.Note); x.Title = "A1"; a.Upsert(x);
        var y = b.NewItem(Categories.Note); y.Title = "B1"; b.Upsert(y);
        await syncB.SyncAsync(b);
        // A croit connaître la dernière version : son envoi est refusé, il refusionne puis renvoie.
        await syncA.SyncAsync(a);
        await syncB.SyncAsync(b);
        Assert.Equal(2, a.Items.Count(i => i.IsActive), "A : les deux éléments");
        Assert.Equal(2, b.Items.Count(i => i.IsActive), "B : les deux éléments");
    }

    [Test("Synchro cloud directe : avant le déverrouillage, version distante récupérée ; pièces jointes copiées")]
    public static async Task PullAndAttachments()
    {
        var cloud = new MemoryCloud();
        var folder = (await cloud.CreateFolderAsync(null, "Coffre")).Id;
        var pathA = Path.Combine(Tmp.Dir(), "Coffre.vault"); var pathB = Path.Combine(Tmp.Dir(), "Coffre.vault");
        var syncA = new CloudSync(cloud, Link(folder));
        var syncB = new CloudSync(cloud, Link(folder));
        string itemId;
        using (var a = VaultSession.Create(pathA, Tmp.Pw, null))
        {
            await syncA.SyncAsync(a);
            await syncB.DownloadToAsync((await syncB.FindExistingAsync())!, pathB);
            var it = a.NewItem(Categories.Document); it.Title = "Contrat"; a.Upsert(it); itemId = it.Id;
            a.AddAttachment(itemId, "contrat.pdf", "PDF secret"u8);
            var r = await syncA.SyncAsync(a);
            Assert.Equal(1, r.AttachmentsUp, "pièce jointe envoyée");
        }
        // B verrouillé, fichier local inchangé : la nouvelle version remplace le fichier avant l'ouverture.
        Assert.True(await syncB.PullBeforeUnlockAsync(pathB), "version distante récupérée");
        using var b = await VaultSession.OpenAsync(pathB, Tmp.Pw);
        var rb = await syncB.SyncAsync(b);
        Assert.Equal(1, rb.AttachmentsDown, "pièce jointe téléchargée");
        Assert.Equal("PDF secret", Encoding.UTF8.GetString(b.ReadAttachment(itemId, b.Get(itemId)!.Attachments![0].Id)), "pièce jointe lisible sur B");
    }

    [Test("Synchro cloud directe : un autre coffre dans le dossier est refusé")]
    public static async Task OtherVaultRefused()
    {
        var cloud = new MemoryCloud();
        var folder = (await cloud.CreateFolderAsync(null, "Coffre")).Id;
        using var a = VaultSession.Create(Path.Combine(Tmp.Dir(), "Coffre.vault"), Tmp.Pw, null);
        using var other = VaultSession.Create(Path.Combine(Tmp.Dir(), "Coffre.vault"), Tmp.Pw, null);
        await new CloudSync(cloud, Link(folder)).SyncAsync(other);
        var syncA = new CloudSync(cloud, Link(folder)) { };
        syncA.Link.FileId = (await syncA.FindExistingAsync())!.Id; syncA.Link.Rev = "v0";
        var e = await Assert.ThrowsAsync<VaultException>(() => syncA.SyncAsync(a), "autre coffre");
        Assert.Equal("SYNC_OTHER", e.Code, "message clair");
    }

    /* ---------- Requêtes HTTP de chaque service (serveur simulé) ---------- */

    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<string> Seen { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Seen.Add($"{request.Method} {request.RequestUri} {request.Headers.Authorization} {(request.Headers.TryGetValues("If-Match", out var v) ? "If-Match:" + v.First() : "")}");
            return Task.FromResult(answer(request));
        }
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    [Test("OneDrive : envoi avec If-Match, 412 → conflit, jeton renouvelé après un 401")]
    public static async Task OneDriveRequests()
    {
        var expired = true;
        var fake = new Fake(req =>
        {
            var u = req.RequestUri!.ToString();
            if (u.StartsWith(OneDriveStore.TokenUrl, StringComparison.Ordinal)) return Json("""{"access_token":"neuf","refresh_token":"r2","expires_in":3600}""");
            if (req.Headers.Authorization?.Parameter == "vieux" && expired) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            if (req.Method == HttpMethod.Put && req.Headers.TryGetValues("If-Match", out var m) && m.First() == "\"ancien\"") return new HttpResponseMessage(HttpStatusCode.PreconditionFailed);
            if (req.Method == HttpMethod.Put) return Json("""{"id":"F1","name":"Coffre.vault","eTag":"\"e2\"","file":{},"size":3,"lastModifiedDateTime":"2026-11-16T12:00:00Z"}""");
            return Json("""{"value":[{"id":"D1","name":"Coffre","folder":{},"eTag":"x"}]}""");
        });
        var token = new CloudToken { Access = "vieux", Refresh = "r1", ExpiresUtc = DateTime.UtcNow.AddHours(1) };
        var store = new OneDriveStore(new HttpClient(fake), token);
        CloudToken? saved = null; store.TokenChanged += t => saved = t;
        var list = await store.ListAsync(null);
        Assert.True(list.Single().IsFolder && list[0].Name == "Coffre", "liste du dossier racine");
        Assert.True(saved?.Access == "neuf" && saved.Refresh == "r2", "jeton renouvelé et enregistré");
        var up = await store.UploadAsync("D1", "Coffre.vault", null, [1, 2, 3], null);
        Assert.Equal("\"e2\"", up.Rev, "version renvoyée (eTag)");
        Assert.True(fake.Seen.Any(s => s.Contains("/items/D1:/Coffre.vault:/content", StringComparison.Ordinal)), "envoi par chemin dans le dossier choisi");
        await Assert.ThrowsAsync<CloudConflictException>(() => store.UploadAsync("D1", "Coffre.vault", "F1", [1], "\"ancien\""), "412 → conflit");
    }

    [Test("Google Drive : dossiers, versions, erreurs")]
    public static async Task GoogleRequests()
    {
        var g = new Fake(req =>
        {
            var u = req.RequestUri!.ToString();
            if (u.Contains("/files/F9?fields", StringComparison.Ordinal)) return Json("""{"id":"F9","name":"Coffre.vault","mimeType":"application/octet-stream","version":"8"}""");
            if (u.Contains("files?q=", StringComparison.Ordinal)) return Json("""{"files":[{"id":"G1","name":"Coffre","mimeType":"application/vnd.google-apps.folder","version":"1"}]}""");
            return Json("""{"id":"F9","name":"Coffre.vault","version":"9"}""");
        });
        var gs = new GoogleDriveStore(new HttpClient(g), new CloudToken { Access = "a" });
        Assert.True((await gs.ListAsync(null)).Single().IsFolder, "Google : dossier reconnu");
        Assert.True(Uri.UnescapeDataString(g.Seen[0]).Contains("'root' in parents", StringComparison.Ordinal), "Google : requête du dossier racine");
        await Assert.ThrowsAsync<CloudConflictException>(() => gs.UploadAsync("G1", "Coffre.vault", "F9", [1], "7"), "Google : version changée → conflit");
        Assert.Equal("9", (await gs.UploadAsync("G1", "Coffre.vault", "F9", [1], "8")).Rev, "Google : nouvelle version");

    }

    [Test("Connexion : adresse d'autorisation avec PKCE et retour du navigateur sur localhost")]
    public static async Task OAuthLoopback()
    {
        var p = CloudOAuth.Begin("onedrive");
        Assert.True(p.Url.Contains("code_challenge_method=S256", StringComparison.Ordinal) && p.Url.Contains("state=" + p.State, StringComparison.Ordinal), "PKCE et état");
        var wait = CloudOAuth.WaitForRedirectAsync(p.State, CancellationToken.None);
        await Task.Delay(200);
        using var http = new HttpClient();
        var other = await http.GetStringAsync(new Uri($"http://127.0.0.1:{CloudOAuth.Port}/favicon.ico")); // ignorée
        Assert.False(wait.IsCompleted, "requête étrangère ignorée");
        var page = await http.GetStringAsync(new Uri($"http://127.0.0.1:{CloudOAuth.Port}/?code=ABC&state={p.State}"));
        var q = await wait;
        Assert.Equal("ABC", q["code"], "code reçu");
        Assert.True(page.Contains("asukey est connecté", StringComparison.Ordinal), "page de confirmation");
        Assert.True(other.Length > 0, "réponse à la requête ignorée");
    }
}
