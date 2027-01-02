import CoffreKit
import Foundation
import SwiftUI
import UIKit
import UniformTypeIdentifiers
import UserNotifications

/// Fonctions ajoutées en 0.3.0 pour rejoindre la version Windows 0.3.0 : coffres (création, couleur, icône,
/// suppression), partage, actions groupées, pièces jointes, imports et exports, sauvegardes, Mode voyage, kit
/// d'urgence, profil, alertes ignorées, rappels d'échéance, actions rapides de l'icône.
extension AppModel {
    // MARK: Coffres

    static let settledColorsKey = "vaultColorsSettled"

    /// Un coffre vu pour la première fois sur cet iPhone reçoit une couleur à lui si la sienne est déjà prise (même règle que sur
    /// Mac). Une seule fois : la couleur choisie ensuite n'est plus touchée, même si c'est celle d'un autre coffre.
    func spreadVaultColors() {
        guard let v = vault, !offline else { return }
        let settled = Set(UserDefaults.standard.stringArray(forKey: Self.settledColorsKey) ?? [])
        let ids = Set(v.vaults.map(\.id))
        guard !ids.isSubset(of: settled),
              perform(nil, { try $0.spreadColors(palette: Theme.vaultPresets.map(\.hex), settled: settled) }) else { return }
        UserDefaults.standard.set(settled.union(ids).sorted(), forKey: Self.settledColorsKey)
    }

    func addVault(name: String, color: String, icon: String) {
        perform(L("Coffre « \(name) » créé")) { v in
            let id = try v.addVault(name: name, color: color)
            if !icon.isEmpty { try v.setVaultIcon(id, icon: icon) }
        }
    }

    func updateVault(_ id: String, name: String, color: String, icon: String) {
        guard let ref = vaultRef(id) else { return }
        perform(L("Coffre modifié")) { v in
            if name != ref.name || color.lowercased() != ref.color.lowercased() {
                if !ref.shared || v.canEdit(id) { try v.renameVault(id, name: name, color: color) }
            }
            if icon != ref.icon { try v.setVaultIcon(id, icon: icon) }
        }
    }

    @discardableResult
    func deleteVault(_ id: String) -> Bool { perform(L("Coffre supprimé")) { try $0.deleteVault(id) } }

    func setSafeForTravel(_ id: String, _ on: Bool) { perform(nil) { try $0.setSafeForTravel(id, on) } }

    /// Coffres personnels modifiables, pour choisir la destination d'un import ou d'un nouvel élément.
    var editableVaults: [Vault.VaultRef] { (vault?.vaults ?? []).filter { vault?.canEdit($0.id) == true } }

    // MARK: Profil

    func saveProfile(firstName: String, lastName: String, photo: String?) {
        perform(L("Profil enregistré")) { try $0.setProfile(firstName: firstName, lastName: lastName, photo: photo) }
        lockPhoto = vault?.profilePhoto ?? ""
    }

    /// Photo réduite à 256 px (JPEG), comme la version Windows, pour ne pas alourdir le coffre.
    static func photoDataURL(_ data: Data) -> String? {
        guard let img = UIImage(data: data) else { return nil }
        let side: CGFloat = 256
        let scale = side / min(img.size.width, img.size.height)
        let size = CGSize(width: img.size.width * scale, height: img.size.height * scale)
        let format = UIGraphicsImageRendererFormat()
        format.scale = 1
        let out = UIGraphicsImageRenderer(size: CGSize(width: side, height: side), format: format).image { _ in
            img.draw(in: CGRect(x: (side - size.width) / 2, y: (side - size.height) / 2, width: size.width, height: size.height))
        }
        guard let jpeg = out.jpegData(compressionQuality: 0.82) else { return nil }
        return "data:image/jpeg;base64," + jpeg.base64EncodedString()
    }

    // MARK: Actions groupées (Windows 0.1.9)

    enum BulkAction {
        case favorite(Bool), archive(Bool), trash, restore, purge, move(String), tag(String)
    }

