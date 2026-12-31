using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Asukey.Core.Bridge;
using Asukey.Core.Model;
using Asukey.Core.Settings;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>0.2.0 : couleur et icône des coffres, palette de commandes, protection des captures.</summary>
public static class V020Tests
{
    [Test("Coffres : couleur et icône enregistrées, icône par défaut selon le type, icône inconnue refusée")]
    public static async Task VaultLookSaved()
    {
        var dir = Tmp.Dir(); var path = Path.Combine(dir, "Coffre.vault");
        string id;
        using (var s = VaultSession.Create(path, Tmp.Pw, null))
        {
            var work = s.AddVault("Travail", "#7c4dff");
            id = work.Id;
            Assert.Equal("", s.Vaults.First(v => v.Id == id).IconKey, "première lettre par défaut (1.0.1)");
            s.SetVaultLook(id, "#1fa463", "briefcase");
            Assert.Throws<VaultException>(() => s.SetVaultLook(id, "#1fa463", "<script>"), "icône inconnue");
            s.SetVaultLook(id, "rouge", "home");
            Assert.Equal("#1a6ef5", s.Vaults.First(v => v.Id == id).Color, "couleur invalide remplacée par la couleur par défaut");
            s.SetVaultLook(id, "#d6409f", "briefcase");
        }
        using (var s = await VaultSession.OpenAsync(path, Tmp.Pw))
        {
            var v = s.Vaults.First(x => x.Id == id);
            Assert.Equal("#d6409f", v.Color, "couleur relue");
            Assert.Equal("briefcase", v.IconKey, "icône relue");
        }
    }

    [Test("Continuer avec Google : enregistré par l'extension, noté sur un identifiant existant, jamais en double")]
    public static async Task SsoFromExtension()
    {
        var dir = Tmp.Dir();
        using var s = VaultSession.Create(Path.Combine(dir, "Coffre.vault"), Tmp.Pw, null);
        var host = new Host(s); var port = FreePort();
        using var bridge = new BridgeServer(host, port);
        bridge.Start();
        var (code, _) = bridge.NewPairingCode();
        var paired = await Http(port, Post(port, "pair", "{\"code\":\"" + code + "\",\"name\":\"Test\"}"));
        var token = JsonElement.Parse(paired[paired.IndexOf('{', StringComparison.Ordinal)..]).GetProperty("token").GetString()!;
        async Task<JsonElement> Call(string route, string body)
        {
            var r = await Http(port, Post(port, route, body, token: token));
            return JsonElement.Parse(r[r.IndexOf('{', StringComparison.Ordinal)..]);
        }

        Assert.Equal("new", (await Call("sso/match", "{\"origin\":\"https://www.notion.so\",\"provider\":\"Google\"}")).GetProperty("state").GetString(), "nouveau compte");
        Assert.True((await Call("sso/save", "{\"origin\":\"https://www.notion.so\",\"provider\":\"Google\"}")).GetProperty("ok").GetBoolean(), "enregistré");
        var it = s.Items.Single(i => i.IsActive);
        Assert.Equal("Google", it.Field("signin"), "service noté");
        Assert.Equal("https://www.notion.so", it.Field("url"), "adresse du site");
        Assert.Equal("same", (await Call("sso/match", "{\"origin\":\"https://www.notion.so\",\"provider\":\"Google\"}")).GetProperty("state").GetString(), "pas de doublon");
        Assert.False((await Call("sso/save", "{\"origin\":\"https://x.fr\",\"provider\":\"Evil\"}")).GetProperty("ok").GetBoolean(), "service inconnu refusé");

        var bare = s.NewItem(Categories.Login); bare.Title = "Figma"; bare.Fields["url"] = "https://www.figma.com"; bare.Fields["username"] = "eric@x.fr"; s.Upsert(bare);
        var m = await Call("sso/match", "{\"origin\":\"https://www.figma.com\",\"provider\":\"Apple\"}");
        Assert.Equal("update", m.GetProperty("state").GetString(), "identifiant sans mot de passe : on y note le service");
        await Call("sso/save", "{\"origin\":\"https://www.figma.com\",\"provider\":\"Apple\",\"id\":\"" + bare.Id + "\"}");
        Assert.Equal("Apple", s.Get(bare.Id)!.Field("signin"), "service ajouté à l'élément existant");
        Assert.False((await Call("sso/save", "{\"origin\":\"https://evil.fr\",\"provider\":\"Apple\",\"id\":\"" + bare.Id + "\"}")).GetProperty("ok").GetBoolean(), "autre site : refusé");
    }

