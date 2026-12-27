#if os(macOS)
import Foundation
import LocalAuthentication
import Security

/// Trousseau partagé entre l'app Mac et son extension de remplissage. La clé des données y est protégée par Touch ID :
/// macOS ne la rend qu'après une empreinte, et l'ajout d'un doigt dans les réglages du Mac l'invalide.
/// Sans groupe signé par Apple (`AutoFillStore.group`), rien n'est écrit.
public enum AutoFillKeychain {
    private static func base(_ account: String) -> [String: Any]? {
        guard let group = AutoFillStore.group else { return nil }
        return [kSecClass as String: kSecClassGenericPassword,
                kSecUseDataProtectionKeychain as String: true,
                kSecAttrAccessGroup as String: group,
                kSecAttrService as String: "dev.sierrda.asukey.remplissage",
                kSecAttrAccount as String: account]
    }

    // MARK: Clé des données (Touch ID)

    public static func storeDataKey(_ key: [UInt8]) {
        guard var q = base("dek") else { return }
        SecItemDelete(q as CFDictionary)
        guard let access = SecAccessControlCreateWithFlags(nil, kSecAttrAccessibleWhenUnlockedThisDeviceOnly, .biometryCurrentSet, nil) else { return }
        q[kSecValueData as String] = Data(key)
        q[kSecAttrAccessControl as String] = access
        SecItemAdd(q as CFDictionary, nil)
    }

    public static func removeDataKey() {
        if let q = base("dek") { SecItemDelete(q as CFDictionary) }
    }

    /// Vrai si une clé est enregistrée et que Touch ID est disponible (sans rien demander).
    public static var canUseBiometry: Bool {
        guard var q = base("dek"), LAContext().canEvaluatePolicy(.deviceOwnerAuthenticationWithBiometrics, error: nil) else { return false }
        let ctx = LAContext()
        ctx.interactionNotAllowed = true
        q[kSecUseAuthenticationContext as String] = ctx
        q[kSecReturnAttributes as String] = true
        let status = SecItemCopyMatching(q as CFDictionary, nil)
        return status == errSecSuccess || status == errSecInteractionNotAllowed
    }

    /// Demande Touch ID puis relit la clé ; nil si refusé ou si la clé n'est plus valable.
    public static func dataKey(reason: String) async -> [UInt8]? {
        let ctx = LAContext()
        ctx.localizedFallbackTitle = ""
        guard (try? await ctx.evaluatePolicy(.deviceOwnerAuthenticationWithBiometrics, localizedReason: reason)) == true,
              var q = base("dek") else { return nil }
        q[kSecReturnData as String] = true
        q[kSecUseAuthenticationContext as String] = ctx
        var out: CFTypeRef?
        guard SecItemCopyMatching(q as CFDictionary, &out) == errSecSuccess, let d = out as? Data else { return nil }
        return [UInt8](d)
    }

    // MARK: Clé secrète (elle ne suffit pas à ouvrir le coffre)

    public static func storeSecretKey(_ key: String, id: String) {
        guard var q = base("sk:\(id)") else { return }
        SecItemDelete(q as CFDictionary)
        q[kSecValueData as String] = Data(key.utf8)
        q[kSecAttrAccessible as String] = kSecAttrAccessibleWhenUnlockedThisDeviceOnly
        SecItemAdd(q as CFDictionary, nil)
    }

    public static func secretKey(id: String) -> String? {
        guard var q = base("sk:\(id)") else { return nil }
        q[kSecReturnData as String] = true
        var out: CFTypeRef?
        guard SecItemCopyMatching(q as CFDictionary, &out) == errSecSuccess, let d = out as? Data else { return nil }
        return String(data: d, encoding: .utf8)
    }
}
#endif
