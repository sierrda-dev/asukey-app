import CryptoKit
import Foundation

/// Dossier partagé entre l'app Mac et son extension de remplissage (Credential Provider). L'extension est dans un bac à
/// sable : elle ne peut pas lire le fichier du coffre là où il est rangé. L'app y laisse donc une copie chiffrée, réduite à
/// ce qui sert au remplissage, et l'extension y dépose les clés d'accès créées sur les sites, chiffrées elles aussi, que
/// l'app range dans le vrai coffre dès qu'il est ouvert.
public struct AutoFillStore: Sendable {
    /// Clé d'Info.plist posée par scripts/build-app.sh dans la version signée ; absente ailleurs (pas d'extension).
    public static let groupKey = "AsukeyAutoFillGroup"
    /// Groupe d'apps, aussi groupe du trousseau : « <équipe>.dev.sierrda.asukey.partage ».
    public static let group: String? = {
        let g = Bundle.main.object(forInfoDictionaryKey: groupKey) as? String ?? ""
        return g.isEmpty ? nil : g
    }()

    /// nil quand l'app n'est pas signée avec les droits de remplissage.
    public static let shared: AutoFillStore? = {
        guard let group, let root = FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: group) else { return nil }
        return AutoFillStore(folder: root.appendingPathComponent("Library/Application Support/asukey", isDirectory: true))
    }()

    public let folder: URL
    public init(folder: URL) { self.folder = folder }

    public var vaultURL: URL { folder.appendingPathComponent("remplissage.vault") }
    private var inbox: URL { folder.appendingPathComponent("cles-a-ranger", isDirectory: true) }

    public var hasVault: Bool { FileManager.default.fileExists(atPath: vaultURL.path) }

    /// Copie chiffrée du coffre (`Vault.autoFillCopy`).
    public func write(_ encrypted: Data) throws { try put(encrypted, vaultURL) }

    /// Oublie la copie. Les clés d'accès pas encore rangées restent : elles ne s'ouvrent qu'avec leur coffre.
    public func removeVault() { try? FileManager.default.removeItem(at: vaultURL) }

    // MARK: Clés d'accès créées dans l'extension

    public struct Pending: Sendable {
        public let url: URL
        public let record: PasskeyRecord
    }

    private static let aad = Data("asukey-passkey-pending-v1".utf8)

    public func addPending(_ record: PasskeyRecord, dataKey: [UInt8]) throws {
        let box = try AES.GCM.seal(Data(record.json.serialized().utf8), using: SymmetricKey(data: dataKey),
                                   nonce: AES.GCM.Nonce(data: Data(Bytes.random(12))), authenticating: Self.aad)
        guard let sealed = box.combined else { throw VaultError("PASSKEY", L("La clé d'accès n'a pas pu être enregistrée.")) }
        try put(sealed, inbox.appendingPathComponent(Bytes.newId() + ".cle"))
    }

    /// Clés d'accès en attente pour ce coffre ; celles d'un autre coffre sont laissées en place.
    public func pending(dataKey: [UInt8]) -> [Pending] {
        let files = (try? FileManager.default.contentsOfDirectory(at: inbox, includingPropertiesForKeys: nil)) ?? []
        return files.filter { $0.pathExtension == "cle" }.compactMap { url in
            guard let d = try? Data(contentsOf: url), let box = try? AES.GCM.SealedBox(combined: d),
                  let plain = try? AES.GCM.open(box, using: SymmetricKey(data: dataKey), authenticating: Self.aad),
                  let json = try? JSON.parse(plain) else { return nil }
            let record = PasskeyRecord(json: json)
            return record.id.isEmpty || record.privateKey.isEmpty ? nil : Pending(url: url, record: record)
        }.sorted { $0.record.created < $1.record.created }
    }

    public func removePending(_ urls: [URL]) { for u in urls { try? FileManager.default.removeItem(at: u) } }

    private func put(_ data: Data, _ url: URL) throws {
        try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true,
                                                attributes: [.posixPermissions: 0o700])
        try data.write(to: url, options: [.atomic])
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)
    }
}

/// Copie du coffre pour l'extension, prête à être chiffrée hors du fil principal.
public struct AutoFillCopy: Sendable {
    public let items: [Item]
    private let data: JSON
    private let dek: [UInt8]
    private let kdf: JSON
    private let wrap: JSON

    init(items: [Item], created: JSON?, dek: [UInt8], kdf: JSON, wrap: JSON) {
        self.items = items.compactMap(Self.trimmed)
        data = .object([
            "version": .number(2), "created": created ?? .number(0), "updated": .number(Double(Bytes.nowMs())),
            "vaults": .array([]), "items": .array(self.items.map(\.json)),
        ])
        self.dek = dek; self.kdf = kdf; self.wrap = wrap
    }

