import CryptoKit
import Foundation

/// Identité de partage du coffre (clés X25519 et Ed25519 au format DER, comme Identity côté Windows).
public struct ShareIdentity: Sendable {
    public let id: String
    public let name: String
    public let xpub: String
    public let xpriv: String
    public let spub: String
    public let spriv: String

    init?(_ j: JSON?) {
        guard let j, let id = j["id"]?.string, let xpriv = j["xpriv"]?.string, let spriv = j["spriv"]?.string else { return nil }
        self.id = id; name = j["name"]?.string ?? ""
        xpub = j["xpub"]?.string ?? ""; spub = j["spub"]?.string ?? ""
        self.xpriv = xpriv; self.spriv = spriv
    }
}

/// État déchiffré d'un coffre partagé (SharedState côté Windows).
public struct SharedState {
    public var vaultId: String
    public var owner: JSON
    public var access: JSON
    public var accessSig: String
    public var key: [UInt8]
    public var payload: JSON
    public var role: String
    public var writerId: String
    public var writerName: String

    public var rev: Int { access["rev"]?.int ?? 0 }
    public var keyId: String { access["keyId"]?.string ?? "" }
    public var members: [JSON] { access["members"]?.array ?? [] }
}

/// Erreur de lecture d'un fichier partagé : FORMAT, INVALID, ROLLBACK, REVOKED, READ_ONLY.
public struct ShareError: Error, LocalizedError, Equatable {
    public let code: String
    public init(_ code: String) { self.code = code }
    public var errorDescription: String? {
        switch code {
        case "REVOKED": return L("Tu ne fais plus partie de ce coffre partagé")
        case "READ_ONLY": return L("Ce coffre partagé est en lecture seule pour toi")
        case "ROLLBACK": return L("Ce fichier partagé est une version plus ancienne que celle déjà vue")
        case "FORMAT": return L("Ce fichier n'est pas un coffre partagé d'asukey")
        case "CODE": return L("Code de partage invalide : il commence par COFFRE1-")
        case "NOT_OWNER": return L("Seul le propriétaire du coffre peut gérer ses membres")
        case "SELF": return L("C'est ton propre code de partage")
        case "ALREADY": return L("Cette personne fait déjà partie du coffre")
        case "NOT_MEMBER": return L("Tu ne fais pas partie de ce coffre partagé : envoie ton code de partage à son propriétaire")
        case "JOINED": return L("Ce coffre partagé est déjà dans ton coffre")
        case "OWNER": return L("Tu es propriétaire de ce coffre : arrête le partage au lieu de le quitter")
        default: return L("Ce coffre partagé est illisible ou a été modifié par quelqu'un d'autre que ses membres")
        }
    }
}

/// Partage chiffré de bout en bout, sans serveur : même format que ShareCrypto.cs (version Windows).
/// Clé du coffre enveloppée pour chaque membre (X25519 éphémère + HKDF-SHA256 + AES-256-GCM), liste des membres
/// signée par le propriétaire, contenu signé par son auteur (Ed25519). Les signatures portent sur le JSON canonique.
public enum ShareCrypto {
    public static let format = "coffre-shared"
    public static let fileExtension = "coffre-partage"
    static let roles: Set<String> = ["owner", "editor", "viewer"]

    // Préfixes DER (SPKI / PKCS#8) des clés 25519 : la clé brute est toujours les 32 derniers octets.
    private static func raw(_ b64: String, length: Int) throws -> [UInt8] {
        guard let b = Bytes.unBase64(b64), b.count == length else { throw ShareError("INVALID") }
        return Array(b.suffix(32))
    }
    private static func rawPublic(_ b64: String) throws -> [UInt8] { try raw(b64, length: 44) }
    private static func rawPrivate(_ b64: String) throws -> [UInt8] { try raw(b64, length: 48) }
    private static let x25519Spki: [UInt8] = [0x30, 0x2a, 0x30, 0x05, 0x06, 0x03, 0x2b, 0x65, 0x6e, 0x03, 0x21, 0x00]

    public static func idOf(spub: String, xpub: String) -> String {
        let bytes = (Bytes.unBase64(spub) ?? []) + (Bytes.unBase64(xpub) ?? [])
        return String(Bytes.hex(Array(SHA256.hash(data: bytes))).uppercased().prefix(16))
    }

    private static func ctx(_ vaultId: String, _ keyId: String, _ memberId: String) -> String { "\(vaultId)|\(keyId)|\(memberId)" }

