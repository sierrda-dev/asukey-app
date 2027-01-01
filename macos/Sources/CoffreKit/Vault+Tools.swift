import CryptoKit
import Foundation

/// Ligne du journal d'activité.
public struct AuditEntry: Identifiable, Hashable {
    public let id: Int
    public let time: Int64
    public let action: String
    public let title: String
    public let detail: String
    public let device: String

    public var label: String { AuditEntry.labels[action] ?? action }
    public var date: Date { Date(timeIntervalSince1970: Double(time) / 1000) }

    /// Mêmes libellés que la version Windows.
    public static let labels: [String: String] = [
        "unlock": L("Déverrouillage"), "unlock_recovery": L("Déverrouillage par clé de récupération"), "create": L("Création"), "update": L("Modification"),
        "delete": L("Mise à la corbeille"), "trash": L("Mise à la corbeille"), "restore": L("Restauration"), "purge": L("Suppression définitive"),
        "copy": L("Copie"), "reveal": L("Affichage"), "autofill": L("Remplissage navigateur"), "passkey": L("Connexion par clé d'accès"),
        "password_change": L("Changement du mot de passe maître"), "recovery_setup": L("Nouvelle clé de récupération"), "export": L("Export"),
        "import": L("Import"), "backup": L("Sauvegarde"), "send": L("Envoi sécurisé"), "ssh_sign": L("Signature SSH"), "ssh_refused": L("Signature SSH refusée"),
        "hello_enable": L("Windows Hello activé"), "hello_disable": L("Windows Hello désactivé"), "share_create": L("Coffre partagé créé"),
        "share_invite": L("Membre invité"), "share_role": L("Rôle d'un membre modifié"), "share_remove": L("Membre retiré"),
        "share_join": L("Coffre partagé rejoint"), "share_leave": L("Coffre partagé quitté"), "share_stop": L("Partage arrêté"),
        "secret_key_enable": L("Clé secrète activée"), "secret_key_disable": L("Clé secrète désactivée"), "travel_on": L("Mode voyage activé"),
        "travel_off": L("Mode voyage désactivé"), "travel_safe": L("Coffre sûr pour le voyage"), "cli_read": L("Lu par la ligne de commande"),
        "cli_refused": L("Ligne de commande refusée"), "autotype": L("Saisie automatique"), "large_type": L("Affiché en grand"),
        "pw_change_start": L("Changement de mot de passe commencé"), "pw_change_cancel": L("Changement de mot de passe abandonné"), "conflict_resolve": L("Conflit de synchronisation réglé"),
        "alert_ignore": L("Alerte Sentinelle ignorée"), "alert_restore": L("Alerte Sentinelle rétablie"), "archive": L("Archivage"), "unarchive": L("Sorti des archives"),
        "vault_create": L("Coffre créé"), "vault_rename": L("Coffre renommé"), "vault_delete": L("Coffre supprimé"), "kdf_upgrade": L("Protection du mot de passe renforcée"),
        "restore_backup": L("Sauvegarde restaurée"),
    ]
}

/// Résultat d'un import.
public struct ImportResult {
    public var items: [JSON] = []
    public var warnings: [String] = []
    public var source = ""
}

/// Sauvegarde zip du coffre.
public struct BackupInfo: Identifiable, Hashable, Sendable {
    public var id: String { url.path }
    public let url: URL
    public let date: Date
    public let size: Int
}

// MARK: - Coffres

extension Vault {
    private func trim(_ s: String, _ max: Int) -> String { String(s.trimmingCharacters(in: .whitespacesAndNewlines).prefix(max)) }

    @discardableResult
    public func addVault(name: String, color: String) throws -> String {
        let id = Bytes.newId()
        let n = trim(name, 80)
        edit { d in d["vaults"] = .array((d["vaults"]?.array ?? []) + [.object(["id": .string(id), "name": .string(n.isEmpty ? L("Coffre") : n), "color": .string(Vault.validColor(color))])]) }
        audit("vault_create", detail: n)
        try save()
        return id
    }

    /// Renomme un coffre ; pour un coffre partagé, le nouveau nom est écrit dans le fichier partagé (tous les membres le voient).
    public func renameVault(_ id: String, name: String, color: String) throws {
        let n = trim(name, 80), c = Vault.validColor(color)
        guard !n.isEmpty else { return }
        if isShared(id) {
            try updateShared(id) { st in
                guard st.role != "viewer" else { throw ShareError("READ_ONLY") }
                st.payload["meta"] = .object(["name": .string(n), "color": .string(c), "updated": .number(Double(Bytes.nowMs()))])
            }
        }
        edit { d in
            var vaults = d["vaults"]?.array ?? []
            if let i = vaults.firstIndex(where: { $0["id"]?.string == id }) { vaults[i]["name"] = .string(n); vaults[i]["color"] = .string(c) }
            d["vaults"] = .array(vaults)
        }
        audit("vault_rename", detail: n)
        try save()
    }

