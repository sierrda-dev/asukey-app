import Foundation

/// Coffre ouvert : lecture, modifications, enregistrement chiffré et synchronisation avec les autres appareils
/// (même fichier dans iCloud Drive, OneDrive ou Dropbox), selon les mêmes règles que VaultSession.cs et
/// VaultSync.cs : fusion élément par élément, la modification la plus récente gagne, les suppressions laissent une
/// « pierre tombale ». À utiliser depuis un seul fil (le fil principal de l'application).
/// `@unchecked Sendable` : l'ouverture se fait hors du fil principal, puis l'instance n'est utilisée que par l'appelant.
public final class Vault: @unchecked Sendable {
    public let url: URL
    public private(set) var data: JSON
    private var dek: [UInt8]
    private var kdfJSON: JSON
    private var wrap: JSON
    private var recovery: JSON?
    private var disk: (date: Date, size: Int)?
    private var seenUpdated: Int64 = 0
    private var seenWrap = ""
    private var seenRecovery = ""
    private var seenChecked = false
    /// Coffres partagés de ce fichier, par identifiant de coffre.
    public private(set) var shared: [String: SharedVault] = [:]

    /// Emplacements des fichiers partagés choisis sur ce Mac : le chemin enregistré dans le coffre est celui de
    /// l'appareil qui a rejoint le partage (souvent un chemin Windows), il n'est donc jamais modifié ici.
    nonisolated(unsafe) public static var sharedLocations: SharedLocationStore?

    /// Où ce Mac retient la dernière version vue de chaque coffre (0.1.5, voir VaultSync.cs).
    nonisolated(unsafe) public static var seenStore: VaultSeenStore?
    /// Identité stable du coffre (date de création, chiffrée dans les données).
    public var seenKey: String? { (data["created"]?.int64 ?? 0) > 0 ? "c\(data["created"]!.int64!)" : nil }

    /// Nom de cet appareil dans le journal d'activité.
    nonisolated(unsafe) public static var deviceName: String = {
        #if os(macOS)
        return Host.current().localizedName ?? "Mac"
        #else
        return "iPhone"
        #endif
    }()

    private init(url: URL, data: JSON, dek: [UInt8], file: VaultFile) {
        self.url = url; self.data = data; self.dek = dek
        kdfJSON = file.raw["kdf"]!; wrap = file.wrap; recovery = file.recovery
        afterOpen()
        synced()
        loadShared()
    }

    deinit { Bytes.wipe(&dek) }

    // MARK: Ouverture

    /// Ouvre avec le mot de passe maître (et la clé secrète si le coffre en exige une). Long (Argon2) : hors du fil principal.
    /// `allowOlder` : ouvrir même si le fichier est plus ancien que la dernière version vue sur ce Mac (après
    /// confirmation). Un coffre protégé par un réglage Argon2id plus faible que celui de ce Mac est ré-enveloppé.
    public static func open(url: URL, password: String, secretKey: String? = nil, allowOlder: Bool = false) async throws -> Vault {
        try await Task.detached(priority: .userInitiated) {
            let file = try VaultFile.parse(try FileIO.read(url))
            let key = try file.dataKey(password: password, secretKey: secretKey)
            let v = try Vault(url: url, file: file, dek: key)
            try v.checkRollback(allowOlder: allowOlder)
            let target = Kdf.target
            // Fichier en lecture seule ou disque plein : le coffre s'ouvre quand même, l'enveloppe attendra (1.0.1).
            if file.kdf.isWeaker(than: target) { try? v.rewrap(password: password, secretKey: secretKey, kdf: target) }
            return v
        }.value
    }

    /// Ouvre avec la clé des données déjà connue (Touch ID).
    public static func open(url: URL, dataKey: [UInt8], allowOlder: Bool = false) throws -> Vault {
        let file = try VaultFile.parse(try FileIO.read(url))
        let v = try Vault(url: url, file: file, dek: dataKey)
        try v.checkRollback(allowOlder: allowOlder)
        return v
    }

    /// Même ouverture, hors du fil appelant.
    public static func openInBackground(url: URL, dataKey: [UInt8], allowOlder: Bool = false) async throws -> Vault {
        try await Task.detached(priority: .userInitiated) { try open(url: url, dataKey: dataKey, allowOlder: allowOlder) }.value
    }

    /// Vrai si ce fichier de coffre a une clé de récupération.
    public static func hasRecovery(at url: URL) -> Bool {
        guard let d = try? FileIO.read(url), let f = try? VaultFile.parse(d) else { return false }
        return f.recovery?.object != nil
    }

    /// Ouvre avec la clé de récupération du kit d'urgence et pose aussitôt un nouveau mot de passe maître
    /// (OpenWithRecovery puis ChangePasswordAsync côté Windows). Le coffre n'est rendu qu'une fois ce mot de passe écrit.
    /// La clé de récupération reste valable. Une clé secrète exigée est gardée, sauf `dropSecretKey`.
    public static func recover(url: URL, code: String, newPassword: String, secretKey: String? = nil,
                               dropSecretKey: Bool = false, allowOlder: Bool = false) async throws -> Vault {
        guard newPassword.count >= 10 else { throw VaultError("PASSWORD_SHORT", L("Choisis un mot de passe maître d'au moins 10 caractères")) }
        return try await Task.detached(priority: .userInitiated) {
            let file = try VaultFile.parse(try FileIO.read(url))
            guard let block = file.recovery, block.object != nil else {
                throw VaultError("NO_RECOVERY", L("Aucune clé de récupération n'a été créée pour ce coffre"))
            }
            var key = try Vault.unwrapRecovery(block, code: code)
            defer { Bytes.wipe(&key) }
            guard key.count == 32 else { throw VaultError("FORMAT") }
            if let skId = file.secretKeyId, !dropSecretKey {
                guard let sk = secretKey, !sk.isEmpty else { throw VaultError("SECRET_KEY") }
                guard try SecretKey.id(of: sk) == skId else { throw VaultError("SECRET_KEY_WRONG") }
            }
            let v = try Vault(url: url, file: file, dek: key)
            try v.checkRollback(allowOlder: allowOlder)
            let next = try MasterKey.derive(newPassword)
            v.audit("unlock_recovery")
            try v.changeMasterPassword(next, secretKey: secretKey, dropSecretKey: dropSecretKey)
            return v
        }.value
    }

    /// Enveloppe actuelle du mot de passe maître, pour le vérifier hors du fil qui utilise ce coffre.
    public var passwordCheck: PasswordCheck { PasswordCheck(kdfJSON: kdfJSON, wrap: wrap) }

    /// Identifiant de la clé secrète exigée par ce coffre.
    public var secretKeyId: String? { wrap["sk"]?.string }

    private func checkRollback(allowOlder: Bool) throws {
        let updated = data["updated"]?.int64 ?? 0
        if !allowOlder, let store = Vault.seenStore, let key = seenKey {
            let last = store.get(key)
            if last > 0 && updated < last { Bytes.wipe(&dek); throw VaultRollbackError(fileUpdated: updated, lastSeen: last) }
        }
        seenChecked = true
        synced()
    }

    /// Nouvelle enveloppe de la clé des données avec le même mot de passe et un réglage plus fort (0.1.5).
    private func rewrap(password: String, secretKey: String?, kdf: Kdf) throws {
        let salt = Bytes.random(16), saltB64 = Bytes.base64(salt)
        var kek = try kdf.derive(password: password, salt: salt)
        defer { Bytes.wipe(&kek) }
        var newWrap: JSON
        if let skId = wrap["sk"]?.string, let sk = secretKey {
            var combined = try SecretKey.combine(passwordKey: kek, secretKey: sk)
            defer { Bytes.wipe(&combined) }
            newWrap = try VaultFile.wrapDek(dek, kek: combined, saltB64: saltB64)
            newWrap["sk"] = .string(skId)
        } else {
            newWrap = try VaultFile.wrapDek(dek, kek: kek, saltB64: saltB64)
        }
        let before = kdfJSON["memory"]?.int ?? 0
        try saveOrRevert {
            wrap = newWrap
            kdfJSON = kdf.json(saltB64: saltB64)
            audit("kdf_upgrade", detail: L("\(before / 1024) → \(kdf.memory / 1024) Mio"))
        }
    }

    private convenience init(url: URL, file: VaultFile, dek: [UInt8]) throws {
        let plain = try file.decrypt(dataKey: dek)
        let data = try JSON.parse(plain)
        guard data.object != nil else { throw VaultError("FORMAT") }
        self.init(url: url, data: data, dek: dek, file: file)
    }

    /// Identifiant de clé secrète demandé par un fichier (pour savoir s'il faut la demander avant d'ouvrir).
    public static func secretKeyId(of url: URL) -> String? {
        guard let d = try? FileIO.read(url), let f = try? VaultFile.parse(d) else { return nil }
        return f.secretKeyId
    }

    /// Nouveau coffre vide, avec le profil donné. Les clés de partage seront créées par la version Windows au besoin.
    public static func create(url: URL, password: String, firstName: String = "", lastName: String = "") async throws -> Vault {
        guard password.count >= 10 else { throw VaultError("PASSWORD_SHORT", L("Choisis un mot de passe maître d'au moins 10 caractères")) }
        return try await Task.detached(priority: .userInitiated) {
            let salt = Bytes.random(16)
            let saltB64 = Bytes.base64(salt)
            let kdf = Kdf.target
            var kek = try kdf.derive(password: password, salt: salt)
            defer { Bytes.wipe(&kek) }
            let dek = Bytes.random(32)
            let wrap = try VaultFile.wrapDek(dek, kek: kek, saltB64: saltB64)
            let now = Double(Bytes.nowMs())
            let data: JSON = .object([
                "version": .number(2), "created": .number(now), "updated": .number(now),
                "profile": .object(["firstName": .string(firstName), "lastName": .string(lastName), "phone": .string(""), "created": .number(now), "updated": .number(now)]),
                "vaults": .array([.object(["id": .string(Bytes.newId()), "name": .string(L("Personnel")), "color": .string("#1a6ef5")])]),
                "items": .array([]), "sharedFavs": .array([]),
                "migrations": .object(["v21": .number(now), "v004": .number(now)]),
                "audit": .array([.object(["t": .number(now), "a": .string("create"), "dev": .string(Vault.deviceName)])]),
            ])
            let fileData = try VaultFile.encrypt(Data(data.serialized().utf8), dek: dek, kdf: kdf.json(saltB64: saltB64), wrap: wrap, recovery: nil)
            try Vault.writeAtomic(fileData, to: url, backup: false)
            return try Vault.open(url: url, dataKey: dek, allowOlder: true)
        }.value
    }