    /// Applique une action à plusieurs éléments ; les éléments en lecture seule (coffre partagé) sont laissés de côté.
    func bulk(_ ids: Set<String>, _ action: BulkAction) {
        let targets = items.filter { ids.contains($0.id) && canEdit($0) }
        guard !targets.isEmpty else { error = L("Ces éléments sont en lecture seule."); return }
        let n = targets.count
        let message: String
        switch action {
        case .favorite(let on): message = on ? N(n, "\(n) élément ajouté aux favoris", "\(n) éléments ajoutés aux favoris")
            : N(n, "\(n) élément retiré des favoris", "\(n) éléments retirés des favoris")
        case .archive(let on): message = on ? N(n, "\(n) élément archivé", "\(n) éléments archivés") : N(n, "\(n) élément sorti des archives", "\(n) éléments sortis des archives")
        case .trash: message = N(n, "\(n) élément dans la corbeille", "\(n) éléments dans la corbeille")
        case .restore: message = N(n, "\(n) élément restauré", "\(n) éléments restaurés")
        case .purge: message = N(n, "\(n) élément supprimé définitivement", "\(n) éléments supprimés définitivement")
        case .move(let id): let name = vaultRef(id)?.name ?? L("Coffre"); message = N(n, "\(n) élément déplacé vers « \(name) »", "\(n) éléments déplacés vers « \(name) »")
        case .tag(let t): message = N(n, "Tag « \(t) » ajouté à \(n) élément", "Tag « \(t) » ajouté à \(n) éléments")
        }
        perform(message) { v in
            try v.batch {
                for it in targets {
                    switch action {
                    case .favorite(let on): try v.setFavorite(it.id, on)
                    case .archive(let on): try v.setArchived(it.id, on)
                    case .trash: try v.moveToTrash(it.id)
                    case .restore: try v.restore(it.id)
                    case .purge: try v.purge(it.id)
                    case .move(let id):
                        guard it.vaultId != id else { continue }
                        var x = it; x.vaultId = id; try v.upsert(x)
                    case .tag(let t):
                        guard !it.tags.contains(t) else { continue }
                        var x = it; x.tags.append(t); try v.upsert(x)
                    }
                }
            }
        }
    }

    // MARK: Sentinelle : alertes ignorées

    func setIgnored(_ item: Item, kind: String, _ on: Bool) {
        let id = item.id
        guard on else { perform(L("Alerte de nouveau signalée")) { try $0.setIgnored(id, kind: kind, false) }; return }
        guard perform(nil, { try $0.setIgnored(id, kind: kind, true) }) else { return }
        let leaked = kind == "breached" && breached?.remove(id) != nil
        guard !pendingSave else { return }   // « Pas encore enregistré » est déjà affiché
        show(kind == "twofa" || kind == "passkey" ? L("Suggestion ignorée") : L("Alerte ignorée"), undo: { [weak self] in
            self?.perform(nil) { try $0.setIgnored(id, kind: kind, false) }
            if leaked { self?.breached?.insert(id) }
        })
    }

    // MARK: Changer un mot de passe pas à pas

    /// Nouveau mot de passe gardé à côté de l'ancien jusqu'à la confirmation ; nil abandonne le changement.
    func setPendingPassword(_ item: Item, _ password: String?) -> Bool {
        guard perform(nil, { try $0.setPendingPassword(item.id, password) }) else { return false }
        // Copié seulement une fois écrit dans le fichier.
        if password != nil && pendingSave {
            if travelPrompt || blockedPrompt { return false }
            error = L("Le nouveau mot de passe n'a pas encore pu être enregistré. Réessaie dans un instant.")
            return false
        }
        return true
    }

    /// Changé sur le site : le nouveau remplace l'ancien, qui rejoint l'historique.
    func confirmPendingPassword(_ item: Item) -> Bool {
        guard perform(L("\(item.title) est à jour"), { try $0.confirmPendingPassword(item.id) }) else { return false }
        breached?.remove(item.id)
        return true
    }

