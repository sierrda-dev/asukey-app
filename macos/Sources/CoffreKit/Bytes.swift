import Foundation
import Security

/// Petites fonctions d'octets partagées par le cœur.
public enum Bytes {
    /// Octets aléatoires cryptographiques.
    public static func random(_ count: Int) -> [UInt8] {
        var out = [UInt8](repeating: 0, count: count)
        let status = SecRandomCopyBytes(kSecRandomDefault, count, &out)
        precondition(status == errSecSuccess, L("Générateur aléatoire indisponible"))
        return out
    }

    /// Entier aléatoire uniforme dans 0..<upper.
    public static func randomInt(_ upper: Int) -> Int {
        precondition(upper > 0)
        var g = SystemRandomNumberGenerator()
        return Int.random(in: 0..<upper, using: &g)
    }

    public static func base64(_ b: [UInt8]) -> String { Data(b).base64EncodedString() }

    public static func unBase64(_ s: String?) -> [UInt8]? {
        guard let s, !s.isEmpty else { return [] }
        guard let d = Data(base64Encoded: s) else { return nil }
        return [UInt8](d)
    }

    public static func base64Url(_ b: [UInt8]) -> String {
        base64(b).replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: "")
    }

    public static func hex(_ b: [UInt8]) -> String { b.map { String(format: "%02x", $0) }.joined() }

    /// Identifiant d'élément ou de coffre, comme la version Windows (12 caractères base64url).
    public static func newId() -> String { base64Url(random(9)) }

    /// Efface un tableau d'octets sensible.
    public static func wipe(_ b: inout [UInt8]) {
        for i in b.indices { b[i] = 0 }
    }

    /// Horloge en millisecondes depuis 1970 (format des dates du coffre).
    public static func nowMs() -> Int64 { Int64((Date().timeIntervalSince1970 * 1000).rounded(.down)) }
}

/// Erreur du cœur, avec un code stable (comme VaultException côté Windows).
public struct VaultError: Error, LocalizedError, Equatable {
    public let code: String
    public let message: String
    public init(_ code: String, _ message: String? = nil) {
        self.code = code
        self.message = message ?? VaultError.defaultMessage(code)
    }
    public var errorDescription: String? { message }

    static func defaultMessage(_ code: String) -> String {
        switch code {
        case "PASSWORD": return L("Mot de passe incorrect")
        case "FORMAT": return L("Ce fichier n'est pas un coffre asukey lisible")
        case "KDF": return L("Paramètres de dérivation refusés")
        case "SECRET_KEY": return L("Ce coffre est protégé par une clé secrète : saisis-la depuis ton kit d'urgence")
        case "SECRET_KEY_WRONG": return L("Cette clé secrète ne correspond pas à ce coffre")
        case "VERSION": return L("Ce coffre a été créé par une version trop ancienne d'asukey : ouvre-le d'abord une fois sous Windows")
        default: return code
        }
    }
}
