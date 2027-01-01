import Foundation

/// Alias e-mail (comme EmailAliases.cs) : une adresse différente par site, créée chez SimpleLogin, addy.io ou Fastmail.
/// asukey n'envoie que le nom du site, avec le jeton que tu as créé chez le service.
public enum EmailAliases {
    public static let simpleLogin = "simplelogin"
    public static let addy = "addy"
    public static let fastmail = "fastmail"
    public static let services = [simpleLogin, addy, fastmail]

    public static func label(_ service: String) -> String {
        switch service {
        case simpleLogin: return "SimpleLogin"
        case addy: return "addy.io"
        case fastmail: return "Fastmail"
        default: return ""
        }
    }

    public static func tokenPage(_ service: String) -> String {
        switch service {
        case simpleLogin: return "https://app.simplelogin.io/dashboard/api_key"
        case addy: return "https://app.addy.io/settings/api"
        case fastmail: return "https://app.fastmail.com/settings/security/tokens"
        default: return ""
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

    public static func server(_ service: String, custom: String?) throws -> URL {
        let raw = (custom ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        let text = raw.isEmpty ? defaultServer(service) : raw.trimmingCharacters(in: CharacterSet(charactersIn: "/"))
        guard let url = URL(string: text), url.scheme == "https", url.host != nil else {
            throw VaultError("SERVER", L("L'adresse du serveur d'alias doit commencer par https://"))
        }
        return url
    }

    public static func site(of raw: String?) -> String {
        let host = Sentinel.host(of: raw ?? "")
        let value = host.isEmpty ? (raw ?? "").trimmingCharacters(in: .whitespacesAndNewlines) : host
        return String(value.prefix(253)).lowercased()
    }

    public static func create(service: String, token: String, site: String?, domain: String? = nil, server custom: String? = nil) async throws -> String {
        let trimmed = token.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { throw VaultError("TOKEN", L("Ajoute ton jeton d'API dans Réglages › Générateur.")) }
        let host = Self.site(of: site)
        let base = try server(service, custom: custom)
        switch service {
        case simpleLogin: return try await simpleLoginAlias(base, token: trimmed, host: host)
        case addy: return try await addyAlias(base, token: trimmed, host: host, domain: domain)
        case fastmail: return try await fastmailAlias(base, token: trimmed, host: host)
        default: throw VaultError("SERVICE", L("Choisis un service d'alias dans Réglages › Générateur."))
        }
    }

    private static func note(_ site: String) -> String { site.isEmpty ? "asukey" : "asukey : \(site)" }

    private static func simpleLoginAlias(_ base: URL, token: String, host: String) async throws -> String {
        var parts = URLComponents(url: base.appendingPathComponent("api/alias/random/new"), resolvingAgainstBaseURL: false)!
        if !host.isEmpty { parts.queryItems = [URLQueryItem(name: "hostname", value: host)] }
        var req = URLRequest(url: parts.url!)
        req.httpMethod = "POST"
        req.setValue(token, forHTTPHeaderField: "Authentication")
        req.setValue("application/json", forHTTPHeaderField: "Content-Type")
        req.httpBody = try JSONSerialization.data(withJSONObject: ["note": note(host)])
        let json = try await send(req, service: simpleLogin)
        return try email(json["alias"] as? String, service: simpleLogin)
    }

    private static func addyAlias(_ base: URL, token: String, host: String, domain: String?) async throws -> String {
        var req = URLRequest(url: base.appendingPathComponent("api/v1/aliases"))
        req.httpMethod = "POST"
        req.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        req.setValue("XMLHttpRequest", forHTTPHeaderField: "X-Requested-With")
        req.setValue("application/json", forHTTPHeaderField: "Content-Type")
        let dom = (domain ?? "").trimmingCharacters(in: .whitespaces)
        req.httpBody = try JSONSerialization.data(withJSONObject: ["domain": dom.isEmpty ? "anonaddy.me" : dom, "description": note(host)])
        let json = try await send(req, service: addy)
        let data = json["data"] as? [String: Any]
        return try email(data?["email"] as? String, service: addy)
    }

    private static func fastmailAlias(_ base: URL, token: String, host: String) async throws -> String {
        var sessionReq = URLRequest(url: base.appendingPathComponent(".well-known/jmap"))
        sessionReq.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        let session = try await send(sessionReq, service: fastmail)
        let cap = "https://www.fastmail.com/dev/maskedemail"
        guard let accounts = session["primaryAccounts"] as? [String: Any], let account = accounts[cap] as? String else {
            throw VaultError("TOKEN", L("Ce jeton Fastmail n'autorise pas les adresses masquées."))
        }
        let api: URL
        if let raw = session["apiUrl"] as? String, let u = URL(string: raw, relativeTo: base)?.absoluteURL, u.scheme == "https", u.host == base.host {
            api = u
        } else {
            api = base.appendingPathComponent("jmap/api/")
        }
        var req = URLRequest(url: api)
        req.httpMethod = "POST"
        req.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        req.setValue("application/json", forHTTPHeaderField: "Content-Type")
        let body: [String: Any] = [
            "using": ["urn:ietf:params:jmap:core", cap],
            "methodCalls": [["MaskedEmail/set", [
                "accountId": account,
                "create": ["a": ["forDomain": host, "description": note(host)]],
            ], "0"]],
        ]
        req.httpBody = try JSONSerialization.data(withJSONObject: body)
        let json = try await send(req, service: fastmail)
        guard let calls = json["methodResponses"] as? [[Any]],
              let first = calls.first, first.count >= 2,
              let payload = first[1] as? [String: Any],
              let created = payload["created"] as? [String: Any],
              let item = created["a"] as? [String: Any] else {
            throw VaultError("RESPONSE", L("Réponse inattendue de Fastmail."))
        }
        return try email(item["email"] as? String, service: fastmail)
    }

    private static func send(_ req: URLRequest, service: String) async throws -> [String: Any] {
        var request = req
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        request.timeoutInterval = 20
        let (data, response) = try await URLSession.shared.data(for: request)
        let code = (response as? HTTPURLResponse)?.statusCode ?? 0
        if code == 401 || code == 403 { throw VaultError("TOKEN", L("\(label(service)) refuse le jeton d'API : vérifie-le dans Réglages › Générateur.")) }
        if code == 429 { throw VaultError("LIMIT", L("\(label(service)) limite le nombre d'alias : réessaie plus tard.")) }
        guard (200..<300).contains(code), let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            throw VaultError("HTTP", L("\(label(service)) : erreur \(code)"))
        }
        return json
    }

    private static func email(_ raw: String?, service: String) throws -> String {
        let e = (raw ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
        guard let at = e.firstIndex(of: "@"), at != e.startIndex, at != e.index(before: e.endIndex), e.count <= 254, !e.contains(where: \.isWhitespace) else {
            throw VaultError("RESPONSE", L("Réponse inattendue de \(label(service))."))
        }
        return e
    }
}
