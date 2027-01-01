import CryptoKit
import Foundation

/// Paramètres de dérivation (en-tête « kdf » du fichier). La version Mac lit les coffres Argon2id (format v3).
public struct Kdf: Equatable, Sendable {
    public let name: String
    public let memory: Int
    public let passes: Int
    public let parallelism: Int

    public static let `default` = Kdf(name: "argon2id", memory: 65536, passes: 3, parallelism: 4) // 64 Mio

    /// Paliers (0.1.5), identiques à Kdf.Ladder côté Windows : le plus coûteux que cet appareil calcule en
    /// environ une seconde, jamais moins que 64 Mio.
    public static let ladder: [Kdf] = [
        Kdf(name: "argon2id", memory: 262_144, passes: 3, parallelism: 4),
        Kdf(name: "argon2id", memory: 196_608, passes: 3, parallelism: 4),
        Kdf(name: "argon2id", memory: 131_072, passes: 3, parallelism: 4),
        .default,
    ]
    public static let budget: Double = 1.2
    /// Pour les tests : réglage imposé (sinon calibré sur ce Mac).
    nonisolated(unsafe) public static var targetOverride: Kdf?
    nonisolated(unsafe) private static var calibrated: Kdf?
    private static let calibrationLock = NSLock()

    /// Réglage visé sur ce Mac : une dérivation de 16 Mio est mesurée une fois, puis extrapolée (le temps
    /// d'Argon2id est proportionnel à la mémoire × le nombre de passes).
    public static var target: Kdf {
        if let o = targetOverride { return o }
        calibrationLock.lock(); defer { calibrationLock.unlock() }
        if let c = calibrated { return c }
        let pw = Array("calibration".utf8), salt = [UInt8](repeating: 0, count: 16)
        let start = Date()
        _ = Argon2.hashId(password: pw, salt: salt, memoryKiB: 16384, iterations: 1, parallelism: 4)
        let unit = Date().timeIntervalSince(start) / 16384
        let chosen = ladder.first { unit * Double($0.memory * $0.passes) <= budget } ?? .default
        calibrated = chosen
        return chosen
    }

    /// Vrai si ce réglage protège moins que `other`.
    public func isWeaker(than other: Kdf) -> Bool { name != "argon2id" || memory * passes < other.memory * other.passes }

    public init(name: String, memory: Int, passes: Int, parallelism: Int) {
        self.name = name; self.memory = memory; self.passes = passes; self.parallelism = parallelism
    }

    public func check() throws {
        guard name == "argon2id", (19456...1_048_576).contains(memory), (2...16).contains(passes), (1...16).contains(parallelism) else {
            throw VaultError("KDF")
        }
    }

    /// Clé de 32 octets dérivée du mot de passe (normalisé NFKC, comme la version Windows).
    public func derive(password: String, salt: [UInt8]) throws -> [UInt8] {
        try check()
        guard !password.isEmpty else { throw VaultError("PASSWORD") }
        var pw = Array(password.precomposedStringWithCompatibilityMapping.utf8)
        defer { Bytes.wipe(&pw) }
        return Argon2.hashId(password: pw, salt: salt, memoryKiB: memory, iterations: passes, parallelism: parallelism)
    }

    func json(saltB64: String) -> JSON {
        .object(["name": .string(name), "memory": .number(Double(memory)), "passes": .number(Double(passes)),
                 "parallelism": .number(Double(parallelism)), "salt": .string(saltB64)])
    }
}

/// Clé secrète (deuxième facteur combiné au mot de passe), identique à SecretKey.cs.
public enum SecretKey {
    static let alphabet = Array("ABCDEFGHJKMNPQRSTUVWXYZ23456789")
    static let prefix = "C7"

    public static func normalize(_ key: String) throws -> String {
        var s = String(key.uppercased().filter { $0.isASCII && ($0.isLetter || $0.isNumber) })
        if !s.hasPrefix(prefix) { s = prefix + s }
        let body = Array(s.dropFirst(2))
        guard s.count == 28, body.allSatisfy({ alphabet.contains($0) }) else {
            throw VaultError("SECRET_KEY_WRONG", L("Clé secrète invalide (format C7-XXXXXX-XXXXX-XXXXX-XXXXX-XXXXX)"))
        }
        return s
    }

    public static func id(of key: String) throws -> String {
        let n = try normalize(key)
        let digest = SHA256.hash(data: Data(("coffre-sk-id|" + n).utf8))
        return String(Bytes.hex(Array(digest)).prefix(16))
    }

    /// Clé du mot de passe combinée à la clé secrète (HKDF-SHA256, sel = clé secrète, info = « coffre-secret-key-v1 »).
    static func combine(passwordKey: [UInt8], secretKey: String) throws -> [UInt8] {
        let n = try normalize(secretKey)
        let key = HKDF<SHA256>.deriveKey(inputKeyMaterial: SymmetricKey(data: passwordKey), salt: Data(n.utf8),
                                          info: Data("coffre-secret-key-v1".utf8), outputByteCount: 32)
        return key.withUnsafeBytes { Array($0) }
    }
}

/// Fichier de coffre chiffré, format v3 (voir VaultFile.cs) :
///   { format, version: 3, kdf: { name, memory, passes, parallelism, salt }, wrap: { iv, tag, ct, sk? },
///     recovery?: {…}, iv, tag, data }
/// Les données sont chiffrées en AES-256-GCM par la clé des données (DEK) avec, comme données authentifiées,
/// le JSON canonique de { format, version, kdf, iv }. La DEK est chiffrée par la clé du mot de passe avec
/// « coffre-kek|<sel> » comme données authentifiées.
public struct VaultFile {
    public static let format = "coffre-vault"
    public let raw: JSON
    public let kdf: Kdf
    public let salt: [UInt8]
    public let saltB64: String
    public let wrap: JSON
    public let recovery: JSON?

