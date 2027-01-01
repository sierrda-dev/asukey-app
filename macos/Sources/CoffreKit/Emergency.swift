import Foundation

/// Contact de confiance qui a reçu un fichier .coffre-secours.
public struct EmergencyContact: Identifiable, Hashable {
    public let id: String
    public let name: String
    public let fingerprint: String
    public let created: Int64
    public let key: String
}

/// En-tête d'un fichier d'accès d'urgence, lisible sans l'ouvrir.
public struct EmergencyPeek {
    public let owner: String
    public let ownerFingerprint: String
    public let contactId: String
    public let contactName: String
    public let created: Int64
    public let note: String
}

/// Accès d'urgence par un contact de confiance, même fichier que Emergency.cs (Windows).
/// La clé des données est chiffrée pour la clé X25519 du contact, avec une copie du coffre.
/// Seul ce contact, coffre déverrouillé, peut ouvrir le fichier et choisir un nouveau mot de passe.
extension Vault {
    public var emergencyContacts: [EmergencyContact] {
        (data["emergency"]?.array ?? []).compactMap { j in
            guard let id = j["id"]?.string else { return nil }
            return EmergencyContact(id: id, name: j["name"]?.string ?? "", fingerprint: j["fingerprint"]?.string ?? "",
                                    created: j["created"]?.int64 ?? 0, key: j["key"]?.string ?? "")
        }
    }

    /// Contenu du fichier .coffre-secours. La copie jointe est celle d'aujourd'hui.
    public func createEmergencyAccess(contactShareCode: String, note: String = "") throws -> String {
        let contact = try ShareCrypto.parseShareCode(contactShareCode)
        let identity = try ensureIdentity()
        if contact.id == identity.id { throw VaultError("SELF", L("C'est ton propre code de partage : demande celui de ton contact")) }
        try save()
        let keyId = Bytes.newId()
        let owner = profileName.isEmpty ? identity.name : profileName
        let pkg = JSON.object([
            "type": .string("coffre-secours"), "v": .number(1), "id": .string(keyId),
            "owner": .string(owner),
            "ownerFingerprint": .string(ShareCrypto.fingerprintDisplay(spub: identity.spub, xpub: identity.xpub)),
            "contact": .object(["id": .string(contact.id), "name": .string(contact.name)]),
            "created": .number(Double(Bytes.nowMs())),
            "note": .string(note),
            "key": try ShareCrypto.wrapKey(dataKey, xpub: contact.xpub, ctx: "secours|\(keyId)|\(contact.id)"),
            "vault": .string(try String(contentsOf: url, encoding: .utf8)),
        ])
        var list = (data["emergency"]?.array ?? []).filter { $0["id"]?.string != contact.id }
        list.append(.object([
            "id": .string(contact.id), "name": .string(contact.name), "fingerprint": .string(contact.fingerprint),
            "created": .number(Double(Bytes.nowMs())), "key": .string(keyId),
        ]))
        edit { $0["emergency"] = .array(list) }
        audit("emergency_grant", detail: contact.name)
        try save()
        return pkg.serialized()
    }

    /// Retire un contact de la liste. Le fichier déjà remis reste utilisable.
    public func forgetEmergencyContact(_ id: String) throws {
        let list = (data["emergency"]?.array ?? []).filter { $0["id"]?.string != id }
        edit { $0["emergency"] = list.isEmpty ? nil : .array(list) }
        try save()
    }

    public static func peekEmergency(_ text: String) throws -> EmergencyPeek {
        guard let o = try? JSON.parse(text), o["type"]?.string == "coffre-secours",
              let owner = o["owner"]?.string, let contactId = o["contact"]?["id"]?.string, let created = o["created"]?.int64 else {
            throw VaultError("FORMAT", L("Ce fichier n'est pas un accès d'urgence asukey"))
        }
        return EmergencyPeek(owner: owner, ownerFingerprint: o["ownerFingerprint"]?.string ?? "", contactId: contactId,
                             contactName: o["contact"]?["name"]?.string ?? "", created: created, note: o["note"]?.string ?? "")
    }

    /// Ouvre l'accès avec l'identité du coffre du contact et écrit une copie protégée par `newPassword`.
    public static func openEmergency(package: String, contact: Vault, destination: URL, newPassword: String, liveVault: URL? = nil) throws -> Vault {
        try openEmergency(package: package, identity: contact.me, destination: destination, newPassword: newPassword, liveVault: liveVault)
    }

    /// Même ouverture, hors du fil appelant. Seule l'identité du contact est lue sur le fil appelant ; le coffre du
    /// contact n'est pas utilisé ensuite.
    @MainActor
    public static func openEmergencyInBackground(package: String, contact: Vault, destination: URL, newPassword: String, liveVault: URL? = nil) async throws -> Vault {
        let identity = contact.me
        return try await Task.detached(priority: .userInitiated) {
            try openEmergency(package: package, identity: identity, destination: destination, newPassword: newPassword, liveVault: liveVault)
        }.value
    }

    private static func openEmergency(package: String, identity: ShareIdentity?, destination: URL, newPassword: String, liveVault: URL?) throws -> Vault {
        let info = try peekEmergency(package)
        guard let me = identity else { throw VaultError("IDENTITY", L("Crée d'abord ton code de partage (Réglages › Partage)")) }
        if info.contactId != me.id {
            throw VaultError("NOT_FOR_YOU", L("Cet accès d'urgence a été créé pour « \(info.contactName) », pas pour toi"))
        }
        let pkg = try JSON.parse(package)
        guard let keyId = pkg["id"]?.string, let wrapped = pkg["key"] else { throw VaultError("FORMAT", L("Ce fichier n'est pas un accès d'urgence asukey")) }
        var dek: [UInt8]
        do { dek = try ShareCrypto.unwrapKey(wrapped, xpriv: me.xpriv, ctx: "secours|\(keyId)|\(me.id)") }
        catch { throw VaultError("NOT_FOR_YOU", L("Impossible d'ouvrir cet accès avec ton identité")) }
        defer { Bytes.wipe(&dek) }
        if FileManager.default.fileExists(atPath: destination.path) {
            throw VaultError("EXISTS", L("Un fichier existe déjà à cet emplacement"))
        }
        var text = pkg["vault"]?.string ?? ""
        if let liveVault {
            let live = try String(contentsOf: liveVault, encoding: .utf8)
            do {
                let file = try VaultFile.parse(Data(live.utf8))
                _ = try file.decrypt(dataKey: dek)
                text = live
            } catch {
                throw VaultError("SYNC_OTHER", L("Le fichier choisi n'est pas le coffre de \(info.owner)"))
            }
        }
        try FileManager.default.createDirectory(at: destination.deletingLastPathComponent(), withIntermediateDirectories: true)
        try text.write(to: destination, atomically: true, encoding: .utf8)
        let opened = try Vault.open(url: destination, dataKey: dek, allowOlder: true)
        try opened.adoptEmergencyCopy(newPassword: newPassword, owner: info.owner)
        return opened
    }
}