    /// Clé des données (pour Touch ID). À garder seulement dans le trousseau, jamais sur disque en clair.
    public var dataKeyForKeychain: [UInt8] { dek }

    /// Copie pour l'extension de remplissage du Mac, coffres partagés compris.
    public func autoFillCopy() -> AutoFillCopy {
        AutoFillCopy(items: items, created: data["created"], dek: dek, kdf: kdfJSON, wrap: wrap)
    }

    // MARK: Lecture

    public var items: [Item] { (data["items"]?.array ?? []).map { Item(json: $0) } + sharedItems }
    public var activeItems: [Item] { items.filter { $0.isActive } }
    public var trash: [Item] { items.filter { $0.deletedAt != nil } }
    public func item(_ id: String) -> Item? { items.first { $0.id == id } }

    public struct VaultRef: Identifiable, Hashable {
        public let id: String
        public let name: String
        public let color: String
        public let shared: Bool
        /// Icône choisie sous Windows (0.2.0) : clé de VaultLook.Icons (lock, briefcase, home…), vide si aucune.
        public let icon: String
        /// Coffre partagé : ok, missing (fichier introuvable sur ce Mac), revoked, invalid, readonly ; nil sinon.
        public let status: String?
    }

    /// Coffres de ce fichier, coffres partagés compris (leurs éléments sont dans un fichier .coffre-partage à part).
    public var vaults: [VaultRef] {
        (data["vaults"]?.array ?? []).map { (j: JSON) -> VaultRef in
            let id = j["id"]?.string ?? ""
            let sh = j["share"] != nil && j["share"] != .null
            var status: String?
            if sh, let sv = shared[id] { status = sv.status == "ok" && sv.state?.role == "viewer" ? "readonly" : sv.status }
            return VaultRef(id: id, name: j["name"]?.string ?? L("Coffre"), color: j["color"]?.string ?? "#1a6ef5", shared: sh,
                            icon: j["icon"]?.string ?? "", status: status)
        }
    }

    /// Faux pour un coffre partagé en lecture seule, introuvable ou dont on a été retiré.
    public func canEdit(_ vaultId: String) -> Bool {
        guard isShared(vaultId) else { return true }
        guard let sv = shared[vaultId], let st = sv.state, sv.status == "ok" else { return false }
        return st.role != "viewer"
    }

    public var defaultVaultId: String { vaults.first { !$0.shared }?.id ?? vaults.first?.id ?? "" }

    public var profileName: String {
        let p = data["profile"]
        return "\(p?["firstName"]?.string ?? "") \(p?["lastName"]?.string ?? "")".trimmingCharacters(in: .whitespaces)
    }

    public var profileFirstName: String { data["profile"]?["firstName"]?.string ?? "" }
    public var profileLastName: String { data["profile"]?["lastName"]?.string ?? "" }
    public var profilePhoto: String? { data["profile"]?["photo"]?.string }

    private var byName: String { data["identity"]?["name"]?.string ?? (profileName.isEmpty ? Vault.deviceName : profileName) }

    public var isTravelMode: Bool { data["travel"] != nil && data["travel"] != .null }

    // MARK: Modifications

    /// Met à jour le profil (prénom, nom, photo) : synchronisé avec les autres appareils comme sous Windows.
    /// `photo` : `nil` = inchangée ; `""` = retirée ; sinon adresse `data:image/…;base64,…`.
    /// Conserve `defaultIdentity` / `defaultCard` (remplissage).
    public func updateProfile(firstName: String, lastName: String, photo: String? = nil) throws {
        let now = Double(Bytes.nowMs())
        var p = data["profile"]?.object ?? [:]
        p["firstName"] = .string(firstName.trimmingCharacters(in: .whitespacesAndNewlines))
        p["lastName"] = .string(lastName.trimmingCharacters(in: .whitespacesAndNewlines))
        if let photo {
            if photo.isEmpty { p.removeValue(forKey: "photo") }
            else { p["photo"] = .string(photo) }
        }
        if p["created"] == nil { p["created"] = .number(now) }
        if p["phone"] == nil { p["phone"] = .string("") }
        p["updated"] = .number(now)
        data["profile"] = .object(p)
        let full = profileName
        if !full.isEmpty, var identity = data["identity"]?.object {
            identity["name"] = .string(full)
            data["identity"] = .object(identity)
        }
        audit("profile_update", detail: full.isEmpty ? nil : full)
        try save()
    }

    /// Identité ou carte par défaut pour le remplissage (même clés de profil que Windows).
    public func setDefaultFill(category: Category, itemId: String?) throws {
        guard category == .identity || category == .card else {
            throw VaultError("NOT_FOUND", L("Seules une identité ou une carte peuvent être choisies par défaut"))
        }
        if let itemId {
            guard let it = item(itemId), it.category == category, it.isActive else {
                throw VaultError("NOT_FOUND", L("Élément introuvable"))
            }
        }
        let now = Double(Bytes.nowMs())
        var p = data["profile"]?.object ?? ["created": .number(now)]
        let key = category == .card ? "defaultCard" : "defaultIdentity"
        if let itemId { p[key] = .string(itemId) } else { p.removeValue(forKey: key) }
        p["updated"] = .number(now)
        data["profile"] = .object(p)
        try save()
    }

    /// Identité ou carte par défaut, si elle existe encore (sinon la favorite, sinon la plus récente).
    public func defaultFill(category: Category) -> Item? {
        let key = category == .card ? "defaultCard" : "defaultIdentity"
        let preferred = data["profile"]?[key]?.string
        let list = items.filter { $0.isActive && $0.category == category }
        if let preferred, let hit = list.first(where: { $0.id == preferred }) { return hit }
        return list.sorted { a, b in
            if a.fav != b.fav { return a.fav && !b.fav }
            return a.updated > b.updated
        }.first
    }

    public var defaultIdentityId: String? { data["profile"]?["defaultIdentity"]?.string }
    public var defaultCardId: String? { data["profile"]?["defaultCard"]?.string }


    /// Crée ou met à jour un élément (mêmes règles que Upsert côté Windows : titre par défaut, champs vides retirés,
    /// historique des mots de passe, versions précédentes, journal), puis enregistre.
    public func upsert(_ input: Item) throws { try upsert(input, settling: false) }

    /// `settling` : règlement d'un conflit, la fiche dit elle-même quels conflits restent.
    private func upsert(_ input: Item, settling: Bool) throws {
        var item = input
        let old = self.item(item.id)
        // Toujours après la version remplacée, même si l'horloge d'un autre appareil avance (sinon la fusion la ferait revenir).
        let now = max(Bytes.nowMs(), (old?.updated ?? 0) + 1)
        // Déplacement vers ou depuis un coffre partagé : la destination est écrite avant le retrait de l'origine.
        if !batching, let old, old.vaultId != item.vaultId, isShared(old.vaultId) || isShared(item.vaultId) {
            return try batch { try upsert(input, settling: settling) }
        }
        if !canEdit(item.vaultId) || (old != nil && !canEdit(old!.vaultId)) { throw ShareError("READ_ONLY") }
        let title = item.title.trimmingCharacters(in: .whitespacesAndNewlines)
        item.title = title.isEmpty ? (item.host.isEmpty ? L("Sans titre") : item.host) : String(title.prefix(300))
        if var fields = item.json["fields"]?.object {
            for (k, v) in fields where (v.string ?? "").isEmpty { fields.removeValue(forKey: k) }
            item.json["fields"] = .object(fields)
        }
        item.custom = item.custom.filter { !($0.value.isEmpty && $0.label.isEmpty) }
        if let old {
            let oldPw = old.field("password")
            if !oldPw.isEmpty && oldPw != item.field("password") {
                var history = item.json["history"]?.array ?? []
                history.append(.object(["v": .string(oldPw), "t": .number(Double(now))]))
                item.json["history"] = .array(Array(history.suffix(20)))
                item.json["pwChanged"] = .number(Double(now))
                item.json["pending"] = nil // mot de passe changé, par le parcours ou autrement : plus rien en attente
            }
            var previous = ItemConflicts.entry(old.json)
            let meanwhile = !settling && ItemConflicts.editedMeanwhile(current: old.json, edited: item.json)
            var versions = item.json["versions"]?.array ?? []
            if !settling {
                // Conflits arrivés pendant la saisie : l'éditeur ne les connaît pas, ils restent à régler.
                let conflicts = ItemConflicts.union(item.json["conflicts"]?.array ?? [], (old.json["conflicts"]?.array ?? []) + (meanwhile ? [previous] : []),
                                                    ItemConflicts.maxConflicts)
                item.json["conflicts"] = conflicts.isEmpty ? nil : .array(conflicts)
            }
            if meanwhile {
                versions = ItemConflicts.union(versions, old.json["versions"]?.array ?? [], ItemConflicts.maxVersions)
            } else {
                if var snap = previous["item"] {
                    snap["pending"] = nil // revenir à une version ne ressuscite pas un changement en cours
                    previous["item"] = snap
                }
                versions.append(previous)
            }
            item.json["versions"] = .array(Array(versions.suffix(ItemConflicts.maxVersions)))
        } else {
            if item.created == 0 { item.json["created"] = .number(Double(now)) }
            if !item.field("password").isEmpty { item.json["pwChanged"] = .number(Double(now)) }
        }
        item.updated = now
        item.json["by"] = .string(byName)
        if let old, old.vaultId != item.vaultId {
            moveAttachmentFiles(from: old.vaultId, to: item.vaultId, attachments: item.attachments.isEmpty ? old.attachments : item.attachments)
            try removeFromStore(old)
        }
        try putInStore(item)
        log(old == nil ? "create" : "update", item)
        try save()
    }

