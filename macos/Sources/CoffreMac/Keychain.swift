import CoffreKit
import Foundation
import LocalAuthentication
import Security

/// Trousseau de macOS : clé des données pour Touch ID et clés secrètes des coffres.
///
/// Touch ID : la clé des données est rangée dans le trousseau de session, réservée à cet appareil, et Coffre
/// exige une vérification Touch ID (ou le mot de passe de la session) avant de la relire. Une fois Coffre signé
/// avec un compte Apple Developer, elle pourra être protégée directement par la biométrie du trousseau.
///
/// Service trousseau : `dev.sierrda.asukey` (aligné sur l'identifiant d'app). Les entrées de l'ancien service
/// `com.sierrda.coffre` sont relues une fois puis réécrites sous le nouveau nom (sans compte Apple).
enum Keychain {
    static let service = "dev.sierrda.asukey"
    /// Ancien service (avant le renommage du bundle) : migration silencieuse à la lecture.
    private static let legacyService = "com.sierrda.coffre"

    private static func account(_ kind: String, _ key: String) -> String { "\(kind):\(key)" }

    static func set(_ data: Data, kind: String, key: String) {
        let acc = account(kind, key)
        for svc in [service, legacyService] {
            let base: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: svc, kSecAttrAccount as String: acc]
            SecItemDelete(base as CFDictionary)
        }
        var add: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: acc,
            kSecValueData as String: data,
            kSecAttrAccessible as String: kSecAttrAccessibleWhenUnlockedThisDeviceOnly,
            kSecAttrLabel as String: "asukey",
        ]
        SecItemAdd(add as CFDictionary, nil)
    }

    static func get(kind: String, key: String) -> Data? {
        let acc = account(kind, key)
        if let d = copy(service: service, account: acc) { return d }
        guard let legacy = copy(service: legacyService, account: acc) else { return nil }
        // Migration : réécrit sous le nouveau service et retire l'ancienne entrée.
        set(legacy, kind: kind, key: key)
        return legacy
    }

    private static func copy(service: String, account: String) -> Data? {
        let q: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: account,
            kSecReturnData as String: true,
            kSecMatchLimit as String: kSecMatchLimitOne,
        ]
        var out: CFTypeRef?
        guard SecItemCopyMatching(q as CFDictionary, &out) == errSecSuccess else { return nil }
        return out as? Data
    }

    static func remove(kind: String, key: String) {
        let acc = account(kind, key)
        for svc in [service, legacyService] {
            let q: [String: Any] = [kSecClass as String: kSecClassGenericPassword, kSecAttrService as String: svc, kSecAttrAccount as String: acc]
            SecItemDelete(q as CFDictionary)
        }
    }

    // MARK: Touch ID

    static var biometryAvailable: Bool {
        var error: NSError?
        return LAContext().canEvaluatePolicy(.deviceOwnerAuthenticationWithBiometrics, error: &error)
    }

    /// Demande Touch ID (ou, à défaut, le mot de passe de la session macOS).
    static func authenticate(reason: String) async -> Bool {
        let ctx = LAContext()
        ctx.localizedFallbackTitle = L("Utiliser le mot de passe maître")
        do { return try await ctx.evaluatePolicy(.deviceOwnerAuthentication, localizedReason: reason) }
        catch { return false }
    }

    private static func vaultKey(_ url: URL) -> String { url.standardizedFileURL.path }

    // L'extension de remplissage a sa propre copie, dans le trousseau partagé (AutoFillKeychain).
    static func storeDataKey(_ key: [UInt8], for url: URL) { set(Data(key), kind: "dek", key: vaultKey(url)); AutoFillKeychain.storeDataKey(key) }
    static func hasDataKey(for url: URL) -> Bool { get(kind: "dek", key: vaultKey(url)) != nil }
    static func removeDataKey(for url: URL) { remove(kind: "dek", key: vaultKey(url)); AutoFillKeychain.removeDataKey() }

    static func dataKey(for url: URL) async -> [UInt8]? {
        guard let d = get(kind: "dek", key: vaultKey(url)) else { return nil }
        guard await authenticate(reason: L("déverrouiller asukey")) else { return nil }
        return [UInt8](d)
    }

    /// Touch ID seul, sans le mot de passe de la session : la clé du coffre gardée ici, si la personne est reconnue.
    static func confirmedDataKey(for url: URL, reason: String) async -> [UInt8]? {
        guard let d = get(kind: "dek", key: vaultKey(url)) else { return nil }
        let ctx = LAContext()
        ctx.localizedFallbackTitle = L("Utiliser le mot de passe maître")
        guard (try? await ctx.evaluatePolicy(.deviceOwnerAuthenticationWithBiometrics, localizedReason: reason)) == true else { return nil }
        return [UInt8](d)
    }

    // MARK: Clés secrètes

    static func secretKey(id: String) -> String? { get(kind: "sk", key: id).flatMap { String(data: $0, encoding: .utf8) } }
    static func storeSecretKey(_ key: String, id: String) { set(Data(key.utf8), kind: "sk", key: id); AutoFillKeychain.storeSecretKey(key, id: id) }
}