    private static func b64(_ s: JSON?) throws -> Data {
        guard let s = s?.string, let d = Data(base64Encoded: s) else { throw ShareError("INVALID") }
        return d
    }

    // MARK: Enveloppes de clé

    static func unwrapKey(_ w: JSON, xpriv: String, ctx: String) throws -> [UInt8] {
        let epk = try b64(w["epk"])
        guard epk.count == 44 else { throw ShareError("INVALID") }
        let priv = try Curve25519.KeyAgreement.PrivateKey(rawRepresentation: rawPrivate(xpriv))
        let pub = try Curve25519.KeyAgreement.PublicKey(rawRepresentation: epk.suffix(32))
        let secret = try priv.sharedSecretFromKeyAgreement(with: pub)
        let k = secret.hkdfDerivedSymmetricKey(using: SHA256.self, salt: epk, sharedInfo: Data("coffre-share-v1|\(ctx)".utf8), outputByteCount: 32)
        let box = try AES.GCM.SealedBox(nonce: AES.GCM.Nonce(data: b64(w["iv"])), ciphertext: b64(w["ct"]), tag: b64(w["tag"]))
        return [UInt8](try AES.GCM.open(box, using: k))
    }

    static func wrapKey(_ key: [UInt8], xpub: String, ctx: String) throws -> JSON {
        let eph = Curve25519.KeyAgreement.PrivateKey()
        let epk = Data(x25519Spki) + eph.publicKey.rawRepresentation
        let secret = try eph.sharedSecretFromKeyAgreement(with: Curve25519.KeyAgreement.PublicKey(rawRepresentation: rawPublic(xpub)))
        let k = secret.hkdfDerivedSymmetricKey(using: SHA256.self, salt: epk, sharedInfo: Data("coffre-share-v1|\(ctx)".utf8), outputByteCount: 32)
        let box = try AES.GCM.seal(Data(key), using: k, nonce: AES.GCM.Nonce(data: Data(Bytes.random(12))))
        return .object(["epk": .string(epk.base64EncodedString()), "iv": .string(box.nonce.withUnsafeBytes { Data($0) }.base64EncodedString()),
                        "ct": .string(box.ciphertext.base64EncodedString()), "tag": .string(box.tag.base64EncodedString())])
    }

    // MARK: Signatures

    private static func sign(_ spriv: String, _ obj: JSON) throws -> String {
        let key = try Curve25519.Signing.PrivateKey(rawRepresentation: rawPrivate(spriv))
        return try key.signature(for: Data(obj.canonical().utf8)).base64EncodedString()
    }

    private static func verify(_ spub: String, _ obj: JSON, _ sig: String?) -> Bool {
        guard let sig, let s = Data(base64Encoded: sig), let raw = try? rawPublic(spub),
              let key = try? Curve25519.Signing.PublicKey(rawRepresentation: raw) else { return false }
        return key.isValidSignature(s, for: Data(obj.canonical().utf8))
    }

    // MARK: Lecture

    /// Épinglage (ShareRef côté Windows) : propriétaire attendu, révision minimale, clé déjà connue.
    public struct Pin {
        public var ownerSpub: String?
        public var rev = 0
        public var key: String?
        public var keyId: String?
        public init(ownerSpub: String? = nil, rev: Int = 0, key: String? = nil, keyId: String? = nil) {
            self.ownerSpub = ownerSpub; self.rev = rev; self.key = key; self.keyId = keyId
        }
    }

    public static func vaultId(ofFile text: String) -> String? {
        guard let f = try? JSON.parse(text), f["format"]?.string == format else { return nil }
        return f["vaultId"]?.string
    }

