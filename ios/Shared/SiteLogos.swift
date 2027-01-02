import CoffreKit
import CryptoKit
import Foundation
import UIKit

/// Logos des sites, comme la version Windows (SiteIcons.cs, 0.1.6) : l'icône d'un site enregistré dans un identifiant
/// est téléchargée directement depuis ce site (jamais par un service tiers), puis gardée sur cet iPhone. Seul le nom
/// du site est demandé : aucune donnée du coffre ne quitte l'iPhone. Les adresses locales (adresses IP, noms sans
/// domaine, .local, .lan…) sont ignorées. Un site sans logo n'est réessayé qu'au bout de 7 jours ; un logo est
/// rafraîchi au bout de 60 jours. Réglages › Apparence › Logos des sites.
actor SiteLogos {
    static let shared = SiteLogos()
    static let settingKey = "siteLogos"
    static var enabled: Bool { UserDefaults.standard.object(forKey: settingKey) as? Bool ?? true }

    private static let maxBytes = 512 * 1024
    private static let retryMissing: TimeInterval = 7 * 86_400
    private static let refresh: TimeInterval = 60 * 86_400
    private static let localSuffixes = [".local", ".lan", ".home", ".internal", ".localhost", ".corp", ".example", ".test", ".invalid", ".home.arpa", ".intranet", ".private"]

    /// Images déjà décodées, lisibles sans attendre (première image d'une ligne de liste).
    /// `NSCache` est déjà protégé par le système ; Swift 6 ne le considère pas `Sendable`.
    nonisolated(unsafe) static let memory: NSCache<NSString, UIImage> = {
        let c = NSCache<NSString, UIImage>()
        c.countLimit = 400
        return c
    }()

    private var inflight: [String: Task<UIImage?, Never>] = [:]
    private var missing: Set<String> = []

    private let session: URLSession = {
        // Aucun cookie, aucun cache partagé, aucun identifiant : seulement la page d'accueil et l'icône du site.
        let c = URLSessionConfiguration.ephemeral
        c.httpCookieStorage = nil
        c.httpShouldSetCookies = false
        c.urlCache = nil
        c.timeoutIntervalForRequest = 8
        c.timeoutIntervalForResource = 15
        c.waitsForConnectivity = false
        c.httpAdditionalHeaders = [
            "User-Agent": "Mozilla/5.0 (iPhone; CPU iPhone OS 26_0 like Mac OS X) asukey",
            "Accept": "text/html,image/avif,image/webp,image/png,image/*;q=0.8,*/*;q=0.5",
        ]
        return URLSession(configuration: c)
    }()

    nonisolated static func cached(_ host: String) -> UIImage? { memory.object(forKey: host as NSString) }

    /// Logo du site, depuis la mémoire, le disque ou le site lui-même ; nil s'il n'y en a pas d'utilisable.
    func logo(for host: String) async -> UIImage? {
        guard Self.enabled, Self.isPublicHost(host), !missing.contains(host) else { return nil }
        if let img = Self.cached(host) { return img }
        if let task = inflight[host] { return await task.value }
        let task = Task<UIImage?, Never> { await self.load(host) }
        inflight[host] = task
        let img = await task.value
        inflight[host] = nil
        if let img { Self.memory.setObject(img, forKey: host as NSString) } else { missing.insert(host) }
        return img
    }

    /// Efface les logos gardés (Réglages › Apparence).
    func clear() {
        Self.memory.removeAllObjects()
        missing.removeAll()
        try? FileManager.default.removeItem(at: Self.folder)
    }

    // MARK: Cache sur disque

    private static var folder: URL {
        FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0].appendingPathComponent("Logos", isDirectory: true)
    }

    /// Nom du fichier : empreinte du nom du site (le dossier ne liste pas les sites en clair), comme sous Windows.
    private static func file(_ host: String) -> URL {
        let h = SHA256.hash(data: Data("asukey-icone|\(host)".utf8)).map { String(format: "%02x", $0) }.joined()
        return folder.appendingPathComponent(String(h.prefix(32)))
    }

    private func load(_ host: String) async -> UIImage? {
        let url = Self.file(host)
        let fm = FileManager.default
        let age = ((try? fm.attributesOfItem(atPath: url.path))?[.modificationDate] as? Date).map { Date().timeIntervalSince($0) }
        let data = try? Data(contentsOf: url)
        if let data, let age {
            if data.isEmpty, age < Self.retryMissing { return nil }                  // « pas de logo » encore récent
            if !data.isEmpty, let img = Self.decode(data) {
                if age > Self.refresh { Task { await self.refreshInBackground(host) } }
                return img
            }
        }
        let fetched = await fetch(host)
        try? fm.createDirectory(at: Self.folder, withIntermediateDirectories: true)
        try? (fetched ?? Data()).write(to: url, options: .atomic)                    // fichier vide : pas de logo
        return fetched.flatMap(Self.decode)
    }

    private func refreshInBackground(_ host: String) async {
        guard let d = await fetch(host), let img = Self.decode(d) else { return }
        try? d.write(to: Self.file(host), options: .atomic)
        Self.memory.setObject(img, forKey: host as NSString)
    }

    private static func decode(_ data: Data) -> UIImage? {
        guard let img = UIImage(data: data), img.size.width >= 16, img.size.height >= 16 else { return nil }
        return img.preparingForDisplay()   // nil : image abîmée, qui s'afficherait vide ; on essaie l'icône suivante
    }

    // MARK: Téléchargement

    /// Icônes annoncées par la page d'accueil, puis /apple-touch-icon.png, puis /favicon.ico.
    private func fetch(_ host: String) async -> Data? {
        guard let home = URL(string: "https://\(host)/") else { return nil }
        var candidates: [URL] = []
        if let r = try? await session.data(from: home), let http = r.1 as? HTTPURLResponse, (200..<300).contains(http.statusCode),
           (http.value(forHTTPHeaderField: "Content-Type") ?? "text/html").contains("html") {
            let html = String(decoding: r.0.prefix(400 * 1024), as: UTF8.self)
            let head = html.range(of: "</head>", options: .caseInsensitive).map { String(html[..<$0.lowerBound]) } ?? html
            let page = http.url ?? home
            candidates += Self.parseIcons(head, page: page)
            if page.host != home.host {
                candidates += [URL(string: "/apple-touch-icon.png", relativeTo: page), URL(string: "/favicon.ico", relativeTo: page)].compactMap { $0?.absoluteURL }
            }
        }
        candidates += [URL(string: "https://\(host)/apple-touch-icon.png"), URL(string: "https://\(host)/favicon.ico")].compactMap { $0 }
        var seen = Set<URL>()
        for url in candidates where seen.insert(url).inserted {
            if seen.count > 6 { break }
            guard let r = try? await session.data(from: url), let http = r.1 as? HTTPURLResponse,
                  (200..<300).contains(http.statusCode), r.0.count <= Self.maxBytes, Self.decode(r.0) != nil else { continue }
            return r.0
        }
        return nil
    }

    /// <link rel="icon" | "apple-touch-icon"> de la meilleure à la moins bonne (grandes icônes d'abord), sans SVG.
    static func parseIcons(_ html: String, page: URL) -> [URL] {
        guard let tagRx = try? NSRegularExpression(pattern: "<link\\b[^>]*>", options: [.caseInsensitive]) else { return [] }
        var found: [(URL, Int)] = []
        let ns = html as NSString
        for m in tagRx.matches(in: html, range: NSRange(location: 0, length: ns.length)) {
            let tag = ns.substring(with: m.range)
            let rel = (attr(tag, "rel") ?? "").lowercased()
            guard rel.contains("icon"), !rel.contains("mask-icon"), let href = attr(tag, "href"), !href.lowercased().hasPrefix("data:") else { continue }
            let decoded = href.trimmingCharacters(in: .whitespaces).replacingOccurrences(of: "&amp;", with: "&")
            guard let url = URL(string: decoded, relativeTo: page)?.absoluteURL, url.scheme == "https" else { continue }
            if url.path.lowercased().hasSuffix(".svg") || (attr(tag, "type") ?? "").lowercased().contains("svg") { continue }
            var size = 0
            if let sizes = attr(tag, "sizes") {
                for s in sizes.split(separator: " ") {
                    if let w = s.lowercased().split(separator: "x").first, let n = Int(w) { size = max(size, n) }
                }
            }
            if size == 0 { size = rel.contains("apple-touch-icon") ? 180 : 32 }
            var score = size > 256 ? 256 - (size - 256) / 8 : size
            if rel.contains("apple-touch-icon") { score += 1 }
            found.append((url, score))
        }
        return found.sorted { $0.1 > $1.1 }.map(\.0)
    }

    private static func attr(_ tag: String, _ name: String) -> String? {
        let pattern = "\\b\(name)\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)'|([^\\s>]+))"
        guard let rx = try? NSRegularExpression(pattern: pattern, options: [.caseInsensitive]) else { return nil }
        let ns = tag as NSString
        guard let m = rx.firstMatch(in: tag, range: NSRange(location: 0, length: ns.length)) else { return nil }
        for i in 1...3 where m.range(at: i).location != NSNotFound { return ns.substring(with: m.range(at: i)) }
        return nil
    }

    /// Vrai si ce nom de site peut être interrogé (domaine public, ni adresse IP ni nom local).
    static func isPublicHost(_ host: String) -> Bool {
        guard !host.isEmpty, host.count <= 253, host.contains(".") else { return false }
        let h = host.lowercased()
        if h.allSatisfy({ $0.isNumber || $0 == "." || $0 == ":" }) || h.contains(":") { return false }   // adresses IP
        if localSuffixes.contains(where: { h.hasSuffix($0) }) { return false }
        return h.allSatisfy { ($0.isASCII && ($0.isLetter || $0.isNumber)) || $0 == "." || $0 == "-" }
    }
}
