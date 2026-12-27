import Foundation

/// Membre d'un coffre partagé.
public struct ShareMember: Identifiable, Hashable {
    public let id: String
    public let name: String
    public let role: String
    public let fingerprint: String
    public let isMe: Bool
}

/// Coffre partagé lu avant de le rejoindre : à vérifier (empreinte du propriétaire) puis confirmer.
public struct JoinPreview: Identifiable {
    public var id: String { vaultId }
    public let vaultId: String
    public let name: String
    public let color: String
    public let owner: String
    public let ownerFingerprint: String
    public let role: String
    public let count: Int
    public let members: Int
    public let url: URL
    let state: SharedState
}

/// Gestion du partage (SharedVaults.cs) : créer un coffre partagé, inviter, rôles, retirer, rejoindre, quitter.
/// Les fichiers .coffre-partage écrits ici sont lisibles par la version Windows, et inversement.
extension Vault {
    public static let roleLabels = ["owner": "Propriétaire", "editor": "Éditeur", "viewer": "Lecteur"]

    /// Identité de partage du coffre, créée au besoin (la version Windows la crée à l'ouverture).
    @discardableResult
    public func ensureIdentity() throws -> ShareIdentity {
        if let me { return me }
        let name = profileName.isEmpty ? Vault.deviceName : profileName
        edit { $0["identity"] = ShareCrypto.newIdentity(name: name) }
        try save()
        guard let me else { throw ShareError("INVALID") }
        return me
    }

    /// Mon code de partage, à envoyer au propriétaire d'un coffre pour qu'il m'invite.
    public func myShareCode() throws -> String { ShareCrypto.shareCode(try ensureIdentity()) }

    public var myFingerprint: String? { me.map { ShareCrypto.fingerprintDisplay(spub: $0.spub, xpub: $0.xpub) } }

    public func isOwner(_ vaultId: String) -> Bool {
        guard let id = me?.id else { return false }
        return shared[vaultId]?.state?.owner["id"]?.string == id || shareRef(vaultId)?["ownerId"]?.string == id
    }

    public func ownerName(_ vaultId: String) -> String? { shared[vaultId]?.state?.owner["name"]?.string }

    public func sharedFileURL(_ vaultId: String) -> URL? { shared[vaultId]?.url }

    public func members(_ vaultId: String) -> [ShareMember] {
        guard let st = shared[vaultId]?.state else { return [] }
        return st.members.map { (m: JSON) -> ShareMember in
            let id = m["id"]?.string ?? ""
            return ShareMember(id: id, name: m["name"]?.string ?? "", role: m["role"]?.string ?? "viewer",
                               fingerprint: ShareCrypto.fingerprintDisplay(spub: m["spub"]?.string ?? "", xpub: m["xpub"]?.string ?? ""),
                               isMe: id == me?.id)
        }
    }

    private func editVaultRef(_ vaultId: String, _ change: (inout JSON) -> Void) {
        edit { d in
            var vaults = d["vaults"]?.array ?? []
            if let i = vaults.firstIndex(where: { $0["id"]?.string == vaultId }) { change(&vaults[i]) }
            d["vaults"] = .array(vaults)
        }
    }

    private func moveAttachments(from: URL, to: URL, items: [JSON]) {
        let fm = FileManager.default
        for it in items {
            for a in it["attachments"]?.array ?? [] {
                guard let id = a["id"]?.string, !id.contains("/"), !id.contains("..") else { continue }
                let src = from.appendingPathComponent(id + ".bin")
                guard fm.fileExists(atPath: src.path) else { continue }
                try? fm.createDirectory(at: to, withIntermediateDirectories: true)
                let dst = to.appendingPathComponent(id + ".bin")
                try? fm.removeItem(at: dst)
                if (try? fm.copyItem(at: src, to: dst)) != nil { try? fm.removeItem(at: src) }
            }
        }
    }