    /// Lit et vérifie un fichier partagé (mêmes contrôles que ShareCrypto.Decode).
    public static func decode(_ text: String, me: ShareIdentity, pin: Pin = Pin()) throws -> SharedState {
        guard let f = try? JSON.parse(text), f["format"]?.string == format,
              let vaultId = f["vaultId"]?.string, let owner = f["owner"], let access = f["access"], let content = f["content"] else {
            throw ShareError("FORMAT")
        }
        guard let ospub = owner["spub"]?.string, let oxpub = owner["xpub"]?.string, let ownerId = owner["id"]?.string,
              idOf(spub: ospub, xpub: oxpub) == ownerId else { throw ShareError("INVALID") }
        if let p = pin.ownerSpub, !p.isEmpty, p != ospub { throw ShareError("INVALID") }
        guard verify(ospub, .object(["vaultId": .string(vaultId), "owner": owner, "access": access]), f["accessSig"]?.string) else {
            throw ShareError("INVALID")
        }
        let rev = access["rev"]?.int ?? 0
        if pin.rev > 0 && rev < pin.rev { throw ShareError("ROLLBACK") }
        let members = access["members"]?.array ?? []
        for m in members {
            guard let id = m["id"]?.string, let s = m["spub"]?.string, let x = m["xpub"]?.string, idOf(spub: s, xpub: x) == id,
                  roles.contains(m["role"]?.string ?? "") else { throw ShareError("INVALID") }
        }
        guard members.contains(where: { $0["id"]?.string == ownerId && $0["role"]?.string == "owner" }) else { throw ShareError("INVALID") }
        guard let mine = members.first(where: { $0["id"]?.string == me.id }) else { throw ShareError("REVOKED") }
        guard let writer = members.first(where: { $0["id"]?.string == content["writer"]?.string }), writer["role"]?.string != "viewer" else {
            throw ShareError("INVALID")
        }
        let keyId = access["keyId"]?.string ?? ""
        guard verify(writer["spub"]?.string ?? "", .object(["vaultId": .string(vaultId), "keyId": .string(keyId), "content": content]), f["contentSig"]?.string) else {
            throw ShareError("INVALID")
        }
        var key: [UInt8]
        if let k = pin.key, !k.isEmpty, pin.keyId == keyId, let kb = Bytes.unBase64(k), kb.count == 32 { key = kb }
        else {
            guard let w = mine["key"] else { throw ShareError("INVALID") }
            do { key = try unwrapKey(w, xpriv: me.xpriv, ctx: ctx(vaultId, keyId, me.id)) } catch { throw ShareError("INVALID") }
        }
        let plain: Data
        do {
            let box = try AES.GCM.SealedBox(nonce: AES.GCM.Nonce(data: b64(content["iv"])), ciphertext: b64(content["data"]), tag: b64(content["tag"]))
            let aad = JSON.object(["vaultId": .string(vaultId), "keyId": .string(keyId)]).canonical()
            plain = try AES.GCM.open(box, using: SymmetricKey(data: key), authenticating: Data(aad.utf8))
        } catch { throw ShareError("INVALID") }
        let payload = (try? JSON.parse(plain)) ?? .object([:])
        return SharedState(vaultId: vaultId, owner: owner, access: access, accessSig: f["accessSig"]?.string ?? "", key: key,
                           payload: normalize(payload), role: mine["role"]?.string ?? "viewer",
                           writerId: writer["id"]?.string ?? "", writerName: writer["name"]?.string ?? "")
    }

    // MARK: Écriture

    /// Fichier partagé signé par ce membre (éditeur ou propriétaire), comme ShareCrypto.Encode.
    public static func encode(_ st: SharedState, me: ShareIdentity) throws -> String {
        guard let w = st.members.first(where: { $0["id"]?.string == me.id }), w["role"]?.string != "viewer" else { throw ShareError("READ_ONLY") }
        let aad = JSON.object(["vaultId": .string(st.vaultId), "keyId": .string(st.keyId)]).canonical()
        let box = try AES.GCM.seal(Data(st.payload.serialized().utf8), using: SymmetricKey(data: st.key),
                                   nonce: AES.GCM.Nonce(data: Data(Bytes.random(12))), authenticating: Data(aad.utf8))
        let content: JSON = .object([
            "writer": .string(me.id), "writtenAt": .number(Double(Bytes.nowMs())), "iv": .string(box.nonce.withUnsafeBytes { Data($0) }.base64EncodedString()),
            "tag": .string(box.tag.base64EncodedString()), "data": .string(box.ciphertext.base64EncodedString()),
        ])
        let contentSig = try sign(me.spriv, .object(["vaultId": .string(st.vaultId), "keyId": .string(st.keyId), "content": content]))
        let file: JSON = .object([
            "format": .string(format), "version": .number(1), "vaultId": .string(st.vaultId), "owner": st.owner, "access": st.access,
            "accessSig": .string(st.accessSig), "content": content, "contentSig": .string(contentSig),
        ])
        return file.serialized()
    }

    // MARK: Identité, code de partage, création, membres

