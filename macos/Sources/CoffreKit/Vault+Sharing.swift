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
    public static let roleLabels = ["owner": L("Propriétaire"), "editor": L("Éditeur"), "viewer": L("Lecteur")]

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

    /// Nom de fichier libre dans `folder` pour un nouveau coffre partagé.
    public static func freeSharedFile(in folder: URL, name: String) -> URL {
        freeFile(in: folder, name: name, fallback: L("Coffre partagé"), ext: ShareCrypto.fileExtension)
    }

    /// Nom de fichier libre dans `folder` : le nom nettoyé, suivi d'un numéro s'il est déjà pris.
    public static func freeFile(in folder: URL, name: String, fallback: String, ext: String) -> URL {
        let bad = Set("/\\:*?\"<>|")
        var safe = String(name.map { (c: Character) -> Character in bad.contains(c) || c.unicodeScalars.contains { $0.value < 32 } ? "-" : c })
            .trimmingCharacters(in: CharacterSet(charactersIn: ". ").union(.whitespacesAndNewlines))
        safe = String(safe.prefix(80))
        if safe.isEmpty { safe = fallback }
        func taken(_ u: URL) -> Bool { FileManager.default.fileExists(atPath: u.path) }
        var file = folder.appendingPathComponent(safe + "." + ext)
        var n = 2
        while taken(file) {
            file = folder.appendingPathComponent("\(safe) (\(n))." + ext)
            n += 1
        }
        return file
    }

    /// Transforme un coffre personnel en coffre partagé, enregistré dans `file` (un dossier synchronisé que les
    /// autres membres voient : iCloud Drive, OneDrive, Dropbox…). Tu en deviens le propriétaire.
    public func makeShared(_ vaultId: String, file: URL) throws {
        let me = try ensureIdentity()
        try mergeDiskChanges()
        guard let ref = (data["vaults"]?.array ?? []).first(where: { $0["id"]?.string == vaultId }), !isShared(vaultId) else {
            throw VaultError("NOT_FOUND", L("Coffre introuvable ou déjà partagé"))
        }
        let url = file.pathExtension == ShareCrypto.fileExtension ? file : file.appendingPathExtension(ShareCrypto.fileExtension)
        guard !FileManager.default.fileExists(atPath: url.path) else {
            throw VaultError("EXISTS", L("Un fichier porte déjà ce nom : choisis-en un autre."))
        }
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
            "meta": .object(["name": ref["name"] ?? .string(L("Coffre partagé")), "color": ref["color"] ?? .string("#1a6ef5"), "updated": .number(Double(Bytes.nowMs()))]),
            "items": .array(items), "tombs": .object([:]),
        ])
        let st = try ShareCrypto.newSharedVault(me, vaultId: vaultId, payload: payload)
        try Vault.writeAtomic(Data(try ShareCrypto.encode(st, me: me).utf8), to: url, backup: false)
        var copy: AttachmentCopy?
        do {
            copy = try AttachmentCopy(from: self.url.appendingPathExtension("pj"), to: url.appendingPathExtension("pj"), items: mine)
            try saveOrRevert {
                editVaultRef(vaultId) {
                    $0["share"] = .object(["path": .string(url.path), "ownerId": .string(me.id), "ownerSpub": .string(me.spub), "rev": .number(Double(st.rev)),
                                           "keyId": .string(st.keyId), "key": .string(Bytes.base64(st.key)), "role": .string("owner")])
                }
                edit { d in
                    d["items"] = .array((d["items"]?.array ?? []).filter { $0["vaultId"]?.string != vaultId })
                    d["sharedFavs"] = .array(favs)
                }
                // Tombes : sans elles, une fusion pourrait ramener les éléments dans le coffre personnel.
                for it in mine { if let id = it["id"]?.string { tomb(id, after: it["updated"]?.int64 ?? 0) } }
                audit("share_create", detail: ref["name"]?.string)
            }
        } catch {
            copy?.undo()
            try? FileManager.default.removeItem(at: url)
            throw error
        }
        registerShared(vaultId, url: url, state: st)
        copy?.commit()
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
        let text = try FileIO.text(url)
        guard let vid = ShareCrypto.vaultId(ofFile: text) else { throw ShareError("FORMAT") }
        if (data["vaults"]?.array ?? []).contains(where: { $0["id"]?.string == vid }) { throw ShareError("JOINED") }
        let st: SharedState
        do { st = try ShareCrypto.decode(text, me: me) }
        catch let e as ShareError where e.code == "REVOKED" { throw ShareError("NOT_MEMBER") }
        let meta = st.payload["meta"]
        return JoinPreview(vaultId: vid, name: meta?["name"]?.string ?? L("Coffre partagé"), color: meta?["color"]?.string ?? "#1a6ef5",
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
        guard isOwner(vaultId), let sv = shared[vaultId], sv.state != nil else { throw ShareError("NOT_OWNER") }
        try mergeDiskChanges()
        guard isShared(vaultId) else { throw VaultError("NOT_FOUND") }
        let st = try refreshedShared(sv)
        let favs = Set((data["sharedFavs"]?.array ?? []).compactMap { $0.string })
        let tombs = data["tombs"]?.object ?? [:]
        let now = Bytes.nowMs()
        var back: [JSON] = []
        for var it in st.payload["items"]?.array ?? [] {
            guard let id = it["id"]?.string, !id.isEmpty else { continue }
            it["vaultId"] = .string(vaultId)
            it["fav"] = .bool(favs.contains(id))
            it["by"] = nil
            // Daté après la tombe laissée au début du partage : sinon la fusion suivante efface l'élément.
            let last = max(tombs[id]?.int64 ?? 0, it["updated"]?.int64 ?? 0)
            it["updated"] = .number(Double(max(now, last + 1)))
            back.append(it)
        }
        let file = sv.url
        adoptLegacyAttachments(vaultId, items: back)
        let source = file?.appendingPathExtension("pj") ?? legacyAttachmentDir(for: vaultId)
        let copy = try source.map { try AttachmentCopy(from: $0, to: url.appendingPathExtension("pj"), items: back) }
        let name = st.payload["meta"]?["name"]?.string
        do {
            try saveOrRevert {
                edit { d in
                    d["items"] = .array((d["items"]?.array ?? []) + back)
                }
                editVaultRef(vaultId) { r in
                    if let name { r["name"] = .string(name) }
                    r["share"] = nil
                }
                audit("share_stop", detail: name)
            }
        } catch {
            copy?.undo()
            throw error
        }
        forgetShared(vaultId)
        if let file { try? FileManager.default.removeItem(at: file) }
        copy?.commit()
    }

    static func validColor(_ c: String?) -> String {
        guard let c, c.count == 7, c.hasPrefix("#"), UInt32(c.dropFirst(), radix: 16) != nil else { return "#1a6ef5" }
        return c
    }
}
