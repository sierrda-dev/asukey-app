import Foundation

/// Sécurité de connexion d'un identifiant (0.4.1, comme la version Windows, piste « Parcours ») : trois étapes
/// reliées, mot de passe, 2FA, clé d'accès. Le niveau monte avec la plus forte des étapes configurées.
public struct SignInSecurity: Equatable {
    public enum Level: Int { case simple = 1, reinforced = 2, maximal = 3 }
    /// Étape à proposer, la plus utile d'abord.
    public enum Offer: Equatable { case nothing, twoFactor, passkey }

    public let hasPassword: Bool
    public let hasTwoFactor: Bool
    public let hasPasskey: Bool
    /// Le site est connu pour proposer la double authentification.
    public let twoFactorPossible: Bool
    /// Le site est connu pour accepter les clés d'accès.
    public let passkeyPossible: Bool

    /// nil : pas un identifiant, ou rien pour se connecter (ni mot de passe ni clé d'accès).
    public init?(_ item: Item) {
        guard item.category == .login, item.deletedAt == nil else { return nil }
        hasPassword = !item.field("password").isEmpty
        hasPasskey = !(item.json["passkeys"]?.array ?? []).isEmpty
        hasTwoFactor = !item.field("totp").isEmpty || item.custom.contains { $0.type == "totp" && !$0.value.isEmpty }
        guard hasPassword || hasPasskey else { return nil }
        // Mêmes sources que la Sentinelle : le catalogue et la liste des sites à 2FA.
        let known = ServiceCatalog.forHost(item.host)
        twoFactorPossible = known?.twoFactor == true || TwoFactorSites.known(item.host) || ServiceCatalog.knownTwoFactor(item.host)
        passkeyPossible = known?.passkey == true
    }

    public var level: Level { hasPasskey ? .maximal : hasTwoFactor ? .reinforced : .simple }

    /// Une seule action, et seulement si elle a un sens : la 2FA d'un site qui la propose, au niveau simple,
    /// sauf si l'utilisateur a demandé de ne plus la proposer (même liste « ignore » que la Sentinelle Windows).
    /// `passkeyFirst` : comme sous Windows, la clé d'accès passe avant la 2FA.
    public func offer(ignored: [String], passkeyFirst: Bool = false) -> Offer {
        if passkeyFirst && level != .maximal && passkeyPossible && !ignored.contains("passkey") { return .passkey }
        return level == .simple && twoFactorPossible && !ignored.contains("twofa") ? .twoFactor : .nothing
    }

    public var title: String {
        switch level {
        case .maximal: return L("Connexion maximale")
        case .reinforced: return L("Connexion renforcée")
        case .simple: return L("Connexion simple")
        }
    }

    public var line: String {
        switch level {
        case .maximal: return L("La clé d'accès suffit, rien à retenir ni à voler.")
        case .reinforced: return L("Un code à usage unique protège ton mot de passe.")
        case .simple: return L("Seul le mot de passe protège ce compte.")
        }
    }
}

/// Sites connus pour proposer la double authentification (même liste que Watchtower.TwoFactorSites sous Windows).
public enum TwoFactorSites {
    public static let all: Set<String> = [
        "google.com", "gmail.com", "github.com", "gitlab.com", "microsoft.com", "live.com", "outlook.com", "amazon.fr", "amazon.com",
        "facebook.com", "instagram.com", "apple.com", "icloud.com", "dropbox.com", "x.com", "twitter.com", "paypal.com", "discord.com",
        "linkedin.com", "steampowered.com", "epicgames.com", "twitch.tv", "ovh.com", "ovhcloud.com", "proton.me", "cloudflare.com",
        "wordpress.com", "reddit.com", "nintendo.com", "playstation.com", "xbox.com", "ubisoft.com", "ea.com", "battle.net", "slack.com",
        "notion.so", "figma.com", "shopify.com", "stripe.com", "brevo.com", "adobe.com", "zoom.us", "binance.com", "coinbase.com",
        "boursorama.com", "impots.gouv.fr", "ameli.fr",
    ]