    /// Page « changer le mot de passe » du site (adresse standard /.well-known/change-password, reconnue par la
    /// plupart des grands sites, comme dans Mots de passe d'Apple et 1Password).
    /// « Changer le mot de passe sur le site » (Windows 0.4.0) : page connue de la liste d'Apple, sinon
    /// /.well-known/change-password si le site la gère vraiment, à défaut la page d'accueil.
    func canChangePassword(_ item: Item) -> Bool {
        item.category == .login && !item.field("password").isEmpty && ChangePasswordPage.canOpen(item.field("url"))
    }

    func changePasswordURL(_ item: Item) async -> URL? { await ChangePasswordPage.resolve(item.field("url")) }

    /// Ouvre la page de changement de mot de passe dans Safari (quelques dixièmes de seconde pour la trouver).
    func openChangePassword(_ item: Item) {
        Task { @MainActor in
            guard let url = await changePasswordURL(item) else { return }
            UIApplication.shared.open(url, options: [:], completionHandler: nil)
        }
    }

    // MARK: Alias e-mail (Windows 0.4.1)

    /// Service choisi dans Réglages › Générateur (vide : aucun).
    nonisolated static let aliasServiceKey = "aliasService", aliasDomainKey = "aliasDomain", aliasServerKey = "aliasServer"
    var aliasService: String { UserDefaults.standard.string(forKey: Self.aliasServiceKey) ?? "" }

    /// Crée un alias pour ce site chez le service choisi ; nil (et message) en cas d'erreur.
    func createEmailAlias(site: String) async -> String? {
        let d = UserDefaults.standard
        do {
            let alias = try await EmailAliases.create(service: aliasService, token: Keychain.aliasToken, site: site,
                                                      domain: d.string(forKey: Self.aliasDomainKey), server: d.string(forKey: Self.aliasServerKey))
            return alias
        } catch {
            self.error = error.readable
            return nil
        }
    }

    // MARK: Pièces jointes

    /// Déchiffre une pièce jointe dans un fichier temporaire (protégé, effacé à la fermeture de l'aperçu).
    func openAttachment(_ item: Item, _ a: AttachmentRef) async -> URL? {
        guard let v = vault else { return nil }
        do {
            let data = try v.readAttachment(itemId: item.id, attachmentId: a.id)
            let dir = FileManager.default.temporaryDirectory.appendingPathComponent("pj-" + UUID().uuidString)
            try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            let file = dir.appendingPathComponent(Vault.attachmentFileName(a.name))
            try data.write(to: file, options: [.atomic, .completeFileProtection])
            return file
        } catch {
            self.error = error.readable
            return nil
        }
    }

    func addAttachment(_ item: Item, file: URL) {
        let scoped = file.startAccessingSecurityScopedResource()
        defer { if scoped { file.stopAccessingSecurityScopedResource() } }
        do {
            let data = try CoordinatedIO.read(file)
            let mime = UTType(filenameExtension: file.pathExtension)?.preferredMIMEType ?? "application/octet-stream"
            addAttachment(item, name: file.lastPathComponent, data: data, mime: mime)
        } catch { self.error = L("Fichier illisible : \(error.readable)") }
    }

    func addAttachment(_ item: Item, name: String, data: Data, mime: String) {
        guard let v = vault else { return }
        let home = v.sharedFileURL(item.vaultId) ?? vaultURL
        if !FolderAccess.covers(home) && !(home.map(Self.isLocal) ?? false) {
            error = L("Pour ajouter une pièce jointe, donne d'abord accès au dossier de ton coffre : Réglages › Synchronisation › Dossier du coffre.")
            return
        }
        perform(L("Pièce jointe ajoutée")) { try $0.addAttachment(itemId: item.id, name: name, content: data, mime: mime) }
    }

    func removeAttachment(_ item: Item, _ a: AttachmentRef) {
        perform(L("Pièce jointe supprimée")) { try $0.removeAttachment(itemId: item.id, attachmentId: a.id) }
    }

    /// Coffre rangé dans « Sur mon iPhone » (dossier de l'app) : accès complet sans autorisation de dossier.
    static func isLocal(_ url: URL) -> Bool {
        let docs = FileManager.default.urls(for: .documentDirectory, in: .userDomainMask)[0].resolvingSymlinksInPath().path
        return url.resolvingSymlinksInPath().path.hasPrefix(docs)
    }

