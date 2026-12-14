using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Asukey.Core.Bridge;
using Asukey.Core.Crypto;
using Asukey.Core.Json;
using Asukey.Core.Passkeys;
using Asukey.Core.Passkeys.Client;
using Asukey.Core.Settings;
using Asukey.Core.Tools;
using Asukey.Core.Vault;

namespace Asukey.Tests;

/// <summary>0.4.1 : déverrouillage par clé de sécurité FIDO2, alias e-mail (SimpleLogin, addy.io, Fastmail).</summary>
public static class V041Tests
{
    /* ---------------- Clé de sécurité FIDO2 ---------------- */

    [Test("Clé de sécurité : la sortie PRF ouvre le coffre, une autre clé ou un identifiant modifié non")]
    public static void SecurityKeyWrap()
    {
        var dir = Tmp.Dir();
        var path = Path.Combine(dir, "Coffre.vault");
        using (var s = VaultSession.Create(path, Tmp.Pw, null)) s.Save();
        byte[] dek;
        using (var s = VaultSession.OpenAsync(path, Tmp.Pw).GetAwaiter().GetResult()) dek = s.ExportKeyForWrapping();
        var credId = Enc.Random(48); var salt = SecurityKeyUnlock.NewSalt(); var prf = Enc.Random(32);
        var entry = SecurityKeyUnlock.Wrap(dek, credId, salt, prf, " YubiKey bleue ", path);
        Assert.Equal("YubiKey bleue", entry.Name, "nom nettoyé");
        Assert.Equal(Path.GetFullPath(path), entry.Vault, "chemin complet du coffre");
        Assert.False(entry.Ct.Contains(Enc.B64(dek), StringComparison.Ordinal), "clé des données jamais en clair");

        var back = SecurityKeyUnlock.Unwrap(entry, prf);
        Assert.Bytes(dek, back, "clé des données retrouvée");
        using (var s = VaultSession.OpenWithKey(path, back, audit: "unlock_security_key"))
            Assert.Equal("unlock_security_key", s.Data.Audit[^1].A, "journal : déverrouillage par clé de sécurité");

        Assert.Equal("SECURITY_KEY", Assert.Throws<VaultException>(() => SecurityKeyUnlock.Unwrap(entry, Enc.Random(32)), "autre clé").Code);
        var swapped = new SecurityKeyEntry { CredentialId = Enc.B64(Enc.Random(48)), Salt = entry.Salt, Iv = entry.Iv, Ct = entry.Ct, Vault = entry.Vault };
        Assert.Equal("SECURITY_KEY", Assert.Throws<VaultException>(() => SecurityKeyUnlock.Unwrap(swapped, prf), "identifiant échangé").Code);
        Assert.Equal("SECURITY_KEY", Assert.Throws<VaultException>(() => SecurityKeyUnlock.Unwrap(entry, Enc.Random(16)), "réponse tronquée").Code);
        var broken = new SecurityKeyEntry { CredentialId = entry.CredentialId, Salt = entry.Salt, Iv = "pas du base64 !", Ct = entry.Ct };
        Assert.Equal("SECURITY_KEY", Assert.Throws<VaultException>(() => SecurityKeyUnlock.Unwrap(broken, prf), "enregistrement abîmé").Code);

        // Le mot de passe maître change : la clé des données reste la même, la clé de sécurité aussi.
        using (var s = VaultSession.OpenAsync(path, Tmp.Pw).GetAwaiter().GetResult()) { s.ChangePasswordAsync(Tmp.Pw, "Autre-Mot-De-Passe-Solide-77").GetAwaiter().GetResult(); s.Save(); }
        using (var s = VaultSession.OpenWithKey(path, SecurityKeyUnlock.Unwrap(entry, prf))) Assert.True(s.Data != null, "toujours valable après changement de mot de passe");
    }

