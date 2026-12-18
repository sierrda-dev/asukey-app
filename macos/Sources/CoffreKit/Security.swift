import CryptoKit
import Foundation

/// Codes à usage unique (RFC 6238), comme Totp dans Security.cs : clé base32 ou adresse otpauth://totp/.
public enum Totp {
    public struct Config {
        public let secret: [UInt8]
        public let digits: Int
        public let period: Int
        public let algorithm: String
        public let issuer: String
        public let account: String
    }

    public static func parse(_ input: String) throws -> Config {
        let raw = input.trimmingCharacters(in: .whitespacesAndNewlines)
        var secret = raw, alg = "SHA1", issuer = "", account = ""
        var digits = 6, period = 30
        if raw.lowercased().hasPrefix("otpauth://") {
            guard let c = URLComponents(string: raw), c.host?.lowercased() == "totp" else { throw VaultError("TOTP", "Seuls les codes TOTP sont pris en charge") }
            let q = Dictionary((c.queryItems ?? []).map { ($0.name.lowercased(), $0.value ?? "") }, uniquingKeysWith: { a, _ in a })
            secret = q["secret"] ?? ""
            if let d = Int(q["digits"] ?? ""), (6...10).contains(d) { digits = d }
            if let p = Int(q["period"] ?? ""), (10...300).contains(p) { period = p }
            alg = (q["algorithm"] ?? "SHA1").uppercased()
            issuer = q["issuer"] ?? ""
            let label = String(c.path.drop(while: { $0 == "/" }))
            if let colon = label.firstIndex(of: ":") {
                account = label[label.index(after: colon)...].trimmingCharacters(in: .whitespaces)
                if issuer.isEmpty { issuer = String(label[..<colon]) }
            } else { account = label }
        }
        let cleaned = secret.uppercased().filter { !$0.isWhitespace && $0 != "-" && $0 != "=" }
        let bytes = try base32(cleaned)
        guard bytes.count >= 10 else { throw VaultError("TOTP", "Clé 2FA trop courte") }
        guard ["SHA1", "SHA256", "SHA512"].contains(alg) else { throw VaultError("TOTP", "Algorithme 2FA inconnu") }
        return Config(secret: bytes, digits: digits, period: period, algorithm: alg, issuer: issuer, account: account)
    }

    static func base32(_ s: String) throws -> [UInt8] {
        let alphabet = Array("ABCDEFGHIJKLMNOPQRSTUVWXYZ234567")
        var bits = 0, value = 0
        var out: [UInt8] = []
        for ch in s {
            guard let v = alphabet.firstIndex(of: ch) else { throw VaultError("TOTP", "Clé 2FA invalide (base32 attendu)") }
            value = (value << 5) | v; bits += 5
            if bits >= 8 { out.append(UInt8((value >> (bits - 8)) & 255)); bits -= 8 }
            value &= 0xFFFF
        }
        return out
    }

    /// Code et secondes restantes à l'instant donné.
    public static func code(_ raw: String, at date: Date = Date()) throws -> (code: String, secondsLeft: Int) {
        let c = try parse(raw)
        let t = Int64(date.timeIntervalSince1970)
        var counter = UInt64(t / Int64(c.period)).bigEndian
        let msg = withUnsafeBytes(of: &counter) { Data($0) }
        let key = SymmetricKey(data: c.secret)
        let h: [UInt8]
        switch c.algorithm {
        case "SHA256": h = Array(HMAC<SHA256>.authenticationCode(for: msg, using: key))
        case "SHA512": h = Array(HMAC<SHA512>.authenticationCode(for: msg, using: key))
        default: h = Array(HMAC<Insecure.SHA1>.authenticationCode(for: msg, using: key))
        }
        let o = Int(h[h.count - 1] & 15)
        let bin = (Int64(h[o] & 0x7f) << 24) | (Int64(h[o + 1]) << 16) | (Int64(h[o + 2]) << 8) | Int64(h[o + 3])
        var mod: Int64 = 1
        for _ in 0..<c.digits { mod *= 10 }
        var code = String(bin % mod)
        while code.count < c.digits { code = "0" + code }
        return (code, c.period - Int(t % Int64(c.period)))
    }
}