    /// L'hôte ou l'un de ses domaines parents est-il dans la liste ?
    public static func known(_ host: String) -> Bool {
        var h = Substring(host.lowercased())
        while !h.isEmpty {
            if all.contains(String(h)) { return true }
            guard let dot = h.firstIndex(of: ".") else { return false }
            h = h[h.index(after: dot)...]
        }
        return false
    }
}

/// Page « changer le mot de passe » d'un site (0.4.1 sur Mac, comme Windows 0.4.0) : d'abord la liste publique
/// d'Apple (apple/password-manager-resources, licence MIT, intégrée), sinon l'adresse standard
/// /.well-known/change-password si le site la gère vraiment, à défaut la page d'accueil.
public enum ChangePasswordPage {
    /// Ressource que la norme interdit d'exister : si elle répond 200, le site répond 200 à tout.
    static let probe = "/.well-known/resource-that-should-not-exist-whose-status-code-should-not-be-200"

    private static let known: [String: String] = {
        guard let obj = try? JSONSerialization.jsonObject(with: Data(ChangePasswordURLs.json.utf8)) as? [String: Any] else { return [:] }
        var map: [String: String] = [:]
        for (k, v) in obj {
            if let s = v as? String, let u = URL(string: s), u.scheme == "https" { map[k.trimmingCharacters(in: .whitespaces).lowercased()] = s }
        }
        return map
    }()

    public static var knownCount: Int { known.count }

    /// Hôte http(s) de l'adresse enregistrée (« www. » retiré), ou vide.
    static func hostOf(_ url: String) -> String {
        let u = url.trimmingCharacters(in: .whitespaces)
        guard !u.isEmpty else { return "" }
        let full = u.contains("://") ? u : "https://" + u
        guard let c = URLComponents(string: full), c.scheme == "https" || c.scheme == "http", let h = c.host?.lowercased(), !h.isEmpty else { return "" }
        return h.hasPrefix("www.") ? String(h.dropFirst(4)) : h
    }

    public static func canOpen(_ url: String) -> Bool { !hostOf(url).isEmpty }

    /// Page connue pour ce site ou l'un de ses domaines parents, sans rien demander au réseau.
    public static func knownFor(_ url: String) -> URL? {
        var h = Substring(hostOf(url))
        while !h.isEmpty {
            if let page = known[String(h)] { return URL(string: page) }
            guard let dot = h.firstIndex(of: "."), h[h.index(after: dot)...].contains(".") else { return nil }
            h = h[h.index(after: dot)...]
        }
        return nil
    }

    /// Adresse à ouvrir. Session sans cookie (éphémère) ; toute erreur de réseau mène à la page d'accueil.
    public static func resolve(_ url: String, session: URLSession = URLSession(configuration: .ephemeral)) async -> URL? {
        let host = hostOf(url)
        guard !host.isEmpty else { return nil }
        if let page = knownFor(url) { return page }
        guard let home = URL(string: "https://\(host)/") else { return nil }
        // Adresse IP ou nom sans point (réseau local) : jamais interrogé.
        if !host.contains(".") || host.allSatisfy({ $0.isNumber || $0 == "." || $0 == ":" }) || host.hasPrefix("[") { return home }
        func status(_ path: String) async -> (Int, URL?) {
            guard let u = URL(string: "https://\(host)\(path)") else { return (0, nil) }
            var r = URLRequest(url: u, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 6)
            r.httpMethod = "GET"; r.httpShouldHandleCookies = false
            guard let (_, resp) = try? await session.data(for: r), let h = resp as? HTTPURLResponse else { return (0, nil) }
            return (h.statusCode, h.url)
        }
        let (wk, target) = await status("/.well-known/change-password")
        guard (200..<300).contains(wk) else { return home }
        let (p, _) = await status(probe)
        if (200..<300).contains(p) { return home }
        return target ?? URL(string: "https://\(host)/.well-known/change-password")
    }
}