    /// Range un élément dans le coffre principal ou dans son fichier partagé (PutInStore côté Windows).
    private func putInStore(_ item: Item) throws {
        if isShared(item.vaultId) {
            var j = item.json
            j["fav"] = nil
            try putShared(item.vaultId, j)
            var list = data["items"]?.array ?? []
            if list.contains(where: { $0["id"]?.string == item.id }) {
                list.removeAll { $0["id"]?.string == item.id }
                data["items"] = .array(list)
                tomb(item.id)
            }
            return
        }
        var item = item
        // Élément vivant dans un coffre personnel : retire une tombe laissée par un déplacement (sinon Merge l'efface).
        if var tombs = data["tombs"]?.object, let t = tombs.removeValue(forKey: item.id) {
            if let when = t.int64, when >= item.updated { item.updated = when + 1 }
            data["tombs"] = tombs.isEmpty ? nil : .object(tombs)
        }
        var list = data["items"]?.array ?? []
        if let i = list.firstIndex(where: { $0["id"]?.string == item.id }) { list[i] = item.json } else { list.append(item.json) }
        data["items"] = .array(list)
    }

    private func removeFromStore(_ item: Item) throws {
        if isShared(item.vaultId) { try removeShared(item.vaultId, item.id); return }
        data["items"] = .array((data["items"]?.array ?? []).filter { $0["id"]?.string != item.id })
        tomb(item.id, after: item.updated)
    }

    /// Modifie un élément sans créer de version (favori, corbeille), en le datant pour la synchronisation.
    private func mutate(_ id: String, _ change: (inout Item) -> Void) throws {
        guard var item = self.item(id) else { return }
        if !canEdit(item.vaultId) { throw ShareError("READ_ONLY") }
        change(&item)
        item.updated = max(Bytes.nowMs(), item.updated + 1)
        try putInStore(item)
    }

    public func setFavorite(_ id: String, _ on: Bool) throws {
        guard let it = item(id) else { return }
        if isShared(it.vaultId) {
            // Favori personnel d'un élément partagé : gardé dans le coffre principal, comme sous Windows.
            var favs = (data["sharedFavs"]?.array ?? []).filter { $0.string != id }
            if on { favs.append(.string(id)) }
            data["sharedFavs"] = .array(favs)
        } else {
            try mutate(id) { $0.fav = on }
        }
        try save()
    }

    public func moveToTrash(_ id: String) throws {
        guard let it = item(id) else { return }
        try mutate(id) { $0.json["deletedAt"] = .number(Double(Bytes.nowMs())) }
        log("delete", it)
        try save()
    }

    public func restore(_ id: String) throws {
        guard let it = item(id) else { return }
        try mutate(id) { $0.json["deletedAt"] = nil }
        log("restore", it)
        try save()
    }

    /// Alerte ou suggestion à ne plus proposer pour cet élément (« ignore », comme SetAlertIgnored sous Windows) :
    /// weak, reused, breached, twofa, passkey. Sans nouvelle version de l'élément.
    public func setAlertIgnored(_ id: String, _ kind: String, _ ignored: Bool) throws {
        guard let it = item(id) else { return }
        try mutate(id) { x in
            var list = (x.json["ignore"]?.array ?? []).filter { $0.string != kind }
            if ignored { list.append(.string(kind)) }
            x.json["ignore"] = list.isEmpty ? nil : .array(list)
        }
        log(ignored ? "alert_ignore" : "alert_restore", it)
        try save()
    }

    /// Changement de mot de passe commencé (SetPendingPassword sous Windows) : garde le nouveau à côté de l'ancien, qui
    /// continue de servir au remplissage. nil abandonne le changement. Sans nouvelle version de l'élément.
    public func setPendingPassword(_ id: String, _ password: String?) throws {
        guard let it = item(id) else { return }
        if it.pendingPassword == password {
            // Déjà en mémoire après un échec : on réécrit avant de laisser copier ce mot de passe.
            if hasPendingWrite { try save() }
            return
        }
        try mutate(id) { x in
            if let password, !password.isEmpty {
                x.json["pending"] = .object(["v": .string(password), "t": .number(Double(Bytes.nowMs()))])
            } else { x.json["pending"] = nil }
        }
        log(password == nil ? "pw_change_cancel" : "pw_change_start", it)
        try save()
    }

    /// Le mot de passe est changé sur le site : le nouveau remplace l'ancien, qui rejoint l'historique.
    public func confirmPendingPassword(_ id: String) throws {
        guard var it = item(id), let next = it.pendingPassword else { return }
        it.setField("password", next)
        it.json["pending"] = nil
        try upsert(it)
    }

    /// Archive (masqué des listes, gardé dans le coffre) ou ressort des archives.
    public func setArchived(_ id: String, _ on: Bool) throws {
        guard let it = item(id) else { return }
        try mutate(id) { $0.json["archived"] = on ? .bool(true) : nil }
        log(on ? "archive" : "unarchive", it)
        try save()
    }

    /// Remet une version précédente d'un élément (la version actuelle rejoint l'historique).
    public func restoreVersion(_ itemId: String, index: Int) throws {
        guard let cur = item(itemId), let versions = cur.json["versions"]?.array, versions.indices.contains(index),
              let snap = versions[index]["item"], snap.object != nil else { throw VaultError("NOT_FOUND") }
        var restored = Item(json: snap)
        restored.json["versions"] = .array(versions)
        restored.json["conflicts"] = cur.json["conflicts"]
        restored.updated = cur.updated
        restored.json["id"] = .string(itemId)
        restored.vaultId = cur.vaultId
        restored.json["deletedAt"] = nil
        try upsert(restored)
    }

    // MARK: Conflits de synchronisation (1.0.2)

    private func conflict(_ itemId: String, _ t: Int64) throws -> (item: Item, other: JSON) {
        guard let it = item(itemId) else { throw VaultError("NOT_FOUND") }
        if !canEdit(it.vaultId) { throw ShareError("READ_ONLY") }
        guard let other = (it.json["conflicts"]?.array ?? []).first(where: { $0["t"]?.int64 == t && $0["item"]?.object != nil }) else { throw VaultError("NOT_FOUND") }
        return (it, other)
    }

    /// L'autre version quitte les conflits pour l'historique : rien n'est effacé.
    private func settle(_ it: inout Item, _ other: JSON) {
        let left = (it.json["conflicts"]?.array ?? []).filter { $0["t"]?.int64 != other["t"]?.int64 }
        it.json["conflicts"] = left.isEmpty ? nil : .array(left)
        var kept = other
        if var snap = other["item"] { snap["pending"] = nil; kept["item"] = snap }
        it.json["versions"] = .array(ItemConflicts.union(it.json["versions"]?.array ?? [], [kept], ItemConflicts.maxVersions))
    }

    /// Conflit réglé : la fiche reste telle qu'elle est.
    public func keepCurrentVersion(_ itemId: String, conflict t: Int64) throws {
        let (it, other) = try conflict(itemId, t)
        try mutate(itemId) { settle(&$0, other) }
        log("conflict_resolve", it)
        try save()
    }

    /// Conflit réglé : l'autre version devient la fiche ; celle d'avant rejoint l'historique.
    public func useOtherVersion(_ itemId: String, conflict t: Int64) throws {
        let (it, other) = try conflict(itemId, t)
        var settled = it
        settle(&settled, other)
        var back = Item(json: other["item"] ?? .object([:]))
        for key in ["id", "vaultId", "created", "updated", "fav", "archived", "deletedAt", "ignore"] { back.json[key] = it.json[key] }
        back.json["versions"] = settled.json["versions"]
        back.json["conflicts"] = settled.json["conflicts"]
        try upsert(back, settling: true)
    }

    /// Conflit réglé : l'autre version devient une deuxième fiche nommée `title`. Les pièces jointes restent à la première, et
    /// une clé d'accès n'est pas copiée si elle y est déjà. Renvoie l'identifiant de la nouvelle fiche.
    @discardableResult
    public func keepBothVersions(_ itemId: String, conflict t: Int64, title: String) throws -> String {
        let (it, other) = try conflict(itemId, t)
        var copy = Item(json: other["item"] ?? .object([:]))
        copy.json["id"] = .string(Bytes.newId())
        copy.vaultId = it.vaultId
        copy.title = title
        copy.fav = false
        for key in ["created", "attachments", "archived", "deletedAt"] { copy.json[key] = nil }
        let mine = Set((it.json["passkeys"]?.array ?? []).compactMap { $0["id"]?.string })
        let keys = (copy.json["passkeys"]?.array ?? []).filter { !mine.contains($0["id"]?.string ?? "") }
        copy.json["passkeys"] = keys.isEmpty ? nil : .array(keys)
        try batch {
            try upsert(copy)
            try keepCurrentVersion(itemId, conflict: t)
        }
        return copy.id
    }

    /// Suppression définitive : l'élément laisse une pierre tombale pour ne pas revenir depuis un autre appareil.
    public func purge(_ id: String) throws {
        guard let it = item(id) else { return }
        if !canEdit(it.vaultId) { throw ShareError("READ_ONLY") }
        for a in it.attachments { deleteAttachmentFile(vaultId: it.vaultId, attachmentId: a.id) }
        try removeFromStore(it)
        log("purge", it)
        try save()
    }

    func tomb(_ id: String, after: Int64 = 0) {
        var tombs = data["tombs"]?.object ?? [:]
        tombs[id] = .number(Double(max(Bytes.nowMs(), after)))
        data["tombs"] = .object(tombs)
    }

    /// Ajoute une ligne au journal d'activité (5 000 lignes au plus, comme sous Windows).
    func audit(_ action: String, id: String? = nil, title: String? = nil, detail: String? = nil) {
        var e: [String: JSON] = ["t": .number(Double(Bytes.nowMs())), "a": .string(action), "dev": .string(Vault.deviceName)]
        if let id { e["id"] = .string(id) }
        if let title { e["title"] = .string(title) }
        if let detail { e["d"] = .string(detail) }
        var audit = data["audit"]?.array ?? []
        audit.append(.object(e))
        data["audit"] = .array(Array(audit.suffix(5000)))
    }