    private static let ed25519Spki: [UInt8] = [0x30, 0x2a, 0x30, 0x05, 0x06, 0x03, 0x2b, 0x65, 0x70, 0x03, 0x21, 0x00]
    private static let x25519Pkcs8: [UInt8] = [0x30, 0x2e, 0x02, 0x01, 0x00, 0x30, 0x05, 0x06, 0x03, 0x2b, 0x65, 0x6e, 0x04, 0x22, 0x04, 0x20]
    private static let ed25519Pkcs8: [UInt8] = [0x30, 0x2e, 0x02, 0x01, 0x00, 0x30, 0x05, 0x06, 0x03, 0x2b, 0x65, 0x70, 0x04, 0x22, 0x04, 0x20]

    /// Nouvelle identité de partage (ShareCrypto.NewIdentity), au format JSON du coffre.
    static func newIdentity(name: String) -> JSON {
        let x = Curve25519.KeyAgreement.PrivateKey(), s = Curve25519.Signing.PrivateKey()
        let xpub = Bytes.base64(x25519Spki + [UInt8](x.publicKey.rawRepresentation))
        let spub = Bytes.base64(ed25519Spki + [UInt8](s.publicKey.rawRepresentation))
        return .object([
            "name": .string(String(name.prefix(60))), "id": .string(idOf(spub: spub, xpub: xpub)),
            "xpub": .string(xpub), "xpriv": .string(Bytes.base64(x25519Pkcs8 + [UInt8](x.rawRepresentation))),
            "spub": .string(spub), "spriv": .string(Bytes.base64(ed25519Pkcs8 + [UInt8](s.rawRepresentation))),
        ])
    }

    /// Empreinte lisible (6 groupes de 4 caractères), à comparer de vive voix avec la personne.
    public static func fingerprintDisplay(spub: String, xpub: String) -> String {
        let bytes = (Bytes.unBase64(spub) ?? []) + (Bytes.unBase64(xpub) ?? [])
        let f = Array(Bytes.hex(Array(SHA256.hash(data: bytes))).uppercased().prefix(24))
        return stride(from: 0, to: 24, by: 4).map { String(f[$0..<$0 + 4]) }.joined(separator: " ")
    }

    /// Code à envoyer aux propriétaires d'un coffre pour être invité (« COFFRE1-… », comme sous Windows).
    public static func shareCode(_ me: ShareIdentity) -> String {
        var json = "{\"n\":"
        JSON.quote(me.name, into: &json)
        json += ",\"x\":"; JSON.quote(me.xpub, into: &json)
        json += ",\"s\":"; JSON.quote(me.spub, into: &json)
        json += "}"
        return "COFFRE1-" + Bytes.base64Url([UInt8](json.utf8))
    }

    public struct Person: Identifiable, Hashable {
        public let id: String
        public let name: String
        public let xpub: String
        public let spub: String
        public var fingerprint: String { ShareCrypto.fingerprintDisplay(spub: spub, xpub: xpub) }
    }

    public static func parseShareCode(_ code: String) throws -> Person {
        let compact = String(code.filter { !$0.isWhitespace })
        guard let r = compact.range(of: "COFFRE1-") else { throw ShareError("CODE") }
        let body = String(compact[r.upperBound...].prefix { $0.isASCII && ($0.isLetter || $0.isNumber || $0 == "-" || $0 == "_") })
        var b64 = body.replacingOccurrences(of: "-", with: "+").replacingOccurrences(of: "_", with: "/")
        while b64.count % 4 != 0 { b64 += "=" }
        guard let d = Data(base64Encoded: b64), let o = try? JSON.parse(d), let x = o["x"]?.string, let s = o["s"]?.string,
              (try? rawPublic(x)) != nil, (try? rawPublic(s)) != nil else { throw ShareError("CODE") }
        let name = o["n"]?.string ?? L("Sans nom")
        return Person(id: idOf(spub: s, xpub: x), name: String(name.prefix(60)), xpub: x, spub: s)
    }

    static func ownerPublic(_ me: ShareIdentity) -> JSON {
        .object(["id": .string(me.id), "name": .string(me.name), "spub": .string(me.spub), "xpub": .string(me.xpub)])
    }

