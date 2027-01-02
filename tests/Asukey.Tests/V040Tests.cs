using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Asukey.Core.Bridge;
using Asukey.Core.Crypto;
using Asukey.Core.Import;
using Asukey.Core.Model;
using Asukey.Core.Security;
using Asukey.Core.Settings;
using Asukey.Core.Tools;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>0.4.0 : export KeePass et CXF, imports CXF et Proton Pass, site trompeur, règles de mot de passe, page de changement, remplissage plus fluide.</summary>
public static class V040Tests
{
    private static PasskeyRecord NewPasskey(string rpId, string user)
    {
        using var ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return new PasskeyRecord
        {
            Id = Enc.B64Url(Enc.Random(32)), RpId = rpId, RpName = rpId, UserId = Enc.B64Url(Enc.Random(16)),
            UserName = user, UserDisplayName = user, PrivateKey = Enc.B64(ec.ExportPkcs8PrivateKey()), Alg = -7, Created = Clock.Now(),
        };
    }

    private static List<VaultItem> Sample()
    {
        var login = new VaultItem
        {
            Id = Enc.Id(), Category = Categories.Login, Title = "Exemple", Created = 1_700_000_000_000, Updated = 1_700_000_500_000, Fav = true,
            Tags = ["Perso", "importé"], Notes = "Note\nsur deux lignes",
            Fields = { ["username"] = "marie", ["email"] = "marie@exemple.fr", ["password"] = "S3cret<&>\"é", ["url"] = "https://www.exemple.fr/login", ["totp"] = "JBSWY3DPEHPK3PXP" },
            Custom = [new CustomField { Id = Enc.Id(), Label = "Question", Type = "secret", Value = "réponse" }],
        };
        login.Passkeys = [NewPasskey("exemple.fr", "marie"), NewPasskey("exemple.fr", "marie.pro")];
        var card = new VaultItem
        {
            Id = Enc.Id(), Category = Categories.Card, Title = "Carte", Created = 1_700_000_000_000, Updated = 1_700_000_000_000,
            Fields = { ["holder"] = "Marie Dupont", ["number"] = "4111111111111111", ["expiry"] = "07/28", ["cvc"] = "123" },
        };
        var wifi = new VaultItem
        {
            Id = Enc.Id(), Category = Categories.Wifi, Title = "Maison", Created = 1_700_000_000_000, Updated = 1_700_000_000_000,
            Fields = { ["ssid"] = "Box-1234", ["password"] = "wifi-pass", ["security"] = "WPA2" },
        };
        var note = new VaultItem { Id = Enc.Id(), Category = Categories.Note, Title = "Mémo", Notes = "Code du portail : 1234", Created = 1_700_000_000_000, Updated = 1_700_000_000_000 };
        var trashed = new VaultItem { Id = Enc.Id(), Category = Categories.Login, Title = "Supprimé", DeletedAt = 1, Fields = { ["password"] = "x" } };
        return [login, card, wifi, note, trashed];
    }

