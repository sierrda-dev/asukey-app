import CryptoKit
import Foundation

/// Enregistrement d'une clé d'accès (passkey) tel qu'il est stocké dans le JSON de l'élément.
public struct PasskeyRecord: Equatable, Sendable {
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

    public init(id: String, rpId: String, rpName: String, userId: String, userName: String, userDisplayName: String, privateKey: String, alg: Int, created: Int64) {
        self.id = id; self.rpId = rpId; self.rpName = rpName; self.userId = userId; self.userName = userName
        self.userDisplayName = userDisplayName; self.privateKey = privateKey; self.alg = alg; self.created = created
    }

    public var json: JSON {
        .object(["id": .string(id), "rpId": .string(rpId), "rpName": .string(rpName), "userId": .string(userId), "userName": .string(userName),
                 "userDisplayName": .string(userDisplayName), "privateKey": .string(privateKey), "alg": .number(Double(alg)), "created": .number(Double(created))])
    }

    /// Identifiant de la clé, en octets (le coffre le garde en base64url).
    public var credentialID: Data? { Data(base64URL: id) }
    /// Identifiant du compte donné par le site, en octets.
    public var userHandle: Data { Data(base64URL: userId) ?? Data(userId.utf8) }
}

public extension Data {
    /// Accepte base64url et base64, avec ou sans « = ».
    init?(base64URL s: String) {
        var t = s.replacingOccurrences(of: "-", with: "+").replacingOccurrences(of: "_", with: "/")
        while t.count % 4 != 0 { t.append("=") }
        self.init(base64Encoded: t)
    }
}

public extension Item {
    /// Clés d'accès complètes (dont la clé privée) pour le fournisseur de remplissage.
    var passkeyRecords: [PasskeyRecord] {
        (json["passkeys"]?.array ?? []).map { PasskeyRecord(json: $0) }
    }
}

/// Authentificateur WebAuthn logiciel (ES256), aligné sur Authenticator.Create et Assert côté Windows.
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

    /// Identifiant d'authentificateur d'asukey, le même sur toutes les plateformes.
    static let aaguid: [UInt8] = [0xc0, 0xff, 0xe5, 0xe0, 0xa7, 0xb8, 0x4d, 0x2e, 0x9f, 0x1c, 0x3b, 0x5d, 0x7e, 0x9a, 0x1c, 0x3e]

    public struct Registration {
        public let record: PasskeyRecord
        public let credentialID: Data
        /// Attestation « none », en CBOR.
        public let attestationObject: Data
    }

    /// Crée une clé d'accès pour un site (Authenticator.CreateRaw côté Windows et Android).
    public static func create(rpId rawRp: String, userHandle: Data, userName: String, userDisplayName: String = "") throws -> Registration {
        let rpId = rawRp.trimmingCharacters(in: .whitespaces).lowercased()
        guard rpId == "localhost" || rpId.contains("."), !userHandle.isEmpty else {
            throw VaultError("PASSKEY", L("Ce site demande une clé d'accès incomplète."))
        }
        let key = P256.Signing.PrivateKey()
        let point = [UInt8](key.publicKey.rawRepresentation) // X puis Y, 32 octets chacun
        // Clé COSE : { 1: 2, 3: -7, -1: 1, -2: X, -3: Y }.
        let cose: [UInt8] = [0xa5, 0x01, 0x02, 0x03, 0x26, 0x20, 0x01, 0x21, 0x58, 0x20] + point[0..<32] + [0x22, 0x58, 0x20] + point[32..<64]
        let credential = Bytes.random(32)
        var auth = authData(rpId: rpId, flags: 0x5d) // UP | UV | BE | BS | AT
        auth.append(contentsOf: aaguid + [0, UInt8(credential.count)] + credential + cose)
        // { "fmt": "none", "attStmt": {}, "authData": … } ; authData fait toujours 164 octets.
        var object = Data([0xa3, 0x63] + Array("fmt".utf8) + [0x64] + Array("none".utf8) + [0x67] + Array("attStmt".utf8) + [0xa0, 0x68] + Array("authData".utf8))
        object.append(contentsOf: [0x58, UInt8(auth.count)])
        object.append(auth)
        let record = PasskeyRecord(id: Bytes.base64Url(credential), rpId: rpId, rpName: rpId, userId: Bytes.base64Url([UInt8](userHandle)),
                                   userName: String(userName.prefix(200)), userDisplayName: String(userDisplayName.prefix(200)),
                                   privateKey: Bytes.base64([UInt8](key.derRepresentation)), alg: -7, created: Bytes.nowMs())
        return Registration(record: record, credentialID: Data(credential), attestationObject: object)
    }

    /// Signe une assertion pour une passkey déjà dans le coffre.
    public static func assert(record: PasskeyRecord, clientDataHash: Data, rpId: String? = nil) throws -> Assertion {
        let rp = rpId ?? record.rpId
        guard !rp.isEmpty, record.rpId == rp || rpId == nil else {
            throw VaultError("RPID", L("Cette clé d'accès ne correspond pas à ce site"))
        }
        guard let pkcs8 = Bytes.unBase64(record.privateKey), !pkcs8.isEmpty else {
            throw VaultError("PASSKEY", L("Clé d'accès illisible"))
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