    /// Liste des membres signée par le propriétaire, avec la clé du coffre enveloppée pour chacun.
    private static func buildAccess(vaultId: String, owner: JSON, me: ShareIdentity, rev: Int, keyId: String, key: [UInt8], members: [JSON]) throws -> (JSON, String) {
        var list: [JSON] = []
        for m in members {
            let id = m["id"]?.string ?? "", xpub = m["xpub"]?.string ?? ""
            let wrapped = try wrapKey(key, xpub: xpub, ctx: ctx(vaultId, keyId, id))
            list.append(.object([
                "id": .string(id), "name": m["name"] ?? .string(""), "xpub": .string(xpub), "spub": m["spub"] ?? .string(""),
                "role": m["role"] ?? .string("viewer"), "key": wrapped,
            ]))
        }
        let access: JSON = .object(["rev": .number(Double(rev)), "keyId": .string(keyId), "members": .array(list)])
        let sig = try sign(me.spriv, .object(["vaultId": .string(vaultId), "owner": owner, "access": access]))
        return (access, sig)
    }

    static func newSharedVault(_ me: ShareIdentity, vaultId: String, payload: JSON) throws -> SharedState {
        let key = Bytes.random(32), keyId = Bytes.base64(Bytes.random(9))
        let owner = ownerPublic(me)
        var selfMember = owner
        selfMember["role"] = .string("owner")
        let (access, sig) = try buildAccess(vaultId: vaultId, owner: owner, me: me, rev: 1, keyId: keyId, key: key, members: [selfMember])
        return SharedState(vaultId: vaultId, owner: owner, access: access, accessSig: sig, key: key, payload: normalize(payload),
                           role: "owner", writerId: me.id, writerName: me.name)
    }

    /// Modifie la liste des membres (propriétaire uniquement). Retirer quelqu'un change la clé du coffre.
    static func changeMembers(_ st: inout SharedState, me: ShareIdentity, _ change: ([JSON]) throws -> [JSON]) throws {
        guard st.owner["id"]?.string == me.id else { throw ShareError("NOT_OWNER") }
        let before: [JSON] = st.members.map {
            .object(["id": $0["id"] ?? .string(""), "name": $0["name"] ?? .string(""), "xpub": $0["xpub"] ?? .string(""),
                     "spub": $0["spub"] ?? .string(""), "role": $0["role"] ?? .string("viewer")])
        }
        let after = try change(before)
        let removed = before.contains { b in !after.contains { $0["id"]?.string == b["id"]?.string } }
        if removed { st.key = Bytes.random(32) }
        let keyId = removed ? Bytes.base64(Bytes.random(9)) : st.keyId
        let (access, sig) = try buildAccess(vaultId: st.vaultId, owner: st.owner, me: me, rev: st.rev + 1, keyId: keyId, key: st.key, members: after)
        st.access = access; st.accessSig = sig
    }

    // MARK: Fusion : la modification la plus récente gagne, élément par élément

    public static func normalize(_ p: JSON) -> JSON {
        var meta = p["meta"]?.object ?? [:]
        if meta["name"] == nil { meta["name"] = .string(L("Coffre partagé")) }
        if meta["color"] == nil { meta["color"] = .string("#1a6ef5") }
        if meta["updated"] == nil { meta["updated"] = .number(0) }
        return .object(["meta": .object(meta), "items": .array(p["items"]?.array ?? []), "tombs": .object(p["tombs"]?.object ?? [:])])
    }

    private static func num(_ j: JSON?) -> Double { j?.double ?? 0 }

    public static func merge(_ a0: JSON, _ b0: JSON) -> JSON {
        let a = normalize(a0), b = normalize(b0)
        var tombs = a["tombs"]?.object ?? [:]
        for (id, t) in b["tombs"]?.object ?? [:] { tombs[id] = .number(max(num(tombs[id]), num(t))) }
        var map: [String: JSON] = [:]
        var order: [String] = []
        for it in a["items"]?.array ?? [] {
            guard let id = it["id"]?.string else { continue }
            if map[id] == nil { order.append(id) }
            map[id] = it
        }
        for it in b["items"]?.array ?? [] {
            guard let id = it["id"]?.string else { continue }
            if let cur = map[id] { map[id] = ItemConflicts.merge(cur, it) }
            else { order.append(id); map[id] = it }
        }
        var items: [JSON] = []
        for id in order {
            let it = map[id]!
            if let t = tombs[id], num(t) >= num(it["updated"]) { continue }
            items.append(it)
        }
        let limit = Double(Bytes.nowMs()) - 180 * 86_400_000
        tombs = tombs.filter { num($0.value) >= limit }
        let meta = num(b["meta"]?["updated"]) > num(a["meta"]?["updated"]) ? b["meta"]! : a["meta"]!
        return .object(["meta": meta, "items": .array(items), "tombs": .object(tombs)])
    }
}
