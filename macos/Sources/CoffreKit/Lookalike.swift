import Foundation

/// Site enregistré auquel une page ressemble sans en être une (Windows 0.4.0, Core/Bridge/Lookalike.cs).
public struct LookalikeHit: Equatable {
    /// Domaine enregistré (« paypal.com »).
    public let site: String
    /// Titre de l'élément du coffre.
    public let title: String
    /// « lookalike » (lettres trompeuses), « typo » (une lettre de différence) ou « inside » (nom repris dans une autre adresse).
    public let reason: String

    /// Phrase de l'alerte, la même partout (remplissage iPhone, Mac, extension).
    public var message: String {
        switch reason {
        case "lookalike": return L("Cette adresse imite \(site) avec des lettres trompeuses.")
        case "inside": return L("Cette adresse reprend le nom de \(site) mais n'est pas ce site.")
        default: return L("Cette adresse ressemble à \(site), à une lettre près.")
        }
    }
}

/// Alerte de site trompeur (Windows 0.4.0). Quand une page demande un mot de passe et qu'aucun élément du coffre ne
/// lui correspond, on regarde si son adresse imite celle d'un site enregistré : lettres d'un autre alphabet ou
/// chiffres qui ressemblent à des lettres (« pаypal », « paypa1 »), une lettre de plus, de moins ou inversée
/// (« gooogle »), ou le nom d'un site enregistré glissé dans une autre adresse (« paypal-securite.com »,
/// « paypal.com.verif.io »). Tout se fait sur l'appareil, à partir des adresses du coffre ; rien n'est envoyé.
public enum Lookalike {
    /// Noms plus courts que cela (« ovh », « free ») : trop de faux positifs, ignorés.
    static let minLabel = 5

    /// Caractères qui ressemblent à des lettres latines (cyrillique, grec, chiffres…), ramenés à cette lettre.
    static let confusables: [Character: Character] = [
        // Cyrillique
        "а": "a", "в": "b", "е": "e", "ё": "e", "һ": "h", "і": "l", "ї": "l", "ј": "j", "к": "k",
        "ӏ": "l", "о": "o", "р": "p", "ԛ": "q", "ѕ": "s", "с": "c", "т": "t", "у": "y", "ү": "y",
        "х": "x", "ԁ": "d", "ԝ": "w", "ɡ": "g", "ո": "n", "ս": "u",
        // Grec
        "α": "a", "β": "b", "ε": "e", "ι": "l", "κ": "k", "ν": "v", "ο": "o", "ρ": "p", "τ": "t",
        "υ": "u", "χ": "x", "ω": "w",
        // Latin étendu et chiffres
        "ı": "l", "ł": "l", "ƚ": "l", "ɩ": "l", "i": "l", "1": "l", "!": "l", "|": "l",
        "0": "o", "3": "e", "5": "s", "@": "a", "$": "s",
    ]

    /// Cherche un site enregistré que `pageHost` imite. Rien si la page correspond à l'un des sites enregistrés
    /// (même domaine), si c'est une adresse locale, ou si aucune ressemblance n'est trouvée.
    public static func check(_ pageHost: String, saved: [(host: String, title: String)]) -> LookalikeHit? {
        let page = normalize(pageHost)
        guard page.contains("."), page != "localhost", !isIP(page) else { return nil }
        let pageSite = ServiceCatalog.registrable(page)
        let pageLabel = firstLabel(pageSite)
        let pageSkeleton = skeleton(pageLabel)
        // Ce qui précède le domaine : « paypal.com.verif » dans « paypal.com.verif.io ».
        let prefix = page.count > pageSite.count ? String(page.dropLast(pageSite.count + 1)) : ""

        var sites: [(site: String, title: String)] = []
        var seen = Set<String>()
        for (host, title) in saved {
            let h = normalize(host)
            guard !h.isEmpty else { continue }
            let site = ServiceCatalog.registrable(h)
            if site == pageSite { return nil }   // la page est un site connu du coffre
            if seen.insert(site).inserted { sites.append((site, title)) }
        }

        var typo: LookalikeHit?, inside: LookalikeHit?
        let pageParts = pageLabel.split(separator: "-").map(String.init)
        let prefixParts = prefix.split(whereSeparator: { $0 == "." || $0 == "-" }).map(String.init)
        for (site, title) in sites {
            let label = firstLabel(site)
            // Même nom, autre extension (amazon.fr / amazon.de) : courant et légitime.
            if label.count < minLabel || label == pageLabel { continue }
            if skeleton(label) == pageSkeleton { return LookalikeHit(site: site, title: title, reason: "lookalike") }
            if inside == nil && (pageParts.contains(label) || prefixParts.contains(label)) {
                inside = LookalikeHit(site: site, title: title, reason: "inside")
            }
            if typo == nil && pageLabel.count >= minLabel && distance(label, pageLabel) == 1 {
                typo = LookalikeHit(site: site, title: title, reason: "typo")
            }
        }
        return inside ?? typo
    }

