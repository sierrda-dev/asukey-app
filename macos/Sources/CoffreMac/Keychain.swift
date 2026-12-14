import CoffreKit
import Foundation
import LocalAuthentication
import Security

/// Trousseau de macOS : clé des données pour Touch ID et clés secrètes des coffres.
///
/// Touch ID : la clé des données est rangée dans le trousseau de session, réservée à cet appareil, et Coffre
/// exige une vérification Touch ID (ou le mot de passe de la session) avant de la relire. Une fois Coffre signé
/// avec un compte Apple Developer, elle pourra être protégée directement par la biométrie du trousseau.
enum Keychain {
    private static let service = "com.sierrda.coffre"

    private static func account(_ kind: String, _ key: String) -> String { "\(kind):\(key)" }

    static func set(_ data: Data, kind: String, key: String) {
        let base: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service, kSecAttrAccount as String: account(kind, key)]
        SecItemDelete(base as CFDictionary)
        var add = base
        add[kSecValueData as String] = data
        add[kSecAttrAccessible as String] = kSecAttrAccessibleWhenUnlockedThisDeviceOnly
        add[kSecAttrLabel as String] = "asukey"
        SecItemAdd(add as CFDictionary, nil)
    }

    static func get(kind: String, key: String) -> Data? {
        let q: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service, kSecAttrAccount as String: account(kind, key),
                                kSecReturnData as String: true, kSecMatchLimit as String: kSecMatchLimitOne]
        var out: CFTypeRef?
        guard SecItemCopyMatching(q as CFDictionary, &out) == errSecSuccess else { return nil }
        return out as? Data
    }

    static func remove(kind: String, key: String) {
        let q: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: service, kSecAttrAccount as String: account(kind, key)]
        SecItemDelete(q as CFDictionary)
    }

    // MARK: Touch ID

    static var biometryAvailable: Bool {
        var error: NSError?
        return LAContext().canEvaluatePolicy(.deviceOwnerAuthenticationWithBiometrics, error: &error)
    }

    /// Demande Touch ID (ou, à défaut, le mot de passe de la session macOS).
    static func authenticate(reason: String) async -> Bool {
        let ctx = LAContext()
        ctx.localizedFallbackTitle = "Utiliser le mot de passe maître"
        do { return try await ctx.evaluatePolicy(.deviceOwnerAuthentication, localizedReason: reason) }
        catch { return false }
    }

    private static func vaultKey(_ url: URL) -> String { url.standardizedFileURL.path }

    static func storeDataKey(_ key: [UInt8], for url: URL) { set(Data(key), kind: "dek", key: vaultKey(url)) }
    static func hasDataKey(for url: URL) -> Bool { get(kind: "dek", key: vaultKey(url)) != nil }
    static func removeDataKey(for url: URL) { remove(kind: "dek", key: vaultKey(url)) }

    static func dataKey(for url: URL) async -> [UInt8]? {
        guard let d = get(kind: "dek", key: vaultKey(url)) else { return nil }
        guard await authenticate(reason: "déverrouiller asukey") else { return nil }
        return [UInt8](d)
    }

    // MARK: Clés secrètes

    static func secretKey(id: String) -> String? { get(kind: "sk", key: id).flatMap { String(data: $0, encoding: .utf8) } }
    static func storeSecretKey(_ key: String, id: String) { set(Data(key.utf8), kind: "sk", key: id) }
}