    /// Supprime un coffre personnel : ses éléments passent dans la corbeille d'un autre coffre personnel.
    public func deleteVault(_ id: String) throws {
        if isShared(id) { throw VaultError("SHARED", L("Quitte ou arrête le partage de ce coffre d'abord")) }
        let personal = vaults.filter { !$0.shared }
        guard personal.count >= 2, let target = personal.first(where: { $0.id != id }) else {
            throw VaultError("LAST", L("Il faut garder au moins un coffre personnel"))
        }
        let name = vaults.first { $0.id == id }?.name
        let now = Double(Bytes.nowMs())
        edit { d in
            d["items"] = .array((d["items"]?.array ?? []).map { (it: JSON) -> JSON in
                guard it["vaultId"]?.string == id else { return it }
                var x = it
                x["vaultId"] = .string(target.id)
                if x["deletedAt"] == nil || x["deletedAt"] == .null { x["deletedAt"] = .number(now) }
                x["updated"] = .number(now)
                return x
            })
            d["vaults"] = .array((d["vaults"]?.array ?? []).filter { $0["id"]?.string != id })
        }
        tomb(id)
        audit("vault_delete", detail: name)
        try save()
    }

    public func isSafeForTravel(_ id: String) -> Bool {
        (data["vaults"]?.array ?? []).first { $0["id"]?.string == id }?["safeForTravel"]?.bool == true
    }

    public func setSafeForTravel(_ id: String, _ safe: Bool) throws {
        if isTravelMode { throw VaultError("TRAVEL_ON", L("Désactive le Mode voyage avant de changer ce réglage")) }
        var name = ""
        edit { d in
            var vaults = d["vaults"]?.array ?? []
            if let i = vaults.firstIndex(where: { $0["id"]?.string == id }) {
                vaults[i]["safeForTravel"] = safe ? .bool(true) : nil
                name = vaults[i]["name"]?.string ?? ""
            }
            d["vaults"] = .array(vaults)
        }
        audit("travel_safe", detail: name + (safe ? " +" : " -"))
        try save()
    }

    // MARK: Journal

    /// Trace une sauvegarde dans le journal.
    public func recordBackup() throws { audit("backup"); try save() }

    public var auditLog: [AuditEntry] {
        (data["audit"]?.array ?? []).enumerated().map { i, a in
            AuditEntry(id: i, time: a["t"]?.int64 ?? 0, action: a["a"]?.string ?? "", title: a["title"]?.string ?? "",
                       detail: a["d"]?.string ?? "", device: a["dev"]?.string ?? "")
        }
    }

    /// Journal au format CSV (point-virgule), comme l'export Windows.
    public func auditCSV() -> String {
        let iso = ISO8601DateFormatter()
        iso.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        var s = "date;action;element;detail;appareil\n"
        for a in auditLog {
            s += [iso.string(from: a.date), a.action, a.title, a.detail, a.device].map(Vault.csvQuote).joined(separator: ";") + "\n"
        }
        return s
    }

    static func csvQuote(_ v: String) -> String { "\"" + v.replacingOccurrences(of: "\"", with: "\"\"") + "\"" }
}

// MARK: - Mode voyage (Travel.cs)

extension Vault {
    public struct TravelPlan {
        public let leaving: [VaultRef]
        public let items: Int
        public let keeping: [String]
    }

    public var travelVaults: [String] { data["travel"]?["vaults"]?.array?.compactMap { $0.string } ?? [] }

    public func travelPreview() -> TravelPlan {
        let leaving = vaults.filter { !isSafeForTravel($0.id) }
        let ids = Set(leaving.map(\.id))
        return TravelPlan(leaving: leaving, items: items.filter { ids.contains($0.vaultId) }.count,
                          keeping: vaults.filter { isSafeForTravel($0.id) }.map(\.name))
    }

    private static func gcmSeal(_ plain: Data, key: [UInt8], aad: String) throws -> (iv: Data, ct: Data) {
        let box = try AES.GCM.seal(plain, using: SymmetricKey(data: key), nonce: AES.GCM.Nonce(data: Data(Bytes.random(12))), authenticating: Data(aad.utf8))
        return (box.nonce.withUnsafeBytes { Data($0) }, box.ciphertext + box.tag)
    }