    func log(_ action: String, _ item: Item) {
        var audit = data["audit"]?.array ?? []
        audit.append(.object(["t": .number(Double(Bytes.nowMs())), "a": .string(action), "id": .string(item.id), "title": .string(item.title), "dev": .string(Vault.deviceName)]))
        data["audit"] = .array(Array(audit.suffix(5000)))
    }

    /// Ouverture : corbeille vidée des éléments de plus de 30 jours (comme AfterOpen côté Windows).
    private func afterOpen() {
        let limit = Bytes.nowMs() - 30 * 86_400_000
        let list = data["items"]?.array ?? []
        let old = list.filter { ($0["deletedAt"]?.int64 ?? Int64.max) < limit }
        guard !old.isEmpty else { return }
        for o in old {
            guard let id = o["id"]?.string else { continue }
            let vaultId = o["vaultId"]?.string ?? ""
            for a in o["attachments"]?.array ?? [] {
                if let aid = a["id"]?.string { deleteAttachmentFile(vaultId: vaultId, attachmentId: aid) }
            }
            tomb(id)
        }
        data["items"] = .array(list.filter { ($0["deletedAt"]?.int64 ?? Int64.max) >= limit })
    }

    // MARK: Enregistrement et synchronisation

    /// App Mac (1.0.1) : quand seule l'écriture du fichier échoue (disque plein, dossier absent…), `save` ne lance pas
    /// d'erreur. La modification reste dans le coffre ouvert, `unsaved` dit pourquoi, et l'app réessaie avec `save()`.
    /// Ailleurs (iPhone, remplissage automatique), l'erreur remonte comme avant.
    nonisolated(unsafe) public static var keepsUnsaved = false
    /// Pourquoi les dernières modifications ne sont pas encore dans le fichier ; nil quand tout est enregistré.
    public private(set) var unsaved: String?
    /// Vrai tant qu'une modification du coffre principal n'a pas pu être écrite, même quand `save` lance l'erreur.
    public private(set) var hasPendingWrite = false
    /// Le fichier sur le disque et ce coffre ouvert ne sont pas dans le même état de Mode voyage : l'écriture est refusée.
    public private(set) var travelConflict = false
    private var batching = false
    private var batchDirty = false
    /// Coffres partagés modifiés pendant `batch`, avec leur état d'avant, dans l'ordre de leur première modification.
    private var batchShared: [PendingShared] = []
    /// Fichiers de pièces jointes à déplacer ou effacer une fois `batch` écrit.
    private var batchFiles: [BatchFile] = []
    /// Pendant l'écriture d'un lot, la dernière version vue n'est retenue qu'une fois tout écrit.
    private var holdingSeen = false

    enum BatchFile {
        case move(from: URL, to: URL)
        case delete(URL)
    }

    public func save() throws {
        if batching { batchDirty = true; return }
        do { try writeChanges() }
        catch {
            hasPendingWrite = true
            failedWrites += 1
            guard Vault.keepsUnsaved else { throw error }
            unsaved = SaveErrors.explain(error, url: url)
        }
    }

    /// Nombre d'écritures du coffre principal qui ont échoué.
    private var failedWrites = 0
    /// Nombre d'écritures refusées du coffre principal : une nouvelle tentative de l'utilisateur repose la question.
    public private(set) var refusedWrites = 0

    /// Applique une modification. Renvoie vrai si elle reste en mémoire en attendant d'être écrite : seule une écriture
    /// du coffre principal qui échoue pendant cette action est mise en attente, toute autre erreur remonte.
    public func apply(_ action: () throws -> Void) throws -> Bool {
        let before = failedWrites
        do { try action(); return false }
        catch {
            guard failedWrites != before, hasPendingWrite else { throw error }
            return true
        }
    }

    /// Plusieurs modifications, une seule écriture du coffre et de chaque fichier partagé touché. Une erreur en route :
    /// ce qui était fait avant est enregistré. Si un fichier partagé est touché et qu'une écriture échoue, le lot est
    /// annulé et la mémoire reprend l'état du disque.
    public func batch(_ work: () throws -> Void) throws {
        guard !batching else { return try work() }
        let before = data
        batching = true; batchDirty = false; batchShared = []; batchFiles = []
        var failure: Error?
        do { try work() } catch { failure = error }
        batching = false
        let pending = batchShared, files = batchFiles
        batchShared = []; batchFiles = []
        if pending.isEmpty {
            for f in files { BatchFile.apply(f) }
            if batchDirty { try save() }
        } else {
            try commitBatch(before: before, pending: pending, files: files)
        }
        if let failure { throw failure }
    }

    /// Action sur un fichier de pièce jointe : reportée à la fin de `batch`, abandonnée si le lot est annulé.
    func afterBatch(_ file: BatchFile) -> Bool {
        guard batching else { return false }
        batchFiles.append(file)
        return true
    }

    /// Modification qui n'a de sens qu'une fois écrite (mot de passe maître, clé de récupération) : si le fichier ne peut pas
    /// l'être, le coffre redevient comme avant et l'erreur remonte. Sinon elle serait écrite plus tard, sans qu'on le sache.
    func saveOrRevert(_ change: () throws -> Void) throws {
        let before = (data: data, wrap: wrap, kdf: kdfJSON, recovery: recovery, disk: disk)
        do { try change(); try writeChanges() }
        catch {
            data = before.data; wrap = before.wrap; kdfJSON = before.kdf; recovery = before.recovery; disk = before.disk
            throw error
        }
    }

    private func writeChanges() throws {
        try mergeDiskChanges()
        let updated = data["updated"]?.int64 ?? 0
        data["updated"] = .number(Double(max(Bytes.nowMs(), updated + 1)))
        try write()
    }

    @discardableResult
    private func write() throws -> Data {
        let file = try VaultFile.encrypt(Data(data.serialized().utf8), dek: dek, kdf: kdfJSON, wrap: wrap, recovery: recovery)
        try Vault.writeAtomic(file, to: url, backup: true)
        unsaved = nil
        hasPendingWrite = false
        synced()
        return file
    }

    /// À appeler régulièrement (toutes les 5 secondes) : fusionne les changements faits sur un autre appareil.
    @discardableResult
    public func syncFromDisk() throws -> Bool {
        let sharedChanged = syncShared()
        // Fichier illisible, étranger ou dans un autre état de Mode voyage : rien n'est écrit, on réessaiera.
        guard (try? mergeIfChangedOnDisk()) == true else { return sharedChanged }
        do { try write() }
        catch {
            hasPendingWrite = true
            guard Vault.keepsUnsaved else { throw error }
            unsaved = SaveErrors.explain(error, url: url)
        }
        return true
    }

    private func stamp() -> (date: Date, size: Int)? {
        guard let a = try? FileManager.default.attributesOfItem(atPath: url.path),
              let d = a[.modificationDate] as? Date, let s = a[.size] as? NSNumber else { return nil }
        return (d, s.intValue)
    }

    private func synced() {
        disk = stamp()
        seenUpdated = data["updated"]?.int64 ?? 0
        seenWrap = wrap.canonical()
        seenRecovery = recovery?.canonical() ?? ""
        travelConflict = false
        refusedSince = 0
        if seenChecked, !holdingSeen, let key = seenKey { Vault.seenStore?.put(key, seenUpdated) }
    }

    func mergeDiskChanges() throws {
        do { _ = try mergeIfChangedOnDisk() }
        catch { refusedWrites += 1; throw error }
    }

    /// Relit le fichier s'il a changé et le fusionne. Lance une erreur s'il ne peut pas être lu, appartient à un autre
    /// coffre ou n'est pas dans le même état de Mode voyage : l'écrire l'écraserait.
    private func mergeIfChangedOnDisk() throws -> Bool {
        var attempt = 1
        while true {
            guard let now = stamp() else { refusedSince = 0; return false }
            if let d = disk, d.date == now.date, d.size == now.size { refusedSince = 0; return false }
            do {
                let (file, remote) = try readDisk()
                refusedSince = 0
                return try mergeDisk(file, remote, now)
            } catch let e as WriteRefused where e.code == "UNREADABLE" || e.code == "SYNC_OTHER" {
                // Fichier en cours d'écriture par l'outil de synchronisation : quelques essais rapprochés.
                if attempt < 3 { Thread.sleep(forTimeInterval: 0.04 * Double(attempt)); attempt += 1; continue }
                if refusedSince == 0 { refusedSince = Bytes.nowMs() }
                throw e
            }
        }
    }

    /// Depuis quand le fichier reste illisible ou étranger (0 sinon).
    var refusedSince: Int64 = 0

    /// Vrai quand le fichier reste illisible ou étranger depuis au moins 30 secondes alors qu'une modification attend.
    public var writeBlocked: Bool { hasPendingWrite && refusedSince != 0 && Bytes.nowMs() - refusedSince >= 30_000 }

    /// Choix de l'utilisateur après `writeBlocked` : garde une copie du fichier illisible, puis écrit l'état de cet
    /// appareil. Si le fichier est redevenu lisible entre-temps, il est fusionné normalement.
    @discardableResult
    public func setAsideAndSave(folder: URL? = nil) throws -> URL? {
        do { try writeChanges(); return nil }
        catch let e as WriteRefused where e.code == "UNREADABLE" || e.code == "SYNC_OTHER" {}
        let seen = stamp()
        let bytes = try FileIO.read(url)
        let dir = folder ?? url.deletingLastPathComponent()
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let aside = Vault.freeFile(in: dir, name: url.lastPathComponent, fallback: "coffre", ext: "mis-de-cote")
        try bytes.write(to: aside, options: [.atomic])
        let previous = disk
        disk = seen
        do { try writeChanges() } catch { disk = previous; throw error }
        return aside
    }

    /// Contenu chiffré de l'état en mémoire, sans toucher au fichier du coffre.
    public func snapshot() throws -> Data {
        try VaultFile.encrypt(Data(data.serialized().utf8), dek: dek, kdf: kdfJSON, wrap: wrap, recovery: recovery)
    }