    [Test("Clé de sécurité : rangée dans les réglages par coffre, relue telle quelle")]
    public static void SecurityKeySettings()
    {
        var dir = Tmp.Dir();
        var a = Path.Combine(dir, "A.vault"); var b = Path.Combine(dir, "B.vault");
        var st = new AppSettings();
        st.SecurityKeys.Add(SecurityKeyUnlock.Wrap(Enc.Random(32), Enc.Random(32), SecurityKeyUnlock.NewSalt(), Enc.Random(32), "Clé A", a));
        st.SecurityKeys.Add(SecurityKeyUnlock.Wrap(Enc.Random(32), Enc.Random(32), SecurityKeyUnlock.NewSalt(), Enc.Random(32), "Clé B", b));
        st.AliasService = EmailAliases.Addy; st.AliasDomain = "exemple.fr";
        Assert.Equal(1, SecurityKeyUnlock.For(st.SecurityKeys, a.ToUpperInvariant()).Count, "chemin sans casse (Windows)");
        Assert.Equal("Clé B", SecurityKeyUnlock.For(st.SecurityKeys, b)[0].Name, "clé du bon coffre");
        Assert.Equal(0, SecurityKeyUnlock.For(st.SecurityKeys, Path.Combine(dir, "C.vault")).Count, "aucune pour un autre coffre");
        var json = JsonSerializer.Serialize(st, AsukeyJsonContext.Default.AppSettings);
        var again = JsonSerializer.Deserialize(json, AsukeyJsonContext.Default.AppSettings)!;
        Assert.Equal(2, again.SecurityKeys.Count, "clés relues");
        Assert.Equal(st.SecurityKeys[0].Ct, again.SecurityKeys[0].Ct, "enveloppe relue");
        Assert.Equal("addy", again.AliasService, "service d'alias relu");
        Assert.Equal("exemple.fr", again.AliasDomain, "domaine relu");
        var cd = JsonNode.Parse(SecurityKeyUnlock.ClientData("webauthn.get"))!;
        Assert.Equal("https://asukey.com", cd["origin"]!.GetValue<string>(), "données client : origine");
        Assert.Equal("webauthn.get", cd["type"]!.GetValue<string>(), "données client : type");
    }

    [Test("WebAuthn : structures natives identiques à webauthn.h (x64 / ARM64)")]
    public static unsafe void WebAuthnLayout()
    {
        if (IntPtr.Size != 8) return;
        // Tailles et positions calculées depuis webauthn.h (github.com/microsoft/webauthn) avec un compilateur C 64 bits.
        Assert.Equal(32, sizeof(WEBAUTHN_RP_ENTITY_INFORMATION), "RP");
        Assert.Equal(40, sizeof(WEBAUTHN_USER_ENTITY_INFORMATION), "utilisateur");
        Assert.Equal(24, sizeof(WEBAUTHN_CLIENT_DATA), "données client");
        Assert.Equal(24, sizeof(WEBAUTHN_COSE_CREDENTIAL_PARAMETER), "algorithme");
        Assert.Equal(16, sizeof(WEBAUTHN_COSE_CREDENTIAL_PARAMETERS), "algorithmes");
        Assert.Equal(24, sizeof(WEBAUTHN_CREDENTIAL), "identifiant");
        Assert.Equal(16, sizeof(WEBAUTHN_CREDENTIALS), "identifiants");
        Assert.Equal(24, sizeof(WEBAUTHN_EXTENSION), "extension");
        Assert.Equal(16, sizeof(WEBAUTHN_EXTENSIONS), "extensions");
        Assert.Equal(32, sizeof(WEBAUTHN_HMAC_SECRET_SALT), "sel");
        Assert.Equal(24, sizeof(WEBAUTHN_CRED_WITH_HMAC_SECRET_SALT), "sel par identifiant");
        Assert.Equal(24, sizeof(WEBAUTHN_HMAC_SECRET_SALT_VALUES), "liste de sels");
        Assert.Equal(72, (int)Marshal.OffsetOf<WEBAUTHN_AUTHENTICATOR_MAKE_CREDENTIAL_OPTIONS_V4>(nameof(WEBAUTHN_AUTHENTICATOR_MAKE_CREDENTIAL_OPTIONS_V4.pExcludeCredentialList)), "création : liste d'exclusion");
        Assert.Equal(96, sizeof(WEBAUTHN_AUTHENTICATOR_MAKE_CREDENTIAL_OPTIONS_V4), "options de création v4");
        Assert.Equal(104, (int)Marshal.OffsetOf<WEBAUTHN_AUTHENTICATOR_GET_ASSERTION_OPTIONS_V6>(nameof(WEBAUTHN_AUTHENTICATOR_GET_ASSERTION_OPTIONS_V6.pHmacSecretSaltValues)), "assertion : sels");
        Assert.Equal(120, sizeof(WEBAUTHN_AUTHENTICATOR_GET_ASSERTION_OPTIONS_V6), "options d'assertion v6");
        Assert.Equal(96, (int)Marshal.OffsetOf<WEBAUTHN_CREDENTIAL_ATTESTATION_V2>(nameof(WEBAUTHN_CREDENTIAL_ATTESTATION_V2.Extensions)), "attestation : extensions");
        Assert.Equal(32, (int)Marshal.OffsetOf<WEBAUTHN_ASSERTION_V3>(nameof(WEBAUTHN_ASSERTION_V3.Credential)), "assertion : identifiant");
        Assert.Equal(112, (int)Marshal.OffsetOf<WEBAUTHN_ASSERTION_V3>(nameof(WEBAUTHN_ASSERTION_V3.pHmacSecret)), "assertion : secret");
        if (!OperatingSystem.IsWindows()) Assert.Equal(0u, SecurityKeyClient.ApiVersion, "hors Windows : pas d'API");
    }

