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
            guard let c = URLComponents(string: raw), c.host?.lowercased() == "totp" else { throw VaultError("TOTP", L("Seuls les codes TOTP sont pris en charge")) }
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
        guard bytes.count >= 10 else { throw VaultError("TOTP", L("Clé 2FA trop courte")) }
        guard ["SHA1", "SHA256", "SHA512"].contains(alg) else { throw VaultError("TOTP", L("Algorithme 2FA inconnu")) }
        return Config(secret: bytes, digits: digits, period: period, algorithm: alg, issuer: issuer, account: account)
    }

    static func base32(_ s: String) throws -> [UInt8] {
        let alphabet = Array("ABCDEFGHIJKLMNOPQRSTUVWXYZ234567")
        var bits = 0, value = 0
        var out: [UInt8] = []
        for ch in s {
            guard let v = alphabet.firstIndex(of: ch) else { throw VaultError("TOTP", L("Clé 2FA invalide (base32 attendu)")) }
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
public struct StrengthResult: Equatable, Sendable {
    public let score: Int   // 0 (très faible) à 4 (excellent)
    public let bits: Int
    public var label: String { [L("Très faible"), L("Faible"), L("Correct"), L("Fort"), L("Excellent")][score] }
}

public enum Strength {
    static let common = ["password", "motdepasse", "azerty", "qwerty", "123456", "admin", "soleil", "bonjour", "loulou", "chouchou", "doudou", "marseille",
                         "football", "iloveyou", "welcome", "dragon", "monkey", "letmein", "princesse", "nicolas", "jetaime", "coucou"]
    static let words = Set(WordList.words)
    nonisolated(unsafe) private static var cache: [String: StrengthResult] = [:]
    /// Change à chaque vidage : un calcul commencé avant ne remplit plus le cache.
    nonisolated(unsafe) private static var generation = 0
    private static let lock = NSLock()

    public static func clearCache() { lock.lock(); cache.removeAll(); generation += 1; lock.unlock() }

    static var currentGeneration: Int { lock.lock(); defer { lock.unlock() }; return generation }
    static var cachedCount: Int { lock.lock(); defer { lock.unlock() }; return cache.count }

    public static func evaluate(_ pw: String) -> StrengthResult { evaluate(pw, generation: nil) }

    static func evaluate(_ pw: String, generation expected: Int?) -> StrengthResult {
        if pw.isEmpty { return StrengthResult(score: 0, bits: 0) }
        lock.lock()
        let started = expected ?? generation
        if started == generation, let r = cache[pw] { lock.unlock(); return r }
        lock.unlock()
        let r = compute(pw)
        lock.lock()
        if started == generation { if cache.count > 20_000 { cache.removeAll() }; cache[pw] = r }
        lock.unlock()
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
        if matches(pw, repeated) { bits -= 10 }
        if matches(pw, sequence) { bits -= 12 }
        if matches(pw, wordThenDigits) { bits *= 0.7 }
        let b = Int(max(0, bits.rounded()))
        let score = b < 30 ? 0 : b < 45 ? 1 : b < 64 ? 2 : b < 85 ? 3 : 4
        return StrengthResult(score: score, bits: b)
    }

    // Compilées une fois ; NSRegularExpression peut servir depuis plusieurs fils.
    private static let repeated = try? NSRegularExpression(pattern: #"(.)\1{2,}"#)
    private static let sequence = try? NSRegularExpression(pattern: "(0123|1234|2345|3456|4567|5678|6789|abcd|bcde|qwer|azer|asdf|wxcv)", options: [.caseInsensitive])
    private static let wordThenDigits = try? NSRegularExpression(pattern: #"^[a-zA-Z]+\d{1,4}[!.?]?$"#)

    private static func matches(_ s: String, _ re: NSRegularExpression?) -> Bool {
        guard let re else { return false }
        return re.firstMatch(in: s, range: NSRange(s.startIndex..., in: s)) != nil
    }
}

/// Sentinelle : mêmes alertes et même score que la Sentinelle de Windows (Watchtower, Security.cs) : mots de passe
/// faibles, réutilisés, compromis, anciens ; 2FA ou passkey disponible ; adresses non sécurisées ; échéances ;
/// doublons. Une alerte ignorée pour un élément (clé « ignore ») n'est plus signalée.
public struct SentinelReport: Sendable {
    public var weak: [Item] = []
    public var reused: [Item] = []
    public var duplicates: [Item] = []
    /// Mots de passe trouvés dans des fuites (Have I Been Pwned, option), renseigné par l'application.
    public var breached: [Item] = []
    /// Mot de passe inchangé depuis plus d'un an (hors Wi-Fi).
    public var old: [Item] = []
    /// Site connu pour proposer la double authentification, sans code 2FA ni passkey enregistrés.
    public var twoFactor: [Item] = []
    /// Site qui accepte les passkeys, sans passkey enregistrée.
    public var passkeyAvailable: [Item] = []
    /// Adresse en http:// (mot de passe envoyé sans chiffrement).
    public var insecure: [Item] = []
    /// Carte, pièce d'identité, document ou clé qui expire dans moins de 60 jours (ou déjà expiré).
    public var expiring: [Item] = []
    /// Alertes ignorées : (élément, type).
    public var ignored: [(item: Item, kind: String)] = []
    public var total = 0
    public init() {}
    /// Score de 0 à 100, même formule que Windows.
    public var score: Int {
        guard total > 0 else { return 0 }
        // Calcul découpé en étapes typées : une seule grande expression
        // dépasse le temps de vérification de types de Swift.
        var pen: Double = 0
        pen += Double(weak.count) * 3
        pen += Double(reused.count) * 2
        pen += Double(breached.count) * 4
        pen += Double(old.count) * 0.7
        pen += Double(twoFactor.count) * 0.8
        pen += Double(insecure.count)
        pen += Double(expiring.count) * 0.5
        let base: Double = Double(max(1, total * 5))
        let raw: Double = 100 - pen / base * 100
        let clamped: Double = Swift.max(0, Swift.min(100, raw.rounded()))
        return Int(clamped)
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

    /// Même analyse, hors du fil appelant. Si le cache de robustesse est vidé entre-temps (verrouillage), elle ne le remplit plus.
    /// À appeler sur le fil qui verrouille : l'état du cache est relevé tout de suite.
    public static func analyseInBackground(_ items: [Item], now: Date = Date()) -> Task<SentinelReport, Never> {
        let generation = Strength.currentGeneration
        return Task.detached(priority: .userInitiated) { analyse(items, now: now, generation: generation) }
    }

    public static func analyse(_ items: [Item], now: Date = Date()) -> SentinelReport {
        analyse(items, now: now, generation: Strength.currentGeneration)
    }

    static func analyse(_ items: [Item], now: Date, generation: Int) -> SentinelReport {
        var r = SentinelReport()
        // Alertes ignorées dans une variable à part : `add` reçoit déjà une liste de `r` en inout.
        var ignored: [(item: Item, kind: String)] = []
        func add(_ list: inout [Item], _ it: Item, _ kind: String) {
            if (it.json["ignore"]?.array ?? []).contains(.string(kind)) { ignored.append((it, kind)) } else { list.append(it) }
        }
        let active = items.filter { $0.isActive }
        let withPw = active.filter { !$0.field("password").isEmpty }
        r.total = withPw.count
        let counts = Dictionary(grouping: withPw, by: { $0.field("password") }).mapValues(\.count)
        let yearAgo = Int64(now.timeIntervalSince1970 * 1000) - 365 * 86_400_000
        for it in withPw {
            let pw = it.field("password")
            if Strength.evaluate(pw, generation: generation).score < 2 { add(&r.weak, it, "weak") }
            if (counts[pw] ?? 0) > 1 { add(&r.reused, it, "reused") }
            if (it.json["pwChanged"]?.int64 ?? it.created) < yearAgo && it.category != .wifi { add(&r.old, it, "old") }
        }
        var hosts: [String: String] = [:]
        func cachedHost(_ url: String) -> String {
            if let h = hosts[url] { return h }
            let h = host(of: url)
            hosts[url] = h
            return h
        }
        for it in active {
            if it.category == .login {
                let url = it.field("url")
                let h = cachedHost(url)
                let hasOtp = !it.field("totp").isEmpty || it.custom.contains { $0.type == "totp" && !$0.value.isEmpty }
                    || !(it.json["passkeys"]?.array ?? []).isEmpty
                let known = ServiceCatalog.forHost(h)
                if !h.isEmpty && !hasOtp && (known?.twoFactor == true || ServiceCatalog.knownTwoFactor(h)) { add(&r.twoFactor, it, "twofa") }
                if known?.passkey == true && (it.json["passkeys"]?.array ?? []).isEmpty { add(&r.passkeyAvailable, it, "passkey") }
                if url.lowercased().hasPrefix("http://") { add(&r.insecure, it, "insecure") }
            }
            if let exp = expiry(of: it), exp.timeIntervalSince(now) < 60 * 86_400 { add(&r.expiring, it, "expiring") }
        }
        // Doublons : même coffre, même catégorie, et soit même site + même identifiant, soit même titre + même mot de passe.
        let candidates = active.filter { $0.category == .login || $0.category == .password }
        let groups = Dictionary(grouping: candidates) { (i: Item) -> String in
            let h = cachedHost(i.field("url"))
            let key = !h.isEmpty && !i.field("username").isEmpty
                ? "u|" + h + "|" + i.field("username").lowercased()
                : "t|" + i.title.trimmingCharacters(in: .whitespaces).lowercased() + "|" + i.field("password")
            return i.vaultId + "#" + key
        }
        for (key, g) in groups where g.count > 1 && !key.hasSuffix("|") {
            for it in g.sorted(by: { $0.created < $1.created }).dropFirst() { add(&r.duplicates, it, "duplicate") }
        }
        r.ignored = ignored
        return r
    }
}

/// Mots de passe compromis (0.1.5, comme la version Windows) : Have I Been Pwned par k-anonymat. Seuls les
/// 5 premiers caractères de l'empreinte SHA-1 d'un mot de passe sont envoyés ; la réponse (avec du remplissage
/// aléatoire) liste les suffixes connus, comparés ici. Désactivé par défaut. Résultats gardés en mémoire
/// jusqu'au verrouillage.
public enum Pwned {
    nonisolated(unsafe) private static var cache: [String: [String: Int]] = [:]   // préfixe → suffixe → nombre de fuites
    /// Change à chaque vidage : une vérification commencée avant ne remplit plus le cache.
    nonisolated(unsafe) private static var generation = 0
    private static let lock = NSLock()

    public static func clearCache() { lock.lock(); cache.removeAll(); generation += 1; lock.unlock() }

    // Accès au cache hors du contexte async (NSLock y est interdit à partir de Swift 6).
    private static func currentGeneration() -> Int { lock.lock(); defer { lock.unlock() }; return generation }
    private static func cached(_ prefix: String) -> [String: Int]? { lock.lock(); defer { lock.unlock() }; return cache[prefix] }
    private static func store(_ prefix: String, _ value: [String: Int], generation started: Int) {
        lock.lock(); if started == generation { cache[prefix] = value }; lock.unlock()
    }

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
        try await check(items, session: session, started: currentGeneration())
    }

    /// Même vérification, lancée tout de suite et annulable. Si le cache est vidé entre-temps, elle ne le remplit plus.
    public static func startCheck(_ items: [Item], session: URLSession = .shared) -> Task<Set<String>, Error> {
        let started = currentGeneration()
        return Task.detached(priority: .userInitiated) { try await check(items, session: session, started: started) }
    }

    private static func check(_ items: [Item], session: URLSession, started: Int) async throws -> Set<String> {
        var byHash: [String: [String]] = [:]
        for it in items where it.isActive && !it.field("password").isEmpty && !(it.json["ignore"]?.array ?? []).contains(.string("breached")) {
            byHash[sha1(it.field("password")), default: []].append(it.id)
        }
        var found = Set<String>()
        for prefix in Set(byHash.keys.map { String($0.prefix(5)) }) {
            if Task.isCancelled && currentGeneration() != started { throw CancellationError() }
            var known = cached(prefix)
            if known == nil {
                var req = URLRequest(url: URL(string: "https://api.pwnedpasswords.com/range/" + prefix)!)
                req.timeoutInterval = 15
                req.setValue("true", forHTTPHeaderField: "Add-Padding")
                req.setValue("asukey-mac", forHTTPHeaderField: "User-Agent")
                let (data, resp) = try await session.data(for: req)
                guard (resp as? HTTPURLResponse)?.statusCode == 200 else { throw URLError(.badServerResponse) }
                let parsed = parse(String(decoding: data, as: UTF8.self))
                store(prefix, parsed, generation: started)
                known = parsed
            }
            for (hash, ids) in byHash where hash.hasPrefix(prefix) {
                if (known?[String(hash.dropFirst(5))] ?? 0) > 0 { found.formUnion(ids) }
            }
        }
        return found
    }
}