    private func mergeDisk(_ file: VaultFile, _ remote: JSON, _ now: (date: Date, size: Int)) throws -> Bool {
        guard Vault.travelKey(data) == Vault.travelKey(remote) else {
            travelConflict = true
            throw WriteRefused("TRAVEL_CONFLICT", L("Le Mode voyage a changé sur un autre appareil : asukey n'écrase pas ce fichier."))
        }
        let remoteNewer = (remote["updated"]?.int64 ?? 0) > seenUpdated
        let keysChanged = adoptKeys(file, remote: remote, remoteNewer: remoteNewer)
        let changed = Merge.merge(local: &data, remote: remote, remoteNewer: remoteNewer)
        disk = now
        return changed || keysChanged
    }

    private func readDisk() throws -> (VaultFile, JSON) {
        let unreadable = WriteRefused("UNREADABLE", L("Le fichier du coffre a changé et ne peut pas être lu : asukey ne l'écrase pas."))
        guard let bytes = try? FileIO.read(url), let file = try? VaultFile.parse(bytes) else { throw unreadable }
        guard let plain = try? file.decrypt(dataKey: dek) else {
            throw WriteRefused("SYNC_OTHER", L("Un autre coffre a pris la place de ce fichier : asukey ne l'écrase pas."))
        }
        guard let remote = try? JSON.parse(plain), remote.object != nil else { throw unreadable }
        return (file, remote)
    }

    // MARK: Synchronisation directe (1.0.2)

    /// Clé qui prouve à un autre appareil que celui-ci a le même coffre ouvert. Voir DirectChannel.
    var directKey: Data { DirectChannel.syncKey(dek) }

    /// Le coffre chiffré tel qu'il est maintenant, même si son fichier attend d'être écrit, et l'empreinte de ses dates.
    func directSnapshot() throws -> (file: Data, digest: String) {
        _ = try? mergeIfChangedOnDisk() // l'état en mémoire reste bon à envoyer
        return (try VaultFile.encrypt(Data(data.serialized().utf8), dek: dek, kdf: kdfJSON, wrap: wrap, recovery: recovery), directDigest())
    }

    /// Fusionne un exemplaire reçu directement d'un autre appareil, puis enregistre si des données ont changé (MergeFrom sous
    /// Windows). Mode voyage changé là-bas : refusé, pour n'écraser aucun des deux états.
    func mergeDirect(_ bytes: Data) throws -> Bool {
        let local = try mergeIfChangedOnDisk()
        let file = try VaultFile.parse(bytes)
        guard let plain = try? file.decrypt(dataKey: dek) else { throw VaultError("SYNC_OTHER", L("L'autre appareil a un autre coffre.")) }
        guard let remote = try? JSON.parse(plain), remote.object != nil else { throw VaultError("FORMAT") }
        let newer = (remote["updated"]?.int64 ?? 0) > seenUpdated
        if newer && Vault.travelKey(data) != Vault.travelKey(remote) {
            throw VaultError("TRAVEL_CONFLICT", L("Le Mode voyage a changé sur l'autre appareil : la synchronisation directe attend qu'il soit dans le même état ici."))
        }
        let keys = adoptKeys(file, remote: remote, remoteNewer: newer)
        guard Merge.merge(local: &data, remote: remote, remoteNewer: newer) || keys || local else { return false }
        do { try write() }
        catch {
            hasPendingWrite = true
            guard Vault.keepsUnsaved else { throw error }
            unsaved = SaveErrors.explain(error, url: url)
        }
        return true
    }

    private static func travelKey(_ j: JSON) -> String? {
        guard let t = j["travel"], t != .null else { return nil }
        return t["archiveId"]?.string ?? ""
    }

    /// Mot de passe ou kit d'urgence changé sur l'autre appareil : on adopte sa nouvelle enveloppe au lieu de l'écraser.
    /// Seulement si le fichier est plus récent : une ancienne copie (ancien mot de passe) ne remplace jamais
    /// l'enveloppe actuelle (0.1.5).
    private func adoptKeys(_ file: VaultFile, remote: JSON, remoteNewer: Bool) -> Bool {
        var retired: [String] = []
        for id in Vault.retiredRecovery(remote) + Vault.retiredRecovery(data) where !retired.contains(id) { retired.append(id) }
        if !retired.isEmpty { data["retiredRecovery"] = .array(retired.suffix(20).map { .string($0) }) }
        guard remoteNewer else { return false }
        var changed = false
        if file.wrap.canonical() != seenWrap && wrap.canonical() == seenWrap {
            wrap = file.wrap; kdfJSON = file.raw["kdf"]!; changed = true
        }
        guard (recovery?.canonical() ?? "") == seenRecovery else { return changed }
        guard let r = file.recovery, r.object != nil else { return changed || recovery != nil }
        guard r.canonical() != seenRecovery else { return changed }
        // Clé déjà remplacée, ou venue d'un appareil qui n'a pas vu la dernière création : la clé actuelle est réécrite.
        let mine = Vault.lastRecoverySetup(data)
        let audit = remote["audit"]?.array ?? []
        let trimmed = audit.count >= 2000 && (audit.compactMap { $0["t"]?.int64 }.min() ?? 0) > mine
        guard let id = r["salt"]?.string, !id.isEmpty, !retired.contains(id), trimmed || Vault.lastRecoverySetup(remote) >= mine else {
            return changed || recovery != nil
        }
        retireRecovery()
        recovery = r
        return true
    }

    private static func retiredRecovery(_ j: JSON) -> [String] {
        (j["retiredRecovery"]?.array ?? []).compactMap { $0.string }.filter { !$0.isEmpty }
    }

    private static func lastRecoverySetup(_ j: JSON) -> Int64 {
        (j["audit"]?.array ?? []).filter { $0["a"]?.string == "recovery_setup" }.compactMap { $0["t"]?.int64 }.max() ?? 0
    }

    /// Retient la clé de récupération actuelle comme remplacée.
    func retireRecovery() {
        guard let id = recovery?["salt"]?.string, !id.isEmpty else { return }
        let list = Vault.retiredRecovery(data).filter { $0 != id } + [id]
        data["retiredRecovery"] = .array(list.suffix(20).map { .string($0) })
    }

    /// Choix de l'utilisateur après un `travelConflict` : reprend l'état du fichier tel quel.
    public func adoptDisk() throws {
        let (file, remote) = try readDisk()
        _ = adoptKeys(file, remote: remote, remoteNewer: (remote["updated"]?.int64 ?? 0) > seenUpdated)
        let retired = data["retiredRecovery"]
        data = remote
        if let retired { data["retiredRecovery"] = retired }
        shared.removeAll()
        loadShared()
        unsaved = nil
        hasPendingWrite = false
        synced()
    }

    /// Autre choix après un `travelConflict` : garde l'état de cet appareil et l'écrit à la place du fichier.
    public func keepOverTravelConflict() throws {
        guard travelConflict else { return }
        let (file, remote) = try readDisk()
        let remoteUpdated = remote["updated"]?.int64 ?? 0
        _ = adoptKeys(file, remote: remote, remoteNewer: remoteUpdated > seenUpdated)
        data["updated"] = .number(Double(max(data["updated"]?.int64 ?? 0, remoteUpdated)))
        let previous = disk
        disk = stamp()
        do { try writeChanges() } catch { disk = previous; throw error }
    }

    // MARK: Coffres partagés (SharedVaults.cs)

    public final class SharedVault {
        public let id: String
        public internal(set) var url: URL?
        public internal(set) var state: SharedState?
        /// ok, missing, revoked, invalid
        public internal(set) var status = "missing"
        var stamp: (date: Date, size: Int)?
        var rechecked: Int64 = 0
        init(id: String) { self.id = id }
    }

    var me: ShareIdentity? { ShareIdentity(data["identity"]) }

    /// Modifie directement les données du coffre (extensions de ce module) ; l'appelant enregistre ensuite.
    func edit(_ change: (inout JSON) throws -> Void) rethrows { try change(&data) }

    /// Clé des données (Mode voyage, clé de récupération) : reste en mémoire, jamais écrite en clair.
    var dataKey: [UInt8] { dek }

    func setRecovery(_ block: JSON) { recovery = block }
    public var hasRecovery: Bool { recovery != nil }
    func clearRecovery() { recovery = nil }

    /// Nouveau mot de passe maître. La clé des données ne change pas : le fichier reste lisible par les autres appareils
    /// une fois le nouveau mot de passe saisi. `dropSecretKey` retire l'exigence de clé secrète (copie d'urgence).
    public func changeMasterPassword(_ password: String, secretKey: String? = nil, dropSecretKey: Bool = false) throws {
        try changeMasterPassword(try MasterKey.derive(password), secretKey: secretKey, dropSecretKey: dropSecretKey)
    }

    /// Applique une clé déjà dérivée (MasterKey.prepare), sur le fil qui utilise ce coffre.
    public func changeMasterPassword(_ key: MasterKey, secretKey: String? = nil, dropSecretKey: Bool = false) throws {
        let saltB64 = key.saltB64, kdf = key.kdf
        var kek = key.take()
        defer { Bytes.wipe(&kek) }
        guard !kek.isEmpty else { throw VaultError("KEY", L("Clé déjà utilisée")) }
        var newWrap: JSON
        if !dropSecretKey, let skId = wrap["sk"]?.string {
            guard let sk = secretKey else { throw VaultError("SECRET_KEY", L("Ce coffre demande aussi la clé secrète")) }
            var combined = try SecretKey.combine(passwordKey: kek, secretKey: sk)
            defer { Bytes.wipe(&combined) }
            newWrap = try VaultFile.wrapDek(dek, kek: combined, saltB64: saltB64)
            newWrap["sk"] = .string(skId)
        } else {
            newWrap = try VaultFile.wrapDek(dek, kek: kek, saltB64: saltB64)
        }
        try saveOrRevert {
            wrap = newWrap
            kdfJSON = kdf.json(saltB64: saltB64)
            audit("password_change")
        }
    }

