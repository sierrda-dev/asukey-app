import Foundation

/// Erreur lisible d'un service d'alias (code comme sous Windows : TOKEN, SERVICE, SERVER, NETWORK, LIMIT, HTTP, RESPONSE).
public struct AliasError: Error, LocalizedError, Equatable {
    public let code: String
    public let message: String
    public init(_ code: String, _ message: String) { self.code = code; self.message = message }
    public var errorDescription: String? { message }
}

/// Alias e-mail (Windows 0.4.1, Core/Tools/EmailAliases.cs) : une adresse différente pour chaque site, créée chez un
/// service de transfert qui renvoie les messages vers ta vraie boîte. asukey appelle seulement l'API du service
/// choisi, avec le jeton que tu y as créé, et n'envoie que le nom du site (pour la note de l'alias).
///   SimpleLogin : POST /api/alias/random/new?hostname=…, en-tête « Authentication: clé » → « alias ».
///   addy.io     : POST /api/v1/aliases { domain, description }, Bearer → « data.email ».
///   Fastmail    : JMAP, session /.well-known/jmap puis MaskedEmail/set { forDomain } → « created.*.email ».
public enum EmailAliases {
    public static let simpleLogin = "simplelogin", addy = "addy", fastmail = "fastmail"
    public static let services = [simpleLogin, addy, fastmail]

    public static func label(_ service: String) -> String {
        switch service {
        case simpleLogin: return "SimpleLogin"
        case addy: return "addy.io"
        case fastmail: return "Fastmail"
        default: return ""
        }
    }

    /// Page du service où l'on crée le jeton d'API.
    public static func tokenPage(_ service: String) -> URL? {
        switch service {
        case simpleLogin: return URL(string: "https://app.simplelogin.io/dashboard/api_key")
        case addy: return URL(string: "https://app.addy.io/settings/api")
        case fastmail: return URL(string: "https://app.fastmail.com/settings/security/tokens")
        default: return nil
        }
    }

    public static func defaultServer(_ service: String) -> String {
        switch service {
        case simpleLogin: return "https://app.simplelogin.io"
        case addy: return "https://app.addy.io"
        case fastmail: return "https://api.fastmail.com"
        default: return ""
        }
    }

    static let chooseService = "Choisis un service d'alias dans Réglages › Générateur."

    /// Adresse du serveur : celle du service, ou un serveur auto-hébergé, toujours en https (finit par « / »).
    public static func server(_ service: String, custom: String? = nil) throws -> URL {
        let c = (custom ?? "").trimmingCharacters(in: .whitespaces)
        var raw = c.isEmpty ? defaultServer(service) : c
        guard !raw.isEmpty else { throw AliasError("SERVICE", chooseService) }
        while raw.hasSuffix("/") { raw.removeLast() }
        guard var comps = URLComponents(string: raw), comps.scheme?.lowercased() == "https", let host = comps.host, !host.isEmpty else {
            throw AliasError("SERVER", "L'adresse du serveur d'alias doit commencer par https://")
        }
        comps.query = nil; comps.fragment = nil
        var path = comps.path
        while path.hasSuffix("/") { path.removeLast() }
        comps.path = path + "/"
        guard let url = comps.url else { throw AliasError("SERVER", "L'adresse du serveur d'alias doit commencer par https://") }
        return url
    }

    /// Site tel qu'envoyé au service : nom d'hôte seul (« https://www.exemple.fr/login » → « exemple.fr »).
    public static func siteOf(_ site: String?) -> String {
        let s = (site ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        guard !s.isEmpty else { return "" }
        var host = Sentinel.host(of: s)
        if host.isEmpty { host = s.lowercased() }
        if host.hasPrefix("www.") { host = String(host.dropFirst(4)) }
        return String(host.prefix(253))
    }

    public static func note(_ site: String) -> String { site.isEmpty ? "asukey" : "asukey : \(site)" }

    /// Crée un alias et renvoie l'adresse. Lève `AliasError` avec un message lisible.
    public static func create(service: String, token: String, site: String?, domain: String? = nil, server custom: String? = nil,
                              session: URLSession = URLSession(configuration: .ephemeral)) async throws -> String {
        let tok = token.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !tok.isEmpty else { throw AliasError("TOKEN", "Ajoute ton jeton d'API dans Réglages › Générateur.") }
        guard services.contains(service) else { throw AliasError("SERVICE", chooseService) }
        let host = siteOf(site)
        let base = try server(service, custom: custom)
        do {
            switch service {
            case simpleLogin: return try await createSimpleLogin(session, base, tok, host)
            case addy: return try await createAddy(session, base, tok, host, domain)
            default: return try await createFastmail(session, base, tok, host)
            }
        } catch let e as AliasError {
            throw e
        } catch let e as URLError where e.code == .timedOut {
            throw AliasError("NETWORK", "\(label(service)) ne répond pas.")
        } catch {
            throw AliasError("NETWORK", "\(label(service)) est injoignable : \(error.localizedDescription)")
        }
    }

    // MARK: Appels

    private static func request(_ url: URL, method: String, body: [String: Any]?) throws -> URLRequest {
        var r = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 20)
        r.httpMethod = method
        r.httpShouldHandleCookies = false
        r.setValue("application/json", forHTTPHeaderField: "Accept")
        if let body {
            r.setValue("application/json", forHTTPHeaderField: "Content-Type")
            r.httpBody = try JSONSerialization.data(withJSONObject: body)
        }
        return r
    }

