using System.Text.Json;
using System.Text.RegularExpressions;
using Asukey.Core.Bridge;
using Asukey.Core.Import;
using Asukey.Core.Model;
using Asukey.Core.Settings;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>0.1.8 : extension (cadres, boutiques), liste des suffixes publics, réglages par défaut.</summary>
public static class V018Tests
{
    private static string? SourceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "asukey.sln"))) dir = dir.Parent;
        return dir?.FullName;
    }

    private static bool Sources(out Func<string, string> read)
    {
        var root = SourceRoot();
        read = rel => File.ReadAllText(Path.Combine(root!, rel));
        if (root == null) Console.WriteLine("     (ignoré : sources absentes)");
        return root != null;
    }

    private static JsonElement Json(Func<string, string> read, string rel) => JsonElement.Parse(read(rel));

    private static Dictionary<string, bool> AllFrames(JsonElement manifest)
        => manifest.GetProperty("content_scripts").EnumerateArray().ToDictionary(
            c => c.GetProperty("js")[0].GetString()!,
            c => c.TryGetProperty("all_frames", out var f) && f.GetBoolean());

    [Test("Extension : remplissage dans les cadres intégrés, passkeys réservées à la page principale")]
    public static void FramesScope()
    {
        if (!Sources(out var read)) return;
        foreach (var m in new[] { "extension/manifest.json", "extension/manifest.firefox.json" })
        {
            var frames = AllFrames(Json(read, m));
            Assert.True(frames["content.js"] && frames["autofill.js"], m + " : content.js et autofill.js dans tous les cadres");
            Assert.False(frames["page.js"], m + " : page.js (passkeys) seulement dans la page principale");
        }
        var bg = read("extension/background.js");
        var routes = Regex.Match(bg, @"const FRAME_ROUTES = \[([^\]]*)\]").Groups[1].Value;
        Assert.True(routes.Length > 0, "liste FRAME_ROUTES");
        Assert.False(routes.Contains("passkey", StringComparison.Ordinal), "aucune route de passkey depuis un cadre");
        Assert.False(routes.Contains("pair", StringComparison.Ordinal), "aucune association depuis un cadre");
        Assert.True(bg.Contains("inFrame && !FRAME_ROUTES.includes", StringComparison.Ordinal), "routes des cadres filtrées");
        Assert.True(read("extension/content.js").Contains("if (TOP) window.addEventListener('message'", StringComparison.Ordinal), "relais des passkeys seulement dans la page principale");
    }

    [Test("Extension : prête pour les boutiques (Firefox, descriptions, traductions)")]
    public static void StoreReady()
    {
        if (!Sources(out var read)) return;
        var gecko = Json(read, "extension/manifest.firefox.json").GetProperty("browser_specific_settings").GetProperty("gecko");
        var id = gecko.GetProperty("id").GetString() ?? "";
        Assert.True(id.Contains('@') && !id.EndsWith(".local", StringComparison.Ordinal), "identifiant Firefox définitif : " + id);
        var required = gecko.GetProperty("data_collection_permissions").GetProperty("required").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.True(required.Count > 0, "data_collection_permissions.required");
        var fr = Json(read, "extension/_locales/fr/messages.json");
        var en = Json(read, "extension/_locales/en/messages.json");
        var frKeys = fr.EnumerateObject().Select(p => p.Name).ToHashSet();
        var enKeys = en.EnumerateObject().Select(p => p.Name).ToHashSet();
        Assert.True(frKeys.SetEquals(enKeys), "mêmes messages en français et en anglais : " + string.Join(", ", frKeys.Except(enKeys).Concat(enKeys.Except(frKeys))));
        foreach (var l in new[] { fr, en })
        {
            Assert.True(l.GetProperty("extDesc").GetProperty("message").GetString()!.Length <= 132, "description de 132 caractères au plus");
            Assert.True(l.GetProperty("extName").GetProperty("message").GetString()!.Length <= 75, "nom de 75 caractères au plus");
            // 0.4.1 : « $1 » écrit directement dans un message est effacé par le navigateur (« de  est aussi actif ») ;
            // une valeur passe par un placeholder nommé ($NOM$) déclaré dans « placeholders ».
            foreach (var m in l.EnumerateObject())
            {
                var text = m.Value.GetProperty("message").GetString() ?? "";
                Assert.False(System.Text.RegularExpressions.Regex.IsMatch(text, @"\$\d"), "pas de $1 direct dans " + m.Name);
                foreach (System.Text.RegularExpressions.Match ph in System.Text.RegularExpressions.Regex.Matches(text, @"\$([A-Za-z_]+)\$"))
                    Assert.True(m.Value.TryGetProperty("placeholders", out var phs) && phs.TryGetProperty(ph.Groups[1].Value.ToLowerInvariant(), out _), "placeholder déclaré : " + m.Name + " " + ph.Value);
            }
        }
        // Chaque message utilisé par les scripts existe (t('clé', …) et chrome.i18n.getMessage('clé')).
        foreach (var js in new[] { "autofill.js", "content.js", "popup.js" })
            foreach (Match m in Regex.Matches(read("extension/" + js), @"\bt\('(\w+)'"))
                Assert.True(frKeys.Contains(m.Groups[1].Value), $"{js} : message {m.Groups[1].Value} traduit");
    }

    [Test("Liste des suffixes publics : l'extension (psl.js) reprend exactement la liste de l'application")]
    public static void PslInSync()
    {
        if (!Sources(out var read)) return;
        var dat = read("src/Asukey.Core/Bridge/public_suffix_list.dat");
        int exact = 0, wild = 0, exc = 0;
        foreach (var raw in dat.Split('\n'))
        {
            var line = raw.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            if (line.StartsWith('!')) exc++; else if (line.StartsWith("*.", StringComparison.Ordinal)) wild++; else exact++;
        }
        var js = read("extension/psl.js");
        int Count(string name) => Regex.Match(js, $"const {name} = new Set\\(\"([^\"]*)\"").Groups[1].Value.Split(',').Length;
        Assert.Equal(exact, Count("EXACT"), "règles exactes");
        Assert.Equal(wild, Count("WILD"), "jokers");
        Assert.Equal(exc, Count("EXC"), "exceptions");
        Assert.True(read("tools/release.ps1").Contains(@"psl\update.ps1", StringComparison.Ordinal), "mise à jour automatique avant chaque version");
        // Même verdict des deux côtés sur quelques cas parlants.
        Assert.Equal("exemple.co.uk", PublicSuffixList.RegistrableDomain("www.exemple.co.uk"), "co.uk");
        Assert.Equal("boutique.myshopify.com", PublicSuffixList.RegistrableDomain("boutique.myshopify.com"), "myshopify.com");
    }

    [Test("Export chiffré d'un coffre : relu avec le bon mot de passe, refusé sinon, modification détectée")]
    public static void VaultExportRoundTrip()
    {
        var fast = new Kdf("argon2id", Memory: 19456, Passes: 2, Parallelism: 1);
        var login = new VaultItem { Id = "a1", VaultId = "v1", Title = "Banque", Fields = { ["username"] = "erc", ["password"] = "S3cret-é" },
            Attachments = [new AttachmentRef { Id = "pj", Name = "x.pdf" }] };
        var gone = new VaultItem { Id = "a2", VaultId = "v1", Title = "Supprimé", DeletedAt = 1 };
        var file = VaultExport.Create("LRDP", [login, gone], "phrase-export-longue", fast);
        Assert.True(VaultExport.IsExport(file), "reconnu comme export");
        Assert.False(System.Text.Encoding.UTF8.GetString(file).Contains("S3cret", StringComparison.Ordinal), "mot de passe absent du fichier en clair");

        var r = VaultExport.Read(file, "phrase-export-longue");
        Assert.Equal(1, r.Items.Count, "élément supprimé non exporté");
        var it = r.Items[0];
        Assert.Equal("S3cret-é", it.Field("password"), "contenu relu");
        Assert.True(it.Id != "a1" && it.VaultId.Length == 0, "nouvel identifiant, sans coffre");
        Assert.True(it.Attachments == null && it.Tags.Contains("importé"), "sans pièce jointe, tag importé");
        Assert.True(r.Source.Contains("LRDP", StringComparison.Ordinal), "source : " + r.Source);

        Assert.Throws<ImportException>(() => VaultExport.Read(file, "mauvais-mot-de-passe"), "mauvais mot de passe");
        var text = System.Text.Encoding.UTF8.GetString(file);
        Assert.Throws<ImportException>(() => VaultExport.Read(System.Text.Encoding.UTF8.GetBytes(text.Replace("\"items\": 1", "\"items\": 2", StringComparison.Ordinal)), "phrase-export-longue"), "en-tête modifié");
        Assert.Throws<ImportException>(() => VaultExport.Read(System.Text.Encoding.UTF8.GetBytes(text.Replace("\"memory\": 19456", "\"memory\": 99999999", StringComparison.Ordinal)), "phrase-export-longue"), "paramètres démesurés refusés");
        Assert.Throws<VaultException>(() => VaultExport.Create("x", [login], "court", fast), "mot de passe d'export trop court");
    }

    [Test("Connexion au cloud (0.1.9) : une connexion ouverte à l'avance par le navigateur ne bloque pas le retour")]
    public static void OAuthRedirectWithPreconnect()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var wait = Asukey.Core.Sync.CloudOAuth.WaitForRedirectAsync("etat-123", cts.Token);
        Thread.Sleep(200);
        // Connexions « préparées » par le navigateur : ouvertes, jamais utilisées.
        using var idle1 = new System.Net.Sockets.TcpClient(); idle1.Connect(System.Net.IPAddress.Loopback, Asukey.Core.Sync.CloudOAuth.Port);
        using var idle2 = new System.Net.Sockets.TcpClient(); idle2.Connect(System.Net.IPAddress.Loopback, Asukey.Core.Sync.CloudOAuth.Port);
        string Get(string path)
        {
            using var c = new System.Net.Sockets.TcpClient(); c.Connect(System.Net.IPAddress.Loopback, Asukey.Core.Sync.CloudOAuth.Port);
            var s = c.GetStream();
            var req = System.Text.Encoding.ASCII.GetBytes($"GET {path} HTTP/1.1\r\nHost: localhost\r\n\r\n");
            s.Write(req); using var r = new StreamReader(s); return r.ReadToEnd();
        }
        Assert.True(Get("/favicon.ico").Contains("200 OK", StringComparison.Ordinal), "autre requête ignorée");
        Assert.False(wait.IsCompleted, "retour pas encore reçu");
        Assert.True(Get("/?code=abc&state=etat-123").Contains("asukey est connecté", StringComparison.Ordinal), "page de confirmation");
        Assert.True(wait.Wait(TimeSpan.FromSeconds(5)), "retour reçu malgré les connexions inutilisées");
        Assert.Equal("abc", wait.Result["code"], "code d'autorisation");
    }

    [Test("Connexion IPv6/IPv4 (0.1.9) : une adresse sans issue ne retarde pas la connexion")]
    public static void FastConnectFallback()
    {
        var order = Asukey.Core.Tools.FastConnect.Interleave([System.Net.IPAddress.Parse("2001:db8::1"), System.Net.IPAddress.Parse("2001:db8::2"), System.Net.IPAddress.Parse("192.0.2.1")]);
        Assert.Equal("2001:db8::1,192.0.2.1,2001:db8::2", string.Join(",", order), "familles en alternance");

        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            // Adresses qui ne mènent nulle part (préfixe « discard » IPv6, IPv4 non routée), puis la bonne.
            using var s = Asukey.Core.Tools.FastConnect.ConnectAsync([System.Net.IPAddress.Parse("100::1"), System.Net.IPAddress.Parse("10.255.255.1"), System.Net.IPAddress.Loopback], port, CancellationToken.None).GetAwaiter().GetResult();
            Assert.True(s.Connected, "connecté");
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"connecté en {sw.ElapsedMilliseconds} ms malgré les adresses mortes");
            using var h = new HttpClient(Asukey.Core.Tools.FastConnect.CreateHandler());
            Assert.True(h.Timeout > TimeSpan.Zero, "gestionnaire HTTP utilisable");
        }
        finally { listener.Stop(); }
    }

    [Test("Création assistée (0.1.9) : recherche sans accents, adresse tapée, titre d'après le site")]
    public static void AssistedCreation()
    {
        Assert.Equal("Crédit Agricole", Asukey.Core.Tools.ServiceCatalog.Search("credit agri").First().Name, "sans accents ni espaces");
        Assert.Equal("Boursorama", Asukey.Core.Tools.ServiceCatalog.Search("boursobank").First().Name, "par l'adresse");
        Assert.True(Asukey.Core.Tools.ServiceCatalog.Search("google").Select(e => e.Name).Distinct().Count() == Asukey.Core.Tools.ServiceCatalog.Search("google").Count(), "un nom par service");
        var a = Asukey.Core.Tools.ServiceCatalog.FromAddress("compte.exemple.co.uk/login")!;
        Assert.Equal("Exemple", a.Name, "titre tiré du site");
        Assert.Equal("https://compte.exemple.co.uk", a.Url, "adresse sans le chemin");
        Assert.Equal("GitHub", Asukey.Core.Tools.ServiceCatalog.FromAddress("github.com")!.Name, "service connu reconnu");
        Assert.True(Asukey.Core.Tools.ServiceCatalog.FromAddress("co.uk") == null && Asukey.Core.Tools.ServiceCatalog.FromAddress("mot de passe") == null && Asukey.Core.Tools.ServiceCatalog.FromAddress("localhost") == null, "pas un site");
        Assert.Equal("Exemple", Asukey.Core.Tools.ServiceCatalog.TitleFor("https://www.exemple.fr/connexion"), "titre d'après l'adresse");
        Assert.Equal("OVHcloud", Asukey.Core.Tools.ServiceCatalog.TitleFor("https://www.ovh.com/manager/#/"), "nom du service connu");
    }

    [Test("Réglages : gestionnaire de passkeys de Windows désactivé tant que l'utilisateur ne l'a pas choisi")]
    public static void PasskeyProviderOff()
    {
        var s = AppSettings.Load(Path.Combine(Tmp.Dir(), "settings.json"));
        Assert.False(s.PasskeyProvider, "désactivé par défaut");
        s.PasskeyProvider = true; s.Save();
        Assert.True(AppSettings.Load(s.FilePath).PasskeyProvider, "choix conservé");
    }
}