    private static func gcmOpen(iv: Data, ctAndTag: Data, key: [UInt8], aad: String) throws -> Data {
        guard ctAndTag.count >= 16 else { throw VaultError("FORMAT") }
        let box = try AES.GCM.SealedBox(nonce: AES.GCM.Nonce(data: iv), ciphertext: ctAndTag.prefix(ctAndTag.count - 16), tag: ctAndTag.suffix(16))
        return try AES.GCM.open(box, using: SymmetricKey(data: key), authenticating: Data(aad.utf8))
    }

    /// Crée l'archive de voyage, la vérifie, puis retire de ce Mac les coffres non marqués « sûrs pour le voyage ».
    public func enableTravel(archive: URL) throws {
        try mergeDiskChanges()
        if isTravelMode { throw VaultError("TRAVEL_ON", L("Le Mode voyage est déjà activé")) }
        let plan = travelPreview()
        if plan.leaving.isEmpty { throw VaultError("TRAVEL_NOTHING", L("Tous les coffres sont marqués sûrs pour le voyage : rien à retirer")) }
        if plan.keeping.isEmpty { throw VaultError("TRAVEL_NONE_SAFE", L("Marque au moins un coffre « sûr pour le voyage »")) }
        let ids = Set(plan.leaving.map(\.id))
        let refs = (data["vaults"]?.array ?? []).filter { ids.contains($0["id"]?.string ?? "") }
        let mine = (data["items"]?.array ?? []).filter { ids.contains($0["vaultId"]?.string ?? "") }
        let archiveId = Bytes.newId()
        let payload: JSON = .object(["vaults": .array(refs), "items": .array(mine), "favs": data["sharedFavs"] ?? .array([])])
        var key = Bytes.random(32)
        defer { Bytes.wipe(&key) }
        let body = try Vault.gcmSeal(Data(payload.serialized().utf8), key: key, aad: "coffre-voyage|" + archiveId)
        let wrapped = try Vault.gcmSeal(Data(key), key: dataKey, aad: "coffre-voyage-key|" + archiveId)
        let header: JSON = .object([
            "format": .string("coffre-voyage"), "version": .number(1), "id": .string(archiveId), "created": .number(Double(Bytes.nowMs())),
            "vaults": .number(Double(refs.count)), "items": .number(Double(mine.count)),
            "wrap": .object(["iv": .string(wrapped.iv.base64EncodedString()), "ct": .string(wrapped.ct.base64EncodedString())]),
            "iv": .string(body.iv.base64EncodedString()), "ct": .string(body.ct.base64EncodedString()),
        ])
        let stage = try Zip.tempFolder()
        defer { try? FileManager.default.removeItem(at: stage) }
        try Data(header.serialized().utf8).write(to: stage.appendingPathComponent("voyage.json"))
        let pj = url.appendingPathExtension("pj")
        let attachmentIds = mine.flatMap { $0["attachments"]?.array ?? [] }.compactMap { $0["id"]?.string }.filter { Vault.isAttachmentId($0) }
        for id in attachmentIds {
            let f = pj.appendingPathComponent(id + ".bin")
            guard FileManager.default.fileExists(atPath: f.path) else { continue }
            try FileManager.default.createDirectory(at: stage.appendingPathComponent("pj"), withIntermediateDirectories: true)
            try FileManager.default.copyItem(at: f, to: stage.appendingPathComponent("pj/" + id + ".bin"))
        }
        let tmp = archive.appendingPathExtension("tmp")
        try Zip.create(from: stage, to: tmp)
        // Vérification avant tout retrait : l'archive doit se relire entièrement.
        let check = try readTravel(tmp)
        try? FileManager.default.removeItem(at: check.folder)
        guard check.items.count == mine.count else { throw VaultError("TRAVEL_VERIFY", L("Vérification de l'archive impossible")) }
        try? FileManager.default.removeItem(at: archive)
        try FileManager.default.moveItem(at: tmp, to: archive)

        try saveOrRevert {
            edit { d in
                d["items"] = .array((d["items"]?.array ?? []).filter { !ids.contains($0["vaultId"]?.string ?? "") })
                d["drafts"] = .array((d["drafts"]?.array ?? []).filter { !ids.contains($0["vaultId"]?.string ?? "") })
                d["vaults"] = .array((d["vaults"]?.array ?? []).filter { !ids.contains($0["id"]?.string ?? "") })
                d["travel"] = .object(["archiveId": .string(archiveId), "since": .number(Double(Bytes.nowMs())), "items": .number(Double(plan.items)),
                                       "vaults": .array(plan.leaving.map { .string($0.name) })])
            }
            audit("travel_on", detail: L("\(plan.leaving.count) coffres, \(plan.items) éléments"))
        }
        for v in plan.leaving where v.shared { forgetShared(v.id) }
        for id in attachmentIds { try? FileManager.default.removeItem(at: pj.appendingPathComponent(id + ".bin")) }
        // La copie de sécurité (.bak) contient encore les données retirées.
        try? FileManager.default.removeItem(at: url.appendingPathExtension("bak"))
    }