/// Générateur de mots de passe (mêmes jeux de caractères et mêmes options que Generator dans Security.cs).
public struct GeneratorOptions: Codable, Equatable {
    public var mode = "random"     // random | memorable | pin
    public var length = 20
    public var digits = true
    public var symbols = true
    public var words = 5
    public var separator = "-"
    public var capitalize = true
    public var addNumber = true
    public var pinLength = 6
    public init() {}
}

public enum Generator {
    static let lower = Array("abcdefghijklmnopqrstuvwxyz"), upper = Array("ABCDEFGHIJKLMNOPQRSTUVWXYZ")
    static let digitSet = Array("0123456789"), symbolSet = Array("!@#$%^&*()-_=+[]{};:,.?/~")

    public static func generate(_ o: GeneratorOptions) -> String {
        switch o.mode {
        case "memorable": return memorable(o)
        case "pin": return String((0..<min(max(o.pinLength, 4), 12)).map { _ in digitSet[Bytes.randomInt(10)] })
        default: return random(o)
        }
    }

    static func random(_ o: GeneratorOptions) -> String {
        var sets = [lower, upper]
        if o.digits { sets.append(digitSet) }
        if o.symbols { sets.append(symbolSet) }
        let pool = sets.flatMap { $0 }
        let len = min(max(o.length, 8), 128)
        var chars = sets.map { $0[Bytes.randomInt($0.count)] }
        while chars.count < len { chars.append(pool[Bytes.randomInt(pool.count)]) }
        if chars.count > 1 {
            for i in stride(from: chars.count - 1, to: 0, by: -1) { chars.swapAt(i, Bytes.randomInt(i + 1)) }
        }
        return String(chars.prefix(len))
    }

    static func memorable(_ o: GeneratorOptions) -> String {
        var list = (0..<min(max(o.words, 3), 12)).map { _ -> String in
            let w = WordList.words[Bytes.randomInt(WordList.words.count)]
            return o.capitalize ? w.prefix(1).uppercased() + w.dropFirst() : w
        }
        if o.addNumber { list[Bytes.randomInt(list.count)] += String(Bytes.randomInt(10)) }
        return list.joined(separator: o.separator)
    }
}

/// Robustesse estimée (même calcul que Strength.Compute dans Security.cs).
public struct StrengthResult: Equatable {
    public let score: Int   // 0 (très faible) à 4 (excellent)
    public let bits: Int
    public var label: String { ["Très faible", "Faible", "Correct", "Fort", "Excellent"][score] }
}

public enum Strength {
    static let common = ["password", "motdepasse", "azerty", "qwerty", "123456", "admin", "soleil", "bonjour", "loulou", "chouchou", "doudou", "marseille",
                         "football", "iloveyou", "welcome", "dragon", "monkey", "letmein", "princesse", "nicolas", "jetaime", "coucou"]
    static let words = Set(WordList.words)
    private static var cache: [String: StrengthResult] = [:]
    private static let lock = NSLock()

    public static func clearCache() { lock.lock(); cache.removeAll(); lock.unlock() }

    public static func evaluate(_ pw: String) -> StrengthResult {
        if pw.isEmpty { return StrengthResult(score: 0, bits: 0) }
        lock.lock(); if let r = cache[pw] { lock.unlock(); return r }; lock.unlock()
        let r = compute(pw)
        lock.lock(); if cache.count > 20_000 { cache.removeAll() }; cache[pw] = r; lock.unlock()
        return r
    }

