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
        guard password.count >= 10 else { throw VaultError("PASSWORD_SHORT", "Choisis un mot de passe maître d'au moins 10 caractères") }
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