    [Test("Export KeePass : base KDBX 4 relue (secrets protégés, 2FA, étiquettes, catégories, passkeys au format KeePassXC)")]
    public static void KeePassRoundTrip()
    {
        var items = Sample();
        var res = KeePassExport.Create("Personnel", items, "mot-de-passe-export", memoryKiB: 1024, iterations: 1);
        Assert.Equal(5, res.Entries, "4 éléments + 1 passkey supplémentaire");
        Assert.Equal(2, res.Passkeys, "deux passkeys");
        Assert.Throws<ImportException>(() => Importers.KeePass(res.File, "mauvais-mot-de-passe"), "mauvais mot de passe refusé");
        var r = Importers.KeePass(res.File, "mot-de-passe-export");
        Assert.Equal(5, r.Items.Count, "entrées relues");

        var login = r.Items.First(i => i.Title == "Exemple");
        Assert.Equal("marie", login.Field("username"));
        Assert.Equal("marie@exemple.fr", login.Field("email"), "e-mail gardé à part");
        Assert.Equal("S3cret<&>\"é", login.Field("password"), "mot de passe protégé, caractères spéciaux");
        Assert.True(login.Field("totp").StartsWith("otpauth://totp/", StringComparison.Ordinal), "2FA au format otpauth");
        Assert.Equal(Totp.Generate("JBSWY3DPEHPK3PXP", 1_700_000_000_000).Code, Totp.Generate(login.Field("totp"), 1_700_000_000_000).Code, "même code 2FA");
        Assert.Equal("Note\nsur deux lignes", login.Notes);
        Assert.True(login.Tags.Contains("Perso") && login.Custom.Any(c => c.Label == "Question" && c.Value == "réponse" && c.Type == "secret"), "étiquette et champ secret");
        var src = items[0].Passkeys![0];
        var pk = login.Passkeys?.Single() ?? throw new AssertException("passkey absente");
        Assert.True(pk.Id == src.Id && pk.RpId == src.RpId && pk.UserId == src.UserId && pk.UserName == "marie", "passkey : identifiants");
        Assert.Bytes(Enc.UnB64(src.PrivateKey), Enc.UnB64(pk.PrivateKey), "passkey : clé privée");
        Assert.False(login.Custom.Any(c => c.Label.StartsWith("KPEX_", StringComparison.Ordinal)), "attributs KPEX retirés des champs");
        var second = r.Items.Single(i => i.Title.StartsWith("Exemple (passkey 2", StringComparison.Ordinal));
        Assert.Equal("marie.pro", second.Passkeys?.Single().UserName, "seconde passkey dans sa propre entrée");

        var card = r.Items.First(i => i.Title == "Carte");
        Assert.Equal(Categories.Card, card.Category, "catégorie retrouvée");
        Assert.True(card.Field("number") == "4111111111111111" && card.Field("cvc") == "123" && card.Field("expiry") == "07/28", "champs de la carte");
        var wifi = r.Items.First(i => i.Title == "Maison");
        Assert.True(wifi.Category == Categories.Wifi && wifi.Field("ssid") == "Box-1234" && wifi.Field("password") == "wifi-pass", "Wi-Fi");
        Assert.Equal(Categories.Note, r.Items.First(i => i.Title == "Mémo").Category, "note");
        Assert.Throws<ImportException>(() => KeePassExport.Create("x", items, "court"), "mot de passe trop court");
    }

    [Test("CXF : export lisible (en-tête 1.0, base32, base64url) et relu sans perte")]
    public static void CxfRoundTrip()
    {
        var items = Sample();
        var json = Cxf.Export(items, "Marie", "Personnel");
        var root = JsonNode.Parse(json)!.AsObject();
        Assert.Equal(1, root["version"]!["major"]!.GetValue<int>(), "version 1");
        Assert.Equal("asukey.com", root["exporterRpId"]!.GetValue<string>());
        var acc = root["accounts"]![0]!;
        Assert.Equal(4, acc["items"]!.AsArray().Count, "éléments actifs seulement");
        var creds = acc["items"]![0]!["credentials"]!.AsArray();
        var totp = creds.First(c => c!["type"]!.GetValue<string>() == "totp")!;
        Assert.Equal("JBSWY3DPEHPK3PXP", totp["secret"]!.GetValue<string>(), "secret en base32");
        var pk = creds.First(c => c!["type"]!.GetValue<string>() == "passkey")!;
        Assert.False(pk["key"]!.GetValue<string>().Contains('+', StringComparison.Ordinal) || pk["key"]!.GetValue<string>().Contains('=', StringComparison.Ordinal), "clé en base64url");

        var r = Importers.Cxf(json);
        Assert.Equal(4, r.Items.Count, "relus");
        var login = r.Items.First(i => i.Title == "Exemple");
        Assert.True(login.Field("username") == "marie" && login.Field("email") == "marie@exemple.fr" && login.Field("password") == "S3cret<&>\"é", "identifiant");
        Assert.Equal("https://www.exemple.fr/login", login.Field("url"));
        Assert.Equal(2, login.Passkeys?.Count, "passkeys");
        Assert.Bytes(Enc.UnB64(items[0].Passkeys![1].PrivateKey), Enc.UnB64(login.Passkeys![1].PrivateKey), "clé privée");
        Assert.Equal(Totp.Generate("JBSWY3DPEHPK3PXP", 1_700_000_000_000).Code, Totp.Generate(login.Field("totp"), 1_700_000_000_000).Code, "2FA");
        Assert.True(login.Fav && login.Tags.Contains("Perso") && login.Tags.Contains("Personnel"), "favori, étiquette, collection");
        var card = r.Items.First(i => i.Title == "Carte");
        Assert.True(card.Category == Categories.Card && card.Field("expiry") == "07/28" && card.Field("cvc") == "123", "carte");
        var wifi = r.Items.First(i => i.Title == "Maison");
        Assert.True(wifi.Category == Categories.Wifi && wifi.Field("security") == "WPA2", "Wi-Fi");
        Assert.Throws<ImportException>(() => Importers.Cxf("""{"hello":1}"""), "pas un fichier CXF");
    }