    /// Transforme un coffre personnel en coffre partagé, enregistré dans `file` (un dossier synchronisé que les
    /// autres membres voient : iCloud Drive, OneDrive, Dropbox…). Tu en deviens le propriétaire.
    public func makeShared(_ vaultId: String, file: URL) throws {
        let me = try ensureIdentity()
        guard let ref = (data["vaults"]?.array ?? []).first(where: { $0["id"]?.string == vaultId }), !isShared(vaultId) else {
            throw VaultError("NOT_FOUND", "Coffre introuvable ou déjà partagé")
        }
        let url = file.pathExtension == ShareCrypto.fileExtension ? file : file.appendingPathExtension(ShareCrypto.fileExtension)
        let mine = (data["items"]?.array ?? []).filter { $0["vaultId"]?.string == vaultId }
        var favs = data["sharedFavs"]?.array ?? []
        var items: [JSON] = []
        for var it in mine {
            if it["fav"]?.bool == true, let id = it["id"], !favs.contains(id) { favs.append(id) }
            it["fav"] = nil
            it["by"] = .string(me.name)
            items.append(it)
        }
        let payload: JSON = .object([
            "meta": .object(["name": ref["name"] ?? .string("Coffre partagé"), "color": ref["color"] ?? .string("#1a6ef5"), "updated": .number(Double(Bytes.nowMs()))]),
            "items": .array(items), "tombs": .object([:]),
        ])
        let st = try ShareCrypto.newSharedVault(me, vaultId: vaultId, payload: payload)
        try Vault.writeAtomic(Data(try ShareCrypto.encode(st, me: me).utf8), to: url, backup: false)
        moveAttachments(from: self.url.appendingPathExtension("pj"), to: url.appendingPathExtension("pj"), items: mine)
        editVaultRef(vaultId) {
            $0["share"] = .object(["path": .string(url.path), "ownerId": .string(me.id), "ownerSpub": .string(me.spub), "rev": .number(Double(st.rev)),
                                   "keyId": .string(st.keyId), "key": .string(Bytes.base64(st.key)), "role": .string("owner")])
        }
        edit { d in
            d["items"] = .array((d["items"]?.array ?? []).filter { $0["vaultId"]?.string != vaultId })
            d["sharedFavs"] = .array(favs)
        }
        registerShared(vaultId, url: url, state: st)
        audit("share_create", detail: ref["name"]?.string)
        try save()
    }

    private func editMembers(_ vaultId: String, action: String, detail: String, _ change: @escaping ([JSON]) throws -> [JSON]) throws {
        let me = try ensureIdentity()
        _ = syncFromDiskQuietly()
        try updateShared(vaultId) { st in try ShareCrypto.changeMembers(&st, me: me, change) }
        audit(action, detail: detail)
        try save()
    }

    private func syncFromDiskQuietly() -> Bool { (try? syncFromDisk()) ?? false }

    /// Invite une personne à partir de son code de partage (rôle « editor » ou « viewer »).
    @discardableResult
    public func invite(_ vaultId: String, code: String, role: String) throws -> ShareCrypto.Person {
        guard role == "editor" || role == "viewer" else { throw ShareError("ROLE") }
        let p = try ShareCrypto.parseShareCode(code)
        if p.id == me?.id { throw ShareError("SELF") }
        if members(vaultId).contains(where: { $0.id == p.id }) { throw ShareError("ALREADY") }
        try editMembers(vaultId, action: "share_invite", detail: "\(p.name) (\(role))") { m in
            m + [.object(["id": .string(p.id), "name": .string(p.name), "xpub": .string(p.xpub), "spub": .string(p.spub), "role": .string(role)])]
        }
        return p
    }

    public func setRole(_ vaultId: String, memberId: String, role: String) throws {
        guard role == "editor" || role == "viewer" else { throw ShareError("ROLE") }
        try editMembers(vaultId, action: "share_role", detail: "\(memberId) → \(role)") { m in
            m.map { (y: JSON) -> JSON in
                var x = y
                if x["id"]?.string == memberId && x["role"]?.string != "owner" { x["role"] = .string(role) }
                return x
            }
        }
    }

    /// Retire un membre : la clé du coffre change, il ne pourra plus lire les prochaines modifications.
    public func removeMember(_ vaultId: String, memberId: String) throws {
        try editMembers(vaultId, action: "share_remove", detail: memberId) { m in
            m.filter { $0["id"]?.string != memberId || $0["role"]?.string == "owner" }
        }
    }

