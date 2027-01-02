import CoffreKit
import Foundation
import LocalAuthentication
import Security

/// Trousseau de l'iPhone : clé des données protégée par Face ID, et clés secrètes des coffres.
///
/// Face ID : la clé des données est rangée dans le trousseau, réservée à cet iPhone, et iOS exige Face ID (avec
/// les visages enregistrés aujourd'hui : un nouveau visage ajouté dans les réglages invalide la clé) pour la relire.
/// Le mot de passe maître n'est jamais enregistré.
enum Keychain {
    private static let service = "dev.sierrda.asukey"

    private static func base(_ account: String) -> [String: Any] {
        var q: [String: Any] = [kSecClass as String: kSecClassGenericPassword,
                                kSecAttrService as String: service,
                                kSecAttrAccount as String: account]
        // Partagé avec l'extension de remplissage : le groupe d'apps sert aussi de groupe du trousseau.
        if AppGroup.enabled { q[kSecAttrAccessGroup as String] = AppGroup.id }
        return q
    }

    // MARK: Clés secrètes (sans biométrie : elles ne suffisent pas à ouvrir le coffre)

    static func secretKey(id: String) -> String? {
        var q = base("sk:\(id)")
        q[kSecReturnData as String] = true
        q[kSecMatchLimit as String] = kSecMatchLimitOne
        var out: CFTypeRef?
        guard SecItemCopyMatching(q as CFDictionary, &out) == errSecSuccess, let d = out as? Data else { return nil }
        return String(data: d, encoding: .utf8)
    }

    static func storeSecretKey(_ key: String, id: String) {
        SecItemDelete(base("sk:\(id)") as CFDictionary)
        var q = base("sk:\(id)")
        q[kSecValueData as String] = Data(key.utf8)
        q[kSecAttrAccessible as String] = kSecAttrAccessibleWhenUnlockedThisDeviceOnly
        SecItemAdd(q as CFDictionary, nil)
    }

    // MARK: Jeton du service d'alias e-mail (0.4.1), sur cet iPhone seulement

    static var aliasToken: String {
        get {
            var q = base("alias-token")
            q[kSecReturnData as String] = true
            q[kSecMatchLimit as String] = kSecMatchLimitOne
            var out: CFTypeRef?
            guard SecItemCopyMatching(q as CFDictionary, &out) == errSecSuccess, let d = out as? Data else { return "" }
            return String(data: d, encoding: .utf8) ?? ""
        }
        set {
            SecItemDelete(base("alias-token") as CFDictionary)
            let v = newValue.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !v.isEmpty else { return }
            var q = base("alias-token")
            q[kSecValueData as String] = Data(v.utf8)
            q[kSecAttrAccessible as String] = kSecAttrAccessibleWhenUnlockedThisDeviceOnly
            SecItemAdd(q as CFDictionary, nil)
        }
    }

    // MARK: Face ID

    static var biometryType: LABiometryType {
        let ctx = LAContext()
        var error: NSError?
        _ = ctx.canEvaluatePolicy(.deviceOwnerAuthenticationWithBiometrics, error: &error)
        return ctx.biometryType
    }

    static var biometryAvailable: Bool {
        var error: NSError?
        return LAContext().canEvaluatePolicy(.deviceOwnerAuthenticationWithBiometrics, error: &error)
    }

    static var biometryName: String {
        switch biometryType {
        case .touchID: return "Touch ID"
        case .opticID: return "Optic ID"
        default: return "Face ID"
        }
    }

    static var biometrySymbol: String { biometryType == .touchID ? "touchid" : "faceid" }

    @discardableResult
    static func storeDataKey(_ key: [UInt8]) -> Bool {
        removeDataKey()
        guard let access = SecAccessControlCreateWithFlags(nil, kSecAttrAccessibleWhenPasscodeSetThisDeviceOnly, .biometryCurrentSet, nil) else { return false }
        var q = base("dek")
        q[kSecValueData as String] = Data(key)
        q[kSecAttrAccessControl as String] = access
        return SecItemAdd(q as CFDictionary, nil) == errSecSuccess
    }

    static func removeDataKey() { SecItemDelete(base("dek") as CFDictionary) }

    /// Vrai si une clé est enregistrée (sans demander Face ID).
    static var hasDataKey: Bool {
        let ctx = LAContext()
        ctx.interactionNotAllowed = true
        var q = base("dek")
        q[kSecUseAuthenticationContext as String] = ctx
        q[kSecReturnAttributes as String] = true
        q[kSecMatchLimit as String] = kSecMatchLimitOne
        let status = SecItemCopyMatching(q as CFDictionary, nil)
        return status == errSecSuccess || status == errSecInteractionNotAllowed
    }

    /// Demande Face ID puis relit la clé des données ; nil si refusé ou si la clé n'est plus valable.
    static func dataKey(reason: String) async -> [UInt8]? {
        let ctx = LAContext()
        ctx.localizedFallbackTitle = ""
        ctx.localizedCancelTitle = L("Annuler")
        do {
            guard try await ctx.evaluatePolicy(.deviceOwnerAuthenticationWithBiometrics, localizedReason: reason) else { return nil }
        } catch { return nil }
        return await Task.detached(priority: .userInitiated) { () -> [UInt8]? in
            var q = base("dek")
            q[kSecReturnData as String] = true
            q[kSecMatchLimit as String] = kSecMatchLimitOne
            q[kSecUseAuthenticationContext as String] = ctx
            var out: CFTypeRef?
            guard SecItemCopyMatching(q as CFDictionary, &out) == errSecSuccess, let d = out as? Data else { return nil }
            return [UInt8](d)
        }.value
    }
}