    // MARK: Dossier du coffre

    func grantFolder(_ url: URL) {
        do {
            try FolderAccess.remember(url)
            folderName = FolderAccess.name
            if let v = vault { v.reloadShared(); refresh() }
            show(FolderAccess.covers(vaultURL) ? L("Accès au dossier accordé") : L("Accès accordé (ce dossier ne contient pas le coffre)"))
        } catch { self.error = L("Accès au dossier impossible : \(error.readable)") }
    }

    func forgetFolder() { FolderAccess.forget(); folderName = nil }

    // MARK: Partage de coffres

    var myShareCode: String { (try? vault?.myShareCode()) ?? "" }

    func previewJoin(_ url: URL) -> JoinPreview? {
        guard let v = vault else { return nil }
        _ = url.startAccessingSecurityScopedResource()
        do { return try v.previewJoin(url) } catch { self.error = error.readable; return nil }
    }

    func join(_ p: JoinPreview) {
        (Vault.sharedLocations as? DefaultsSharedLocations)?.remember(p.vaultId, picked: p.url)
        perform(L("Coffre partagé « \(p.name) » rejoint")) { try $0.join(p) }
    }

    /// Partage un coffre personnel : le fichier .coffre-partage est créé dans le dossier choisi (synchronisé, que
    /// les autres membres voient aussi).
    func makeShared(_ vaultId: String, folder: URL) {
        guard let ref = vaultRef(vaultId) else { return }
        _ = folder.startAccessingSecurityScopedResource()
        let file = Vault.freeSharedFile(in: folder, name: ref.name)
        if perform(L("« \(ref.name) » est partagé : invite des membres avec leur code de partage"), { try $0.makeShared(vaultId, file: file) }) {
            (Vault.sharedLocations as? DefaultsSharedLocations)?.remember(vaultId, picked: file)
        }
    }

    func chooseSharedFile(_ vaultId: String, _ url: URL) {
        _ = url.startAccessingSecurityScopedResource()
        if perform(L("Fichier partagé retrouvé"), { try $0.setSharedFile(vaultId, url: url) }) {
            (Vault.sharedLocations as? DefaultsSharedLocations)?.remember(vaultId, picked: url)
        }
    }

    @discardableResult
    func invite(_ vaultId: String, code: String, role: String) -> Bool {
        perform(nil) { v in
            let p = try v.invite(vaultId, code: code.trimmingCharacters(in: .whitespacesAndNewlines), role: role)
            show(L("\(p.name) invité"))
        }
    }

    func setRole(_ vaultId: String, _ m: ShareMember, _ role: String) { perform(L("Rôle modifié")) { try $0.setRole(vaultId, memberId: m.id, role: role) } }
    func removeMember(_ vaultId: String, _ m: ShareMember) { perform(L("\(m.name) a été retiré")) { try $0.removeMember(vaultId, memberId: m.id) } }
    @discardableResult func leaveShared(_ vaultId: String) -> Bool { perform(L("Coffre quitté")) { try $0.leave(vaultId) } }
    @discardableResult func stopSharing(_ vaultId: String) -> Bool { perform(L("Partage arrêté")) { try $0.stopSharing(vaultId) } }

    // MARK: Import et export

    /// Importe un fichier et rend le compte rendu à afficher (Réglages › Données).
    func importFile(_ url: URL, into vaultId: String) -> String? {
        guard let done = readImport(url, .csv, into: vaultId) else { return nil }
        var msg = N(done.count, "\(done.count) élément importé avec le tag « importé ».", "\(done.count) éléments importés avec le tag « importé ».")
        if !done.warnings.isEmpty { msg += "\n\n" + done.warnings.prefix(8).joined(separator: "\n") }
        return msg + "\n\n" + L("Supprime maintenant le fichier exporté : il contient tes mots de passe en clair.")
    }

    struct ImportDone { let count: Int; let warnings: [String] }

