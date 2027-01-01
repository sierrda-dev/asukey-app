import Foundation

/// Clé dérivée d'un nouveau mot de passe maître, avec le réglage Argon2id visé sur cet appareil. La dérivation ne
/// touche aucun coffre : elle peut se faire en arrière-plan, puis Vault.changeMasterPassword l'applique une fois.
public final class MasterKey: @unchecked Sendable {
    let kdf: Kdf
    let saltB64: String
    private let lock = NSLock()
    private var bytes: [UInt8]

    private init(kdf: Kdf, saltB64: String, bytes: [UInt8]) {
        self.kdf = kdf; self.saltB64 = saltB64; self.bytes = bytes
    }

    deinit { Bytes.wipe(&bytes) }

    static func derive(_ password: String) throws -> MasterKey {
        guard password.count >= 10 else { throw VaultError("PASSWORD_SHORT", L("Choisis un mot de passe maître d'au moins 10 caractères")) }
        let salt = Bytes.random(16)
        let kdf = Kdf.target
        return MasterKey(kdf: kdf, saltB64: Bytes.base64(salt), bytes: try kdf.derive(password: password, salt: salt))
    }

    /// Dérive la clé hors du fil appelant.
    public static func prepare(_ password: String) async throws -> MasterKey {
        try await Task.detached(priority: .userInitiated) { try derive(password) }.value
    }

    func take() -> [UInt8] {
        lock.lock(); defer { lock.unlock() }
        let out = bytes
        bytes = []
        return out
    }
}

/// Vérifie le mot de passe maître sans modifier le coffre (VerifyPasswordAsync côté Windows).
public struct PasswordCheck: Sendable, Equatable {
    let kdfJSON: JSON
    let wrap: JSON

    /// Vrai si `password` ouvre cette enveloppe. La dérivation se fait hors du fil appelant.
    public func verify(_ password: String, secretKey: String? = nil) async throws -> Bool {
        let kdf = Kdf(name: kdfJSON["name"]?.string ?? "", memory: kdfJSON["memory"]?.int ?? 0,
                      passes: kdfJSON["passes"]?.int ?? 0, parallelism: kdfJSON["parallelism"]?.int ?? 0)
        let saltB64 = kdfJSON["salt"]?.string ?? ""
        guard let salt = Bytes.unBase64(saltB64), salt.count >= 8 else { throw VaultError("FORMAT") }
        let envelope = wrap
        let needsSecret = envelope["sk"]?.string
        if let skId = needsSecret {
            guard let sk = secretKey else { throw VaultError("SECRET_KEY") }
            guard try SecretKey.id(of: sk) == skId else { throw VaultError("SECRET_KEY_WRONG") }
        }
        guard !password.isEmpty else { return false }
        return try await Task.detached(priority: .userInitiated) {
            var kek = try kdf.derive(password: password, salt: salt)
            defer { Bytes.wipe(&kek) }
            if needsSecret != nil, let sk = secretKey {
                let combined = try SecretKey.combine(passwordKey: kek, secretKey: sk)
                Bytes.wipe(&kek)
                kek = combined
            }
            do {
                var opened = try VaultFile.unwrapDek(envelope, kek: kek, saltB64: saltB64)
                Bytes.wipe(&opened)
                return true
            } catch let e as VaultError where e.code == "PASSWORD" {
                return false
            }
        }.value
    }
}

/// Confirmation demandée avant une action sensible (export en clair, Mode voyage, kit d'urgence).
public enum OwnerCheck {
    /// Vrai si la clé rendue par la biométrie est celle de ce coffre.
    public static func matches(_ key: [UInt8]?, vaultKey: [UInt8]) -> Bool {
        guard let key, key.count == vaultKey.count, !key.isEmpty else { return false }
        var diff: UInt8 = 0
        for i in key.indices { diff |= key[i] ^ vaultKey[i] }
        return diff == 0
    }

    /// Le kit d'urgence proposé au premier démarrage, juste après le choix du mot de passe, n'est pas redemandé.
    public static func kitNeedsCheck(firstLaunch: Bool, hasRecovery: Bool) -> Bool { !firstLaunch || hasRecovery }
}
