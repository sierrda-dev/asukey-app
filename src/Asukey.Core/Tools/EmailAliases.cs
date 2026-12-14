using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using static Asukey.Core.L10n.Strings;

namespace Asukey.Core.Tools;

/// <summary>
/// Alias e-mail (0.4.1) : une adresse différente pour chaque site, créée chez un service de transfert qui renvoie les
/// messages vers ta vraie boîte. Un site qui fuit ou revend l'adresse ne révèle pas la tienne, et l'alias se coupe en
/// un clic chez le service. asukey appelle seulement l'API du service choisi, avec le jeton que tu y as créé, et
/// n'envoie que le nom du site (pour la note de l'alias).
///   SimpleLogin : POST /api/alias/random/new?hostname=…, en-tête « Authentication: clé » → « alias ».
///   addy.io     : POST /api/v1/aliases { domain, description }, Bearer → « data.email ».
///   Fastmail    : JMAP, session /.well-known/jmap puis MaskedEmail/set { forDomain } → « created.*.email ».
/// </summary>
public static class EmailAliases
{
    public const string SimpleLogin = "simplelogin", Addy = "addy", Fastmail = "fastmail";
    public static readonly IReadOnlyList<string> Services = [SimpleLogin, Addy, Fastmail];

    public static string Label(string service) => service switch
    {
        SimpleLogin => "SimpleLogin",
        Addy => "addy.io",
        Fastmail => "Fastmail",
        _ => "",
    };

    /// <summary>Page du service où l'on crée le jeton d'API.</summary>
    public static string TokenPage(string service) => service switch
    {
        SimpleLogin => "https://app.simplelogin.io/dashboard/api_key",
        Addy => "https://app.addy.io/settings/api",
        Fastmail => "https://app.fastmail.com/settings/security/tokens",
        _ => "",
    };

    public static string DefaultServer(string service) => service switch
    {
        SimpleLogin => "https://app.simplelogin.io",
        Addy => "https://app.addy.io",
        Fastmail => "https://api.fastmail.com",
        _ => throw new AliasException("SERVICE", T("Choisis un service d'alias dans Réglages › Générateur.")),
    };

    /// <summary>Adresse du serveur : celle du service, ou un serveur auto-hébergé, toujours en https.</summary>
    public static Uri Server(string service, string? custom)
    {
        var raw = string.IsNullOrWhiteSpace(custom) ? DefaultServer(service) : custom.Trim().TrimEnd('/');
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || u.Host.Length == 0)
            throw new AliasException("SERVER", T("L'adresse du serveur d'alias doit commencer par https://"));
        return new Uri(u.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/");
    }

    /// <summary>Site tel qu'envoyé au service : nom d'hôte seul (« https://www.exemple.fr/login » → « exemple.fr »).</summary>
    public static string SiteOf(string? site)
    {
        var s = (site ?? "").Trim();
        if (s.Length == 0) return "";
        var host = Security.Watchtower.HostOf(s);
        if (host.Length == 0) host = s;
        if (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) host = host[4..];
        return host.Length > 253 ? host[..253] : host.ToLowerInvariant();
    }

    public static string Note(string site) => site.Length > 0 ? $"asukey : {site}" : "asukey";