    /// Importe un export de 1Password (.1pux), Bitwarden ou Proton Pass, CXF (JSON, reconnu à son contenu) ou un CSV
    /// (Chrome, Safari, Firefox, LastPass…). L'extension du fichier passe avant `asked`, le gestionnaire annoncé.
    func readImport(_ url: URL, _ asked: Importers.Format, into vaultId: String) -> ImportDone? {
        guard vault != nil, !offline else { error = L("Hors ligne : le coffre est en lecture seule."); return nil }
        let scoped = url.startAccessingSecurityScopedResource()
        defer { if scoped { url.stopAccessingSecurityScopedResource() } }
        let ext = url.pathExtension.lowercased()
        let format: Importers.Format = ext == "csv" ? .csv : ext == "1pux" ? .onePux : asked == .proton ? .proton : ext == "json" ? .bitwarden : asked
        do {
            // Copie locale d'abord : l'import lit le fichier plusieurs fois et le zip .1pux doit être sur l'iPhone.
            let tmp = FileManager.default.temporaryDirectory.appendingPathComponent("import-" + UUID().uuidString + "." + ext)
            try CoordinatedIO.read(url).write(to: tmp, options: [.completeFileProtection])
            defer { try? FileManager.default.removeItem(at: tmp) }
            let r = try Importers.read(format, file: tmp)
            guard !r.items.isEmpty else { error = L("Aucun élément trouvé dans ce fichier."); return nil }
            var n = r.items.count
            guard perform(nil, { v in n = try v.importItems(r, into: vaultId) }) else { return nil }
            return ImportDone(count: n, warnings: r.warnings)
        } catch {
            self.error = error.readable
            refresh()
            return nil
        }
    }

    private func updateCacheAfterImport() { Task { if let u = vaultURL { await LocalCache.update(from: u) } } }

    /// Fichier temporaire protégé, à partager puis effacé.
    func temporaryFile(_ name: String, _ text: String, bom: Bool = true) -> URL? {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("export-" + UUID().uuidString)
        do {
            try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            let url = dir.appendingPathComponent(name)
            try Data(((bom ? "\u{FEFF}" : "") + text).utf8).write(to: url, options: [.atomic, .completeFileProtection])
            return url
        } catch { self.error = error.readable; return nil }
    }

    func exportCSV() -> URL? { vault.flatMap { temporaryFile("asukey-export.csv", $0.exportCSV()) } }
    /// Export CXF (Windows 0.4.0) : mots de passe, clés d'accès, codes 2FA, cartes, Wi-Fi, notes ; lisible par asukey
    /// sur tous les appareils et par les gestionnaires qui suivent le format de la FIDO Alliance.
    func exportCXF() -> URL? { vault.flatMap { temporaryFile("asukey-export-cxf.json", $0.exportCXF(), bom: false) } }
    func exportAudit() -> URL? { vault.flatMap { temporaryFile("asukey-journal.csv", $0.auditCSV()) } }

    static func eraseTemporary(_ url: URL?) {
        guard let url else { return }
        try? FileManager.default.removeItem(at: url.deletingLastPathComponent())
    }

    // MARK: Sauvegardes (sur cet iPhone)

    /// « Sur mon iPhone › asukey › Sauvegardes » : visible dans Fichiers, chiffré comme le coffre.
    var backupFolder: URL { FileManager.default.urls(for: .documentDirectory, in: .userDomainMask)[0].appendingPathComponent("Sauvegardes") }

    var backups: [BackupInfo] { _ = revision; return Backups.list(backupFolder) }

    /// Une sauvegarde par jour au plus, au déverrouillage, à partir de la copie chiffrée de l'iPhone (aucun
    /// téléchargement) ; 30 gardées.
    func backupIfDue() {
        let last = UserDefaults.standard.double(forKey: "lastBackup")
        guard autoBackup, !offline, Date().timeIntervalSince1970 - last > 86_400 else { return }
        Task { await backupNow(quiet: true) }
    }