    /// Lit un fichier .coffre-partage reçu pour le rejoindre (après vérification de l'empreinte du propriétaire).
    public func previewJoin(_ url: URL) throws -> JoinPreview {
        let me = try ensureIdentity()
        let text = try String(contentsOf: url, encoding: .utf8)
        guard let vid = ShareCrypto.vaultId(ofFile: text) else { throw ShareError("FORMAT") }
        if (data["vaults"]?.array ?? []).contains(where: { $0["id"]?.string == vid }) { throw ShareError("JOINED") }
        let st: SharedState
        do { st = try ShareCrypto.decode(text, me: me) }
        catch let e as ShareError where e.code == "REVOKED" { throw ShareError("NOT_MEMBER") }
        let meta = st.payload["meta"]
        return JoinPreview(vaultId: vid, name: meta?["name"]?.string ?? "Coffre partagé", color: meta?["color"]?.string ?? "#1a6ef5",
                           owner: st.owner["name"]?.string ?? "",
                           ownerFingerprint: ShareCrypto.fingerprintDisplay(spub: st.owner["spub"]?.string ?? "", xpub: st.owner["xpub"]?.string ?? ""),
                           role: st.role, count: st.payload["items"]?.array?.count ?? 0, members: st.members.count, url: url, state: st)
    }

    public func join(_ p: JoinPreview) throws {
        let st = p.state
        edit { d in
            var vaults = d["vaults"]?.array ?? []
            vaults.append(.object([
                "id": .string(st.vaultId), "name": .string(p.name), "color": .string(Vault.validColor(p.color)),
                "share": .object(["path": .string(p.url.path), "ownerId": st.owner["id"] ?? .string(""), "ownerSpub": st.owner["spub"] ?? .string(""),
                                  "rev": .number(Double(st.rev)), "keyId": .string(st.keyId), "key": .string(Bytes.base64(st.key)), "role": .string(st.role)]),
            ]))
            d["vaults"] = .array(vaults)
        }
        registerShared(st.vaultId, url: p.url, state: st)
        audit("share_join", detail: p.name)
        try save()
    }

    /// Quitte un coffre partagé dont on n'est pas propriétaire (ses éléments disparaissent de cet appareil).
    public func leave(_ vaultId: String) throws {
        guard isShared(vaultId) else { throw VaultError("NOT_FOUND") }
        if isOwner(vaultId) { throw ShareError("OWNER") }
        let name = (data["vaults"]?.array ?? []).first { $0["id"]?.string == vaultId }?["name"]?.string
        edit { d in d["vaults"] = .array((d["vaults"]?.array ?? []).filter { $0["id"]?.string != vaultId }) }
        forgetShared(vaultId)
        audit("share_leave", detail: name)
        try save()
    }

    /// Arrête le partage (propriétaire) : les éléments reviennent dans ton coffre et le fichier partagé est supprimé.
    public func stopSharing(_ vaultId: String) throws {
        guard isOwner(vaultId), let sv = shared[vaultId], let st = sv.state else { throw ShareError("NOT_OWNER") }
        mergeDiskChanges()
        let favs = Set((data["sharedFavs"]?.array ?? []).compactMap { $0.string })
        let tombs = data["tombs"]?.object ?? [:]
        let now = Bytes.nowMs()
        var back: [JSON] = []
        for var it in st.payload["items"]?.array ?? [] {
            let id = it["id"]?.string ?? ""
            it["vaultId"] = .string(vaultId)
            it["fav"] = .bool(favs.contains(id))
            it["by"] = nil
            // Daté après la tombe laissée au début du partage : sinon la fusion suivante efface l'élément.
            let last = max(tombs[id]?.int64 ?? 0, it["updated"]?.int64 ?? 0)
            it["updated"] = .number(Double(max(now, last + 1)))
            back.append(it)
        }
        let file = sv.url
        if let file { moveAttachments(from: file.appendingPathExtension("pj"), to: url.appendingPathExtension("pj"), items: back) }
        let name = st.payload["meta"]?["name"]?.string
        edit { d in
            d["items"] = .array((d["items"]?.array ?? []) + back)
        }
        editVaultRef(vaultId) { r in
            if let name { r["name"] = .string(name) }
            r["share"] = nil
        }
        forgetShared(vaultId)
        if let file { try? FileManager.default.removeItem(at: file) }
        audit("share_stop", detail: name)
        try save()
    }

    static func validColor(_ c: String?) -> String {
        guard let c, c.count == 7, c.hasPrefix("#"), UInt32(c.dropFirst(), radix: 16) != nil else { return "#1a6ef5" }
        return c
    }
}