    static func compute(_ pw: String) -> StrengthResult {
        let scalars = Array(pw.unicodeScalars)
        func isLower(_ u: Unicode.Scalar) -> Bool { u.value >= 97 && u.value <= 122 }
        func isUpper(_ u: Unicode.Scalar) -> Bool { u.value >= 65 && u.value <= 90 }
        func isDigit(_ u: Unicode.Scalar) -> Bool { u.value >= 48 && u.value <= 57 }
        var pool = 0
        if scalars.contains(where: isLower) { pool += 26 }
        if scalars.contains(where: isUpper) { pool += 26 }
        if scalars.contains(where: isDigit) { pool += 10 }
        if scalars.contains(where: { !isLower($0) && !isUpper($0) && !isDigit($0) }) { pool += 33 }
        // Longueur en unités UTF-16, comme string.Length en C#.
        var bits = Double(pw.utf16.count) * log2(Double(max(pool, 2)))
        let parts = pw.split(whereSeparator: { "-_. ".contains($0) }).map(String.init)
        if parts.count >= 3 && parts.allSatisfy({ words.contains(String($0.reversed().drop(while: { $0.isNumber && $0.isASCII }).reversed()).lowercased()) }) {
            let wordBits = Double(parts.count) * log2(Double(WordList.words.count))
            let digitBits = scalars.contains(where: isDigit) ? log2(Double(parts.count * 10)) : 0
            let upperBits: Double = scalars.contains(where: isUpper) ? 1 : 0
            bits = min(bits, wordBits + digitBits + upperBits)
        }
        if scalars.allSatisfy(isDigit) { bits = Double(pw.utf16.count) * log2(10) }
        let low = pw.lowercased()
        if common.contains(where: { low.contains($0) }) { bits *= 0.45 }
        if matches(pw, #"(.)\1{2,}"#) { bits -= 10 }
        if matches(pw, "(0123|1234|2345|3456|4567|5678|6789|abcd|bcde|qwer|azer|asdf|wxcv)", caseInsensitive: true) { bits -= 12 }
        if matches(pw, #"^[a-zA-Z]+\d{1,4}[!.?]?$"#) { bits *= 0.7 }
        let b = Int(max(0, bits.rounded()))
        let score = b < 30 ? 0 : b < 45 ? 1 : b < 64 ? 2 : b < 85 ? 3 : 4
        return StrengthResult(score: score, bits: b)
    }

    private static func matches(_ s: String, _ pattern: String, caseInsensitive: Bool = false) -> Bool {
        guard let re = try? NSRegularExpression(pattern: pattern, options: caseInsensitive ? [.caseInsensitive] : []) else { return false }
        return re.firstMatch(in: s, range: NSRange(s.startIndex..., in: s)) != nil
    }
}

/// Sentinelle (version Mac) : mots de passe faibles, réutilisés, sites sans double authentification renseignée.
public struct SentinelReport {
    public var weak: [Item] = []
    public var reused: [Item] = []
    public var duplicates: [Item] = []
    /// Mots de passe trouvés dans des fuites (Have I Been Pwned, option), renseigné par l'application.
    public var breached: [Item] = []
    public var total = 0
    public var score: Int {
        guard total > 0 else { return 0 }
        let bad = Set((weak + reused + breached).map { $0.id }).count
        return max(0, min(100, 100 - bad * 100 / total))
    }
}

public enum Sentinel {
    public static func host(of url: String) -> String {
        let u = url.trimmingCharacters(in: .whitespaces)
        guard !u.isEmpty else { return "" }
        let full = u.contains("://") ? u : "https://" + u
        guard let h = URLComponents(string: full)?.host?.lowercased() else { return "" }
        return h.hasPrefix("www.") ? String(h.dropFirst(4)) : h
    }

    public static func analyse(_ items: [Item]) -> SentinelReport {
        var r = SentinelReport()
        let withPw = items.filter { $0.isActive && !$0.field("password").isEmpty && !($0.json["ignore"]?.array ?? []).contains(.string("weak")) }
        r.total = items.filter { $0.isActive && !$0.field("password").isEmpty }.count
        r.weak = withPw.filter { Strength.evaluate($0.field("password")).score < 2 }
        let groups = Dictionary(grouping: items.filter { $0.isActive && !$0.field("password").isEmpty }, by: { $0.field("password") })
        r.reused = groups.values.filter { $0.count > 1 }.flatMap { $0 }
            .filter { !($0.json["ignore"]?.array ?? []).contains(.string("reused")) }
        let dup = Dictionary(grouping: items.filter { $0.isActive && !$0.host.isEmpty }, by: { "\($0.host)|\($0.field("username").lowercased())" })
        r.duplicates = dup.values.filter { $0.count > 1 }.flatMap { $0 }
        return r
    }
}

/// Mots de passe compromis (0.1.5, comme la version Windows) : Have I Been Pwned par k-anonymat. Seuls les
/// 5 premiers caractères de l'empreinte SHA-1 d'un mot de passe sont envoyés ; la réponse (avec du remplissage
/// aléatoire) liste les suffixes connus, comparés ici. Désactivé par défaut. Résultats gardés en mémoire
/// jusqu'au verrouillage.
public enum Pwned {
    private static var cache: [String: [String: Int]] = [:]   // préfixe → suffixe → nombre de fuites
    private static let lock = NSLock()

    public static func clearCache() { lock.lock(); cache.removeAll(); lock.unlock() }

    // Accès au cache hors du contexte async (NSLock y est interdit à partir de Swift 6).
    private static func cached(_ prefix: String) -> [String: Int]? { lock.lock(); defer { lock.unlock() }; return cache[prefix] }
    private static func store(_ prefix: String, _ value: [String: Int]) { lock.lock(); cache[prefix] = value; lock.unlock() }

    /// Empreinte SHA-1 en hexadécimal majuscule (format de l'API).
    public static func sha1(_ password: String) -> String {
        Insecure.SHA1.hash(data: Data(password.utf8)).map { String(format: "%02X", $0) }.joined()
    }

    /// Lit une réponse « SUFFIXE:NOMBRE » par ligne ; les lignes de remplissage ont un nombre nul.
    public static func parse(_ body: String) -> [String: Int] {
        var r: [String: Int] = [:]
        for line in body.split(whereSeparator: \.isNewline) {
            let parts = line.split(separator: ":")
            guard parts.count == 2, let n = Int(parts[1].trimmingCharacters(in: .whitespaces)), n > 0 else { continue }
            r[parts[0].trimmingCharacters(in: .whitespaces).uppercased()] = n
        }
        return r
    }

    /// Identifiants des éléments dont le mot de passe apparaît dans une fuite connue.
    public static func check(_ items: [Item], session: URLSession = .shared) async throws -> Set<String> {
        var byHash: [String: [String]] = [:]
        for it in items where it.isActive && !it.field("password").isEmpty && !(it.json["ignore"]?.array ?? []).contains(.string("breached")) {
            byHash[sha1(it.field("password")), default: []].append(it.id)
        }
        var found = Set<String>()
        for prefix in Set(byHash.keys.map { String($0.prefix(5)) }) {
            var known = cached(prefix)
            if known == nil {
                var req = URLRequest(url: URL(string: "https://api.pwnedpasswords.com/range/" + prefix)!)
                req.timeoutInterval = 15
                req.setValue("true", forHTTPHeaderField: "Add-Padding")
                req.setValue("asukey-mac", forHTTPHeaderField: "User-Agent")
                let (data, resp) = try await session.data(for: req)
                guard (resp as? HTTPURLResponse)?.statusCode == 200 else { throw URLError(.badServerResponse) }
                let parsed = parse(String(decoding: data, as: UTF8.self))
                store(prefix, parsed)
                known = parsed
            }
            for (hash, ids) in byHash where hash.hasPrefix(prefix) {
                if (known?[String(hash.dropFirst(5))] ?? 0) > 0 { found.formUnion(ids) }
            }
        }
        return found
    }
}