    @discardableResult
    func backupNow(quiet: Bool = false) async -> Bool {
        guard let url = vaultURL else { return false }
        await LocalCache.update(from: url)
        let source = LocalCache.exists ? LocalCache.url : url
        let folder = backupFolder
        let reachable = !offline && (FolderAccess.covers(url) || Self.isLocal(url))
        let missing = !reachable && vault?.hasPersonalAttachments == true
        let attachments = reachable ? url.appendingPathExtension("pj") : nil
        let result = await Task.detached(priority: .utility) { Result { try Backups.run(vault: source, folder: folder, attachments: attachments) } }.value
        switch result {
        case .success:
            UserDefaults.standard.set(Date().timeIntervalSince1970, forKey: "lastBackup")
            let done = missing ? L("Sauvegarde créée sans les pièces jointes : donne accès au dossier du coffre pour les inclure") : L("Sauvegarde créée")
            if !offline { perform(quiet ? nil : done) { try $0.recordBackup() } }
            refresh()
            return true
        case .failure(let e):
            if !quiet { error = L("Sauvegarde impossible : \(e.readable)") }
            return false
        }
    }

    /// Remplace le coffre par une sauvegarde (le coffre actuel est d'abord sauvegardé), puis verrouille.
    func restoreBackup(_ b: BackupInfo) async {
        guard let url = vaultURL else { return }
        guard !offline else { error = L("Hors ligne : réessaie quand le fichier du coffre sera de nouveau là."); return }
        do {
            // Lue avant la sauvegarde de sécurité, dont la rotation peut retirer cette archive.
            let chosen = try Backups.contents(b.url)
            var pending: Data?
            if let v = vault, v.hasPendingWrite {
                do { try v.save() }
                catch is WriteRefused { pending = try v.snapshot() }
            }
            if let pending {
                // Le fichier refuse l'écriture : l'état en mémoire est sauvegardé, puis la restauration peut le remplacer.
                let attachments = FolderAccess.covers(url) || Self.isLocal(url) ? url.appendingPathExtension("pj") : nil
                do { try Backups.run(snapshot: pending, folder: backupFolder, attachments: attachments) }
                catch { throw VaultError("BACKUP", L("Le coffre actuel n'a pas pu être sauvegardé : rien n'a été remplacé.")) }
            } else if !(await backupNow(quiet: true)) {
                throw VaultError("BACKUP", L("Le coffre actuel n'a pas pu être sauvegardé : rien n'a été remplacé."))
            }
            guard vaultURL == url else { return }
            if !chosen.attachments.isEmpty, FolderAccess.covers(url) || Self.isLocal(url) {
                let pj = url.appendingPathExtension("pj")
                try? FileManager.default.createDirectory(at: pj, withIntermediateDirectories: true)
                for (name, bytes) in chosen.attachments where !FileManager.default.fileExists(atPath: pj.appendingPathComponent(name).path) {
                    try CoordinatedIO.write(bytes, pj.appendingPathComponent(name))
                }
            }
            lock()
            if pending != nil { error = nil }
            try CoordinatedIO.write(chosen.vault, url)
            LocalCache.store(chosen.vault)
            show(L("Sauvegarde restaurée : déverrouille le coffre"))
        } catch { self.error = L("Restauration impossible : \(error.readable)") }
    }

    func deleteBackup(_ b: BackupInfo) {
        try? FileManager.default.removeItem(at: b.url)
        refresh()
    }

    // MARK: Mode voyage

    /// L'archive est écrite dans le dossier choisi (pCloud, iCloud Drive, OneDrive…), vérifiée, puis les coffres non
    /// sûrs quittent le coffre.
    func startTravel(folder: URL) {
        _ = folder.startAccessingSecurityScopedResource()
        let archive = Vault.freeTravelArchive(in: folder)
        perform(L("Mode voyage activé")) { try $0.enableTravel(archive: archive) }
    }

    func endTravel(_ url: URL) {
        _ = url.startAccessingSecurityScopedResource()
        var n = 0
        if perform(nil, { n = try $0.disableTravel(archive: url) }) { show(N(n, "Mode voyage désactivé : \(n) élément réintégré", "Mode voyage désactivé : \(n) éléments réintégrés")) }
    }

    // MARK: Kit d'urgence