    private static func send(_ session: URLSession, _ req: URLRequest, _ service: String) async throws -> Any {
        let (data, resp) = try await session.data(for: req)
        let status = (resp as? HTTPURLResponse)?.statusCode ?? 0
        let json = try? JSONSerialization.jsonObject(with: data)
        if status == 401 || status == 403 {
            throw AliasError("TOKEN", "\(label(service)) refuse le jeton d'API : vérifie-le dans Réglages › Générateur.")
        }
        if status == 429 { throw AliasError("LIMIT", "\(label(service)) limite le nombre d'alias : réessaie plus tard.") }
        guard (200..<300).contains(status) else {
            let o = json as? [String: Any]
            let detail = (o?["error"] as? String) ?? (o?["message"] as? String) ?? ""
            throw AliasError("HTTP", "\(label(service)) : \(detail.isEmpty ? "erreur \(status)" : detail)")
        }
        guard let json else { throw unexpected(service) }
        return json
    }

    static func unexpected(_ service: String) -> AliasError { AliasError("RESPONSE", "Réponse inattendue de \(label(service)).") }

    /// Adresse plausible, sinon réponse inattendue.
    static func checkEmail(_ email: String?, _ service: String) throws -> String {
        let e = (email ?? "").trimmingCharacters(in: .whitespaces)
        guard let at = e.firstIndex(of: "@"), at != e.startIndex, e.index(after: at) != e.endIndex, e.count <= 254,
              !e.contains(where: { $0.isWhitespace }) else { throw unexpected(service) }
        return e
    }

    private static func createSimpleLogin(_ s: URLSession, _ base: URL, _ token: String, _ host: String) async throws -> String {
        var c = URLComponents(url: base.appendingPathComponent("api/alias/random/new"), resolvingAgainstBaseURL: false)!
        if !host.isEmpty { c.queryItems = [URLQueryItem(name: "hostname", value: host)] }
        var r = try request(c.url!, method: "POST", body: ["note": note(host)])
        r.setValue(token, forHTTPHeaderField: "Authentication")
        let o = try await send(s, r, simpleLogin) as? [String: Any]
        return try checkEmail(o?["alias"] as? String, simpleLogin)
    }

    private static func createAddy(_ s: URLSession, _ base: URL, _ token: String, _ host: String, _ domain: String?) async throws -> String {
        let d = (domain ?? "").trimmingCharacters(in: .whitespaces)
        var r = try request(base.appendingPathComponent("api/v1/aliases"), method: "POST",
                            body: ["domain": d.isEmpty ? "anonaddy.me" : d, "description": note(host)])
        r.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        r.setValue("XMLHttpRequest", forHTTPHeaderField: "X-Requested-With")
        let o = try await send(s, r, addy) as? [String: Any]
        return try checkEmail((o?["data"] as? [String: Any])?["email"] as? String, addy)
    }

    static let maskedEmailCapability = "https://www.fastmail.com/dev/maskedemail"

    private static func createFastmail(_ s: URLSession, _ base: URL, _ token: String, _ host: String) async throws -> String {
        // Session JMAP : compte principal pour les adresses masquées, et adresse de l'API.
        var sr = try request(base.appendingPathComponent(".well-known/jmap"), method: "GET", body: nil)
        sr.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        guard let session = try await send(s, sr, fastmail) as? [String: Any] else { throw unexpected(fastmail) }
        guard let account = (session["primaryAccounts"] as? [String: Any])?[maskedEmailCapability] as? String else {
            throw AliasError("TOKEN", "Ce jeton Fastmail n'autorise pas les adresses masquées (Masked Email).")
        }
        // L'adresse de l'API donnée par la session n'est suivie que sur le même serveur (pas de jeton envoyé ailleurs).
        var api = base.appendingPathComponent("jmap/api/")
        if let a = session["apiUrl"] as? String, let u = URL(string: a, relativeTo: base)?.absoluteURL,
           u.scheme == "https", u.host == base.host { api = u }
        let body: [String: Any] = [
            "using": ["urn:ietf:params:jmap:core", maskedEmailCapability],
            "methodCalls": [["MaskedEmail/set", [
                "accountId": account,
                "create": ["asukey": ["state": "enabled", "forDomain": host, "description": note(host)]],
            ] as [String: Any], "0"] as [Any]],
        ]
        var cr = try request(api, method: "POST", body: body)
        cr.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        let r = try await send(s, cr, fastmail) as? [String: Any]
        guard let responses = r?["methodResponses"] as? [Any], let first = responses.first as? [Any], first.count >= 2 else {
            throw unexpected(fastmail)
        }
        let result = first[1] as? [String: Any]
        if first[0] as? String == "error" {
            throw AliasError("HTTP", "Fastmail : " + ((result?["description"] as? String) ?? (result?["type"] as? String) ?? "erreur"))
        }
        if let created = (result?["created"] as? [String: Any])?["asukey"] as? [String: Any] {
            return try checkEmail(created["email"] as? String, fastmail)
        }
        let why = (result?["notCreated"] as? [String: Any])?["asukey"] as? [String: Any]
        throw AliasError("HTTP", "Fastmail : " + ((why?["description"] as? String) ?? (why?["type"] as? String) ?? "adresse non créée"))
    }
}