    private func readTravel(_ archive: URL) throws -> (id: String, vaults: [JSON], items: [JSON], favs: [JSON], folder: URL) {
        let dir = try Zip.extract(archive)
        do {
            guard let h = try? JSON.parse(Data(contentsOf: dir.appendingPathComponent("voyage.json"))), h["format"]?.string == "coffre-voyage",
                  let id = h["id"]?.string, let w = h["wrap"],
                  let wiv = Data(base64Encoded: w["iv"]?.string ?? ""), let wct = Data(base64Encoded: w["ct"]?.string ?? ""),
                  let iv = Data(base64Encoded: h["iv"]?.string ?? ""), let ct = Data(base64Encoded: h["ct"]?.string ?? "") else {
                throw VaultError("FORMAT", L("Ce fichier n'est pas une archive de voyage asukey"))
            }
            let plain: Data
            do {
                var key = [UInt8](try Vault.gcmOpen(iv: wiv, ctAndTag: wct, key: dataKey, aad: "coffre-voyage-key|" + id))
                defer { Bytes.wipe(&key) }
                plain = try Vault.gcmOpen(iv: iv, ctAndTag: ct, key: key, aad: "coffre-voyage|" + id)
            } catch {
                throw VaultError("TRAVEL_FOREIGN", L("Cette archive appartient à un autre coffre ou a été modifiée"))
            }
            let p = try JSON.parse(plain)
            return (id, p["vaults"]?.array ?? [], p["items"]?.array ?? [], p["favs"]?.array ?? [], dir)
        } catch {
            try? FileManager.default.removeItem(at: dir)
            throw error
        }
    }

    /// Fin du voyage : réintègre l'archive. Renvoie le nombre d'éléments réintégrés.
    @discardableResult
    public func disableTravel(archive: URL) throws -> Int {
        guard isTravelMode, let archiveId = data["travel"]?["archiveId"]?.string else { throw VaultError("TRAVEL_OFF", L("Le Mode voyage n'est pas activé")) }
        let c = try readTravel(archive)
        defer { try? FileManager.default.removeItem(at: c.folder) }
        guard c.id == archiveId else { throw VaultError("TRAVEL_OTHER", L("Ce n'est pas l'archive de ce voyage (une archive plus récente existe)")) }
        let fm = FileManager.default
        let src = c.folder.appendingPathComponent("pj")
        let pj = url.appendingPathExtension("pj")
        for name in (try? fm.contentsOfDirectory(atPath: src.path)) ?? [] where name.hasSuffix(".bin") && Vault.isAttachmentId(String(name.dropLast(4))) {
            try fm.createDirectory(at: pj, withIntermediateDirectories: true)
            try? fm.removeItem(at: pj.appendingPathComponent(name))
            try fm.copyItem(at: src.appendingPathComponent(name), to: pj.appendingPathComponent(name))
        }
        do {
            try saveOrRevert {
                edit { d in
                    var vaults = d["vaults"]?.array ?? []
                    for v in c.vaults where !vaults.contains(where: { $0["id"]?.string == v["id"]?.string }) { vaults.append(v) }
                    d["vaults"] = .array(vaults)
                    var list = d["items"]?.array ?? []
                    let existing = Set(list.compactMap { $0["id"]?.string })
                    list += c.items.filter { !existing.contains($0["id"]?.string ?? "") }
                    d["items"] = .array(list)
                    d["travel"] = nil
                }
                loadShared()
                audit("travel_off", detail: L("\(c.items.count) éléments réintégrés"))
            }
        } catch {
            for id in Array(shared.keys) where !isShared(id) { forgetShared(id) }
            throw error
        }
        return c.items.count
    }

