import CryptoKit
import Foundation

extension Vault {
    /// Taille maximale d'une pièce jointe (50 Mio), comme sous Windows.
    public static let maxAttachmentBytes = 50 * 1024 * 1024

    /// Dossier des fichiers `.bin` chiffrés pour un coffre (personnel → `fichier.vault.pj` ; partagé → `chemin.coffre-partage.pj`).
    public func attachmentDir(for vaultId: String) -> URL {
        if let path = shareRef(vaultId)?["path"]?.string, !path.isEmpty {
            return URL(fileURLWithPath: path).appendingPathExtension("pj")
        }
        return url.appendingPathExtension("pj")
    }

    /// Ajoute une pièce jointe chiffrée (AES-256-GCM, AAD = id), octet pour octet comme Windows.
    @discardableResult
    public func addAttachment(itemId: String, name: String, content: Data, mime: String = "application/octet-stream") throws -> AttachmentRef {
        guard content.count <= Self.maxAttachmentBytes else {
            throw VaultError("TOO_BIG", "Pièce jointe limitée à 50 Mo")
        }
        guard var it = item(itemId) else { throw VaultError("NOT_FOUND") }
        if !canEdit(it.vaultId) { throw ShareError("READ_ONLY") }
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
        let file = attachmentDir(for: it.vaultId).appendingPathComponent(att.id + ".bin")
        guard FileManager.default.fileExists(atPath: file.path) else {
            throw VaultError("MISSING", "Fichier de la pièce jointe introuvable")
        }
        let all = try FileIO.read(file)
        guard all.count >= 28, let key = Bytes.unBase64(att.key), key.count == 32 else {
            throw VaultError("INVALID", "Pièce jointe illisible")
        }
        do {
            return try Self.attachmentOpen(all, key: key, aad: att.id)
        } catch {
            throw VaultError("INVALID", "Pièce jointe altérée")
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
        guard fromVaultId != toVaultId, !attachments.isEmpty else { return }
        if afterBatch({ [unowned self] in self.moveAttachmentFiles(from: fromVaultId, to: toVaultId, attachments: attachments) }) { return }
        let src = attachmentDir(for: fromVaultId)
        let dst = attachmentDir(for: toVaultId)
        if src.standardizedFileURL == dst.standardizedFileURL { return }
        let fm = FileManager.default
        for a in attachments {
            guard !a.id.contains("/"), !a.id.contains("..") else { continue }
            let from = src.appendingPathComponent(a.id + ".bin")
            guard fm.fileExists(atPath: from.path) else { continue }
            try? fm.createDirectory(at: dst, withIntermediateDirectories: true)
            let to = dst.appendingPathComponent(a.id + ".bin")
            try? fm.removeItem(at: to)
            if (try? fm.copyItem(at: from, to: to)) != nil { try? fm.removeItem(at: from) }
        }
    }

    func deleteAttachmentFile(vaultId: String, attachmentId: String) {
        guard !attachmentId.contains("/"), !attachmentId.contains("..") else { return }
        if afterBatch({ [unowned self] in self.deleteAttachmentFile(vaultId: vaultId, attachmentId: attachmentId) }) { return }
        let f = attachmentDir(for: vaultId).appendingPathComponent(attachmentId + ".bin")
        try? FileManager.default.removeItem(at: f)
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