    private const string ProtonJson = """
    {
      "encrypted": false, "version": "1.21.0", "userId": "u",
      "vaults": {
        "share1": {
          "name": "Perso",
          "items": [
            { "itemId": "a", "state": 1, "pinned": true, "createTime": 1700000000,
              "data": { "type": "login", "metadata": { "name": "GitHub", "note": "n" },
                "extraFields": [ { "fieldName": "PIN", "type": "hidden", "data": { "content": "0000" } } ],
                "content": { "itemEmail": "m@ex.fr", "itemUsername": "marie", "password": "pw", "urls": ["https://github.com", "https://gist.github.com"],
                  "totpUri": "otpauth://totp/GitHub:marie?secret=JBSWY3DPEHPK3PXP&issuer=GitHub", "passkeys": [ { "keyId": "k" } ] } } },
            { "itemId": "b", "state": 2, "data": { "type": "note", "metadata": { "name": "Corbeille", "note": "x" }, "content": {} } },
            { "itemId": "c", "state": 1,
              "data": { "type": "creditCard", "metadata": { "name": "Visa", "note": "" },
                "content": { "cardholderName": "Marie", "number": "4111111111111111", "verificationCode": "123", "expirationDate": "2028-07", "pin": "" } } }
          ]
        }
      }
    }
    """;

