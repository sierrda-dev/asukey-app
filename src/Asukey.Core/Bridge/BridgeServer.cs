using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Asukey.Core.Crypto;
using Asukey.Core.Model;
using Asukey.Core.Passkeys;
using Asukey.Core.Security;
using Asukey.Core.Settings;
using Asukey.Core.Vault;

namespace Asukey.Core.Bridge;

/// <summary>Ce que l'application (WinUI ou CLI) fournit au pont.</summary>
public interface IBridgeHost
{
    VaultSession? Session { get; }
    AppSettings Settings { get; }
    void SaveSettings();
    void ShowWindow();
    /// <summary>
    /// Déverrouillage demandé depuis un champ du navigateur (0.4.0) : asukey passe au premier plan et lance Windows Hello
    /// s'il est disponible, puis rend la main au navigateur une fois déverrouillé.
    /// </summary>
    void RequestUnlock(string site) => ShowWindow();
    /// <summary>
    /// Association en un clic (0.4.0) : asukey passe devant et demande « Autoriser ce navigateur ? ». Vrai si
    /// l'utilisateur accepte. <paramref name="official"/> : la demande vient de l'extension publiée dans une boutique.
    /// </summary>
    Task<bool> ConfirmPairingAsync(string browser, bool official) => Task.FromResult(false);
    Task<bool> ConfirmPairingAsync(string browser, bool official, CancellationToken ct) => ConfirmPairingAsync(browser, official);
    /// <summary>
    /// Alias e-mail (0.4.1) : crée une adresse chez le service choisi (SimpleLogin, addy.io, Fastmail) pour ce site.
    /// Lève <see cref="Tools.AliasException"/> si aucun service n'est réglé ou si le service refuse.
    /// </summary>
    Task<string> CreateEmailAliasAsync(string site) => Task.FromException<string>(new BridgeException("ALIAS"));
    /// <summary>Mots de passe trouvés dans une fuite lors de la dernière vérification (1.0.0) ; null si aucune n'a été faite.</summary>
    IReadOnlyDictionary<string, int>? Breaches => null;
    /// <summary>« Le changer » dans la fenêtre de l'extension (1.0.0) : asukey passe devant et ouvre le changement pas à pas.</summary>
    void ChangePassword(string id) => ShowWindow();
    /// <summary>Exécute une opération sur le coffre dans le bon thread (thread UI pour l'application).</summary>
    Task<T> RunAsync<T>(Func<T> work);
    void Notify(string message) { }
}

public sealed class BridgeException(string code) : Exception(code) { public string Code { get; } = code; }

/// <summary>
/// Pont local entre Coffre et l'extension Chrome/Edge (même protocole que la version 2.x).
/// 127.0.0.1:47920 uniquement, Host vérifié (anti DNS-rebinding), Origin d'extension seulement,
/// appairage par code à usage unique puis jeton haché. Le remplissage ne livre un mot de passe
/// qu'à une origine qui correspond à l'adresse enregistrée dans l'élément.
/// </summary>
public sealed class BridgeServer(IBridgeHost host, int port = BridgeServer.DefaultPort) : IDisposable
{
    public const int DefaultPort = 47920;
    private const int MaxBody = 64 * 1024, MaxHeader = 8 * 1024;
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private (string Code, DateTime Expires, int Attempts)? _pairing;
    private readonly Lock _gate = new();
    /// <summary>Requêtes traitées en même temps, au plus (l'extension n'en ouvre que quelques-unes).</summary>
    internal const int MaxConnections = 32;
    /// <summary>Délai pour recevoir la requête complète : au-delà, la connexion est fermée.</summary>
    internal static TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(10);
    private readonly SemaphoreSlim _slots = new(MaxConnections, MaxConnections);

    public bool Listening { get; private set; }
    public string? Error { get; private set; }
    public int Port => port;

    public void Start()
    {
        try
        {
            _cts = new CancellationTokenSource();
            _listener = new TcpListener(IPAddress.Loopback, port);
            _listener.Server.ExclusiveAddressUse = true;
            _listener.Start(32);
            Listening = true; Error = null;
            _ = AcceptLoop(_cts.Token);
        }
        catch (SocketException e) { Listening = false; Error = e.SocketErrorCode == SocketError.AddressAlreadyInUse ? "PORT_IN_USE" : e.SocketErrorCode.ToString(); }
    }

    public void Stop() { _cts?.Cancel(); _listener?.Stop(); Listening = false; }
    public void Dispose() { Stop(); _cts?.Dispose(); _slots.Dispose(); }

