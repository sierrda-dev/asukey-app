import CryptoKit
import Foundation

/// Enregistrement d'une clé d'accès (passkey) tel qu'il est stocké dans le JSON de l'élément.
public struct PasskeyRecord: Equatable {
    public var id: String
    public var rpId: String
    public var rpName: String
    public var userId: String
    public var userName: String
    public var userDisplayName: String
    /// Clé privée PKCS#8 (base64), ES256 / P-256 — même format que Windows.
    public var privateKey: String
    public var alg: Int
    public var created: Int64

    public init(json: JSON) {
        id = json["id"]?.string ?? ""
        rpId = json["rpId"]?.string ?? ""
        rpName = json["rpName"]?.string ?? ""
        userId = json["userId"]?.string ?? ""
        userName = json["userName"]?.string ?? ""
        userDisplayName = json["userDisplayName"]?.string ?? ""
        privateKey = json["privateKey"]?.string ?? ""
        alg = Int(json["alg"]?.int64 ?? -7)
        created = json["created"]?.int64 ?? 0
    }
}

public extension Item {
    /// Clés d'accès complètes (dont la clé privée) pour le fournisseur de remplissage.
    var passkeyRecords: [PasskeyRecord] {
        (json["passkeys"]?.array ?? []).map { PasskeyRecord(json: $0) }
    }
}

/// Assertion WebAuthn logicielle (ES256), alignée sur Authenticator.Assert côté Windows.
/// Utilisable par l'extension Credential Provider une fois signée ; testable sans compte Apple.
public enum PasskeyCrypto {
    public struct Assertion {
        public let credentialId: String
        public let authenticatorData: Data
        public let signature: Data
        public let userHandle: String
    }

    /// Construit l'authData (rpIdHash || flags || signCount) comme sous Windows.
    public static func authData(rpId: String, flags: UInt8 = 0x1d) -> Data {
        var out = Data(SHA256.hash(data: Data(rpId.utf8)))
        out.append(flags) // UP | UV | BE | BS
        out.append(contentsOf: [0, 0, 0, 0]) // compteur
        return out
    }

    /// Signe une assertion pour une passkey déjà dans le coffre.
    public static func assert(record: PasskeyRecord, clientDataHash: Data, rpId: String? = nil) throws -> Assertion {
        let rp = rpId ?? record.rpId
        guard !rp.isEmpty, record.rpId == rp || rpId == nil else {
            throw VaultError("RPID", "Cette clé d'accès ne correspond pas à ce site")
        }
        guard let pkcs8 = Bytes.unBase64(record.privateKey), !pkcs8.isEmpty else {
            throw VaultError("PASSKEY", "Clé d'accès illisible")
        }
        let key = try P256.Signing.PrivateKey(derRepresentation: pkcs8)
        let ad = authData(rpId: record.rpId)
        var toSign = ad
        toSign.append(clientDataHash)
        let sig = try key.signature(for: toSign)
        return Assertion(
            credentialId: record.id,
            authenticatorData: ad,
            signature: sig.derRepresentation,
            userHandle: record.userId
        )
    }

    /// Empreinte SHA-256 des octets clientDataJSON (WebAuthn).
    public static func clientDataHash(_ clientDataJSON: Data) -> Data {
        Data(SHA256.hash(data: clientDataJSON))
    }
}

/// Correspondance site ↔ identifiant pour le remplissage automatique (Safari / apps).
public enum AutoFillMatch {
    /// Normalise un identifiant de service (URL ou domaine) en hôte minuscule.
    public static func host(of identifier: String) -> String {
        let h = Sentinel.host(of: identifier)
        return h.isEmpty ? identifier.lowercased() : h
    }

    /// Vrai si l'élément correspond à l'un des hôtes demandés.
    public static func matches(_ item: Item, hosts: [String]) -> Bool {
        let h = item.host
        guard !h.isEmpty else { return false }
        return hosts.contains { $0 == h || $0.hasSuffix("." + h) || h.hasSuffix("." + $0) }
    }

    /// Identifiants actifs avec mot de passe, triés (suggestions d'abord).
    public static func passwordItems(from items: [Item], hosts: [String]) -> (suggested: [Item], others: [Item]) {
        let withPassword = items.filter { $0.isActive && !$0.field("password").isEmpty }
            .sorted { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending }
        let suggested = withPassword.filter { matches($0, hosts: hosts) }
        let others = withPassword.filter { !matches($0, hosts: hosts) }
        return (suggested, others)
    }

    public static func user(of item: Item) -> String {
        let u = item.field("username")
        return u.isEmpty ? item.field("email") : u
    }
}