    /// Historique des envois sécurisés, sans les secrets (comme Sends côté Windows).
    public func recordSend(itemId: String, title: String, recipients: [String]) throws {
        var sends = data["sends"]?.array ?? []
        sends.append(.object([
            "id": .string(Bytes.newId()), "itemId": .string(itemId), "title": .string(title),
            "recipients": .array(recipients.filter { !$0.isEmpty }.map { .string($0) }),
            "created": .number(Double(Bytes.nowMs())),
        ]))
        data["sends"] = .array(Array(sends.suffix(200)))
        audit("send", id: itemId, title: title)
        try save()
    }

    /// Copie ouverte par un accès d'urgence : identité, kit et coffres partagés du propriétaire retirés, puis nouveau mot de passe.
    public func adoptEmergencyCopy(newPassword: String, owner: String) throws {
        data["emergency"] = nil
        data["tombs"] = nil
        data["identity"] = nil
        data["vaults"] = .array((data["vaults"]?.array ?? []).filter { $0["share"] == nil || $0["share"] == .null })
        shared.removeAll()
        clearRecovery()
        audit("emergency_open", detail: owner)
        try changeMasterPassword(newPassword, dropSecretKey: true)
    }

    /// Ajoute un coffre partagé déjà déchiffré (création ou adhésion).
    func registerShared(_ vaultId: String, url: URL, state: SharedState) {
        let sv = shared[vaultId] ?? SharedVault(id: vaultId)
        sv.url = url; sv.state = state; sv.status = "ok"; sv.stamp = fileStamp(url)
        shared[vaultId] = sv
        Vault.sharedLocations?.set(vaultId, url.path)
    }

    /// Oublie un coffre partagé sur cet appareil (sans toucher au fichier).
    func forgetShared(_ vaultId: String) { shared[vaultId] = nil }

    /// Remplace l'état d'un coffre partagé puis écrit son fichier (membres, nom du coffre).
    func updateShared(_ vaultId: String, _ change: (inout SharedState) throws -> Void) throws {
        guard let sv = shared[vaultId], var st = sv.state, sv.status == "ok" else { throw ShareError("READ_ONLY") }
        try change(&st)
        try writeSharedOrRevert(sv, st)
        batchShared.removeAll { $0.sv === sv }
    }

    func isShared(_ vaultId: String) -> Bool {
        (data["vaults"]?.array ?? []).contains { $0["id"]?.string == vaultId && $0["share"] != nil && $0["share"] != .null }
    }

    func shareRef(_ vaultId: String) -> JSON? {
        (data["vaults"]?.array ?? []).first { $0["id"]?.string == vaultId }?["share"]
    }

    private func pin(_ vaultId: String) -> ShareCrypto.Pin {
        let r = shareRef(vaultId)
        return ShareCrypto.Pin(ownerSpub: r?["ownerSpub"]?.string, rev: r?["rev"]?.int ?? 0, key: r?["key"]?.string, keyId: r?["keyId"]?.string)
    }

    /// Éléments des coffres partagés lisibles (copies : les modifier passe par upsert).
    private var sharedItems: [Item] {
        let favs = Set((data["sharedFavs"]?.array ?? []).compactMap { $0.string })
        var out: [Item] = []
        for (vid, sv) in shared where sv.status == "ok" {
            for j in sv.state?.payload["items"]?.array ?? [] {
                var it = Item(json: j)
                it.json["vaultId"] = .string(vid)
                it.fav = favs.contains(it.id)
                out.append(it)
            }
        }
        return out
    }

    /// `searchAgain` : reparcourt les dossiers même pour un coffre cherché sans succès il y a peu.
    func loadShared(searchAgain: Bool = false) {
        let fm = FileManager.default
        var refs: [SharedVault] = []
        var missing: [SharedVault] = []
        for ref in data["vaults"]?.array ?? [] {
            guard let id = ref["id"]?.string, ref["share"] != nil, ref["share"] != .null else { continue }
            let sv = shared[id] ?? SharedVault(id: id)
            shared[id] = sv
            refs.append(sv)
            if sv.url == nil || !fm.fileExists(atPath: sv.url!.path) {
                sv.url = knownShared(id)
                if sv.url == nil { missing.append(sv) }
            }
        }
        if !missing.isEmpty { locateShared(missing, searchAgain: searchAgain) }
        for sv in refs { _ = loadOne(sv) }
    }

    /// Choisit à la main le fichier .coffre-partage d'un coffre partagé (introuvable automatiquement sur ce Mac).
    public func setSharedFile(_ vaultId: String, url: URL) throws {
        guard let me else { throw ShareError("INVALID") }
        let text = try FileIO.text(url)
        guard ShareCrypto.vaultId(ofFile: text) == vaultId else {
            throw VaultError("SHARE_FILE", L("Ce fichier n'est pas celui de ce coffre partagé"))
        }
        _ = try ShareCrypto.decode(text, me: me, pin: pin(vaultId))
        Vault.sharedLocations?.set(vaultId, url.path)
        let sv = shared[vaultId] ?? SharedVault(id: vaultId)
        shared[vaultId] = sv
        sv.url = url
        sv.stamp = nil
        _ = loadOne(sv)
    }

    /// Emplacement retenu sur ce Mac, sinon chemin enregistré.
    private func knownShared(_ vaultId: String) -> URL? {
        let fm = FileManager.default
        if let p = Vault.sharedLocations?.get(vaultId), fm.fileExists(atPath: p) { return URL(fileURLWithPath: p) }
        let stored = shareRef(vaultId)?["path"]?.string ?? ""
        if stored.hasPrefix("/"), fm.fileExists(atPath: stored) { return URL(fileURLWithPath: stored) }
        return nil
    }

    /// Cherche les fichiers partagés : même nom de fichier (ou même coffre) dans le dossier du coffre principal,
    /// iCloud Drive et les dossiers OneDrive, Dropbox, Google Drive et pCloud (~/Library/CloudStorage).
    /// Sur Mac, le parcours est borné et un coffre introuvable n'est pas recherché à chaque ouverture.
    private func locateShared(_ missing: [SharedVault], searchAgain: Bool) {
        let fm = FileManager.default
        let folder = url.deletingLastPathComponent()
        var roots = [folder, folder.deletingLastPathComponent()]
        #if os(macOS)
        let limit: SharedFileSearch.Limit? = SharedFileSearch.macLimit
        let remember = Vault.sharedLocations != nil
        let wanted = remember && !searchAgain
            ? missing.filter { !SharedSearchMemory.shared.recentlyMissed(folder.path + "|" + $0.id) }
            : missing
        if wanted.isEmpty { return }
        let home = fm.homeDirectoryForCurrentUser
        roots.append(home.appendingPathComponent("Library/Mobile Documents/com~apple~CloudDocs"))
        let cloud = home.appendingPathComponent("Library/CloudStorage")
        roots += ((try? fm.contentsOfDirectory(at: cloud, includingPropertiesForKeys: nil)) ?? [])
        #else
        let limit: SharedFileSearch.Limit? = nil
        let remember = false
        let wanted = missing
        #endif
        var search = SharedFileSearch(roots: roots, limit: limit)
        for sv in wanted {
            let stored = shareRef(sv.id)?["path"]?.string ?? ""
            let name = stored.split(whereSeparator: { $0 == "\\" || $0 == "/" }).last.map(String.init) ?? ""
            let f = search.find(sv.id, name: name)
            if let f {
                Vault.sharedLocations?.set(sv.id, f.path)
                sv.url = f
            }
            if remember { SharedSearchMemory.shared.record(folder.path + "|" + sv.id, found: f != nil) }
        }
    }

    func fileStamp(_ u: URL) -> (date: Date, size: Int)? {
        guard let a = try? FileManager.default.attributesOfItem(atPath: u.path),
              let d = a[.modificationDate] as? Date, let s = a[.size] as? NSNumber else { return nil }
        return (d, s.intValue)
    }

    /// État à jour d'un coffre partagé avant d'arrêter le partage. Un fichier présent mais illisible est refusé.
    func refreshedShared(_ sv: SharedVault) throws -> SharedState {
        _ = loadOne(sv)
        guard let st = sv.state else { throw ShareError("NOT_OWNER") }
        if sv.status != "ok", let u = sv.url, FileManager.default.fileExists(atPath: u.path) {
            throw WriteRefused("SHARED_INVALID", L("Le fichier du coffre partagé ne peut pas être lu : asukey ne l'écrase pas."))
        }
        return st
    }

    /// Relit un fichier partagé ; vrai si ses éléments ont changé.
    private func loadOne(_ sv: SharedVault) -> Bool {
        guard let u = sv.url, FileManager.default.fileExists(atPath: u.path) else { sv.status = "missing"; return false }
        guard let me else { sv.status = "invalid"; return false }
        let before = sv.state?.payload["items"]
        do {
            var st = try ShareCrypto.decode(try FileIO.text(u), me: me, pin: pin(sv.id))
            if let cur = sv.state { st.payload = ShareCrypto.merge(st.payload, cur.payload) }
            sv.state = st
            sv.status = "ok"
            updatePin(sv.id, st)
            adoptLegacyAttachments(sv.id, items: st.payload["items"]?.array ?? [])
        } catch let e as ShareError {
            sv.status = e.code == "REVOKED" ? "revoked" : "invalid"
            if e.code == "REVOKED" { sv.state = nil }
        } catch {
            sv.status = "missing"
        }
        sv.stamp = fileStamp(u)
        return before != nil && before != sv.state?.payload["items"]
    }

    /// Retient la révision, la clé et le rôle vus (protection contre une ancienne copie), et le nom du coffre.
    private func updatePin(_ vaultId: String, _ st: SharedState) {
        var vaults = data["vaults"]?.array ?? []
        guard let i = vaults.firstIndex(where: { $0["id"]?.string == vaultId }), var share = vaults[i]["share"] else { return }
        share["rev"] = .number(Double(st.rev)); share["keyId"] = .string(st.keyId)
        share["key"] = .string(Bytes.base64(st.key)); share["role"] = .string(st.role)
        vaults[i]["share"] = share
        if let n = st.payload["meta"]?["name"]?.string { vaults[i]["name"] = .string(n) }
        if let c = st.payload["meta"]?["color"]?.string { vaults[i]["color"] = .string(c) }
        data["vaults"] = .array(vaults)
    }

