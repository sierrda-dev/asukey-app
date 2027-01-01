import CryptoKit
import Foundation

extension Vault {
    /// Taille maximale d'une pièce jointe (50 Mio), comme sous Windows.
    public static let maxAttachmentBytes = 50 * 1024 * 1024

    /// Dossier des fichiers `.bin` chiffrés pour un coffre (personnel → `fichier.vault.pj` ; partagé → `chemin.coffre-partage.pj`).
    public func attachmentDir(for vaultId: String) -> URL {
        if isShared(vaultId) {
            // L'emplacement trouvé sur cet appareil : le chemin enregistré est souvent celui d'un autre appareil.
            if let file = shared[vaultId]?.url { return file.appendingPathExtension("pj") }
            return FileManager.default.temporaryDirectory.appendingPathComponent("asukey-introuvable.pj")
        }
        return url.appendingPathExtension("pj")
    }

    /// Vrai si un élément du coffre principal a une pièce jointe.
    public var hasPersonalAttachments: Bool {
        (data["items"]?.array ?? []).contains { !($0["attachments"]?.array ?? []).isEmpty }
    }

    private func hasAttachmentDir(_ vaultId: String) -> Bool { !isShared(vaultId) || shared[vaultId]?.url != nil }

    /// Dossier où les versions précédentes rangeaient les pièces jointes d'un coffre partagé (à côté du chemin enregistré).
    func legacyAttachmentDir(for vaultId: String) -> URL? {
        guard isShared(vaultId), let path = shareRef(vaultId)?["path"]?.string, !path.isEmpty else { return nil }
        let old = URL(fileURLWithPath: path).appendingPathExtension("pj")
        guard old.standardizedFileURL != attachmentDir(for: vaultId).standardizedFileURL else { return nil }
        return old
    }

    /// Fichier chiffré d'une pièce jointe : à côté du fichier partagé, sinon à l'ancien emplacement.
    private func attachmentFile(_ vaultId: String, _ id: String) -> URL? {
        let fm = FileManager.default
        let file = attachmentDir(for: vaultId).appendingPathComponent(id + ".bin")
        if hasAttachmentDir(vaultId), fm.fileExists(atPath: file.path) { return file }
        if let old = legacyAttachmentDir(for: vaultId)?.appendingPathComponent(id + ".bin"), fm.fileExists(atPath: old.path) { return old }
        return nil
    }

    /// Recopie à côté du fichier partagé les pièces jointes restées à l'ancien emplacement.
    func adoptLegacyAttachments(_ vaultId: String, items: [JSON]) {
        guard hasAttachmentDir(vaultId), let old = legacyAttachmentDir(for: vaultId) else { return }
        let fm = FileManager.default
        guard fm.fileExists(atPath: old.path) else { return }
        let dir = attachmentDir(for: vaultId)
        for it in items {
            for a in it["attachments"]?.array ?? [] {
                guard let id = a["id"]?.string, Vault.isAttachmentId(id) else { continue }
                let src = old.appendingPathComponent(id + ".bin"), dst = dir.appendingPathComponent(id + ".bin")
                guard !fm.fileExists(atPath: dst.path), fm.fileExists(atPath: src.path), let bytes = try? FileIO.read(src) else { continue }
                try? fm.createDirectory(at: dir, withIntermediateDirectories: true)
                try? FileIO.write(bytes, dst)
            }
        }
    }

    /// Identifiant de pièce jointe utilisable comme nom de fichier : lettres, chiffres, « - » et « _ » (base64url).
    public static func isAttachmentId(_ id: String) -> Bool {
        let b = Array(id.utf8)
        guard !b.isEmpty, b.count <= 128 else { return false }
        return b.allSatisfy { ($0 >= 48 && $0 <= 57) || ($0 >= 65 && $0 <= 90) || ($0 >= 97 && $0 <= 122) || $0 == 45 || $0 == 95 }
    }

    /// Nom réduit d'une pièce jointe, pour un fichier temporaire en clair.
    public static func attachmentFileName(_ name: String) -> String {
        let last = name.split(whereSeparator: { $0 == "/" || $0 == "\\" || $0 == ":" }).last.map(String.init) ?? ""
        let clean = String(last.unicodeScalars.filter { $0.value >= 32 }.map(Character.init)).trimmingCharacters(in: .whitespaces)
        guard !clean.isEmpty, clean != ".", clean != ".." else { return "piece-jointe" }
        return String(clean.prefix(200))
    }

    /// Copie des pièces jointes chiffrées ; les originaux ne partent qu'une fois la destination enregistrée.
    struct AttachmentCopy {
        var files: [BatchFile] = []
        var copies: [URL] = []