    /// Nom libre pour une nouvelle archive de voyage dans `folder`.
    public static func freeTravelArchive(in folder: URL, date: Date = Date()) -> URL {
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX"); f.dateFormat = "yyyy-MM-dd-HHmmss"
        return freeFile(in: folder, name: "asukey-voyage-" + f.string(from: date), fallback: "asukey-voyage", ext: "coffre-voyage")
    }
}

// MARK: - Clé de récupération (Recovery dans VaultSession.cs)

extension Vault {
    private static let recoveryAlphabet = Array("ABCDEFGHJKMNPQRSTUVWXYZ23456789")

    static func normalizeRecovery(_ code: String) -> String {
        String(code.uppercased().filter { recoveryAlphabet.contains($0) })
    }

    private static func recoveryKey(_ code: String, salt: Data) -> SymmetricKey {
        HKDF<SHA256>.deriveKey(inputKeyMaterial: SymmetricKey(data: Data(normalizeRecovery(code).utf8)), salt: salt,
                               info: Data("coffre-recovery-v1".utf8), outputByteCount: 32)
    }

    /// Crée (ou remplace) la clé de récupération et renvoie le code à imprimer dans le kit d'urgence.
    public func setupRecovery() throws -> String {
        let chars = (0..<25).map { _ in Vault.recoveryAlphabet[Bytes.randomInt(Vault.recoveryAlphabet.count)] }
        let code = stride(from: 0, to: 25, by: 5).map { String(chars[$0..<$0 + 5]) }.joined(separator: "-")
        let salt = Data(Bytes.random(16))
        let box = try AES.GCM.seal(Data(dataKey), using: Vault.recoveryKey(code, salt: salt), nonce: AES.GCM.Nonce(data: Data(Bytes.random(12))),
                                   authenticating: Data("coffre-recovery".utf8))
        let block = JSON.object([
            "v": .number(1), "salt": .string(salt.base64EncodedString()), "iv": .string(box.nonce.withUnsafeBytes { Data($0) }.base64EncodedString()),
            "tag": .string(box.tag.base64EncodedString()), "ct": .string(box.ciphertext.base64EncodedString()),
        ])
        // Pas écrite : l'ancien kit reste valable, celui-ci n'est pas donné.
        try mergeDiskChanges()
        try saveOrRevert { retireRecovery(); setRecovery(block); audit("recovery_setup") }
        return code
    }

    /// Vérifie un code de récupération sur ce coffre (sans rien modifier).
    static func unwrapRecovery(_ block: JSON, code: String) throws -> [UInt8] {
        guard normalizeRecovery(code).count == 25 else { throw VaultError("RECOVERY_CODE", L("Clé de récupération incomplète")) }
        guard let salt = Data(base64Encoded: block["salt"]?.string ?? ""), let iv = Data(base64Encoded: block["iv"]?.string ?? ""),
              let tag = Data(base64Encoded: block["tag"]?.string ?? ""), let ct = Data(base64Encoded: block["ct"]?.string ?? "") else {
            throw VaultError("FORMAT")
        }
        do {
            let box = try AES.GCM.SealedBox(nonce: AES.GCM.Nonce(data: iv), ciphertext: ct, tag: tag)
            return [UInt8](try AES.GCM.open(box, using: recoveryKey(code, salt: salt), authenticating: Data("coffre-recovery".utf8)))
        } catch { throw VaultError("RECOVERY_CODE", L("Clé de récupération incorrecte")) }
    }
}

// MARK: - Sauvegardes (Backups.cs)

public enum Backups {
    static let prefix = "asukey-sauvegarde-"
    static let legacyPrefix = "Coffre-sauvegarde-"

    public static func defaultFolder(for vault: URL) -> URL { vault.deletingLastPathComponent().appendingPathComponent("Sauvegardes") }