/// Recherche sans tenir compte des accents ni de la casse (0.4.1 sur Mac, comme Windows 0.3.1) : « eleve » trouve
/// « Élève ». Filtres avancés dans le champ (wave 2) : `tag:…`, `cat:` / `catégorie:…`, `coffre:…`.
public enum SearchText {
    private static let french = Locale(identifier: "fr_FR")

    public static func fold(_ s: String) -> String {
        s.folding(options: [.diacriticInsensitive, .caseInsensitive, .widthInsensitive], locale: french)
    }

    public static func matches(_ item: Item, _ query: String) -> Bool {
        let words = words(query)
        guard !words.isEmpty else { return true }
        return matches(haystack(item), words: words)
    }

    /// Mots cherchés, déjà normalisés : à préparer une fois pour toute une liste.
    public static func words(_ query: String) -> [String] { fold(query).split(separator: " ").map(String.init) }

    /// Texte normalisé d'un élément dans lequel on cherche.
    public static func haystack(_ item: Item) -> String {
        fold([item.title, item.field("username"), item.field("email"), item.host, item.notes, item.tags.joined(separator: " "),
              item.category.label].joined(separator: "\n"))
    }

    public static func matches(_ haystack: String, words: [String]) -> Bool { words.allSatisfy { haystack.contains($0) } }

    /// Découpe la saisie : mots libres + filtres `tag:`, `cat:`/`catégorie:`, `coffre:`.
    public static func parse(_ raw: String) -> SearchQuery {
        var tag: String?
        var category: Category?
        var vault: String?
        var free: [String] = []
        for token in raw.split(whereSeparator: { $0.isWhitespace }) {
            let s = String(token)
            if let v = value(after: "tag:", in: s) ?? value(after: "etiqueta:", in: s) { tag = v; continue }
            if let v = value(after: "catégorie:", in: s) ?? value(after: "categorie:", in: s) ?? value(after: "category:", in: s) ?? value(after: "cat:", in: s) {
                category = resolveCategory(v)
                continue
            }
            if let v = value(after: "coffre:", in: s) ?? value(after: "vault:", in: s) ?? value(after: "caja:", in: s) { vault = v; continue }
            free.append(s)
        }
        return SearchQuery(text: free.joined(separator: " "), tag: tag, category: category, vault: vault)
    }

    private static func value(after prefix: String, in token: String) -> String? {
        let t = fold(token), p = fold(prefix)
        guard t.hasPrefix(p) else { return nil }
        let v = String(token.dropFirst(prefix.count)).trimmingCharacters(in: .whitespaces)
        return v.isEmpty ? nil : v
    }

    /// `cat:identifiant`, `cat:login`, `cat:carte`… (un seul mot ; libellé, rawValue ou premier mot du libellé).
    private static func resolveCategory(_ raw: String) -> Category? {
        let needle = fold(raw)
        return Category.allCases.first { c in
            let label = fold(c.label)
            if label == needle || fold(c.rawValue) == needle { return true }
            return label.split(separator: " ").contains { $0 == needle }
        }
    }
}

/// Résultat de `SearchText.parse` : texte libre et filtres optionnels.
public struct SearchQuery: Equatable {
    public var text: String
    public var tag: String?
    public var category: Category?
    public var vault: String?

    public var isEmpty: Bool { text.trimmingCharacters(in: .whitespaces).isEmpty && tag == nil && category == nil && vault == nil }
    public var hasFilters: Bool { tag != nil || category != nil || vault != nil }
}

public extension Item {
    /// Alertes et suggestions à ne plus proposer pour cet élément (« ignore »).
    var ignored: [String] { (json["ignore"]?.array ?? []).compactMap { $0.string } }

    /// Clés d'accès enregistrées (créées depuis Windows ou l'extension) : site, compte, date de création.
    var passkeys: [(rpId: String, userName: String, created: Int64)] {
        (json["passkeys"]?.array ?? []).map { ($0["rpId"]?.string ?? "", $0["userName"]?.string ?? "", $0["created"]?.int64 ?? 0) }
    }
}