        init(from: URL, to: URL, items: [JSON]) throws {
            let fm = FileManager.default
            guard from.standardizedFileURL != to.standardizedFileURL else { return }
            do {
                for it in items {
                    for a in it["attachments"]?.array ?? [] {
                        guard let id = a["id"]?.string, Vault.isAttachmentId(id) else { continue }
                        let src = from.appendingPathComponent(id + ".bin"), dst = to.appendingPathComponent(id + ".bin")
                        guard fm.fileExists(atPath: src.path) else { continue }
                        if !fm.fileExists(atPath: dst.path) {
                            try? fm.createDirectory(at: to, withIntermediateDirectories: true)
                            try FileIO.write(try FileIO.read(src), dst)
                            copies.append(dst)
                        }
                        files.append(.move(from: src, to: dst))
                    }
                }
            } catch {
                BatchFile.unstage(copies)
                throw error
            }
        }

        func commit() { BatchFile.finish(files) }
        func undo() { BatchFile.unstage(copies) }
    }

    /// Ajoute une pièce jointe chiffrée (AES-256-GCM, AAD = id), octet pour octet comme Windows.
    @discardableResult
    public func addAttachment(itemId: String, name: String, content: Data, mime: String = "application/octet-stream") throws -> AttachmentRef {
        guard content.count <= Self.maxAttachmentBytes else {
            throw VaultError("TOO_BIG", L("Pièce jointe limitée à 50 Mo"))
        }
        guard var it = item(itemId) else { throw VaultError("NOT_FOUND") }
        if !canEdit(it.vaultId) { throw ShareError("READ_ONLY") }
        if isShared(it.vaultId) {
            guard let f = shared[it.vaultId]?.url, FileManager.default.fileExists(atPath: f.path) else {
                throw VaultError("MISSING", L("Le fichier du coffre partagé est introuvable"))
            }
        }
        let id = Bytes.newId()
        let key = Bytes.random(32)
        defer { var k = key; Bytes.wipe(&k) }
        let att = AttachmentRef(
            id: id,
            name: String(URL(fileURLWithPath: name).lastPathComponent.prefix(200)),
            size: content.count,
            mime: mime.isEmpty ? "application/octet-stream" : mime,
            key: Bytes.base64(key),
            created: Bytes.nowMs()
        )
        let sealed = try Self.attachmentSeal(content, key: key, aad: id)
        let dir = attachmentDir(for: it.vaultId)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let file = dir.appendingPathComponent(id + ".bin")
        var out = Data()
        out.append(sealed.iv)
        out.append(sealed.tag)
        out.append(sealed.ct)
        try FileIO.write(out, file)   // lecture et écriture coordonnées sur iPhone (pCloud, OneDrive…)
        var list = it.attachments
        list.append(att)
        it.attachments = list
        try upsert(it)
        audit("attach", id: it.id, title: it.title, detail: att.name)
        return att
    }

    /// Déchiffre et renvoie le contenu d'une pièce jointe.
    public func readAttachment(itemId: String, attachmentId: String) throws -> Data {
        guard let it = item(itemId) else { throw VaultError("NOT_FOUND") }
        guard let att = it.attachments.first(where: { $0.id == attachmentId }) else { throw VaultError("NOT_FOUND") }
        guard Vault.isAttachmentId(att.id) else { throw VaultError("INVALID", L("Pièce jointe illisible")) }
        guard let file = attachmentFile(it.vaultId, att.id) else {
            throw VaultError("MISSING", L("Fichier de la pièce jointe introuvable"))
        }
        let all = try FileIO.read(file)
        guard all.count >= 28, let key = Bytes.unBase64(att.key), key.count == 32 else {
            throw VaultError("INVALID", L("Pièce jointe illisible"))
        }
        do {
            return try Self.attachmentOpen(all, key: key, aad: att.id)
        } catch {
            throw VaultError("INVALID", L("Pièce jointe altérée"))
        }
    }

    /// Retire la pièce jointe de l'élément et efface son fichier chiffré.
    public func removeAttachment(itemId: String, attachmentId: String) throws {
        guard var it = item(itemId) else { throw VaultError("NOT_FOUND") }
        if !canEdit(it.vaultId) { throw ShareError("READ_ONLY") }
        guard it.attachments.contains(where: { $0.id == attachmentId }) else { throw VaultError("NOT_FOUND") }
        let name = it.attachments.first(where: { $0.id == attachmentId })?.name
        it.attachments = it.attachments.filter { $0.id != attachmentId }
        try upsert(it)
        deleteAttachmentFile(vaultId: it.vaultId, attachmentId: attachmentId)
        audit("attach_remove", id: it.id, title: it.title, detail: name)
    }