    /// Archive zip du coffre (entrée « Coffre.vault ») et de ses pièces jointes, comme la version Windows.
    @discardableResult
    public static func run(vault: URL, folder: URL, keep: Int = 30, attachments: URL? = nil) throws -> BackupInfo {
        let fm = FileManager.default
        guard fm.fileExists(atPath: vault.path) else { throw VaultError("MISSING", L("Fichier du coffre introuvable")) }
        try fm.createDirectory(at: folder, withIntermediateDirectories: true)
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX"); f.dateFormat = "yyyyMMdd-HHmmss"
        let zip = folder.appendingPathComponent(prefix + f.string(from: Date()) + ".zip")
        let stage = try Zip.tempFolder()
        defer { try? fm.removeItem(at: stage) }
        try fm.copyItem(at: vault, to: stage.appendingPathComponent("Coffre.vault"))
        let pj = attachments ?? vault.appendingPathExtension("pj")
        let bins = ((try? fm.contentsOfDirectory(atPath: pj.path)) ?? []).filter { $0.hasSuffix(".bin") }
        if !bins.isEmpty {
            let dst = stage.appendingPathComponent("asukey.vault.pj")
            try fm.createDirectory(at: dst, withIntermediateDirectories: true)
            for b in bins {
                if attachments != nil { try FileIO.read(pj.appendingPathComponent(b)).write(to: dst.appendingPathComponent(b)) }
                else { try fm.copyItem(at: pj.appendingPathComponent(b), to: dst.appendingPathComponent(b)) }
            }
        }
        let tmp = zip.appendingPathExtension("tmp")
        try Zip.create(from: stage, to: tmp)
        try verify(tmp)
        try? fm.removeItem(at: zip)
        try fm.moveItem(at: tmp, to: zip)
        for old in list(folder).dropFirst(max(1, keep)) { try? fm.removeItem(at: old.url) }
        return BackupInfo(url: zip, date: Date(), size: (try? fm.attributesOfItem(atPath: zip.path)[.size] as? Int) ?? 0)
    }

    /// Contrôle qu'une archive contient un coffre lisible (en-tête valide).
    public static func verify(_ zip: URL) throws {
        let dir = try Zip.extract(zip)
        defer { try? FileManager.default.removeItem(at: dir) }
        guard let d = try? Data(contentsOf: dir.appendingPathComponent("Coffre.vault")) else {
            throw VaultError("FORMAT", L("Sauvegarde sans fichier de coffre"))
        }
        _ = try VaultFile.parse(d)
    }

    public static func list(_ folder: URL) -> [BackupInfo] {
        let fm = FileManager.default
        let names = ((try? fm.contentsOfDirectory(atPath: folder.path)) ?? [])
            .filter { ($0.hasPrefix(prefix) || $0.hasPrefix(legacyPrefix)) && $0.hasSuffix(".zip") }
        func stamp(_ n: String) -> String { n.hasPrefix(legacyPrefix) ? String(n.dropFirst(legacyPrefix.count)) : String(n.dropFirst(prefix.count)) }
        return names.sorted { stamp($0) > stamp($1) }.map { (n: String) -> BackupInfo in
            let u = folder.appendingPathComponent(n)
            let a = try? fm.attributesOfItem(atPath: u.path)
            return BackupInfo(url: u, date: a?[.modificationDate] as? Date ?? Date(), size: (a?[.size] as? NSNumber)?.intValue ?? 0)
        }
    }

    /// Où garder le coffre actuel avant une restauration : une copie par restauration, jamais par-dessus une copie d'avant.
    static func safetyCopy(of vault: URL, now: Date = Date()) -> URL {
        let fm = FileManager.default
        let first = vault.appendingPathExtension("avant-restauration")
        guard fm.fileExists(atPath: first.path) else { return first }
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX"); f.dateFormat = "yyyyMMdd-HHmmss"
        let dated = first.path + "-" + f.string(from: now)
        var path = dated, n = 2
        while fm.fileExists(atPath: path) { path = "\(dated)-\(n)"; n += 1 }
        return URL(fileURLWithPath: path)
    }

    /// Restaure une sauvegarde ; le coffre actuel est gardé à côté (.avant-restauration), sans écraser une copie d'avant.
    /// À faire coffre verrouillé.
    public static func restore(_ zip: URL, to vault: URL) throws {
        try verify(zip)
        let fm = FileManager.default
        let dir = try Zip.extract(zip)
        defer { try? fm.removeItem(at: dir) }
        if fm.fileExists(atPath: vault.path) {
            try fm.copyItem(at: vault, to: safetyCopy(of: vault))
        }
        let data = try Data(contentsOf: dir.appendingPathComponent("Coffre.vault"))
        try data.write(to: vault, options: [.atomic])
        let src = dir.appendingPathComponent("asukey.vault.pj")
        let pj = vault.appendingPathExtension("pj")
        for b in ((try? fm.contentsOfDirectory(atPath: src.path)) ?? []) where b.hasSuffix(".bin") && !b.contains("..") && !b.contains("/") {
            try fm.createDirectory(at: pj, withIntermediateDirectories: true)
            try? fm.removeItem(at: pj.appendingPathComponent(b))
            try fm.copyItem(at: src.appendingPathComponent(b), to: pj.appendingPathComponent(b))
        }
    }
}