    private func putShared(_ vaultId: String, _ item: JSON) throws {
        guard let sv = shared[vaultId], var st = sv.state, sv.status == "ok", st.role != "viewer" else { throw ShareError("READ_ONLY") }
        var item = item
        // Retour dans un coffre partagé quitté auparavant : daté après la tombe, sinon la fusion l'efface.
        if let id = item["id"]?.string, let t = st.payload["tombs"]?[id]?.int64, t >= (item["updated"]?.int64 ?? 0) {
            item["updated"] = .number(Double(t + 1))
        }
        var items = st.payload["items"]?.array ?? []
        if let i = items.firstIndex(where: { $0["id"]?.string == item["id"]?.string }) { items[i] = item } else { items.append(item) }
        st.payload["items"] = .array(items)
        try storeShared(sv, st)
    }

    private func removeShared(_ vaultId: String, _ itemId: String) throws {
        guard let sv = shared[vaultId], var st = sv.state, sv.status == "ok", st.role != "viewer" else { throw ShareError("READ_ONLY") }
        let items = st.payload["items"]?.array ?? []
        let was = items.first { $0["id"]?.string == itemId }?["updated"]?.int64 ?? 0
        st.payload["items"] = .array(items.filter { $0["id"]?.string != itemId })
        var tombs = st.payload["tombs"]?.object ?? [:]
        tombs[itemId] = .number(Double(max(Bytes.nowMs(), was)))
        st.payload["tombs"] = .object(tombs)
        try storeShared(sv, st)
    }

    /// Garde le nouvel état d'un coffre partagé et l'écrit, ou attend la fin de `batch`.
    private func storeShared(_ sv: SharedVault, _ st: SharedState) throws {
        guard batching, let before = sv.state else {
            try writeSharedOrRevert(sv, st)
            return
        }
        guard me != nil, sv.url != nil else { throw ShareError("READ_ONLY") }
        if !batchShared.contains(where: { $0.sv === sv }) { batchShared.append((sv, before, sv.stamp)) }
        sv.state = st
    }

    /// Écrit le nouvel état d'un coffre partagé ; en cas d'échec, l'état d'avant revient et l'erreur remonte.
    private func writeSharedOrRevert(_ sv: SharedVault, _ st: SharedState) throws {
        let before = sv.state, stampBefore = sv.stamp
        sv.state = st
        do { try writeShared(sv) }
        catch {
            if let before { restoreShared((sv, before, stampBefore)) }
            throw error
        }
    }

    private typealias PendingShared = (sv: SharedVault, before: SharedState, stamp: (date: Date, size: Int)?)

    /// Un fichier touché par un lot : le coffre principal (`shared` nil) ou un coffre partagé.
    private struct BatchTarget {
        var shared: PendingShared?
        var final: JSON
        var outgoing: [JSON] = []
        var incoming = false
        var beforeTombs: [String: JSON] = [:]

        /// Contenu final qui garde encore les éléments partis ailleurs.
        var holding: JSON {
            var j = final
            j["items"] = .array((j["items"]?.array ?? []) + outgoing)
            var tombs = j["tombs"]?.object ?? [:]
            for it in outgoing {
                guard let id = it["id"]?.string else { continue }
                tombs[id] = beforeTombs[id]
            }
            if j["tombs"] != nil || !tombs.isEmpty { j["tombs"] = .object(tombs) }
            return j
        }
    }

    private static func ids(_ j: JSON) -> [String: JSON] {
        var out: [String: JSON] = [:]
        for it in j["items"]?.array ?? [] { if let id = it["id"]?.string, out[id] == nil { out[id] = it } }
        return out
    }

    /// Écrit un lot qui touche des coffres partagés. Un élément déplacé est d'abord écrit dans son nouveau fichier, puis
    /// retiré de l'ancien : un arrêt entre deux écritures le laisse au moins à un endroit. Si une écriture échoue, celles
    /// déjà faites sont défaites dans l'ordre inverse et la mémoire reprend ce que le disque contient.
    private func commitBatch(before: JSON, pending: [PendingShared], files: [BatchFile]) throws {
        let mainBytes = try? FileIO.read(url)
        let mainBefore = (disk: disk, seenUpdated: seenUpdated, seenWrap: seenWrap, unsaved: unsaved, wrap: wrap, kdf: kdfJSON, recovery: recovery)
        let seenBefore = (recovery: seenRecovery, pending: hasPendingWrite)

        // Fusion avec le disque et contrôle des droits, avant toute écriture.
        var targets: [BatchTarget] = []
        var states: [String: SharedState] = [:]
        do {
            guard let me else { throw ShareError("READ_ONLY") }
            for p in pending {
                let st = try mergeShared(p.sv)
                guard let w = st.members.first(where: { $0["id"]?.string == me.id }), w["role"]?.string != "viewer" else { throw ShareError("READ_ONLY") }
                states[p.sv.id] = st
                targets.append(BatchTarget(shared: p, final: st.payload, beforeTombs: p.before.payload["tombs"]?.object ?? [:]))
            }
            // Changements venus d'un autre appareil, repris avant de calculer l'ordre des écritures.
            try mergeDiskChanges()
        } catch {
            data = before
            for p in pending { restoreShared(p) }
            throw error
        }
        // Le coffre principal en dernier : il retient la révision des fichiers partagés.
        targets.append(BatchTarget(shared: nil, final: data, beforeTombs: before["tombs"]?.object ?? [:]))

        let olds = pending.map { Vault.ids($0.before.payload) } + [Vault.ids(before)]
        let news = targets.map { Vault.ids($0.final) }
        var owner: [String: Int] = [:]
        for (i, items) in news.enumerated() { for id in items.keys { owner[id] = i } }
        for (i, items) in olds.enumerated() {
            for (id, it) in items where news[i][id] == nil {
                guard let to = owner[id], to != i else { continue }
                targets[i].outgoing.append(it)
                targets[to].incoming = true
            }
        }

        // Pièces jointes copiées d'abord à leur nouvel emplacement ; l'ancien n'est effacé qu'à la fin.
        let copies = BatchFile.stage(files)

        var journal: [(url: URL, previous: Data?, written: Data)] = []
        // Le contenu d'avant est lu avant la fusion : s'il change avant l'écriture, on s'arrête au lieu de l'écraser.
        func unchanged(_ u: URL, _ previous: Data?) throws {
            guard (try? FileIO.read(u)) == previous else { throw VaultError("CHANGED", L("Le fichier a été modifié ailleurs pendant l'enregistrement. Réessaie.")) }
        }
        func putMain() throws {
            let previous = try? FileIO.read(url)
            try mergeDiskChanges()
            let updated = data["updated"]?.int64 ?? 0
            data["updated"] = .number(Double(max(Bytes.nowMs(), updated + 1)))
            try unchanged(url, previous)
            let written = try write()
            journal.append((url, previous, written))
        }
        func put(_ t: BatchTarget, _ content: JSON) throws {
            if let p = t.shared, var st = states[p.sv.id], let u = p.sv.url {
                let previous = try? FileIO.read(u)
                st.payload = content
                p.sv.state = st
                let w = try prepareShared(p.sv)
                try unchanged(u, previous)
                try commitShared(p.sv, w)
                journal.append((u, previous, w.bytes))
                states[p.sv.id] = w.state
            } else {
                var d = content
                d["vaults"] = data["vaults"]
                if journal.contains(where: { $0.url == url }) {
                    // Seconde écriture : on retire seulement les éléments gardés le temps du déplacement.
                    _ = try mergeIfChangedOnDisk()
                    d = data
                    let gone = Set(t.outgoing.compactMap { $0["id"]?.string })
                    d["items"] = .array((d["items"]?.array ?? []).filter { !gone.contains($0["id"]?.string ?? "") })
                    var tombs = d["tombs"]?.object ?? [:]
                    for id in gone { tombs[id] = content["tombs"]?[id] }
                    d["tombs"] = .object(tombs)
                }
                data = d
                try putMain()
            }
        }

        holdingSeen = true
        defer { holdingSeen = false }
        do {
            // D'abord les fichiers qui reçoivent des éléments, en gardant ceux qui les quittent.
            var mainWritten: JSON?
            for t in targets where t.incoming {
                try put(t, t.outgoing.isEmpty ? t.final : t.holding)
                if t.shared == nil { mainWritten = data["vaults"] }
            }
            for t in targets where !t.incoming || !t.outgoing.isEmpty {
                try put(t, t.final)
                if t.shared == nil { mainWritten = data["vaults"] }
            }
            if mainWritten != data["vaults"] { try putMain() }
        } catch {
            var undone = true
            for j in journal.reversed() {
                guard let previous = j.previous, (try? FileIO.read(j.url)) == j.written,
                      (try? Vault.writeAtomic(previous, to: j.url, backup: false)) != nil else { undone = false; break }
            }
            if undone { BatchFile.unstage(copies) }
            data = before
            disk = mainBefore.disk; seenUpdated = mainBefore.seenUpdated; seenWrap = mainBefore.seenWrap
            unsaved = mainBefore.unsaved; wrap = mainBefore.wrap; kdfJSON = mainBefore.kdf; recovery = mainBefore.recovery
            seenRecovery = seenBefore.recovery; hasPendingWrite = seenBefore.pending
            holdingSeen = false
            reloadMainFromDisk(original: mainBytes)
            for p in pending { restoreShared(p) }
            throw error
        }
        holdingSeen = false
        synced()
        BatchFile.finish(files)
    }

