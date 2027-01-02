using System.Net;
using System.Text;
using Asukey.Core.Sync;
using Asukey.Core.Tools;

namespace Asukey.Tests;

/// <summary>0.3.1 : liste publique des sites qui acceptent les clés d'accès ; synchronisation Dropbox et WebDAV.</summary>
public static class V031Tests
{
    [Test("Clés d'accès : liste publique lue, domaines parents et supplémentaires trouvés, entrées douteuses ignorées")]
    public static void PasskeyDirectoryLookup()
    {
        const string json = """
        {
          "amazon.com": { "passwordless": "allowed", "documentation": "https://www.amazon.com/help/passkeys" },
          "example.org": { "mfa": "required", "additional-domains": ["example.net"], "url": "javascript:alert(1)" },
          "nothing.io": { "notes": "ni mfa ni passwordless" },
          "bad": 42
        }
        """;
        try
        {
            Assert.Equal(2, PasskeyDirectory.Load(json), "deux sites retenus");
            Assert.Equal("https://www.amazon.com/help/passkeys", PasskeyDirectory.ForUrl("https://www.amazon.com/ap/signin")?.Documentation, "sous-domaine → domaine");
            Assert.True(PasskeyDirectory.ForUrl("https://login.example.net") is { Mfa: true }, "domaine supplémentaire");
            Assert.Equal("https://example.org", PasskeyDirectory.ForUrl("https://example.org")?.Url, "adresse non https remplacée");
            Assert.True(PasskeyDirectory.ForUrl("https://nothing.io") == null, "site sans passkey ignoré");
            Assert.True(PasskeyDirectory.ForUrl("https://com") == null && PasskeyDirectory.ForUrl("") == null, "pas de domaine nu");
            Assert.Throws<System.Text.Json.JsonException>(() => PasskeyDirectory.Load("[1,"), "JSON illisible");
        }
        finally { PasskeyDirectory.Load("{}"); }
    }

    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Seen { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Seen.Add(request);
            return Task.FromResult(answer(request));
        }
    }

    private static HttpResponseMessage Body(string text, HttpStatusCode code = HttpStatusCode.OK, string type = "application/json") =>
        new(code) { Content = new StringContent(text, Encoding.UTF8, type) };

    [Test("Dropbox : chemins relatifs à un id, argument d'en-tête en ASCII, rev attendue → conflit")]
    public static async Task DropboxRequests()
    {
        var fake = new Fake(req =>
        {
            var u = req.RequestUri!.ToString();
            if (u.EndsWith("files/upload", StringComparison.Ordinal))
            {
                var arg = req.Headers.GetValues("Dropbox-API-Arg").First();
                return arg.Contains("\"r-old\"", StringComparison.Ordinal)
                    ? Body("""{"error_summary":"path/conflict/file/.."}""", HttpStatusCode.Conflict)
                    : Body("""{"id":"id:F1","name":"asukey.vault","rev":"r2","size":3,"server_modified":"2026-12-09T12:00:00Z"}""");
            }
            if (u.EndsWith("files/get_metadata", StringComparison.Ordinal)) return Body("""{"error_summary":"path/not_found/.."}""", HttpStatusCode.Conflict);
            return Body("""{"entries":[{".tag":"folder","id":"id:D1","name":"Coffre"},{".tag":"file","id":"id:F1","name":"asukey.vault","rev":"r1","size":3}],"has_more":false}""");
        });
        var store = new DropboxStore(new HttpClient(fake), new CloudToken { Access = "a" });
        var list = await store.ListAsync(null);
        Assert.True(list.Count == 2 && list[0].IsFolder && list[1].Rev == "r1", "dossier et fichier lus");
        var up = await store.UploadAsync("id:D1", "Été.vault", null, [1, 2, 3], null);
        Assert.Equal("r2", up.Rev, "envoi : nouvelle rev");
        var arg = fake.Seen[^1].Headers.GetValues("Dropbox-API-Arg").First();
        Assert.True(arg.All(c => c < 0x80) && arg.Contains("id:D1/", StringComparison.Ordinal), "en-tête ASCII, chemin sous l'id du dossier");
        await Assert.ThrowsAsync<CloudConflictException>(() => store.UploadAsync("id:D1", "asukey.vault", "id:F1", [1], "r-old"), "rev dépassée");
        Assert.True(await store.StatAsync("id:X") == null, "fichier supprimé → null");
        Assert.Equal("/asukey", DropboxStore.Child(null, "asukey"), "racine du dossier d'app");
    }

    [Test("WebDAV : PROPFIND lu (dossier lui-même ignoré), Basic, If-Match, 412 → conflit, http refusé hors réseau local")]
    public static async Task WebDavRequests()
    {
        const string multi = """
        <?xml version="1.0"?>
        <d:multistatus xmlns:d="DAV:">
          <d:response><d:href>/dav/files/eric/</d:href><d:propstat><d:prop><d:resourcetype><d:collection/></d:resourcetype></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>
          <d:response><d:href>/dav/files/eric/Coffre%20perso/</d:href><d:propstat><d:prop><d:resourcetype><d:collection/></d:resourcetype><d:getetag>"d1"</d:getetag></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>
          <d:response><d:href>/dav/files/eric/asukey.vault</d:href><d:propstat><d:prop><d:resourcetype/><d:getetag>"e1"</d:getetag><d:getcontentlength>3</d:getcontentlength><d:getlastmodified>Wed, 09 Dec 2026 12:00:00 GMT</d:getlastmodified></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>
        </d:multistatus>
        """;
        var fake = new Fake(req =>
        {
            if (req.Method == HttpMethod.Put)
                return req.Headers.TryGetValues("If-Match", out var m) && m.First() == "\"old\"" ? new HttpResponseMessage(HttpStatusCode.PreconditionFailed) : new HttpResponseMessage(HttpStatusCode.Created);
            return Body(multi, (HttpStatusCode)207, "application/xml");
        });
        var token = new CloudToken { Server = WebDavStore.Normalize("https://cloud.example.org/dav/files/eric"), User = "eric", Access = "mdp" };
        var store = new WebDavStore(new HttpClient(fake), token);
        var list = await store.ListAsync(null);
        Assert.Equal(2, list.Count, "le dossier lui-même n'est pas listé");
        Assert.True(list[0].IsFolder && list[0].Name == "Coffre perso", "nom de dossier décodé");
        Assert.True(list[1].Id == "https://cloud.example.org/dav/files/eric/asukey.vault" && list[1].Rev == "\"e1\"" && list[1].Size == 3, "fichier : adresse complète, ETag, taille");
        Assert.Equal("Basic", fake.Seen[0].Headers.Authorization?.Scheme, "authentification Basic");
        Assert.Equal("PROPFIND", fake.Seen[0].Method.Method, "PROPFIND");
        await Assert.ThrowsAsync<CloudConflictException>(() => store.UploadAsync(null, "asukey.vault", list[1].Id, [1], "\"old\""), "ETag dépassé");
        Assert.True(WebDavStore.Check("https://cloud.example.org") == null, "https accepté");
        Assert.Equal("http", WebDavStore.Check("http://cloud.example.org"), "http refusé sur Internet");
        Assert.True(WebDavStore.Check("http://192.168.1.20:5005/") == null && WebDavStore.Check("http://nas.local/") == null, "http accepté sur le réseau local");
        Assert.Equal("address", WebDavStore.Check("ftp://x"), "adresse invalide");

        // SSRF : un href hors origine est ignoré (sinon l'auth Basic suivrait).
        const string evil = """
        <?xml version="1.0"?>
        <d:multistatus xmlns:d="DAV:">
          <d:response><d:href>https://evil.example/steal</d:href><d:propstat><d:prop><d:resourcetype/><d:getetag>"x"</d:getetag></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>
          <d:response><d:href>/dav/files/eric/ok.vault</d:href><d:propstat><d:prop><d:resourcetype/><d:getetag>"y"</d:getetag></d:prop><d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>
        </d:multistatus>
        """;
        var parsed = WebDavStore.Parse(evil, new Uri("https://cloud.example.org/dav/files/eric/"));
        Assert.Equal(1, parsed.Count, "href hors origine ignoré");
        Assert.True(parsed[0].Id.Contains("ok.vault", StringComparison.Ordinal), "entrée locale conservée");

        // SSRF : StatAsync/DownloadAsync/UploadAsync refusent un fileId pointant vers une autre origine.
        await Assert.ThrowsAsync<CloudException>(() => store.DownloadAsync("https://evil.example/steal"), "WebDAV DownloadAsync hors origine refusé");
        await Assert.ThrowsAsync<CloudException>(() => store.StatAsync("https://evil.example/steal"), "WebDAV StatAsync hors origine refusé");
        await Assert.ThrowsAsync<CloudException>(() => store.UploadAsync(null, "a", "https://evil.example/steal", [1], null), "WebDAV UploadAsync hors origine refusé");

        // OneDrive : @odata.nextLink hors graph.microsoft.com ignoré (évite de fuiter le Bearer token).
        var odFake = new Fake(_ => Body("""{"value":[],"@odata.nextLink":"https://evil.example/next"}""", HttpStatusCode.OK, "application/json"));
        var od = new OneDriveStore(new HttpClient(odFake), new CloudToken { Access = "tok" });
        await od.ListAsync(null);
        Assert.Equal(1, odFake.Seen.Count, "nextLink hors graph.microsoft.com ignoré");
    }

    [Test("AppSettings : lectures/écritures et Save concurrents sans erreur de collection modifiée")]
    public static async Task ConcurrentSettingsSave()
    {
        var dir = Tmp.Dir();
        var path = Path.Combine(dir, "settings.json");
        var st = Asukey.Core.Settings.AppSettings.Load(path);
        var tasks = new List<Task>();
        for (var t = 0; t < 4; t++)
        {
            var tid = t;
            tasks.Add(Task.Run(() =>
            {
                for (var i = 0; i < 40; i++)
                {
                    st.RememberAccount(Path.Combine(dir, $"v{tid}-{i}.vault"), $"User {tid}", "u@example.com");
                    lock (st.SyncRoot) st.Browsers.Add(new Asukey.Core.Settings.PairedBrowser { Id = $"{tid}-{i}", Name = "Chrome", Hash = "h" });
                    st.Save();
                }
            }));
        }
        await Task.WhenAll(tasks);
        Assert.True(File.Exists(path), "settings.json écrit sans exception de concurrence");
    }
}