    /// Hôte en minuscules, sans « www. » ni point final, étiquettes punycode (« xn--… ») ramenées en Unicode.
    static func normalize(_ host: String) -> String {
        var h = host.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        if h.contains("://") { h = Sentinel.host(of: h) }
        while h.hasSuffix(".") { h.removeLast() }
        if h.hasPrefix("www.") { h = String(h.dropFirst(4)) }
        return h.split(separator: ".", omittingEmptySubsequences: false).map { unicode(String($0)) }.joined(separator: ".")
    }

    static func isIP(_ h: String) -> Bool {
        h.hasPrefix("[") || h.contains(":") || h.allSatisfy { $0.isNumber || $0 == "." }
    }

    /// Premier élément du domaine enregistrable : « paypal » pour « paypal.co.uk ».
    static func firstLabel(_ site: String) -> String {
        site.split(separator: ".").first.map(String.init) ?? site
    }

    /// Forme visuelle simplifiée : sans accents, lettres trompeuses ramenées à la lettre imitée, « rn » → « m ».
    static func skeleton(_ s: String) -> String {
        let folded = s.lowercased().folding(options: [.diacriticInsensitive], locale: nil)
        var out = ""
        for c in folded { out.append(confusables[c] ?? c) }
        return out.replacingOccurrences(of: "rn", with: "m").replacingOccurrences(of: "vv", with: "w")
    }

    /// Distance d'édition avec inversion de deux lettres voisines (« gogole » → « google » = 1).
    static func distance(_ s1: String, _ s2: String) -> Int {
        let a = Array(s1), b = Array(s2)
        if abs(a.count - b.count) > 1 { return 2 }
        var d = Array(repeating: Array(repeating: 0, count: b.count + 1), count: a.count + 1)
        for i in 0...a.count { d[i][0] = i }
        for j in 0...b.count { d[0][j] = j }
        if a.isEmpty || b.isEmpty { return d[a.count][b.count] }
        for i in 1...a.count {
            for j in 1...b.count {
                let cost = a[i - 1] == b[j - 1] ? 0 : 1
                d[i][j] = min(d[i - 1][j] + 1, d[i][j - 1] + 1, d[i - 1][j - 1] + cost)
                if i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1] { d[i][j] = min(d[i][j], d[i - 2][j - 2] + 1) }
            }
        }
        return d[a.count][b.count]
    }

    // MARK: Punycode (RFC 3492), décodage seulement

    /// « xn--pypal-4ve » → « pаypal » ; inchangé si ce n'est pas du punycode valide.
    static func unicode(_ label: String) -> String {
        guard label.hasPrefix("xn--") else { return label }
        return decodePunycode(String(label.dropFirst(4))) ?? label
    }

    static func decodePunycode(_ input: String) -> String? {
        let base = 36, tMin = 1, tMax = 26, skew = 38, damp = 700
        var n = 128, i = 0, bias = 72
        var output: [UnicodeScalar] = []
        var rest = Substring(input)
        if let dash = input.lastIndex(of: "-") {
            for c in input[..<dash].unicodeScalars { guard c.isASCII else { return nil }; output.append(c) }
            rest = input[input.index(after: dash)...]
        }
        func digit(_ c: Character) -> Int? {
            guard let v = c.asciiValue else { return nil }
            switch v {
            case 48...57: return Int(v) - 22      // 0-9 → 26-35
            case 65...90: return Int(v) - 65      // A-Z
            case 97...122: return Int(v) - 97     // a-z
            default: return nil
            }
        }
        func adapt(_ delta: Int, _ numPoints: Int, _ first: Bool) -> Int {
            var delta = first ? delta / damp : delta / 2
            delta += delta / numPoints
            var k = 0
            while delta > ((base - tMin) * tMax) / 2 { delta /= base - tMin; k += base }
            return k + (base - tMin + 1) * delta / (delta + skew)
        }
        let pending = Array(rest)
        var idx = 0
        while idx < pending.count {
            let oldi = i
            var w = 1, k = base
            while true {
                guard idx < pending.count, let d = digit(pending[idx]) else { return nil }
                idx += 1
                let (m, o1) = d.multipliedReportingOverflow(by: w)
                let (sum, o2) = i.addingReportingOverflow(m)
                guard !o1, !o2 else { return nil }
                i = sum
                let t = k <= bias ? tMin : (k >= bias + tMax ? tMax : k - bias)
                if d < t { break }
                let (nw, o3) = w.multipliedReportingOverflow(by: base - t)
                guard !o3 else { return nil }
                w = nw
                k += base
            }
            bias = adapt(i - oldi, output.count + 1, oldi == 0)
            n += i / (output.count + 1)
            i %= output.count + 1
            guard let scalar = UnicodeScalar(n) else { return nil }
            output.insert(scalar, at: i)
            i += 1
        }
        var s = ""
        s.unicodeScalars.append(contentsOf: output)
        return s
    }
}