    public static func parse(_ data: Data) throws -> VaultFile {
        let f = try JSON.parse(data)
        guard f["format"]?.string == format, let kdfObj = f["kdf"], f["iv"]?.string != nil, f["tag"]?.string != nil, f["data"]?.string != nil else {
            throw VaultError("FORMAT")
        }
        guard f["version"]?.int == 3 else { throw VaultError("VERSION") }
        guard let wrap = f["wrap"], wrap.object != nil else { throw VaultError("FORMAT") }
        let kdf = Kdf(name: kdfObj["name"]?.string ?? "", memory: kdfObj["memory"]?.int ?? 0, passes: kdfObj["passes"]?.int ?? 0, parallelism: kdfObj["parallelism"]?.int ?? 0)
        try kdf.check()
        let saltB64 = kdfObj["salt"]?.string ?? ""
        guard let salt = Bytes.unBase64(saltB64), salt.count >= 8 else { throw VaultError("FORMAT") }
        return VaultFile(raw: f, kdf: kdf, salt: salt, saltB64: saltB64, wrap: wrap, recovery: f["recovery"])
    }

    /// Identifiant de la clé secrète exigée par ce coffre, s'il y en a une.
    public var secretKeyId: String? { wrap["sk"]?.string }

    /// Clé du mot de passe (et de la clé secrète éventuelle) → clé des données.
    public func dataKey(password: String, secretKey: String?) throws -> [UInt8] {
        var kek = try kdf.derive(password: password, salt: salt)
        defer { Bytes.wipe(&kek) }
        if let id = secretKeyId {
            guard let sk = secretKey else { throw VaultError("SECRET_KEY") }
            guard try SecretKey.id(of: sk) == id else { throw VaultError("SECRET_KEY_WRONG") }
            var combined = try SecretKey.combine(passwordKey: kek, secretKey: sk)
            defer { Bytes.wipe(&combined) }
            return try VaultFile.unwrapDek(wrap, kek: combined, saltB64: saltB64)
        }
        return try VaultFile.unwrapDek(wrap, kek: kek, saltB64: saltB64)
    }

    private var aad: Data {
        let header: JSON = .object(["format": .string(VaultFile.format), "version": .number(3), "kdf": raw["kdf"]!, "iv": raw["iv"]!])
        return Data(header.canonical().utf8)
    }

    /// Déchiffre les données ; PASSWORD si la clé est fausse ou le fichier modifié.
    public func decrypt(dataKey: [UInt8]) throws -> Data {
        guard let iv = Bytes.unBase64(raw["iv"]?.string), let tag = Bytes.unBase64(raw["tag"]?.string), let ct = Bytes.unBase64(raw["data"]?.string) else {
            throw VaultError("FORMAT")
        }
        do {
            let box = try AES.GCM.SealedBox(nonce: AES.GCM.Nonce(data: iv), ciphertext: ct, tag: tag)
            return try AES.GCM.open(box, using: SymmetricKey(data: dataKey), authenticating: aad)
        } catch {
            throw VaultError("PASSWORD")
        }
    }

    static func unwrapDek(_ wrap: JSON, kek: [UInt8], saltB64: String) throws -> [UInt8] {
        guard let iv = Bytes.unBase64(wrap["iv"]?.string), let tag = Bytes.unBase64(wrap["tag"]?.string), let ct = Bytes.unBase64(wrap["ct"]?.string) else {
            throw VaultError("FORMAT")
        }
        do {
            let box = try AES.GCM.SealedBox(nonce: AES.GCM.Nonce(data: iv), ciphertext: ct, tag: tag)
            let dek = try AES.GCM.open(box, using: SymmetricKey(data: kek), authenticating: Data(("coffre-kek|" + saltB64).utf8))
            return [UInt8](dek)
        } catch {
            throw VaultError("PASSWORD")
        }
    }

    static func wrapDek(_ dek: [UInt8], kek: [UInt8], saltB64: String) throws -> JSON {
        let box = try AES.GCM.seal(dek, using: SymmetricKey(data: kek), nonce: AES.GCM.Nonce(data: Bytes.random(12)),
                                   authenticating: Data(("coffre-kek|" + saltB64).utf8))
        return .object(["iv": .string(Bytes.base64(box.nonce.withUnsafeBytes { Array($0) })), "tag": .string(Bytes.base64(Array(box.tag))), "ct": .string(Bytes.base64(Array(box.ciphertext)))])
    }

    /// Nouveau fichier chiffré : nouvel iv, même DEK, même enveloppe (wrap) et même récupération.
    public static func encrypt(_ plaintext: Data, dek: [UInt8], kdf: JSON, wrap: JSON, recovery: JSON?) throws -> Data {
        let iv = Bytes.random(12)
        var header: JSON = .object(["format": .string(format), "version": .number(3), "kdf": kdf, "iv": .string(Bytes.base64(iv))])
        let aad = Data(header.canonical().utf8)
        let box = try AES.GCM.seal(plaintext, using: SymmetricKey(data: dek), nonce: AES.GCM.Nonce(data: iv), authenticating: aad)
        header["wrap"] = wrap
        if let recovery { header["recovery"] = recovery }
        header["tag"] = .string(Bytes.base64(Array(box.tag)))
        header["data"] = .string(Bytes.base64(Array(box.ciphertext)))
        return Data(header.serialized().utf8)
    }
}
