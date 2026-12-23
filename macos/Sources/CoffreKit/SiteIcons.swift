import CryptoKit
import Foundation

/// Logos des sites, même règles que la version Windows (SiteIcons.cs et PublicNetwork.cs) : quels sites peuvent être
/// interrogés, quelles adresses sont publiques, et quelles icônes une page d'accueil annonce. Aucun accès au coffre ici.
public enum SiteIcons {
    public static let maxBytes = 512 * 1024
    public static let maxPageBytes = 400 * 1024
    /// Un site sans logo n'est réessayé qu'au bout de 7 jours ; un logo est rafraîchi au bout de 60 jours.
    public static let retryMissing: TimeInterval = 7 * 86_400
    public static let refresh: TimeInterval = 60 * 86_400

    private static let localSuffixes = [".local", ".lan", ".home", ".internal", ".localhost", ".corp", ".example", ".test", ".invalid", ".home.arpa", ".intranet", ".private"]

    /// Vrai si ce nom de site peut être interrogé : domaine public, ni adresse IP ni nom local.
    public static func isPublicHost(_ host: String) -> Bool {
        let h = host.lowercased()
        guard !h.isEmpty, h.utf8.count <= 253, !localSuffixes.contains(where: { h.hasSuffix($0) }) else { return false }
        let labels = h.split(separator: ".", omittingEmptySubsequences: false)
        guard labels.count >= 2, let last = labels.last, !last.allSatisfy(\.isNumber) else { return false }
        return labels.allSatisfy { label in
            !label.isEmpty && label.first != "-" && label.last != "-"
                && label.allSatisfy { ($0.isASCII && ($0.isLetter || $0.isNumber)) || $0 == "-" }
        }
    }

    /// Nom du fichier gardé pour un site : une empreinte, pour que le dossier ne liste pas les sites en clair.
    public static func cacheName(_ host: String) -> String {
        let hash = SHA256.hash(data: Data("asukey-icone|\(host)".utf8)).map { String(format: "%02x", $0) }.joined()
        return String(hash.prefix(32))
    }

    /// Icônes annoncées par la page (`<link rel="icon">` et `apple-touch-icon`), de la meilleure à la moins bonne.
    /// Les SVG et les adresses qui ne sont pas en https sont ignorés.
    public static func parseIcons(_ html: String, page: URL) -> [URL] {
        guard let tags = try? NSRegularExpression(pattern: "<link\\b[^>]*>", options: .caseInsensitive) else { return [] }
        var found: [(url: URL, score: Int)] = []
        for match in tags.matches(in: html, range: NSRange(html.startIndex..., in: html)) {
            guard let range = Range(match.range, in: html) else { continue }
            let tag = String(html[range])
            let rel = (attribute("rel", in: tag) ?? "").lowercased()
            guard rel.contains("icon"), !rel.contains("mask-icon"), let raw = attribute("href", in: tag) else { continue }
            let href = raw.trimmingCharacters(in: .whitespacesAndNewlines).replacingOccurrences(of: "&amp;", with: "&")
            guard !href.isEmpty, let url = URL(string: href, relativeTo: page)?.absoluteURL, url.scheme == "https" else { continue }
            if url.path.lowercased().hasSuffix(".svg") || (attribute("type", in: tag) ?? "").lowercased().contains("svg") { continue }
            let touch = rel.contains("apple-touch-icon")
            let widths = (attribute("sizes", in: tag) ?? "").lowercased().split(separator: " ").compactMap { $0.split(separator: "x").first.flatMap { Int($0) } }
            let size = min(widths.max() ?? (touch ? 180 : 32), 4096)
            // Au-delà de 256 pixels, rien à gagner pour une tuile : les très grandes images passent après.
            found.append((url, (size > 256 ? 256 - (size - 256) / 8 : size) + (touch ? 1 : 0)))
        }
        var seen = Set<URL>()
        return found.sorted { $0.score > $1.score }.map(\.url).filter { seen.insert($0).inserted }
    }

    private static func attribute(_ name: String, in tag: String) -> String? {
        let pattern = "\\b\(name)\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)'|([^\\s>]+))"
        guard let rx = try? NSRegularExpression(pattern: pattern, options: .caseInsensitive),
              let m = rx.firstMatch(in: tag, range: NSRange(tag.startIndex..., in: tag)) else { return nil }
        return (1...3).lazy.compactMap { Range(m.range(at: $0), in: tag).map { String(tag[$0]) } }.first
    }

    // MARK: Adresses publiques

    /// Vrai si le nom mène seulement à des adresses joignables sur Internet : un nom public peut pointer vers le réseau
    /// local (box, NAS, imprimante). La résolution attend le réseau : à appeler hors du fil principal.
    public static func resolvesToPublicAddress(_ host: String) -> Bool {
        var hints = addrinfo()
        hints.ai_socktype = SOCK_STREAM
        var list: UnsafeMutablePointer<addrinfo>?
        guard getaddrinfo(host, nil, &hints, &list) == 0 else { return false }
        defer { freeaddrinfo(list) }
        var count = 0
        var next = list
        while let info = next {
            next = info.pointee.ai_next
            guard let address = info.pointee.ai_addr else { continue }
            let raw = UnsafeRawPointer(address)
            let bytes: [UInt8]
            switch info.pointee.ai_family {
            case AF_INET: bytes = withUnsafeBytes(of: raw.loadUnaligned(as: sockaddr_in.self).sin_addr) { Array($0) }
            case AF_INET6: bytes = withUnsafeBytes(of: raw.loadUnaligned(as: sockaddr_in6.self).sin6_addr) { Array($0) }
            default: continue
            }
            guard isPublicAddress(bytes) else { return false }
            count += 1
        }
        return count > 0
    }

    /// Adresse IPv4 (4 octets) ou IPv6 (16 octets) joignable sur Internet ; faux pour le local, le privé et le réservé.
    public static func isPublicAddress(_ b: [UInt8]) -> Bool {
        if b.count == 4 {
            switch (b[0], b[1], b[2]) {
            case (0, _, _), (10, _, _), (127, _, _), (169, 254, _), (192, 168, _), (192, 0, 0), (192, 0, 2), (198, 51, 100), (203, 0, 113): return false
            case (100, 64...127, _), (172, 16...31, _), (198, 18...19, _), (224..., _, _): return false
            default: return true
            }
        }
        guard b.count == 16 else { return false }
        if b[0..<10].allSatisfy({ $0 == 0 }), b[10] == 0xFF, b[11] == 0xFF { return isPublicAddress(Array(b[12...])) }   // IPv4 dans IPv6
        if b[0..<4] == [0x00, 0x64, 0xFF, 0x9B] { return isPublicAddress(Array(b[12...])) }                                  // NAT64
        if b[0..<4] == [0x20, 0x01, 0x0D, 0xB8] { return false }                                                             // documentation
        return b[0] & 0xE0 == 0x20                                                                                           // 2000::/3
    }
}