    /// Déplace les `.bin` quand un élément change de coffre (dossiers `.pj` différents).
    func moveAttachmentFiles(from fromVaultId: String, to toVaultId: String, attachments: [AttachmentRef]) {
        guard fromVaultId != toVaultId, !attachments.isEmpty, hasAttachmentDir(toVaultId) else { return }
        let src = attachmentDir(for: fromVaultId)
        let dst = attachmentDir(for: toVaultId)
        if src.standardizedFileURL == dst.standardizedFileURL { return }
        for a in attachments {
            guard Vault.isAttachmentId(a.id) else { continue }
            guard let from = attachmentFile(fromVaultId, a.id) else { continue }
            let f = BatchFile.move(from: from, to: dst.appendingPathComponent(a.id + ".bin"))
            if !afterBatch(f) { BatchFile.apply(f) }
        }
    }

    func deleteAttachmentFile(vaultId: String, attachmentId: String) {
        guard Vault.isAttachmentId(attachmentId) else { return }
        var dirs: [URL] = []
        if hasAttachmentDir(vaultId) { dirs.append(attachmentDir(for: vaultId)) }
        if let old = legacyAttachmentDir(for: vaultId) { dirs.append(old) }
        for dir in dirs {
            let f = BatchFile.delete(dir.appendingPathComponent(attachmentId + ".bin"))
            if !afterBatch(f) { BatchFile.apply(f) }
        }
    }

    /// Format disque : IV (12) + tag (16) + ciphertext ; AAD = UTF-8 de l'id (comme Windows).
    private static func attachmentSeal(_ plain: Data, key: [UInt8], aad: String) throws -> (iv: Data, tag: Data, ct: Data) {
        let nonce = try AES.GCM.Nonce(data: Data(Bytes.random(12)))
        let box = try AES.GCM.seal(plain, using: SymmetricKey(data: key), nonce: nonce, authenticating: Data(aad.utf8))
        return (box.nonce.withUnsafeBytes { Data($0) }, box.tag, box.ciphertext)
    }

    private static func attachmentOpen(_ all: Data, key: [UInt8], aad: String) throws -> Data {
        let iv = all.prefix(12)
        let tag = all.dropFirst(12).prefix(16)
        let ct = all.dropFirst(28)
        let box = try AES.GCM.SealedBox(nonce: AES.GCM.Nonce(data: iv), ciphertext: ct, tag: tag)
        return try AES.GCM.open(box, using: SymmetricKey(data: key), authenticating: Data(aad.utf8))
    }
}

extension Vault.BatchFile {
    static func apply(_ f: Vault.BatchFile) {
        let fm = FileManager.default
        switch f {
        case .move(let from, let to):
            guard fm.fileExists(atPath: from.path) else { return }
            try? fm.createDirectory(at: to.deletingLastPathComponent(), withIntermediateDirectories: true)
            try? fm.removeItem(at: to)
            if (try? fm.copyItem(at: from, to: to)) != nil { try? fm.removeItem(at: from) }
        case .delete(let file):
            try? fm.removeItem(at: file)
        }
    }

    /// Copie chaque pièce jointe déplacée à son nouvel emplacement, sans toucher l'ancien. Renvoie les copies créées.
    static func stage(_ files: [Vault.BatchFile]) -> [URL] {
        let fm = FileManager.default
        var copies: [URL] = []
        for case .move(let from, let to) in files where fm.fileExists(atPath: from.path) {
            try? fm.createDirectory(at: to.deletingLastPathComponent(), withIntermediateDirectories: true)
            if fm.fileExists(atPath: to.path) {
                if !fm.contentsEqual(atPath: from.path, andPath: to.path), let bytes = try? Data(contentsOf: from) { try? bytes.write(to: to, options: .atomic) }
                continue
            }
            if (try? fm.copyItem(at: from, to: to)) != nil { copies.append(to) }
        }
        return copies
    }

    static func unstage(_ copies: [URL]) {
        for c in copies { try? FileManager.default.removeItem(at: c) }
    }

    /// Après l'écriture du lot : efface les anciens emplacements et les pièces jointes supprimées.
    static func finish(_ files: [Vault.BatchFile]) {
        let fm = FileManager.default
        var kept = Set<String>()
        var dropped: [URL] = []
        for f in files {
            switch f {
            case .move(let from, let to):
                guard fm.fileExists(atPath: to.path) else { continue }
                kept.remove(from.standardizedFileURL.path)
                kept.insert(to.standardizedFileURL.path)
                dropped.append(from)
            case .delete(let file):
                kept.remove(file.standardizedFileURL.path)
                dropped.append(file)
            }
        }
        for d in dropped where !kept.contains(d.standardizedFileURL.path) { try? fm.removeItem(at: d) }
    }
}