    /* ---------------- Alias e-mail ---------------- */

    private sealed class FakeHandler(Func<HttpRequestMessage, string?, (HttpStatusCode, string)> reply) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Req, string? Body)> Seen { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(ct);
            Seen.Add((request, body));
            var (code, text) = reply(request, body);
            return new HttpResponseMessage(code) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }

    [Test("Alias SimpleLogin : bonne requête, nom du site seul, alias renvoyé, jeton refusé")]
    public static async Task AliasSimpleLogin()
    {
        var h = new FakeHandler((_, _) => (HttpStatusCode.Created, "{\"alias\":\"tortue.agile123@simplelogin.com\",\"id\":1}"));
        using var http = new HttpClient(h);
        var a = await EmailAliases.CreateAsync(http, EmailAliases.SimpleLogin, " cle-api ", "https://www.exemple.fr/inscription?x=1");
        Assert.Equal("tortue.agile123@simplelogin.com", a, "alias");
        var (req, body) = h.Seen[0];
        Assert.Equal(HttpMethod.Post, req.Method, "POST");
        Assert.Equal("https://app.simplelogin.io/api/alias/random/new?hostname=exemple.fr", req.RequestUri!.ToString(), "adresse et site");
        Assert.Equal("cle-api", req.Headers.GetValues("Authentication").Single(), "en-tête Authentication");
        Assert.Equal("asukey : exemple.fr", JsonNode.Parse(body!)!["note"]!.GetValue<string>(), "note");

        var refused = new FakeHandler((_, _) => (HttpStatusCode.Unauthorized, "{\"error\":\"Wrong api key\"}"));
        using var http2 = new HttpClient(refused);
        Assert.Equal("TOKEN", (await Assert.ThrowsAsync<AliasException>(() => EmailAliases.CreateAsync(http2, EmailAliases.SimpleLogin, "x", "exemple.fr"))).Code, "jeton refusé");
        var odd = new FakeHandler((_, _) => (HttpStatusCode.Created, "{\"alias\":\"pas une adresse\"}"));
        using var http3 = new HttpClient(odd);
        Assert.Equal("RESPONSE", (await Assert.ThrowsAsync<AliasException>(() => EmailAliases.CreateAsync(http3, EmailAliases.SimpleLogin, "x", "exemple.fr"))).Code, "réponse sans adresse valable");
        Assert.Equal("TOKEN", (await Assert.ThrowsAsync<AliasException>(() => EmailAliases.CreateAsync(http3, EmailAliases.SimpleLogin, "  ", "exemple.fr"))).Code, "sans jeton");
        Assert.Equal("SERVICE", (await Assert.ThrowsAsync<AliasException>(() => EmailAliases.CreateAsync(http3, "", "x", "exemple.fr"))).Code, "sans service");
    }

    [Test("Alias addy.io : domaine choisi, serveur auto-hébergé en https seulement, erreur lisible")]
    public static async Task AliasAddy()
    {
        var h = new FakeHandler((_, _) => (HttpStatusCode.Created, "{\"data\":{\"id\":\"x\",\"email\":\"50c9e585@exemple.fr\"}}"));
        using var http = new HttpClient(h);
        var a = await EmailAliases.CreateAsync(http, EmailAliases.Addy, "jeton", "compte.exemple.org", domain: "exemple.fr", server: "https://addy.maison.fr/");
        Assert.Equal("50c9e585@exemple.fr", a, "alias");
        var (req, body) = h.Seen[0];
        Assert.Equal("https://addy.maison.fr/api/v1/aliases", req.RequestUri!.ToString(), "serveur auto-hébergé");
        Assert.Equal("Bearer jeton", req.Headers.Authorization!.ToString(), "Bearer");
        Assert.Equal("XMLHttpRequest", req.Headers.GetValues("X-Requested-With").Single(), "X-Requested-With");
        var j = JsonNode.Parse(body!)!;
        Assert.Equal("exemple.fr", j["domain"]!.GetValue<string>(), "domaine");
        Assert.Equal("asukey : compte.exemple.org", j["description"]!.GetValue<string>(), "description");
        await EmailAliases.CreateAsync(http, EmailAliases.Addy, "jeton", "exemple.org");
        Assert.Equal("anonaddy.me", JsonNode.Parse(h.Seen[1].Body!)!["domain"]!.GetValue<string>(), "domaine par défaut");
        Assert.Equal("https://app.addy.io/api/v1/aliases", h.Seen[1].Req.RequestUri!.ToString(), "serveur par défaut");
        Assert.Equal("SERVER", (await Assert.ThrowsAsync<AliasException>(() => EmailAliases.CreateAsync(http, EmailAliases.Addy, "jeton", "x.fr", server: "http://addy.maison.fr"))).Code, "http refusé");
        var limited = new FakeHandler((_, _) => ((HttpStatusCode)429, "{}"));
        using var http2 = new HttpClient(limited);
        Assert.Equal("LIMIT", (await Assert.ThrowsAsync<AliasException>(() => EmailAliases.CreateAsync(http2, EmailAliases.Addy, "jeton", "x.fr"))).Code, "limite atteinte");
        var bad = new FakeHandler((_, _) => (HttpStatusCode.UnprocessableEntity, "{\"message\":\"The domain is invalid.\"}"));
        using var http3 = new HttpClient(bad);
        var e = await Assert.ThrowsAsync<AliasException>(() => EmailAliases.CreateAsync(http3, EmailAliases.Addy, "jeton", "x.fr"));
        Assert.True(e.Message.Contains("The domain is invalid.", StringComparison.Ordinal), "message du service repris");
    }

    [Test("Alias Fastmail : session JMAP, MaskedEmail/set pour le site, jeton sans adresses masquées refusé")]
    public static async Task AliasFastmail()
    {
        const string Session = "{\"primaryAccounts\":{\"https://www.fastmail.com/dev/maskedemail\":\"u123\"},\"apiUrl\":\"https://api.fastmail.com/jmap/api/\"}";
        var h = new FakeHandler((req, body) => req.Method == HttpMethod.Get
            ? (HttpStatusCode.OK, Session)
            : (HttpStatusCode.OK, "{\"methodResponses\":[[\"MaskedEmail/set\",{\"created\":{\"asukey\":{\"email\":\"abc.def1234@fastmail.com\"}}},\"0\"]]}"));
        using var http = new HttpClient(h);
        var a = await EmailAliases.CreateAsync(http, EmailAliases.Fastmail, "fmu1-jeton", "https://exemple.fr");
        Assert.Equal("abc.def1234@fastmail.com", a, "adresse masquée");
        Assert.Equal("https://api.fastmail.com/.well-known/jmap", h.Seen[0].Req.RequestUri!.ToString(), "session");
        Assert.Equal("https://api.fastmail.com/jmap/api/", h.Seen[1].Req.RequestUri!.ToString(), "API");
        var call = JsonNode.Parse(h.Seen[1].Body!)!;
        var args = call["methodCalls"]![0]![1]!;
        Assert.Equal("MaskedEmail/set", call["methodCalls"]![0]![0]!.GetValue<string>(), "méthode");
        Assert.Equal("u123", args["accountId"]!.GetValue<string>(), "compte");
        Assert.Equal("exemple.fr", args["create"]!["asukey"]!["forDomain"]!.GetValue<string>(), "site");
        Assert.True(call["using"]!.AsArray().Any(x => x!.GetValue<string>() == "https://www.fastmail.com/dev/maskedemail"), "capacité masquée");

        var noCap = new FakeHandler((_, _) => (HttpStatusCode.OK, "{\"primaryAccounts\":{},\"apiUrl\":\"https://api.fastmail.com/jmap/api/\"}"));
        using var http2 = new HttpClient(noCap);
        Assert.Equal("TOKEN", (await Assert.ThrowsAsync<AliasException>(() => EmailAliases.CreateAsync(http2, EmailAliases.Fastmail, "x", "exemple.fr"))).Code, "jeton sans adresses masquées");

        // Une session qui renvoie l'API ailleurs ne reçoit pas le jeton : on reste sur le serveur de Fastmail.
        var elsewhere = new FakeHandler((req, _) => req.Method == HttpMethod.Get
            ? (HttpStatusCode.OK, "{\"primaryAccounts\":{\"https://www.fastmail.com/dev/maskedemail\":\"u1\"},\"apiUrl\":\"https://evil.example/api\"}")
            : (HttpStatusCode.OK, "{\"methodResponses\":[[\"MaskedEmail/set\",{\"notCreated\":{\"asukey\":{\"type\":\"forbidden\",\"description\":\"Refusé\"}}},\"0\"]]}"));
        using var http3 = new HttpClient(elsewhere);
        var e = await Assert.ThrowsAsync<AliasException>(() => EmailAliases.CreateAsync(http3, EmailAliases.Fastmail, "x", "exemple.fr"));
        Assert.Equal("api.fastmail.com", elsewhere.Seen[1].Req.RequestUri!.Host, "jeton jamais envoyé à un autre serveur");
        Assert.True(e.Message.Contains("Refusé", StringComparison.Ordinal), "raison de Fastmail reprise");
    }

    [Test("Alias : nom du site seul envoyé au service")]
    public static void AliasSite()
    {
        Assert.Equal("exemple.fr", EmailAliases.SiteOf("https://www.exemple.fr/compte/inscription?ref=abc"), "adresse complète");
        Assert.Equal("compte.exemple.fr", EmailAliases.SiteOf("compte.exemple.fr"), "nom d'hôte");
        Assert.Equal("", EmailAliases.SiteOf("  "), "vide");
        Assert.Equal("https://app.simplelogin.io/", EmailAliases.Server(EmailAliases.SimpleLogin, null).ToString(), "serveur du service");
        Assert.Equal("SERVER", Assert.Throws<AliasException>(() => EmailAliases.Server(EmailAliases.Addy, "ftp://x")).Code, "schéma refusé");
    }

    /* ---------------- Pont du navigateur ---------------- */

    private sealed class AliasHost : IBridgeHost
    {
        public VaultSession? Session { get; set; }
        public AppSettings Settings { get; } = new();
        public string? Site { get; private set; }
        public string? Notified { get; private set; }
        public bool Fail { get; set; }
        public void SaveSettings() { }
        public void ShowWindow() { }
        public void Notify(string message) => Notified = message;
        public Task<T> RunAsync<T>(Func<T> work) => Task.FromResult(work());
        public Task<string> CreateEmailAliasAsync(string site)
        {
            Site = site;
            return Fail ? Task.FromException<string>(new AliasException("TOKEN", "Jeton refusé")) : Task.FromResult("alias-" + site + "@relais.fr");
        }
    }

    [Test("Navigateur : « Créer un alias e-mail » dans le champ d'inscription, coffre ouvert et https exigés")]
    public static async Task BridgeAlias()
    {
        var dir = Tmp.Dir();
        using var s = VaultSession.Create(Path.Combine(dir, "Coffre.vault"), Tmp.Pw, null);
        var host = new AliasHost();
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        using var bridge = new BridgeServer(host, port);
        bridge.Start();
        var (code, _) = bridge.NewPairingCode();
        async Task<JsonElement> Raw(string route, string body, string? token = null)
        {
            using var c = new TcpClient();
            await c.ConnectAsync(IPAddress.Loopback, port);
            var st = c.GetStream();
            var raw = $"POST /v1/{route} HTTP/1.1\r\nHost: 127.0.0.1:{port}\r\nOrigin: chrome-extension://abc\r\n" + (token != null ? $"Authorization: Bearer {token}\r\n" : "")
                + $"Content-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}";
            await st.WriteAsync(Encoding.ASCII.GetBytes(raw));
            using var r = new StreamReader(st, Encoding.UTF8);
            var text = await r.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));
            return JsonElement.Parse(text[text.IndexOf('{', StringComparison.Ordinal)..]);
        }
        var token = (await Raw("pair", "{\"code\":\"" + code + "\",\"name\":\"Test\"}")).GetProperty("token").GetString()!;
        Task<JsonElement> Call(string route, string body) => Raw(route, body, token);

        Assert.False((await Call("status", "{}")).GetProperty("alias").GetBoolean(), "pas de service : pas de proposition");
        host.Settings.AliasService = EmailAliases.SimpleLogin;
        var st = await Call("status", "{}");
        Assert.True(st.GetProperty("alias").GetBoolean(), "service réglé : proposition dans le champ");
        Assert.Equal("SimpleLogin", st.GetProperty("aliasService").GetString(), "nom du service affiché");
        Assert.Equal("LOCKED", (await Call("alias/new", "{\"origin\":\"https://www.exemple.fr\"}")).GetProperty("error").GetString(), "verrouillé");
        host.Session = s;
        var r = await Call("alias/new", "{\"origin\":\"https://www.exemple.fr\"}");
        Assert.Equal("alias-www.exemple.fr@relais.fr", r.GetProperty("email").GetString(), "alias renvoyé");
        Assert.Equal("ORIGIN", (await Call("alias/new", "{\"origin\":\"http://exemple.fr\"}")).GetProperty("error").GetString(), "page http refusée");
        host.Settings.UsernameMode = "service";
        Assert.Equal("alias-autre.fr@relais.fr", (await Call("username", "{\"origin\":\"https://autre.fr\"}")).GetProperty("username").GetString(), "nom d'utilisateur = alias du service");
        host.Fail = true;
        Assert.Equal("ALIAS_TOKEN", (await Call("alias/new", "{\"origin\":\"https://exemple.fr\"}")).GetProperty("error").GetString(), "refus du service transmis");
        Assert.Equal("Jeton refusé", host.Notified, "message affiché dans asukey");
        host.Settings.AliasService = "";
        Assert.False((await Call("username", "{\"origin\":\"https://autre.fr\"}")).GetProperty("username").GetString()!.Contains('@', StringComparison.Ordinal), "service retiré : générateur habituel");
    }

    /* ---------------- Port du pont déjà pris ---------------- */
    [Test("Pont : port déjà pris par une autre copie signalé, repris dès qu'il se libère")]
    public static void BridgePortInUse()
    {
        var other = new TcpListener(IPAddress.Loopback, 0); other.Start();
        var port = ((IPEndPoint)other.LocalEndpoint).Port;
        using var bridge = new BridgeServer(new AliasHost(), port);
        bridge.Start();
        Assert.False(bridge.Listening, "port pris : pas d'écoute");
        Assert.Equal("PORT_IN_USE", bridge.Error, "cause lisible pour les réglages");
        other.Stop();
        bridge.Start();
        Assert.True(bridge.Listening, "port libéré : le pont reprend la main");
        Assert.True(bridge.Error == null, "plus d'erreur");
    }
}