    /// <summary>Crée un alias et renvoie l'adresse. Lève <see cref="AliasException"/> avec un message lisible.</summary>
    public static async Task<string> CreateAsync(HttpClient http, string service, string token, string? site, string? domain = null, string? server = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(token)) throw new AliasException("TOKEN", T("Ajoute ton jeton d'API dans Réglages › Générateur."));
        var host = SiteOf(site);
        var baseUri = Server(service, server);
        try
        {
            return service switch
            {
                SimpleLogin => await SimpleLoginAsync(http, baseUri, token.Trim(), host, ct).ConfigureAwait(false),
                Addy => await AddyAsync(http, baseUri, token.Trim(), host, domain, ct).ConfigureAwait(false),
                Fastmail => await FastmailAsync(http, baseUri, token.Trim(), host, ct).ConfigureAwait(false),
                _ => throw new AliasException("SERVICE", T("Choisis un service d'alias dans Réglages › Générateur.")),
            };
        }
        catch (HttpRequestException e) { throw new AliasException("NETWORK", T("{0} est injoignable : {1}", Label(service), e.Message)); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new AliasException("NETWORK", T("{0} ne répond pas.", Label(service))); }
        catch (System.Text.Json.JsonException) { throw new AliasException("RESPONSE", T("Réponse inattendue de {0}.", Label(service))); }
    }

    private static StringContent Json(JsonNode body) => new(body.ToJsonString(), Encoding.UTF8, "application/json");

    private static async Task<JsonNode?> SendAsync(HttpClient http, HttpRequestMessage req, string service, CancellationToken ct)
    {
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var res = await http.SendAsync(req, ct).ConfigureAwait(false);
        var text = await res.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new AliasException("TOKEN", T("{0} refuse le jeton d'API : vérifie-le dans Réglages › Générateur.", Label(service)));
        if ((int)res.StatusCode == 429) throw new AliasException("LIMIT", T("{0} limite le nombre d'alias : réessaie plus tard.", Label(service)));
        if (!res.IsSuccessStatusCode)
        {
            var detail = TryParse(text) is JsonObject o ? (Str(o, "error") ?? Str(o, "message")) : null;
            throw new AliasException("HTTP", $"{Label(service)} : {(detail is { Length: > 0 } ? detail : T("erreur {0}", (int)res.StatusCode))}");
        }
        return TryParse(text) ?? throw new AliasException("RESPONSE", T("Réponse inattendue de {0}.", Label(service)));
    }

    private static JsonNode? TryParse(string text) { try { return JsonNode.Parse(text); } catch (System.Text.Json.JsonException) { return null; } }
    private static string? Str(JsonObject? o, string k) => o?[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static string CheckEmail(string? email, string service)
    {
        var e = (email ?? "").Trim();
        var at = e.IndexOf('@', StringComparison.Ordinal);
        if (at <= 0 || at == e.Length - 1 || e.Length > 254 || e.Any(char.IsWhiteSpace)) throw new AliasException("RESPONSE", T("Réponse inattendue de {0}.", Label(service)));
        return e;
    }

    private static async Task<string> SimpleLoginAsync(HttpClient http, Uri server, string token, string host, CancellationToken ct)
    {
        var url = new Uri(server, "api/alias/random/new" + (host.Length > 0 ? "?hostname=" + Uri.EscapeDataString(host) : ""));
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = Json(new JsonObject { ["note"] = Note(host) }) };
        req.Headers.TryAddWithoutValidation("Authentication", token);
        var r = await SendAsync(http, req, SimpleLogin, ct).ConfigureAwait(false);
        return CheckEmail(Str(r as JsonObject, "alias"), SimpleLogin);
    }

    private static async Task<string> AddyAsync(HttpClient http, Uri server, string token, string host, string? domain, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, new Uri(server, "api/v1/aliases"))
        {
            Content = Json(new JsonObject { ["domain"] = string.IsNullOrWhiteSpace(domain) ? "anonaddy.me" : domain.Trim(), ["description"] = Note(host) }),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");
        var r = await SendAsync(http, req, Addy, ct).ConfigureAwait(false);
        return CheckEmail(Str(r?["data"] as JsonObject, "email"), Addy);
    }

    internal const string MaskedEmailCapability = "https://www.fastmail.com/dev/maskedemail";

    private static async Task<string> FastmailAsync(HttpClient http, Uri server, string token, string host, CancellationToken ct)
    {
        // Session JMAP : compte principal pour les adresses masquées, et adresse de l'API.
        JsonObject session;
        using (var req = new HttpRequestMessage(HttpMethod.Get, new Uri(server, ".well-known/jmap")))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            session = await SendAsync(http, req, Fastmail, ct).ConfigureAwait(false) as JsonObject ?? throw new AliasException("RESPONSE", T("Réponse inattendue de {0}.", "Fastmail"));
        }
        var account = Str(session["primaryAccounts"] as JsonObject, MaskedEmailCapability)
            ?? throw new AliasException("TOKEN", T("Ce jeton Fastmail n'autorise pas les adresses masquées (Masked Email)."));
        // L'adresse de l'API donnée par la session n'est suivie que sur le même serveur (pas de jeton envoyé ailleurs).
        var api = Str(session, "apiUrl") is { } a && Uri.TryCreate(server, a, out var au) && au.Scheme == Uri.UriSchemeHttps && au.Host == server.Host ? au : new Uri(server, "jmap/api/");
        var body = new JsonObject
        {
            ["using"] = new JsonArray("urn:ietf:params:jmap:core", MaskedEmailCapability),
            ["methodCalls"] = new JsonArray(new JsonArray("MaskedEmail/set", new JsonObject
            {
                ["accountId"] = account,
                ["create"] = new JsonObject
                {
                    ["asukey"] = new JsonObject { ["state"] = "enabled", ["forDomain"] = host, ["description"] = Note(host) },
                },
            }, "0")),
        };
        using var call = new HttpRequestMessage(HttpMethod.Post, api) { Content = Json(body) };
        call.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var r = await SendAsync(http, call, Fastmail, ct).ConfigureAwait(false);
        if (r?["methodResponses"] is not JsonArray { Count: > 0 } responses || responses[0] is not JsonArray { Count: >= 2 } first)
            throw new AliasException("RESPONSE", T("Réponse inattendue de {0}.", "Fastmail"));
        var result = first[1] as JsonObject;
        if (first[0]?.GetValue<string>() == "error") throw new AliasException("HTTP", "Fastmail : " + (Str(result, "description") ?? Str(result, "type") ?? T("erreur")));
        if (result?["created"]?["asukey"] is JsonObject created) return CheckEmail(Str(created, "email"), Fastmail);
        var why = result?["notCreated"]?["asukey"] as JsonObject;
        throw new AliasException("HTTP", "Fastmail : " + (Str(why, "description") ?? Str(why, "type") ?? T("adresse non créée")));
    }
}

public sealed class AliasException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