    /// Même format et mêmes clés que le coffre : elle s'ouvre avec Touch ID ou le mot de passe maître, et rien d'autre.
    public func encrypted() throws -> Data {
        try VaultFile.encrypt(Data(data.serialized().utf8), dek: dek, kdf: kdf, wrap: wrap, recovery: nil)
    }

    private static let fields = ["username", "email", "password", "url", "totp"]

    /// Identifiants et mots de passe actifs, sans notes, historique ni autres champs.
    private static func trimmed(_ item: Item) -> Item? {
        guard item.isActive, item.category == .login || item.category == .password else { return nil }
        var out: [String: JSON] = ["id": .string(item.id), "category": .string(item.category.rawValue), "title": .string(item.title)]
        var kept: [String: JSON] = [:]
        for f in fields where !item.field(f).isEmpty { kept[f] = .string(item.field(f)) }
        if kept["totp"] == nil, case let code = SukiAsk.totp(of: item), !code.isEmpty { kept["totp"] = .string(code) }
        out["fields"] = .object(kept)
        if let keys = item.json["passkeys"] { out["passkeys"] = keys }
        return Item(json: .object(out))
    }
}

public extension Vault {
    /// Range une clé d'accès créée sur un site, comme PasskeyStore.Save sous Windows : dans l'identifiant du même site et du
    /// même compte s'il existe, sinon dans un nouvel identifiant. nil si elle est déjà dans le coffre.
    @discardableResult
    func savePasskey(_ record: PasskeyRecord) throws -> Item? {
        let all = items
        guard !all.contains(where: { $0.passkeyRecords.contains { $0.id == record.id } }) else { return nil }
        var item = all.first { it in
            guard it.isActive, it.category == .login, canEdit(it.vaultId), !it.host.isEmpty else { return false }
            let h = it.host, rp = record.rpId
            guard h == rp || h.hasSuffix("." + rp) || rp.hasSuffix("." + h) else { return false }
            return record.userName.isEmpty || it.field("username") == record.userName || it.field("email") == record.userName
        } ?? {
            var new = Item.new(category: .login, vaultId: defaultVaultId, by: profileName)
            new.title = record.rpName.isEmpty ? record.rpId : record.rpName
            new.setField("username", record.userName)
            new.setField("url", "https://" + record.rpId)
            return new
        }()
        item.json["passkeys"] = .array((item.json["passkeys"]?.array ?? []) + [record.json])
        try upsert(item)
        return self.item(item.id)
    }

    /// Range les clés d'accès en attente dans ce coffre. `written` ne contient que les dépôts dont la clé a été relue
    /// dans le fichier qui la contient (coffre principal ou partagé) : seuls ceux-là peuvent être effacés.
    public func adoptPendingPasskeys(from store: AutoFillStore, skipping: [URL] = []) throws -> (saved: Int, written: [URL]) {
        let waiting = store.pending(dataKey: dataKey).filter { !skipping.contains($0.url) }
        guard !waiting.isEmpty else { return (0, []) }
        var saved = 0
        var failure: Error?
        do {
            try batch {
                for p in waiting { if try savePasskey(p.record) != nil { saved += 1 } }
            }
        } catch {
            // Un dépôt qui échoue n'empêche pas les autres d'être rangés.
            guard waiting.count > 1, !hasPendingWrite else { throw error }
            saved = 0
            for p in waiting {
                do { try batch { if try savePasskey(p.record) != nil { saved += 1 } } }
                catch { failure = failure ?? error }
            }
        }
        if hasPendingWrite { try save() }
        guard !hasPendingWrite else { return (0, []) }
        var onDisk: [String: Set<String>] = [:]
        var done: [URL] = []
        for p in waiting {
            guard let holder = items.first(where: { $0.passkeyRecords.contains { $0.id == p.record.id } }) else { continue }
            let key = isShared(holder.vaultId) ? holder.vaultId : ""
            if onDisk[key] == nil { onDisk[key] = passkeysOnDisk(holder.vaultId) }
            if onDisk[key]?.contains(p.record.id) == true { done.append(p.url) }
        }
        if done.isEmpty, let failure { throw failure }
        return (saved, done)
    }

    private func passkeysOnDisk(_ vaultId: String) -> Set<String> {
        let content: JSON
        if isShared(vaultId) {
            guard let me, let u = shared[vaultId]?.url, let text = try? FileIO.text(u),
                  let st = try? ShareCrypto.decode(text, me: me, pin: ShareCrypto.Pin(ownerSpub: shareRef(vaultId)?["ownerSpub"]?.string)) else { return [] }
            content = st.payload
        } else {
            guard let bytes = try? FileIO.read(url), let file = try? VaultFile.parse(bytes),
                  let plain = try? file.decrypt(dataKey: dataKey), let j = try? JSON.parse(plain) else { return [] }
            content = j
        }
        var ids = Set<String>()
        for it in content["items"]?.array ?? [] {
            for k in Item(json: it).passkeyRecords { ids.insert(k.id) }
        }
        return ids
    }
}