    [Test("Extension : conseil de Suki pour un identifiant, et « Le changer » ouvert dans asukey (1.0.0)")]
    public static async Task PopupAdviceAndChange()
    {
        using var s = VaultSession.Create(Path.Combine(Tmp.Dir(), "Coffre.vault"), Tmp.Pw, null);
        string Login(string title, string password)
        {
            var it = s.NewItem(Categories.Login);
            it.Title = title; it.Fields["password"] = password; it.Fields["url"] = "https://" + title + ".example"; s.Upsert(it);
            return it.Id;
        }
        var good = Login("solide", "Vague-Lune-Tracteur-88-Kiwi");
        var weak = Login("faible", "azerty12");
        var one = Login("mail", "Meme-mot-de-passe-77!"); Login("banque", "Meme-mot-de-passe-77!");
        var leak = Login("fuite", "Volcan-Phare-Mistral-42-Zut");
        var host = new Host(s) { Breaches = new Dictionary<string, int>(StringComparer.Ordinal) { ["Volcan-Phare-Mistral-42-Zut"] = 3 } };
        var port = FreePort();
        using var bridge = new BridgeServer(host, port);
        bridge.Start();
        var (code, _) = bridge.NewPairingCode();
        var paired = await Http(port, Post(port, "pair", "{\"code\":\"" + code + "\",\"name\":\"Test\"}"));
        var token = JsonElement.Parse(paired[paired.IndexOf('{', StringComparison.Ordinal)..]).GetProperty("token").GetString();
        async Task<JsonElement> Call(string route, string id)
        {
            var r = await Http(port, Post(port, route, "{\"id\":\"" + id + "\"}", token));
            return JsonElement.Parse(r[r.IndexOf('{', StringComparison.Ordinal)..]);
        }
        async Task<string?> Kind(string id) => (await Call("popup/item", id)).GetProperty("advice").GetProperty("kind").GetString();

        Assert.Equal("ok", await Kind(good), "rien à signaler");
        Assert.Equal("weak", await Kind(weak), "facile à deviner");
        Assert.Equal("breached", await Kind(leak), "trouvé dans une fuite");
        var advice = (await Call("popup/item", one)).GetProperty("advice");
        Assert.Equal("reused", advice.GetProperty("kind").GetString(), "réutilisé");
        Assert.Equal("banque", advice.GetProperty("with").GetString(), "l'autre compte est nommé");
        Assert.False((await Http(port, Post(port, "popup/item", "{\"id\":\"" + leak + "\"}", token))).Contains("Volcan", StringComparison.Ordinal), "jamais le mot de passe");
        // 1.0.1 : la liste dit le même problème que la fiche.
        async Task<Dictionary<string, string?>> Issues()
        {
            var r = await Http(port, Post(port, "popup/items", "{\"mode\":\"all\"}", token));
            Assert.False(r.Contains("Volcan", StringComparison.Ordinal), "liste : jamais le mot de passe");
            return JsonElement.Parse(r[r.IndexOf('{', StringComparison.Ordinal)..]).GetProperty("items").EnumerateArray()
                .ToDictionary(i => i.GetProperty("id").GetString()!, i => i.TryGetProperty("issue", out var x) ? x.GetString() : null);
        }
        var issues = await Issues();
        Assert.Equal(null, issues[good], "liste : rien à signaler");
        Assert.Equal("weak", issues[weak], "liste : faible");
        Assert.Equal("reused", issues[one], "liste : réutilisé");
        Assert.Equal("breached", issues[leak], "liste : fuite");
        var ignored = s.Get(weak)!.Clone(); ignored.Ignore = ["weak"]; s.Upsert(ignored);
        Assert.Equal("ok", await Kind(weak), "alerte ignorée dans la Sentinelle : ignorée ici aussi");
        Assert.Equal(null, (await Issues())[weak], "liste : alerte ignorée aussi");
        var keyed = s.Get(good)!.Clone(); keyed.Passkeys = [new PasskeyRecord { Id = "k", PrivateKey = "secrete", Created = 1_700_000_000_000 }]; s.Upsert(keyed);
        var withKey = await Http(port, Post(port, "popup/item", "{\"id\":\"" + good + "\"}", token));
        Assert.True(withKey.Contains("1700000000000", StringComparison.Ordinal), "clé d'accès : sa date");
        Assert.False(withKey.Contains("secrete", StringComparison.Ordinal), "clé d'accès : jamais la clé privée");
        s.SetPendingPassword(leak, "Un-Nouveau-Mot-De-Passe-9!");
        Assert.Equal("pending", await Kind(leak), "changement commencé");

        Assert.True((await Call("popup/change", leak)).GetProperty("ok").GetBoolean(), "changement demandé");
        Assert.Equal(leak, host.Changed, "asukey sait quel élément changer");
        Assert.False((await Call("popup/change", "inconnu")).GetProperty("ok").GetBoolean(), "élément inconnu refusé");
    }