    /// Reprend le contenu du coffre principal tel qu'il est sur le disque.
    private func reloadMainFromDisk(original: Data?) {
        guard let now = stamp(), let bytes = try? FileIO.read(url) else { return }
        if bytes == original { if disk != nil { disk = now }; return }
        guard let file = try? VaultFile.parse(bytes), let plain = try? file.decrypt(dataKey: dek),
              let remote = try? JSON.parse(plain) else { return }
        if hasPendingWrite || Vault.travelKey(data) != Vault.travelKey(remote) {
            // Des modifications attendaient déjà d'être enregistrées : on les garde.
            _ = try? mergeIfChangedOnDisk()
            return
        }
        _ = adoptKeys(file, remote: remote, remoteNewer: (remote["updated"]?.int64 ?? 0) > seenUpdated)
        let retired = data["retiredRecovery"]
        data = remote
        if let retired { data["retiredRecovery"] = retired }
        synced()
    }

    /// Abandonne les modifications d'un lot : l'état d'avant, fusionné avec ce que le disque contient.
    private func restoreShared(_ p: PendingShared) {
        let sv = p.sv
        sv.stamp = p.stamp
        guard sv.status != "revoked" else { return }
        sv.state = p.before
        guard sv.status == "ok", let me, let u = sv.url, let text = try? FileIO.text(u),
              let disk = try? ShareCrypto.decode(text, me: me, pin: pin(sv.id)) else { return }
        var st = p.before
        st.payload = ShareCrypto.merge(disk.payload, st.payload)
        if disk.rev >= st.rev { st.owner = disk.owner; st.access = disk.access; st.accessSig = disk.accessSig; st.key = disk.key }
        st.role = disk.role
        sv.state = st
        sv.stamp = fileStamp(u)
        updatePin(sv.id, st)
    }

    /// Écrit le fichier partagé après avoir fusionné ce qu'un autre membre y a écrit entre-temps (Write côté Windows).
    func writeShared(_ sv: SharedVault) throws {
        try commitShared(sv, try prepareShared(sv))
    }

    private struct SharedWrite {
        let url: URL
        let state: SharedState
        let bytes: Data
    }

    private func mergeShared(_ sv: SharedVault) throws -> SharedState {
        guard let me, let u = sv.url, var st = sv.state else { throw ShareError("READ_ONLY") }
        var attempt = 1
        var read: Result<SharedState, Error>
        while true {
            read = Result { try ShareCrypto.decode(try FileIO.text(u), me: me, pin: pin(sv.id)) }
            guard attempt < 3, case .failure(let e) = read, (e as? ShareError).map({ $0.code == "FORMAT" }) ?? true else { break }
            Thread.sleep(forTimeInterval: 0.04 * Double(attempt))
            attempt += 1
        }
        do {
            let disk = try read.get()
            guard disk.vaultId == sv.id else { throw ShareError("INVALID") }
            st.payload = ShareCrypto.merge(disk.payload, st.payload)
            if disk.rev >= st.rev { st.owner = disk.owner; st.access = disk.access; st.accessSig = disk.accessSig; st.key = disk.key }
            st.role = disk.role
        } catch let e as ShareError where e.code == "REVOKED" {
            sv.status = "revoked"; sv.state = nil
            throw e
        } catch let e as ShareError where e.code != "ROLLBACK" {
            sv.status = "invalid"
            sv.stamp = fileStamp(u)
            throw e
        } catch let e as ShareError where e.code == "ROLLBACK" {
            // Le fichier sur le disque est plus ancien que la version déjà vue ; on le remplace.
        }
        sv.state = st
        if st.role == "viewer" { throw ShareError("READ_ONLY") }
        return st
    }

    private func prepareShared(_ sv: SharedVault) throws -> SharedWrite {
        let st = try mergeShared(sv)
        guard let me, let u = sv.url else { throw ShareError("READ_ONLY") }
        return SharedWrite(url: u, state: st, bytes: Data(try ShareCrypto.encode(st, me: me).utf8))
    }

    private func commitShared(_ sv: SharedVault, _ w: SharedWrite) throws {
        try Vault.writeAtomic(w.bytes, to: w.url, backup: false)
        sv.stamp = fileStamp(w.url)
        sv.status = "ok"
        updatePin(sv.id, w.state)
    }

    /// Relit les fichiers partagés modifiés par les autres membres ; vrai si des éléments ont changé.
    private func syncShared() -> Bool {
        var changed = false
        for sv in shared.values {
            if sv.url == nil || sv.status == "missing" {
                if let u = locateCached(sv.id) { sv.url = u } else if sv.url == nil { continue }
            }
            guard let u = sv.url, let now = fileStamp(u) else { continue }
            if let s = sv.stamp, s.date == now.date, s.size == now.size {
                // Une lecture ratée un instant ne bloque pas le coffre partagé jusqu'à sa prochaine modification.
                let recheck = sv.status == "invalid" && Bytes.nowMs() - sv.rechecked > 60_000
                guard sv.status == "missing" || recheck else { continue }
                if recheck { sv.rechecked = Bytes.nowMs() }
            }
            let wasOk = sv.status == "ok"
            if loadOne(sv) || (sv.status == "ok") != wasOk { changed = true }
        }
        return changed
    }

    /// Emplacement déjà connu sur ce Mac (sans nouvelle recherche dans les dossiers toutes les 5 secondes).
    private func locateCached(_ vaultId: String) -> URL? {
        guard let p = Vault.sharedLocations?.get(vaultId), FileManager.default.fileExists(atPath: p) else { return nil }
        return URL(fileURLWithPath: p)
    }

    static func writeAtomic(_ data: Data, to url: URL, backup: Bool) throws {
        let fm = FileManager.default
        // Sur iPhone, le dossier d'un fichier choisi dans Fichiers peut être invisible pour asukey : on ne crée le
        // dossier que si c'est possible, l'écriture elle-même dira si le fichier est inaccessible.
        if !fm.fileExists(atPath: url.deletingLastPathComponent().path) {
            try? fm.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        }
        if backup && FileIO.backups && fm.fileExists(atPath: url.path) {
            let bak = url.appendingPathExtension("bak")
            try? fm.removeItem(at: bak)
            try? fm.copyItem(at: url, to: bak)
        }
        try FileIO.write(data, url)
    }
}

/// Lecture et écriture des fichiers de coffre. Sur iPhone, l'application les remplace par des accès coordonnés
/// (NSFileCoordinator) : le fichier est téléchargé depuis OneDrive, Dropbox ou iCloud Drive avant d'être lu,
/// et l'outil de synchronisation est prévenu quand il est réécrit.
public enum FileIO {
    nonisolated(unsafe) public static var read: (URL) throws -> Data = { try Data(contentsOf: $0) }
    nonisolated(unsafe) public static var write: (Data, URL) throws -> Void = { data, url in try data.write(to: url, options: [.atomic]) }
    /// Copie « .bak » à côté du coffre avant chaque écriture (désactivée sur iPhone : dossier d'un autre fournisseur).
    nonisolated(unsafe) public static var backups = true

    static func text(_ url: URL) throws -> String {
        guard let s = String(data: try read(url), encoding: .utf8) else { throw ShareError("FORMAT") }
        return s
    }
}

/// Écriture refusée pour ne pas écraser un fichier illisible, étranger ou dans un autre état de Mode voyage.
public struct WriteRefused: Error, LocalizedError, Equatable {
    public let code: String
    public let message: String
    init(_ code: String, _ message: String) { self.code = code; self.message = message }
    public var errorDescription: String? { message }
}

/// Erreurs d'écriture dites en clair (1.0.1), comme SaveErrors.cs sous Windows.
public enum SaveErrors {
    public static func explain(_ error: Error, url: URL) -> String {
        if let r = error as? WriteRefused { return r.message }
        var codes: [(domain: String, code: Int)] = []
        var next: NSError? = error as NSError
        while let e = next, codes.count < 5 { codes.append((e.domain, e.code)); next = e.userInfo[NSUnderlyingErrorKey] as? NSError }
        func has(_ cocoa: [Int], _ posix: [Int32]) -> Bool {
            codes.contains { $0.domain == NSCocoaErrorDomain ? cocoa.contains($0.code) : $0.domain == NSPOSIXErrorDomain && posix.contains(Int32($0.code)) }
        }
        if has([640], [ENOSPC, EDQUOT]) { return L("Il n'y a plus de place sur le disque.") }
        if !FileManager.default.fileExists(atPath: url.deletingLastPathComponent().path) || has([4, 260], [ENOENT]) {
            return L("Le dossier du coffre est introuvable. Rebranche le disque ou vérifie ton dossier synchronisé.")
        }
        if has([513, 642], [EACCES, EPERM, EROFS]) { return L("L'accès au fichier est refusé. Vérifie qu'il n'est pas en lecture seule.") }
        return error.localizedDescription
    }
}

/// Dernière version vue de chaque coffre sur cet appareil (date « updated » des données, en ms).
public protocol VaultSeenStore: AnyObject {
    func get(_ vaultKey: String) -> Int64
    /// Retient `updated` s'il est plus récent que la valeur connue.
    func put(_ vaultKey: String, _ updated: Int64)
    /// Oublie ce coffre : une sauvegarde plus ancienne vient d'être restaurée volontairement.
    func forget(_ vaultKey: String)
}

public extension VaultSeenStore {
    func forget(_ vaultKey: String) {}
}

/// Le fichier est plus ancien que la dernière version de ce coffre vue sur cet appareil.
public struct VaultRollbackError: Error, LocalizedError {
    public let fileUpdated: Int64
    public let lastSeen: Int64
    public var errorDescription: String? { L("Ce fichier est une version plus ancienne du coffre que celle déjà vue sur cet appareil") }
}

/// Magasin en mémoire (tests).
public final class MemorySeenStore: VaultSeenStore {
    private var seen: [String: Int64] = [:]
    private let lock = NSLock()
    public init() {}
    public func get(_ vaultKey: String) -> Int64 { lock.lock(); defer { lock.unlock() }; return seen[vaultKey] ?? 0 }
    public func put(_ vaultKey: String, _ updated: Int64) { lock.lock(); defer { lock.unlock() }; if updated > (seen[vaultKey] ?? 0) { seen[vaultKey] = updated } }
}

/// Emplacements des fichiers partagés sur cet appareil (préférences du Mac).
public protocol SharedLocationStore: AnyObject {
    func get(_ vaultId: String) -> String?
    func set(_ vaultId: String, _ path: String)
}