    [Test("Proton Pass : JSON ou archive .zip, corbeille ignorée, passkeys signalées, export chiffré refusé")]
    public static void ProtonPassImport()
    {
        var r = Importers.ProtonPass(Encoding.UTF8.GetBytes(ProtonJson));
        Assert.Equal(2, r.Items.Count, "corbeille ignorée");
        var gh = r.Items[0];
        Assert.True(gh.Field("username") == "marie" && gh.Field("email") == "m@ex.fr" && gh.Field("password") == "pw" && gh.Field("url") == "https://github.com", "identifiant");
        Assert.True(gh.Fav && gh.Tags.Contains("Perso") && gh.Custom.Any(c => c.Label == "PIN" && c.Type == "secret") && gh.Custom.Any(c => c.Type == "url"), "favori, coffre, champs");
        Assert.True(gh.Field("totp").Length > 0, "2FA");
        Assert.True(r.Warnings.Any(w => w.Contains("passkey", StringComparison.Ordinal)), "passkeys signalées");
        Assert.Equal("07/28", r.Items[1].Field("expiry"), "expiration de la carte");

        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var w = new StreamWriter(zip.CreateEntry("Proton Pass/data.json").Open(), Encoding.UTF8);
            w.Write(ProtonJson);
        }
        Assert.Equal(2, Importers.ProtonPass(ms.ToArray()).Items.Count, "archive .zip");
        Assert.Throws<ImportException>(() => Importers.ProtonPass(Encoding.UTF8.GetBytes("""{"encrypted":true,"vaults":{}}""")), "export chiffré");
    }

    [Test("Site trompeur : lettres d'un autre alphabet, chiffres, faute de frappe, nom glissé dans une autre adresse ; vrais sites épargnés")]
    public static void LookalikeSites()
    {
        var saved = new List<(string, string)> { ("paypal.com", "PayPal"), ("accounts.google.com", "Google"), ("amazon.fr", "Amazon"), ("ovh.com", "OVH") };
        var cyrillic = new IdnMapping().GetAscii("pаypal.com"); // « а » cyrillique
        Assert.Equal("lookalike", Lookalike.Check(cyrillic, saved)?.Reason, "punycode cyrillique");
        Assert.Equal("lookalike", Lookalike.Check("paypa1.com", saved)?.Reason, "chiffre 1 pour l");
        Assert.Equal("paypal.com", Lookalike.Check("www.paypa1.com", saved)?.Site, "site imité");
        Assert.Equal("typo", Lookalike.Check("gooogle.com", saved)?.Reason, "lettre en trop");
        Assert.Equal("typo", Lookalike.Check("gogole.com", saved)?.Reason, "lettres inversées");
        Assert.Equal("inside", Lookalike.Check("paypal-securite.com", saved)?.Reason, "nom dans un autre domaine");
        Assert.Equal("inside", Lookalike.Check("paypal.com.verification.io", saved)?.Reason, "nom en sous-domaine");
        Assert.True(Lookalike.Check("www.paypal.com", saved) == null && Lookalike.Check("mail.google.com", saved) == null, "vrais sites");
        Assert.True(Lookalike.Check("amazon.de", saved) == null, "même nom, autre pays");
        Assert.True(Lookalike.Check("ovh.net", saved) == null && Lookalike.Check("ovb.com", saved) == null, "noms courts ignorés");
        Assert.True(Lookalike.Check("wikipedia.org", saved) == null && Lookalike.Check("localhost", saved) == null && Lookalike.Check("192.168.1.1", saved) == null, "sans rapport");
    }

    [Test("Règles de mot de passe : attribut passwordrules, liste intégrée des sites, longueurs du champ")]
    public static void SitePasswordRules()
    {
        var rules = PasswordRules.Parse("minlength: 8; maxlength: 12; required: lower; required: upper; required: digit; allowed: [-_]; max-consecutive: 2;");
        Assert.True(rules != null && rules.Required.Count == 3 && rules.MinLength == 8 && rules.MaxLength == 12 && rules.MaxConsecutive == 2, "règle lue");
        var o = new GeneratorOptions(Length: 20);
        for (var i = 0; i < 50; i++)
        {
            var pw = PasswordRules.Generate(rules!, o);
            Assert.Equal(12, pw.Length, "longueur bornée par le site");
            Assert.True(pw.Any(char.IsAsciiLetterLower) && pw.Any(char.IsAsciiLetterUpper) && pw.Any(char.IsAsciiDigit), "classes obligatoires : " + pw);
            Assert.True(pw.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'), "caractères permis seulement : " + pw);
            for (var j = 2; j < pw.Length; j++) Assert.False(pw[j] == pw[j - 1] && pw[j] == pw[j - 2], "pas trois identiques : " + pw);
        }
        Assert.True(PasswordRules.KnownCount > 100, "liste intégrée chargée");
        var site = PasswordRules.For("mail.163.com", null);
        Assert.True(site is { FromSite: true, MaxLength: 16 }, "règle connue, domaine parent");
        Assert.True(PasswordRules.Generate(site!, o).Length == 16, "16 caractères au plus");
        var field = PasswordRules.For("inconnu.example", "required: digit", maxLength: 8);
        Assert.True(field is { FromSite: false, MaxLength: 8 } && PasswordRules.Generate(field, o) is { Length: 8 } p && p.All(char.IsAsciiDigit), "attribut + maxlength du champ");
        Assert.True(PasswordRules.For("inconnu.example", "") == null && PasswordRules.Parse("n'importe quoi") == null, "rien à respecter");
    }

    private sealed class Fake(Func<HttpRequestMessage, HttpStatusCode> answer) : HttpMessageHandler
    {
        public List<string> Seen { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Seen.Add(request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(answer(request)) { RequestMessage = request });
        }
    }

    [Test("Changer le mot de passe : page connue, /.well-known/change-password vérifié, sinon page d'accueil")]
    public static async Task ChangePasswordPages()
    {
        Assert.Equal("https://www.1800contacts.com/account/settings", ChangePasswordPage.KnownFor("https://www.1800contacts.com/login"), "liste intégrée");
        var none = new Fake(_ => HttpStatusCode.OK);
        Assert.Equal("https://www.1800contacts.com/account/settings", await ChangePasswordPage.ResolveAsync("1800contacts.com", new HttpClient(none)), "sans réseau pour un site connu");
        Assert.Equal(0, none.Seen.Count, "aucune requête");

        var good = new Fake(req => req.RequestUri!.AbsolutePath.Contains("resource-that-should-not-exist", StringComparison.Ordinal) ? HttpStatusCode.NotFound : HttpStatusCode.OK);
        Assert.Equal("https://site-inconnu.example/.well-known/change-password", await ChangePasswordPage.ResolveAsync("https://site-inconnu.example/compte", new HttpClient(good)), "adresse standard");
        var all200 = new Fake(_ => HttpStatusCode.OK);
        Assert.Equal("https://site-inconnu.example/", await ChangePasswordPage.ResolveAsync("site-inconnu.example", new HttpClient(all200)), "site qui répond 200 à tout");
        var missing = new Fake(_ => HttpStatusCode.NotFound);
        Assert.Equal("https://site-inconnu.example/", await ChangePasswordPage.ResolveAsync("site-inconnu.example", new HttpClient(missing)), "pas de page standard");
        Assert.True(await ChangePasswordPage.ResolveAsync("", new HttpClient(missing)) == null && !ChangePasswordPage.CanOpen("ftp://x.example"), "pas d'adresse web");
    }

    [Test("Navigateur : « Jamais pour ce site » retenu même verrouillé, déverrouillage demandé depuis un champ")]
    public static async Task BrowserNeverAndUnlock()
    {
        var dir = Tmp.Dir();
        using var s = VaultSession.Create(Path.Combine(dir, "Coffre.vault"), Tmp.Pw, null);
        var host = new BridgeHost(); var port = FreePort();
        using var bridge = new BridgeServer(host, port);
        bridge.Start();
        var (code, _) = bridge.NewPairingCode();
        var paired = await Http(port, Post(port, "pair", "{\"code\":\"" + code + "\",\"name\":\"Test\"}"));
        var token = JsonElement.Parse(paired[paired.IndexOf('{', StringComparison.Ordinal)..]).GetProperty("token").GetString()!;
        async Task<JsonElement> Call(string route, string body)
        {
            var r = await Http(port, Post(port, route, body, token));
            return JsonElement.Parse(r[r.IndexOf('{', StringComparison.Ordinal)..]);
        }
        const string Login = "{\"origin\":\"https://www.exemple.fr\",\"username\":\"eric\",\"password\":\"Mot-de-passe-1\"}";

        var st = await Call("status", "{}");
        Assert.True(st.GetProperty("inlineMenu").GetBoolean(), "liste sous le champ activée par défaut");
        Assert.Equal("never", st.GetProperty("suki").GetString(), "pas de Suki dans la 1.0.1, l'extension le sait");
        Assert.False(st.GetProperty("unlocked").GetBoolean(), "verrouillé");
        var u = await Call("unlock", "{\"origin\":\"https://compte.exemple.fr\"}");
        Assert.True(u.GetProperty("ok").GetBoolean() && !u.GetProperty("unlocked").GetBoolean(), "demande de déverrouillage transmise");
        Assert.Equal("compte.exemple.fr", host.Asked, "asukey sait quel site attend");
        Assert.Equal("LOCKED", (await Call("login/match", Login)).GetProperty("error").GetString(), "verrouillé : enregistrement en attente");

        Assert.Equal("exemple.fr", (await Call("never/save", "{\"origin\":\"https://compte.exemple.fr\"}")).GetProperty("site").GetString(), "domaine enregistrable retenu");
        Assert.Equal("never", (await Call("login/match", Login)).GetProperty("state").GetString(), "plus de proposition, même verrouillé");
        host.Session = s;
        Assert.Equal("never", (await Call("login/match", Login)).GetProperty("state").GetString(), "plus de proposition une fois déverrouillé");
        Assert.Equal("new", (await Call("login/match", "{\"origin\":\"https://autre.fr\",\"username\":\"eric\",\"password\":\"x\"}")).GetProperty("state").GetString(), "les autres sites ne changent pas");
        await Call("never/save", "{\"origin\":\"https://exemple.fr\"}");
        Assert.Equal(1, host.Settings.AutofillNeverSave.Count, "pas de doublon");
        host.Asked = null;
        Assert.True((await Call("unlock", "{\"origin\":\"https://exemple.fr\"}")).GetProperty("unlocked").GetBoolean(), "déjà déverrouillé");
        Assert.True(host.Asked == null, "déjà déverrouillé : asukey ne passe pas devant");
        Assert.True(BridgeServer.NeverSite("pas une adresse") == null, "adresse invalide");
    }

    [Test("Association en un clic : accord dans asukey, extension officielle reconnue, refus, une demande à la fois")]
    public static async Task OneClickPairing()
    {
        var host = new BridgeHost { Approve = true }; var port = FreePort();
        using var bridge = new BridgeServer(host, port);
        bridge.Start();
        static JsonElement Body(string r) => JsonElement.Parse(r[r.IndexOf('{', StringComparison.Ordinal)..]);
        const string Secret = "{\"secret\":\"0123456789abcdefghijklmnop\",\"name\":\"Google Chrome\"}";

        var ok = Body(await Http(port, Post(port, "pair/request", Secret, origin: BridgeServer.OfficialOrigins[0])));
        Assert.True(ok.GetProperty("ok").GetBoolean(), "autorisé dans asukey");
        var token = ok.GetProperty("token").GetString()!;
        Assert.True(host.Official == true && host.Browser == "Google Chrome", "extension officielle reconnue, nom du navigateur affiché");
        Assert.True(Body(await Http(port, Post(port, "status", "{}", token))).GetProperty("ok").GetBoolean(), "jeton valable");
        Assert.Equal(token, Body(await Http(port, Post(port, "pair/claim", "{\"secret\":\"0123456789abcdefghijklmnop\"}"))).GetProperty("token").GetString(), "réclamable si la fenêtre de l'extension s'est fermée");
        Assert.Equal("PAIR_DENIED", Body(await Http(port, Post(port, "pair/claim", "{\"secret\":\"0123456789abcdefghijklmnop\"}"))).GetProperty("error").GetString(), "une seule fois");
        Assert.Equal("INVALID", Body(await Http(port, Post(port, "pair/request", "{\"secret\":\"court\"}"))).GetProperty("error").GetString(), "secret trop court");

        host.Approve = false;
        var before = host.Settings.Browsers.Count;
        Assert.Equal("PAIR_DENIED", Body(await Http(port, Post(port, "pair/request", Secret, origin: "moz-extension://1234"))).GetProperty("error").GetString(), "refusé");
        Assert.True(host.Official == false, "Firefox : extension non vérifiable");
        Assert.Equal("PAIR_WAIT", Body(await Http(port, Post(port, "pair/request", Secret))).GetProperty("error").GetString(), "pas de nouvelle fenêtre juste après un refus");
        Assert.Equal(before, host.Settings.Browsers.Count, "aucun navigateur ajouté");
        Assert.Equal("ORIGIN", Body(await Http(port, Post(port, "pair/request", Secret, origin: "https://evil.example"))).GetProperty("error").GetString(), "page web refusée");

        // Caractères de contrôle retirés du nom du navigateur
        host.Approve = true;
        var (pcode, _) = bridge.NewPairingCode();
        var clean = Body(await Http(port, Post(port, "pair", "{\"code\":\"" + pcode + "\",\"name\":\"Chrome\\r\\nFake\"}", origin: BridgeServer.OfficialOrigins[0])));
        Assert.True(clean.GetProperty("ok").GetBoolean(), "appairage ok");
        Assert.Equal("ChromeFake", host.Settings.Browsers[^1].Name, "caractères de contrôle retirés");
    }

    private sealed class BridgeHost : IBridgeHost
    {
        public VaultSession? Session { get; set; }
        public AppSettings Settings { get; } = new();
        public string? Asked { get; set; }
        public bool Approve { get; set; }
        public bool? Official { get; set; }
        public string? Browser { get; set; }
        public Task<bool> ConfirmPairingAsync(string browser, bool official) { Browser = browser; Official = official; return Task.FromResult(Approve); }
        public void SaveSettings() { }
        public void ShowWindow() { }
        public void RequestUnlock(string site) => Asked = site;
        public Task<T> RunAsync<T>(Func<T> work) => Task.FromResult(work());
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        return port;
    }

    private static async Task<string> Http(int port, string raw)
    {
        using var c = new TcpClient();
        await c.ConnectAsync(IPAddress.Loopback, port);
        var st = c.GetStream();
        await st.WriteAsync(Encoding.ASCII.GetBytes(raw));
        using var r = new StreamReader(st, Encoding.UTF8);
        return await r.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static string Post(int port, string route, string body, string? token = null, string origin = "chrome-extension://abc") =>
        $"POST /v1/{route} HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nOrigin: {origin}\r\n" + (token != null ? $"Authorization: Bearer {token}\r\n" : "")
        + $"Content-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}";
}