    internal sealed class Host(VaultSession s) : IBridgeHost
    {
        public string? Changed { get; private set; }
        public IReadOnlyDictionary<string, int>? Breaches { get; init; }
        public void ChangePassword(string id) => Changed = id;
        public VaultSession? Session => s;
        public AppSettings Settings { get; } = new();
        public void SaveSettings() { }
        public void ShowWindow() { }
        public Task<T> RunAsync<T>(Func<T> work) => Task.FromResult(work());
    }

    internal static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        return port;
    }

    internal static async Task<string> Http(int port, string raw)
    {
        using var c = new TcpClient();
        await c.ConnectAsync(IPAddress.Loopback, port);
        var st = c.GetStream();
        await st.WriteAsync(Encoding.ASCII.GetBytes(raw));
        using var r = new StreamReader(st, Encoding.UTF8);
        return await r.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }

    internal static string Post(int port, string route, string body, string? token = null) =>
        $"POST /v1/{route} HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nOrigin: chrome-extension://abc\r\n" + (token != null ? $"Authorization: Bearer {token}\r\n" : "")
        + $"Content-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}";

    [Test("Dossier de données : %LOCALAPPDATA%\\Coffre recopié dans asukey, chemins corrigés, ancien dossier intact")]
    public static void DataFolderRename()
    {
        var local = Tmp.Dir();
        var old = Path.Combine(local, "Coffre");
        Directory.CreateDirectory(Path.Combine(old, "Logos"));
        File.WriteAllText(Path.Combine(old, "secret-keys.dat"), "dpapi");
        File.WriteAllText(Path.Combine(old, "coffre.log"), "journal");
        File.WriteAllText(Path.Combine(old, "Logos", "x.png"), "png");
        File.WriteAllText(Path.Combine(old, "settings.json"), "{\"LockPhoto\":" + JsonSerializer.Serialize(Path.Combine(old, "photo.png")) + ",\"Theme\":\"dark\"}");

        var now = AppSettings.ResolveFolder(local);
        Assert.Equal(Path.Combine(local, "asukey"), now, "nouveau dossier");
        Assert.True(File.Exists(Path.Combine(now, "secret-keys.dat")) && File.Exists(Path.Combine(now, "Logos", "x.png")), "tout est recopié");
        Assert.True(File.Exists(Path.Combine(now, "asukey.log")) && !File.Exists(Path.Combine(now, "coffre.log")), "journal renommé");
        var s = JsonElement.Parse(File.ReadAllText(Path.Combine(now, "settings.json")));
        Assert.Equal(Path.Combine(now, "photo.png"), s.GetProperty("LockPhoto").GetString(), "chemin corrigé");
        Assert.Equal("dark", s.GetProperty("Theme").GetString(), "autres réglages gardés");
        Assert.True(File.Exists(Path.Combine(old, "secret-keys.dat")), "ancien dossier intact");
        Assert.False(Directory.Exists(now + ".copie-en-cours"), "pas de dossier temporaire");
        File.WriteAllText(Path.Combine(now, "marque"), "1");
        Assert.Equal(now, AppSettings.ResolveFolder(local), "une seule fois");
        Assert.True(File.Exists(Path.Combine(now, "marque")), "pas recopié une deuxième fois");
        var fresh = Tmp.Dir();
        Assert.Equal(Path.Combine(fresh, "asukey"), AppSettings.ResolveFolder(fresh), "installation neuve : directement asukey");
    }

    [Test("Coffres : palette de 8 couleurs (dont les 7 d'avant) et 60 icônes connues de l'application, les mêmes que sur Mac")]
    public static void VaultLookPalette()
    {
        Assert.Equal(8, VaultLook.Colors.Length, "8 couleurs");
        foreach (var old in new[] { "#1a6ef5", "#7c4dff", "#e5484d", "#f5a623", "#1fa463", "#00a3bf", "#596273" })
            Assert.True(VaultLook.Colors.Contains(old), "ancienne couleur gardée : " + old);
        Assert.Equal(60, VaultLook.Icons.Distinct().Count(), "60 icônes");
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "asukey.sln"))) root = root.Parent;
        if (root == null) { Console.WriteLine("     (ignoré : sources absentes)"); return; }
        var ui = File.ReadAllText(Path.Combine(root.FullName, "src/Asukey.App/Views/Ui.cs"));
        var dialogs = File.ReadAllText(Path.Combine(root.FullName, "src/Asukey.App/Views/VaultDialogs.cs"));
        var swift = File.ReadAllText(Path.Combine(root.FullName, "macos/Sources/CoffreKit/VaultIcons.swift"));
        var mac = System.Text.RegularExpressions.Regex.Matches(swift, "VaultIcon\\(\"(\\w+)\"").Select(m => m.Groups[1].Value);
        Assert.Equal(string.Join(",", mac), string.Join(",", VaultLook.Icons), "mêmes icônes, dans le même ordre, que sur Mac et iPhone");
        foreach (var k in VaultLook.Icons)
        {
            Assert.True(ui.Contains($"\"{k}\" =>", StringComparison.Ordinal), "glyphe pour " + k);
            Assert.True(dialogs.Contains($"\"{k}\" =>", StringComparison.Ordinal), "nom lisible pour " + k);
        }
    }

    [Test("Sécurité de publication : aucun identifiant ni secret dans les fichiers publics ni dans la CI")]
    public static void NoSecretsInPublicFiles()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "asukey.sln"))) root = root.Parent;
        if (root == null) { Console.WriteLine("     (ignoré : sources absentes)"); return; }
        string Read(string rel) => File.ReadAllText(Path.Combine(root.FullName, rel));
        var apps = Read("src/Asukey.Core/Sync/CloudApps.cs");
        Assert.False(System.Text.RegularExpressions.Regex.IsMatch(apps, "[0-9a-f]{8}-[0-9a-f]{4}-|GOCSPX|apps\\.googleusercontent", System.Text.RegularExpressions.RegexOptions.IgnoreCase), "CloudApps.cs public sans identifiant");
        Assert.True(Read(".gitignore").Contains("CloudApps.Local.cs", StringComparison.Ordinal), "CloudApps.Local.cs ignoré par Git");
        var ci = Read(".github/workflows/ci.yml");
        // Seuls secrets admis (choix d'Eric, déc. 2026) : les identifiants publics des applications cloud, pour l'APK de
        // test Android. Jamais de clé de signature ni d'autre secret ; ils ne sont écrits que dans les *.Local.cs ignorés.
        string[] allowed = ["ASUKEY_ONEDRIVE_CLIENT_ID", "ASUKEY_GOOGLE_CLIENT_ID", "ASUKEY_GOOGLE_CLIENT_SECRET", "ASUKEY_DROPBOX_APP_KEY"];
        var used = System.Text.RegularExpressions.Regex.Matches(ci, @"\{\{\s*secrets\.(\w+)").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.True(used.All(allowed.Contains), "la CI n'utilise aucun autre secret que les identifiants cloud : " + string.Join(", ", used));
        Assert.False(System.Text.RegularExpressions.Regex.IsMatch(ci, @"\{\{\s*secrets\s*\[|toJSON\(\s*secrets"), "aucun accès global aux secrets");
        Assert.False(ci.Contains(".pfx", StringComparison.OrdinalIgnoreCase), "la CI ne signe rien");
        foreach (var script in new[] { "tools/release.ps1", "tools/store.ps1" })
            Assert.True(Read(script).Contains("CloudApps.Local.cs", StringComparison.Ordinal), "publication refusée sans identifiants cloud : " + script);
        Assert.True(File.Exists(Path.Combine(root.FullName, "tools/verifier-publication.ps1")), "outil de vérification de la publication");
    }

    [Test("Captures d'écran : chaque fenêtre suit le réglage « Masquer des captures », sans mode qui le contourne")]
    public static void CaptureProtection()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "asukey.sln"))) root = root.Parent;
        if (root == null) { Console.WriteLine("     (ignoré : sources absentes)"); return; }
        string Read(string rel) => File.ReadAllText(Path.Combine(root.FullName, rel));
        Assert.True(Read("src/Asukey.App/Services/AppHost.cs").Contains("CaptureAffinity => Settings.HideFromCapture ?", StringComparison.Ordinal), "le réglage seul décide");
        foreach (var f in new[] { "src/Asukey.App/MainWindow.cs", "src/Asukey.App/Views/SukiWindow.cs", "src/Asukey.App/Views/LargeTypeWindow.cs" })
            Assert.True(Read(f).Contains("CaptureAffinity", StringComparison.Ordinal), "fenêtre visible dans les captures : " + f);
    }
}