    /// Crée la clé de récupération et le PDF à imprimer (fichier temporaire à partager).
    func makeEmergencyKit() -> URL? {
        guard let v = vault, !offline else { error = L("Hors ligne : impossible de créer le kit."); return nil }
        do {
            let code = try v.setupRecovery()
            let sk = vaultURL.flatMap { Vault.secretKeyId(of: $0) }.flatMap { Keychain.secretKey(id: $0) }
            let pdf = EmergencyKit.pdf(owner: v.profileName, vaultName: vaultName, recoveryCode: code, secretKey: sk)
            let dir = FileManager.default.temporaryDirectory.appendingPathComponent("kit-" + UUID().uuidString)
            try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            let url = dir.appendingPathComponent(L("Kit d'urgence asukey.pdf"))
            try pdf.write(to: url, options: [.atomic, .completeFileProtection])
            refresh(); updateCacheAfterImport()
            return url
        } catch { self.error = error.readable; rearmConflict(v); return nil }
    }

    // MARK: Rappels d'échéance (notifications Windows de la Sentinelle)

    /// Un rappel 30 jours avant et le jour de l'échéance ; le texte ne nomme pas l'élément (écran verrouillé).
    func scheduleExpiryReminders() {
        let center = UNUserNotificationCenter.current()
        center.removePendingNotificationRequests(withIdentifiers: (0..<64).map { "expiry-\($0)" })
        guard expiryReminders, phase == .unlocked else { return }
        let upcoming = items.filter { $0.isActive }.compactMap { it -> (Item, Date)? in
            guard let d = Sentinel.expiry(of: it), d > Date().addingTimeInterval(-86_400) else { return nil }
            return (it, d)
        }.sorted { $0.1 < $1.1 }
        Task {
            let granted = (try? await center.requestAuthorization(options: [.alert, .sound])) ?? false
            guard granted else { return }
            var n = 0
            for (it, date) in upcoming {
                for days in [30, 0] {
                    guard n < 64, let when = Calendar.current.date(byAdding: .day, value: -days, to: date),
                          let fire = Calendar.current.date(bySettingHour: 10, minute: 0, second: 0, of: when), fire > Date() else { continue }
                    let c = UNMutableNotificationContent()
                    c.title = days == 0 ? L("Échéance aujourd'hui") : L("Échéance dans 30 jours")
                    c.body = L("\(it.category.label) : une échéance approche dans ton coffre asukey.")
                    c.sound = .default
                    let comps = Calendar.current.dateComponents([.year, .month, .day, .hour, .minute], from: fire)
                    try? await center.add(UNNotificationRequest(identifier: "expiry-\(n)", content: c,
                                                                trigger: UNCalendarNotificationTrigger(dateMatching: comps, repeats: false)))
                    n += 1
                }
            }
        }
    }

    // MARK: Actions rapides de l'icône (équivalent de la recherche rapide Ctrl+Maj+Espace de Windows)

    static func installQuickActions() {
        UIApplication.shared.shortcutItems = [
            UIApplicationShortcutItem(type: "search", localizedTitle: L("Rechercher"), localizedSubtitle: nil,
                                      icon: UIApplicationShortcutIcon(systemImageName: "magnifyingglass")),
            UIApplicationShortcutItem(type: "generate", localizedTitle: L("Générer un mot de passe"), localizedSubtitle: nil,
                                      icon: UIApplicationShortcutIcon(systemImageName: "wand.and.sparkles")),
            UIApplicationShortcutItem(type: "new", localizedTitle: L("Nouvel identifiant"), localizedSubtitle: nil,
                                      icon: UIApplicationShortcutIcon(systemImageName: "plus")),
        ]
    }

    func handleQuickAction(_ type: String) {
        pendingQuickAction = type
        if phase == .unlocked { runPendingQuickAction() }
    }

    func runPendingQuickAction() {
        guard phase == .unlocked, let type = pendingQuickAction else { return }
        pendingQuickAction = nil
        switch type {
        case "generate": showGenerator = true
        case "new": newItem(.login)
        default: searchRequested = true
        }
    }
}