    /* ---------------- Appairage ---------------- */
    public (string Code, DateTime Expires) NewPairingCode()
    {
        var c = new string(Enumerable.Range(0, 8).Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]).ToArray());
        var exp = DateTime.UtcNow.AddMinutes(5);
        lock (_gate) _pairing = (c, exp, 0);
        return (c[..4] + "-" + c[4..], exp);
    }

    private static string Sha(string s) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

    /* ---------------- Association en un clic (0.4.0) ----------------
     * L'extension demande l'association, asukey affiche « Autoriser ce navigateur ? » et l'utilisateur décide : rien à
     * recopier. Une seule demande à la fois, 5 secondes d'attente après un refus (un programme ne peut pas harceler
     * l'utilisateur de fenêtres). La fenêtre de l'extension se ferme quand asukey passe devant : le jeton reste donc
     * réclamable 2 minutes avec le secret de la demande (« pair/claim »), au cas où la réponse aurait été perdue. */
    /// <summary>Extensions publiées (Chrome Web Store, Edge Add-ons). Firefox donne une adresse différente à chaque installation.</summary>
    internal static readonly string[] OfficialOrigins = ["chrome-extension://enifbmdemcmalcmdpbhpjjenhoaepmhc", "chrome-extension://logfbppofeiooccdndjnipidfghlnnbp"];
    internal static TimeSpan PairAskTimeout { get; set; } = TimeSpan.FromSeconds(100);
    private bool _asking;
    private DateTime _nextAsk;
    private readonly Dictionary<string, (string Token, DateTime Expires)> _claims = [];

    private static string BrowserName(JsonObject body)
    {
        var raw = new string((Str(body, "name") ?? "Navigateur").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return raw.Length == 0 ? "Navigateur" : raw.Length > 60 ? raw[..60] : raw;
    }

    private string IssueToken(string name)
    {
        var token = Enc.B64Url(Enc.Random(32));
        var now = Clock.Now();
        lock (_gate)
        lock (host.Settings.SyncRoot)
        {
            host.Settings.Browsers.Add(new PairedBrowser { Id = Enc.Id(), Name = name, Hash = Sha(token), Created = now, LastUsed = now });
            host.SaveSettings();
        }
        return token;
    }

    private async Task<JsonObject> PairRequest(JsonObject body, string origin)
    {
        var secret = Str(body, "secret") ?? "";
        if (secret.Length is < 20 or > 200) throw new BridgeException("INVALID");
        lock (_gate)
        {
            if (_asking) throw new BridgeException("PAIR_BUSY");
            if (DateTime.UtcNow < _nextAsk) throw new BridgeException("PAIR_WAIT");
            _asking = true;
        }
        try
        {
            var name = BrowserName(body);
            bool ok;
            using var askCts = new CancellationTokenSource(PairAskTimeout);
            try { ok = await host.ConfirmPairingAsync(name, OfficialOrigins.Contains(origin, StringComparer.Ordinal), askCts.Token).WaitAsync(askCts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { ok = false; }
            if (!ok)
            {
                lock (_gate) _nextAsk = DateTime.UtcNow.AddSeconds(5);
                throw new BridgeException("PAIR_DENIED");
            }
            var token = IssueToken(name);
            lock (_gate)
            {
                foreach (var k in _claims.Where(c => c.Value.Expires < DateTime.UtcNow).Select(c => c.Key).ToList()) _claims.Remove(k);
                _claims[Sha(secret)] = (token, DateTime.UtcNow.AddMinutes(2));
            }
            return new JsonObject { ["token"] = token };
        }
        finally { lock (_gate) _asking = false; }
    }

    private JsonObject PairClaim(JsonObject body)
    {
        var key = Sha(Str(body, "secret") ?? "");
        lock (_gate)
        {
            if (_claims.Remove(key, out var c) && c.Expires >= DateTime.UtcNow) return new JsonObject { ["token"] = c.Token };
            throw new BridgeException(_asking ? "PAIR_PENDING" : "PAIR_DENIED");
        }
    }

    private JsonObject Pair(JsonObject body)
    {
        string expected;
        lock (_gate)
        {
            if (_pairing is not { } p || p.Expires < DateTime.UtcNow) throw new BridgeException("PAIR_EXPIRED");
            if (p.Attempts + 1 > 5) { _pairing = null; throw new BridgeException("PAIR_EXPIRED"); }
            _pairing = p with { Attempts = p.Attempts + 1 };
            expected = p.Code;
        }
        var norm = new string((Str(body, "code") ?? "").ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Sha(norm)), Encoding.ASCII.GetBytes(Sha(expected)))) throw new BridgeException("PAIR_CODE");
        lock (_gate) _pairing = null;
        return new JsonObject { ["token"] = IssueToken(BrowserName(body)) };
    }

    private PairedBrowser? Auth(string? authorization)
    {
        if (authorization is null || !authorization.StartsWith("Bearer ", StringComparison.Ordinal)) return null;
        var h = Encoding.ASCII.GetBytes(Sha(authorization[7..]));
        bool save = false;
        PairedBrowser? found;
        lock (_gate)
        lock (host.Settings.SyncRoot)
        {
            found = host.Settings.Browsers.FirstOrDefault(x => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(x.Hash), h));
            if (found != null && Clock.Now() - found.LastUsed > 60_000) { found.LastUsed = Clock.Now(); save = true; }
        }
        if (save) host.SaveSettings();
        return found;
    }

    public void Revoke(string id)
    {
        lock (_gate)
        lock (host.Settings.SyncRoot)
        {
            host.Settings.Browsers.RemoveAll(b => b.Id == id);
            host.SaveSettings();
        }
    }

    /* ---------------- Routes ---------------- */
    private VaultSession S => host.Session ?? throw new BridgeException("LOCKED");

    private static string? Str(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static string Origin(JsonObject b) => Str(b, "origin") ?? throw new BridgeException("ORIGIN");

    private Task<JsonObject> Route(string route, JsonObject b) => route switch
    {
        "status" => Task.FromResult(new JsonObject
        {
            ["unlocked"] = host.Session != null, ["user"] = host.Session?.Data.Profile?.FirstName ?? "",
            ["autofill"] = host.Settings.AutofillOffer, ["savePrompt"] = host.Settings.AutofillSavePrompt, ["version"] = Asukey.Core.Tools.UpdateInfo.Current,
            ["inlineMenu"] = host.Settings.AutofillInlineMenu, ["suki"] = !host.Settings.HasSuki ? "never" : host.Settings.Suki == "click" ? "click" : "always",
            ["alias"] = host.Settings.AliasService.Length > 0, ["aliasService"] = Tools.EmailAliases.Label(host.Settings.AliasService),
        }),
        "show" => host.RunAsync(() => { host.ShowWindow(); return new JsonObject(); }),
        "unlock" => host.RunAsync(() => { if (host.Session == null) host.RequestUnlock(Watchtower.HostOf(Str(b, "origin"))); return new JsonObject { ["unlocked"] = host.Session != null }; }), // fenêtre de l'extension : pas toujours de site
        "never/save" => host.RunAsync(() => NeverSave(b)),
        "passkey/list" => host.RunAsync(() => PasskeyList(b)),
        "passkey/create" => Task.Run(() => PasskeyCreate(b)),
        "passkey/get" => host.RunAsync(() => PasskeyGet(b)),
        "login/list" => host.RunAsync(() => LoginList(b)),
        "login/fill" => host.RunAsync(() => LoginFill(b)),
        "login/match" => host.RunAsync(() => LoginMatch(b)),
        "login/save" => Task.Run(() => LoginSave(b)),
        "sso/match" => host.RunAsync(() => SsoMatch(b)),
        "sso/save" => Task.Run(() => SsoSave(b)),
        "generate" => Task.FromResult(Generate(b)),
        "username" when host.Settings.UsernameMode == "service" && host.Settings.AliasService.Length > 0 => AliasNew(b, "username"),
        "username" => host.RunAsync(() => new JsonObject { ["username"] = Tools.UsernameGenerator.Generate(host.Settings.UsernameMode, email: host.Settings.AliasEmail.Length > 0 ? host.Settings.AliasEmail : null, site: Str(b, "origin")) }),
        "alias/new" => AliasNew(b, "email"),
        "fill/list" => host.RunAsync(() => FillList(b)),
        "fill/get" => host.RunAsync(() => FillGet(b)),
        // Fenêtre de l'extension (0.1.5.1) : liste, fiche et copie. L'extension ne les accepte que de sa propre fenêtre.
        "popup/items" => host.RunAsync(() => PopupItems(b)),
        "popup/item" => host.RunAsync(() => PopupItem(b)),
        "popup/copy" => host.RunAsync(() => PopupCopy(b)),
        "popup/change" => host.RunAsync(() => PopupChange(b)),
        _ => throw new BridgeException("ROUTE"),
    };

    /// <summary>
    /// Nouvel alias e-mail pour la page (0.4.1) : coffre ouvert exigé (le jeton du service n'est utilisé qu'à ce moment),
    /// origine https obligatoire, nom du site seulement envoyé au service.
    /// </summary>
    private async Task<JsonObject> AliasNew(JsonObject b, string key)
    {
        _ = S;
        var origin = Origin(b);
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var o) || (o.Scheme != "https" && o.Host is not ("localhost" or "127.0.0.1"))) throw new BridgeException("ORIGIN");
        if (host.Settings.AliasService.Length == 0) throw new BridgeException("ALIAS");
        try { return new JsonObject { [key] = await host.CreateEmailAliasAsync(o.Host).ConfigureAwait(false) }; }
        catch (Tools.AliasException e)
        {
            host.Notify(e.Message);
            throw new BridgeException("ALIAS_" + e.Code);
        }
    }

    private static bool Usable(VaultItem it) => it.Category == Categories.Login && it.IsActive;
    private string VaultName(string id) => S.Data.Vaults.FirstOrDefault(v => v.Id == id)?.Name ?? "";

    /// <summary>
    /// L'origine de la page correspond-elle à une adresse de l'élément ? Selon le comportement choisi pour chaque
    /// adresse (0.1.4) : par défaut tout le site (même domaine enregistrable : login.exemple.fr et www.exemple.fr),
    /// « host » cet hôte seulement, « never » jamais. Une page http n'est jamais remplie (sauf localhost).
    /// </summary>
    public static bool Matches(VaultItem it, string origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var o)) return false;
        var host = AutofillRules.Normalize(o.Host);
        var local = host is "localhost" or "127.0.0.1";
        if (o.Scheme != "https" && !local) return false;
        foreach (var (url, mode) in AutofillRules.Urls(it))
            if (AutofillRules.HostMatches(host, Watchtower.HostOf(url), mode)) return true;
        return false;
    }

    private JsonObject LoginList(JsonObject b)
    {
        var origin = Origin(b);
        var arr = new JsonArray();
        foreach (var it in S.Items.Where(Usable).Where(i => Matches(i, origin)).OrderByDescending(i => i.Fav).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).Take(30))
            arr.Add(new JsonObject
            {
                ["id"] = it.Id, ["title"] = it.Title, ["username"] = it.Field("username").Length > 0 ? it.Field("username") : it.Field("email"),
                ["vault"] = VaultName(it.VaultId), ["totp"] = it.Field("totp").Length > 0,
            });
        var r = new JsonObject { ["logins"] = arr };
        if (arr.Count == 0 && LookalikeOf(origin) is { } hit) r["lookalike"] = hit;
        return r;
    }

    /// <summary>
    /// Alerte de site trompeur (0.4.0) : la page imite-t-elle un site du coffre ? Seulement le domaine et le titre de
    /// l'élément imité, jamais ses identifiants.
    /// </summary>
    private JsonObject? LookalikeOf(string origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var o)) return null;
        var saved = S.Items.Where(Usable).SelectMany(it => AutofillRules.Urls(it).Select(u => (Watchtower.HostOf(u.Url), it.Title)));
        return Lookalike.Check(o.Host, saved) is { } hit ? new JsonObject { ["site"] = hit.Site, ["title"] = hit.Title, ["reason"] = hit.Reason } : null;
    }

    /// <summary>
    /// Mot de passe pour un champ de page (0.4.0) : règles connues du site, sinon attribut passwordrules et longueurs du
    /// champ ; sans règle, le générateur des réglages.
    /// </summary>
    private JsonObject Generate(JsonObject b)
    {
        static int? Int(JsonObject body, string k) => body[k] is JsonValue v && v.TryGetValue<double>(out var d) && d > 0 && d <= 4096 ? (int)d : null;
        static bool? Bool(JsonObject body, string k) => body[k] is JsonValue v && v.TryGetValue<bool>(out var flag) ? flag : null;
        var origin = Str(b, "origin");
        var baseOpts = host.Settings.Generator;
        var mode = Str(b, "mode");
        var opts = baseOpts with
        {
            Mode = mode is "random" or "memorable" or "pin" ? mode : baseOpts.Mode,
            Length = Int(b, "length") is { } len ? Math.Clamp(len, 8, 64) : baseOpts.Length,
            Words = Int(b, "words") is { } w ? Math.Clamp(w, 3, 12) : baseOpts.Words,
            PinLength = Int(b, "pinLength") is { } p ? Math.Clamp(p, 4, 12) : (mode == "pin" && Int(b, "length") is { } pl ? Math.Clamp(pl, 4, 12) : baseOpts.PinLength),
            Digits = Bool(b, "digits") ?? baseOpts.Digits,
            Symbols = Bool(b, "symbols") ?? baseOpts.Symbols,
        };
        var rules = PasswordRules.For(origin != null && Uri.TryCreate(origin, UriKind.Absolute, out var page) ? page.Host : null, Str(b, "rules"), Int(b, "minLength"), Int(b, "maxLength"));
        var pw = rules == null ? Generator.Generate(opts) : PasswordRules.Generate(rules, opts);
        var st = Strength.Evaluate(pw);
        var r = new JsonObject
        {
            ["password"] = pw,
            ["mode"] = opts.Mode,
            ["strength"] = new JsonObject { ["score"] = st.Score, ["label"] = st.Label },
        };
        // La fenêtre de l'extension part des réglages du générateur de l'app.
        r["options"] = new JsonObject { ["length"] = opts.Length, ["words"] = opts.Words, ["pinLength"] = opts.PinLength, ["digits"] = opts.Digits, ["symbols"] = opts.Symbols };
        if (rules != null) r["rules"] = rules.FromSite ? "site" : "field";
        return r;
    }

    /* ---------------- Fenêtre de l'extension (0.1.5.1) ---------------- */

    /// <summary>Identifiants : « suggestions » (site ouvert), « all », « fav » ; avec une recherche, dans tout le coffre.</summary>
    private JsonObject PopupItems(JsonObject b)
    {
        var origin = Str(b, "origin") ?? "";
        var query = (Str(b, "query") ?? "").Trim();
        var mode = Str(b, "mode") ?? "suggestions";
        IEnumerable<VaultItem> items = S.Items.Where(Usable);
        if (query.Length > 0)
            items = items.Where(i => i.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) || i.Field("username").Contains(query, StringComparison.CurrentCultureIgnoreCase)
                || i.Field("email").Contains(query, StringComparison.CurrentCultureIgnoreCase) || i.Field("url").Contains(query, StringComparison.CurrentCultureIgnoreCase));
        else if (mode == "fav") items = items.Where(i => i.Fav);
        else if (mode != "all") items = origin.Length > 0 ? items.Where(i => Matches(i, origin)) : [];
        var arr = new JsonArray();
        // Compté une fois pour toute la liste : chaque frappe dans la recherche la redemande.
        var uses = S.Items.Where(i => i.IsActive && i.Field("password").Length > 0).GroupBy(i => i.Field("password"), StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var similar = new Lazy<HashSet<string>>(() => Watchtower.SimilarIds(S.Items));
        foreach (var it in items.OrderByDescending(i => i.Fav).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).Take(200))
        {
            var row = new JsonObject
            {
                ["id"] = it.Id, ["title"] = it.Title, ["username"] = it.Field("username").Length > 0 ? it.Field("username") : it.Field("email"),
                ["fav"] = it.Fav, ["match"] = origin.Length > 0 && Matches(it, origin),
            };
            if (Problem(it, () => uses.GetValueOrDefault(it.Field("password")) > 1, () => similar.Value.Contains(it.Id)) is { } issue) row["issue"] = issue;
            arr.Add(row);
        }
        return new JsonObject { ["items"] = arr };
    }

    /// <summary>Fiche d'un identifiant, sans le mot de passe (masqué ; copié à la demande par popup/copy).</summary>
    private JsonObject PopupItem(JsonObject b)
    {
        var it = S.Get(Str(b, "id") ?? "") ?? throw new BridgeException("NOT_FOUND");
        if (!Usable(it)) throw new BridgeException("NOT_FOUND");
        var origin = Str(b, "origin") ?? "";
        var vault = S.Data.Vaults.FirstOrDefault(v => v.Id == it.VaultId);
        var urlList = AutofillRules.Urls(it).ToList();
        var urls = new JsonArray();
        foreach (var (url, _) in urlList) urls.Add(url);
        var tags = new JsonArray();
        foreach (var tag in it.Tags) tags.Add(tag);
        var r = new JsonObject
        {
            ["id"] = it.Id, ["title"] = it.Title, ["username"] = it.Field("username").Length > 0 ? it.Field("username") : it.Field("email"),
            ["urls"] = urls, ["tags"] = tags, ["vault"] = vault?.Name ?? "", ["vaultColor"] = vault?.Color ?? "#1a6ef5", ["fav"] = it.Fav,
            ["owner"] = S.Data.Profile?.FullName ?? "", ["match"] = origin.Length > 0 && Matches(it, origin),
            ["hasPassword"] = it.Field("password").Length > 0, ["notes"] = it.Notes.Length > 0,
            ["canTwoFactor"] = urlList.Any(u => Watchtower.SupportsTwoFactor(u.Url)),
            ["canPasskey"] = urlList.Any(u => Watchtower.SupportsPasskey(u.Url)),
        };
        if (it.Field("password") is { Length: > 0 } pw)
        {
            var st = Strength.Evaluate(pw);
            r["strength"] = new JsonObject { ["score"] = st.Score, ["label"] = st.Label };
        }
        if (it.Field("totp") is { Length: > 0 } otp)
        {
            try { var cfg = Totp.Parse(otp); var (code, left) = Totp.Generate(otp); r["totp"] = new JsonObject { ["code"] = code, ["left"] = left, ["period"] = cfg.Period }; } catch (FormatException) { }
        }
        if (it.Passkeys is { Count: > 0 } keys) r["passkey"] = new JsonObject { ["created"] = keys.Max(k => k.Created) }; // la date seulement, jamais la clé
        r["advice"] = PopupAdvice(it);
        return r;
    }

    /// <summary>
    /// Ce que Suki dit de cet identifiant (1.0.0), dans l'ordre de l'application : changement commencé, fuite, mot de
    /// passe réutilisé, faible, prévisible, similaire. Les alertes ignorées dans la Sentinelle le restent ici. Jamais le mot de passe lui-même.
    /// </summary>
    private JsonObject PopupAdvice(VaultItem it)
    {
        var a = new JsonObject { ["kind"] = "ok", ["canChange"] = S.CanEdit(it.VaultId) };
        if (it.Pending != null) { a["kind"] = "pending"; return a; }
        var same = Watchtower.SamePassword(S.Items, it);
        List<VaultItem>? similar = null;
        if (Problem(it, () => same.Count > 0, () => (similar = Watchtower.SimilarPasswords(S.Items, it)).Count > 0) is not { } kind) return a;
        a["kind"] = kind;
        if (kind == "reused") { a["count"] = same.Count; a["with"] = same[0].Title; }
        else if (kind == "predictable" && Watchtower.PredictableToken(it, it.Field("password")) is { } tok) a["token"] = tok;
        else if (kind == "similar" && similar is { Count: > 0 }) { a["count"] = similar.Count; a["with"] = similar[0].Title; }
        return a;
    }

    /// <summary>Le problème le plus grave du mot de passe : « breached », « reused », « weak », « predictable », « similar », ou null. Même réponse dans la liste et sur la fiche.</summary>
    private string? Problem(VaultItem it, Func<bool> reused, Func<bool>? similar = null)
    {
        bool Said(string kind) => it.Ignore?.Contains(kind) != true;
        var pw = it.Field("password");
        if (pw.Length == 0) return null;
        if (Said("breached") && ((host.Breaches is { } found && found.TryGetValue(pw, out var n) && n > 0) || (host.Breaches == null && host.Settings.BreachCheck && S.Data.Breaches?.Hashes is { Count: > 0 } saved && saved.Contains(VaultSession.BreachHash(pw))))) return "breached";
        if (Said("reused") && reused()) return "reused";
        if (Said("weak") && Strength.Evaluate(pw).Score < 2) return "weak";
        if (Said("predictable") && Watchtower.PredictableToken(it, pw) != null) return "predictable";
        return Said("similar") && similar?.Invoke() == true ? "similar" : null;
    }

    /// <summary>« Le changer » depuis la fenêtre de l'extension (1.0.0) : le changement se fait dans asukey, étape par étape.</summary>
    private JsonObject PopupChange(JsonObject b)
    {
        var it = S.Get(Str(b, "id") ?? "") ?? throw new BridgeException("NOT_FOUND");
        if (!Usable(it) || !S.CanEdit(it.VaultId)) throw new BridgeException("NOT_FOUND");
        host.ChangePassword(it.Id);
        return new JsonObject();
    }

    /// <summary>Copie d'un champ depuis la fenêtre de l'extension (noté dans le journal pour le mot de passe).</summary>
    private JsonObject PopupCopy(JsonObject b)
    {
        var it = S.Get(Str(b, "id") ?? "") ?? throw new BridgeException("NOT_FOUND");
        if (!Usable(it)) throw new BridgeException("NOT_FOUND");
        var field = Str(b, "field") ?? "";
        string value = field switch
        {
            "username" => it.Field("username").Length > 0 ? it.Field("username") : it.Field("email"),
            "password" => it.Field("password"),
            "totp" => it.Field("totp") is { Length: > 0 } otp ? Totp.Generate(otp).Code : "",
            _ => throw new BridgeException("FIELD"),
        };
        if (field != "username") S.LogAccess("copy", it, "extension");
        return new JsonObject { ["value"] = value };
    }

    private JsonObject LoginFill(JsonObject b)
    {
        var origin = Origin(b);
        var it = S.Get(Str(b, "id") ?? "") ?? throw new BridgeException("NOT_FOUND");
        if (!Usable(it) || !Matches(it, origin)) throw new BridgeException("ORIGIN_MISMATCH");
        var r = new JsonObject { ["username"] = it.Field("username").Length > 0 ? it.Field("username") : it.Field("email"), ["password"] = it.Field("password") };
        if (it.Field("totp") is { Length: > 0 } otp) { try { r["totp"] = Totp.Generate(otp).Code; } catch (FormatException) { } }
        S.LogAccess("autofill", it, new Uri(origin).Host);
        NoteFirstFill();
        return r;
    }

    /// <summary>Après envoi d'un formulaire : rien à faire, mise à jour proposée ou nouvel élément.</summary>
    private JsonObject LoginMatch(JsonObject b)
    {
        var origin = Origin(b); var user = Str(b, "username") ?? ""; var pw = Str(b, "password") ?? "";
        if (pw.Length == 0) return new JsonObject { ["state"] = "none" };
        if (NeverSite(origin) is { } never)
        {
            bool skipped;
            lock (host.Settings.SyncRoot) skipped = host.Settings.AutofillNeverSave.Contains(never);
            if (skipped) return new JsonObject { ["state"] = "never" }; // avant le coffre : rien à déverrouiller
        }
        var cands = S.Items.Where(Usable).Where(i => Matches(i, origin)).ToList();
        if (cands.Any(i => i.Field("password") == pw)) return new JsonObject { ["state"] = "same" };
        var same = cands.FirstOrDefault(i => user.Length > 0 && (i.Field("username") == user || i.Field("email") == user)) ?? (user.Length == 0 && cands.Count == 1 ? cands[0] : null);
        if (same != null) return new JsonObject { ["state"] = S.CanEdit(same.VaultId) ? "update" : "readonly", ["id"] = same.Id, ["title"] = same.Title };
        var r = new JsonObject { ["state"] = "new", ["title"] = Watchtower.HostOf(origin) };
        if (cands.Count == 0 && LookalikeOf(origin) is { } hit) r["lookalike"] = hit;
        return r;
    }

    /* ---------- « Jamais pour ce site » (0.4.0) ---------- */
    internal const int MaxNeverSites = 500;

    /// <summary>Domaine enregistrable de la page (« compte.exemple.fr » → « exemple.fr »), ou null pour une adresse invalide.</summary>
    internal static string? NeverSite(string origin)
    {
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var u) || u.Host.Length == 0) return null;
        return AutofillRules.SiteOf(u.IdnHost.ToLowerInvariant());
    }

    private JsonObject NeverSave(JsonObject b)
    {
        var site = NeverSite(Origin(b)) ?? throw new BridgeException("ORIGIN");
        bool added = false;
        lock (host.Settings.SyncRoot)
        {
            var list = host.Settings.AutofillNeverSave;
            if (!list.Contains(site))
            {
                list.Add(site);
                if (list.Count > MaxNeverSites) list.RemoveRange(0, list.Count - MaxNeverSites);
                added = true;
            }
        }
        if (added) host.SaveSettings();
        return new JsonObject { ["site"] = site };
    }

    private JsonObject LoginSave(JsonObject b)
    {
        var origin = Origin(b); var user = (Str(b, "username") ?? "").Trim(); var pw = Str(b, "password") ?? "";
        if (pw.Length == 0 || pw.Length > 4096 || user.Length > 300) throw new BridgeException("INVALID");
        VaultItem it;
        if (Str(b, "id") is { Length: > 0 } id)
        {
            var cur = S.Get(id) ?? throw new BridgeException("NOT_FOUND");
            if (!Usable(cur) || !Matches(cur, origin)) throw new BridgeException("ORIGIN_MISMATCH");
            it = cur.Clone();
            it.Fields["password"] = pw;
            if (user.Length > 0 && it.Field("username").Length == 0 && it.Field("email") != user) it.Fields["username"] = user;
        }
        else
        {
            it = S.NewItem(Categories.Login);
            var u = new Uri(origin);
            it.Title = (Str(b, "title") is { Length: > 0 } t ? t : Watchtower.HostOf(origin)).Trim();
            if (user.Length > 0) it.Fields["username"] = user;
            it.Fields["password"] = pw; it.Fields["url"] = u.GetLeftPart(UriPartial.Authority);
        }
        S.Upsert(it);
        host.Notify(Str(b, "id") is { Length: > 0 } ? $"Mot de passe mis à jour : {it.Title}" : $"Identifiant enregistré : {it.Title}");
        return new JsonObject { ["id"] = it.Id, ["title"] = it.Title };
    }

    /* ---------- « Continuer avec Google » (0.2.0) ---------- */
    private static readonly string[] SsoProviders = ["Google", "Apple", "Microsoft", "Facebook", "GitHub"];

    private static string Provider(JsonObject b) =>
        Str(b, "provider") is { } p && Array.IndexOf(SsoProviders, p) >= 0 ? p : throw new BridgeException("INVALID");

    /// <summary>
    /// Compte ouvert par un service de connexion : « same » s'il est déjà noté, « update » si un identifiant du site
    /// existe sans service noté (un seul, modifiable), sinon « new ».
    /// </summary>
    private JsonObject SsoMatch(JsonObject b)
    {
        var origin = Origin(b); var provider = Provider(b);
        var cands = S.Items.Where(Usable).Where(i => Matches(i, origin)).ToList();
        if (cands.Any(i => string.Equals(i.Field("signin"), provider, StringComparison.OrdinalIgnoreCase))) return new JsonObject { ["state"] = "same" };
        var bare = cands.Where(i => i.Field("signin").Length == 0 && i.Field("password").Length == 0).ToList();
        if (bare.Count == 1) return new JsonObject { ["state"] = S.CanEdit(bare[0].VaultId) ? "update" : "readonly", ["id"] = bare[0].Id, ["title"] = bare[0].Title };
        return new JsonObject { ["state"] = "new", ["title"] = Watchtower.HostOf(origin) };
    }

    private JsonObject SsoSave(JsonObject b)
    {
        var origin = Origin(b); var provider = Provider(b);
        VaultItem it;
        if (Str(b, "id") is { Length: > 0 } id)
        {
            var cur = S.Get(id) ?? throw new BridgeException("NOT_FOUND");
            if (!Usable(cur) || !Matches(cur, origin)) throw new BridgeException("ORIGIN_MISMATCH");
            it = cur.Clone();
        }
        else
        {
            it = S.NewItem(Categories.Login);
            it.Title = Watchtower.HostOf(origin);
            it.Fields["url"] = new Uri(origin).GetLeftPart(UriPartial.Authority);
        }
        it.Fields["signin"] = provider;
        S.Upsert(it);
        host.Notify($"Identifiant enregistré : {it.Title} (se connecte avec {provider})");
        return new JsonObject { ["id"] = it.Id, ["title"] = it.Title };
    }

    /* ---------- Cartes et identités (0.0.6) ---------- */
    private static readonly string[] CardFields = ["holder", "number", "expiry", "cvc"];
    private static readonly string[] IdentityFields = ["firstName", "lastName", "email", "phone", "address", "birthDate"];

    private JsonObject FillList(JsonObject b)
    {
        if (!Uri.TryCreate(Origin(b), UriKind.Absolute, out var o) || (o.Scheme != "https" && o.Host is not ("localhost" or "127.0.0.1"))) throw new BridgeException("ORIGIN");
        var kind = Str(b, "kind") == "card" ? Categories.Card : Categories.Identity;
        var arr = new JsonArray();
        var preferred = S.DefaultFill(kind)?.Id; // identité / carte par défaut de la page Profil en tête
        foreach (var it in S.Items.Where(i => i.IsActive && i.Category == kind).OrderByDescending(i => i.Id == preferred).ThenByDescending(i => i.Fav).ThenBy(i => i.Title, StringComparer.CurrentCultureIgnoreCase).Take(30))
        {
            var sub = kind == Categories.Card
                ? (it.Field("number").Length >= 4 ? "•••• " + it.Field("number")[^4..] : "") + (it.Field("expiry").Length > 0 ? " · " + it.Field("expiry") : "")
                : $"{it.Field("firstName")} {it.Field("lastName")}".Trim() + (it.Field("email").Length > 0 ? " · " + it.Field("email") : "");
            arr.Add(new JsonObject { ["id"] = it.Id, ["title"] = it.Title, ["sub"] = sub });
        }
        return new JsonObject { ["items"] = arr };
    }

    private JsonObject FillGet(JsonObject b)
    {
        var origin = Origin(b);
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var o) || (o.Scheme != "https" && o.Host is not ("localhost" or "127.0.0.1"))) throw new BridgeException("ORIGIN");
        var it = S.Get(Str(b, "id") ?? "") ?? throw new BridgeException("NOT_FOUND");
        if (!it.IsActive || it.Category is not (Categories.Card or Categories.Identity)) throw new BridgeException("NOT_FOUND");
        var fields = new JsonObject();
        foreach (var k in it.Category == Categories.Card ? CardFields : IdentityFields)
            if (it.Field(k).Length > 0) fields[k] = it.Field(k);
        S.LogAccess("autofill", it, o.Host);
        NoteFirstFill();
        return new JsonObject { ["category"] = it.Category, ["fields"] = fields };
    }

    /// <summary>Premier remplissage : le conseil navigateur ne revient plus. Aucun secret n'est enregistré.</summary>
    private void NoteFirstFill()
    {
        lock (host.Settings.SyncRoot)
        {
            if (host.Settings.FirstBrowserFill) return;
            host.Settings.FirstBrowserFill = true;
        }
        host.SaveSettings();
    }

    private JsonObject PasskeyList(JsonObject b)
    {
        var rpId = Authenticator.CheckRp(Origin(b), Str(b, "rpId"));
        var allow = (b["allow"] as JsonArray)?.Select(x => x?.GetValue<string>()).OfType<string>();
        var arr = new JsonArray();
        foreach (var (it, p) in PasskeyStore.Find(S, rpId, allow))
            arr.Add(new JsonObject { ["id"] = p.Id, ["userName"] = p.UserName, ["displayName"] = p.UserDisplayName, ["title"] = it.Title, ["vault"] = VaultName(it.VaultId) });
        return new JsonObject { ["rpId"] = rpId, ["passkeys"] = arr };
    }

    private JsonObject PasskeyCreate(JsonObject b)
    {
        var s = S;
        var exclude = (b["exclude"] as JsonArray)?.Select(x => x?.GetValue<string>()).OfType<string>() ?? [];
        if (PasskeyStore.AnyExists(s, exclude)) throw new BridgeException("EXCLUDED");
        var user = b["user"] as JsonObject ?? [];
        var (rec, resp) = Authenticator.Create(new CreateRequest(Origin(b), Str(b, "rpId"), Str(b, "rpName"), Str(user, "id") ?? "", Str(user, "name"), Str(user, "displayName"), Str(b, "clientDataJSON") ?? ""));
        var item = PasskeyStore.Save(s, rec);
        return new JsonObject { ["credential"] = JsonSerializer.SerializeToNode(resp, Json.Canon.Options), ["item"] = item.Title };
    }

    private JsonObject PasskeyGet(JsonObject b)
    {
        if (PasskeyStore.ById(S, Str(b, "credentialId") ?? "") is not { } m) throw new BridgeException("NOT_FOUND");
        var a = Authenticator.Assert(m.Passkey, Origin(b), Str(b, "rpId"), Str(b, "clientDataJSON") ?? "");
        S.LogAccess("passkey", m.Item, m.Passkey.RpId);
        return new JsonObject { ["assertion"] = JsonSerializer.SerializeToNode(a, Json.Canon.Options) };
    }

    /* ---------------- HTTP minimal ---------------- */
    private async Task AcceptLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient c;
            try { c = await _listener!.AcceptTcpClientAsync(ct).ConfigureAwait(false); }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { return; }
            // Connexions simultanées plafonnées (0.1.6.1) : un programme local ne peut pas épuiser la mémoire du pont.
            if (!_slots.Wait(0, CancellationToken.None)) { c.Dispose(); continue; }
            _ = Task.Run(async () => { try { await Serve(c, ct).ConfigureAwait(false); } finally { _slots.Release(); } }, ct);
        }
    }

    private async Task Serve(TcpClient client, CancellationToken ct)
    {
        using var _ = client;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(120)); // laisse le temps de confirmer dans l'application
        var stream = client.GetStream();
        try
        {
            if (client.Client.RemoteEndPoint is not IPEndPoint ep || !IPAddress.IsLoopback(ep.Address)) { await Send(stream, 403, Err("REMOTE"), timeout.Token); return; }
            // La requête doit arriver vite (0.1.6.1) ; seul son traitement (confirmation dans l'application) peut durer.
            using var reading = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            reading.CancelAfter(RequestTimeout);
            var (method, path, headers, body) = await ReadRequest(stream, reading.Token).ConfigureAwait(false);
            if (headers.GetValueOrDefault("host") != $"127.0.0.1:{port}") { await Send(stream, 421, Err("HOST"), timeout.Token); return; }
            var origin = headers.GetValueOrDefault("origin") ?? "";
            if (origin.Length > 0 && !origin.StartsWith("chrome-extension://", StringComparison.Ordinal) && !origin.StartsWith("extension://", StringComparison.Ordinal)
                && !origin.StartsWith("moz-extension://", StringComparison.Ordinal)) // Firefox (0.0.9)
            { await Send(stream, 403, Err("ORIGIN"), timeout.Token); return; }
            if (method != "POST") { await Send(stream, 405, Err("METHOD"), timeout.Token); return; }
            var route = path.StartsWith("/v1/", StringComparison.Ordinal) ? path[4..].Split('?')[0] : "";
            JsonObject req;
            try { req = (body.Length == 0 ? new JsonObject() : JsonNode.Parse(body) as JsonObject) ?? throw new JsonException(); }
            catch (JsonException) { await Send(stream, 400, Err("JSON"), timeout.Token); return; }
            JsonObject res;
            try
            {
                if (route == "pair") res = Pair(req);
                else if (route == "pair/request") res = await PairRequest(req, origin).ConfigureAwait(false);
                else if (route == "pair/claim") res = PairClaim(req);
                else if (Auth(headers.GetValueOrDefault("authorization")) == null) { await Send(stream, 401, Err("UNPAIRED"), timeout.Token); return; }
                else res = await Route(route, req).ConfigureAwait(false);
                res["ok"] = true;
            }
            catch (BridgeException e) { res = Err(e.Code); }
            catch (PasskeyException e) { res = Err(e.Code); }
            catch (VaultException e) { res = Err(e.Code); }
            await Send(stream, 200, res, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or FormatException or InvalidDataException) { }
    }

    private static JsonObject Err(string code) => new() { ["ok"] = false, ["error"] = code };

    private static async Task<(string Method, string Path, Dictionary<string, string> Headers, byte[] Body)> ReadRequest(NetworkStream s, CancellationToken ct)
    {
        var buf = new byte[MaxHeader + MaxBody]; var len = 0; var headerEnd = -1;
        while (headerEnd < 0)
        {
            if (len >= MaxHeader) throw new InvalidDataException();
            var n = await s.ReadAsync(buf.AsMemory(len, MaxHeader - len), ct).ConfigureAwait(false);
            if (n == 0) throw new IOException();
            len += n;
            headerEnd = buf.AsSpan(0, len).IndexOf("\r\n\r\n"u8);
        }
        var lines = Encoding.ASCII.GetString(buf, 0, headerEnd).Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length != 3) throw new InvalidDataException();
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var l in lines.Skip(1)) { var i = l.IndexOf(':', StringComparison.Ordinal); if (i > 0) headers[l[..i].Trim()] = l[(i + 1)..].Trim(); }
        if (headers.ContainsKey("transfer-encoding")) throw new InvalidDataException();
        var cl = headers.TryGetValue("content-length", out var v) && int.TryParse(v, out var x) ? x : 0;
        if (cl is < 0 or > MaxBody) throw new InvalidDataException();
        var start = headerEnd + 4;
        while (len - start < cl)
        {
            var n = await s.ReadAsync(buf.AsMemory(len, start + cl - len), ct).ConfigureAwait(false);
            if (n == 0) throw new IOException();
            len += n;
        }
        return (first[0], first[1], headers, buf[start..(start + cl)]);
    }

    private static async Task Send(NetworkStream s, int code, JsonObject body, CancellationToken ct)
    {
        var json = Encoding.UTF8.GetBytes(body.ToJsonString());
        var head = $"HTTP/1.1 {code} {(code == 200 ? "OK" : "Error")}\r\nContent-Type: application/json\r\nCache-Control: no-store\r\nContent-Length: {json.Length}\r\nConnection: close\r\n\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(head), ct).ConfigureAwait(false);
        await s.WriteAsync(json, ct).ConfigureAwait(false);
    }
}
