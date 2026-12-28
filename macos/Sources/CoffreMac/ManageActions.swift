import AppKit
import CoffreKit
import Foundation
import UniformTypeIdentifiers

/// Fenêtres d'enregistrement / d'ouverture et confirmations (0.1.5.2).
enum Panels {
    static func save(_ name: String, ext: String, title: String, message: String? = nil, folder: URL? = nil) -> URL? {
        let p = NSSavePanel()
        p.title = title
        if let message { p.message = message }
        p.nameFieldStringValue = name
        p.allowedContentTypes = [UTType(filenameExtension: ext) ?? .data]
        p.canCreateDirectories = true
        if let folder { p.directoryURL = folder }
        return p.runModal() == .OK ? p.url : nil
    }

    static func open(_ exts: [String], title: String, message: String? = nil) -> URL? {
        let p = NSOpenPanel()
        p.title = title
        if let message { p.message = message }
        p.allowedContentTypes = exts.map { UTType(filenameExtension: $0) ?? .data }
        p.allowsOtherFileTypes = true
        p.allowsMultipleSelection = false
        return p.runModal() == .OK ? p.url : nil
    }

    static func folder(title: String) -> URL? {
        let p = NSOpenPanel()
        p.title = title
        p.canChooseFiles = false
        p.canChooseDirectories = true
        p.canCreateDirectories = true
        return p.runModal() == .OK ? p.url : nil
    }

    static func confirm(_ title: String, _ text: String, _ ok: String, destructive: Bool = false) -> Bool {
        let a = NSAlert()
        a.alertStyle = destructive ? .critical : .informational
        a.messageText = title
        a.informativeText = text
        let b = a.addButton(withTitle: ok)
        if destructive { b.hasDestructiveAction = true }
        a.addButton(withTitle: "Annuler")
        return a.runModal() == .alertFirstButtonReturn
    }

    /// Mot de passe maître demandé avant une action sensible ; nil si la personne annule.
    @MainActor static func masterPassword(_ reason: String, secretKey: Bool) -> (password: String, secretKey: String)? {
        let a = NSAlert()
        a.messageText = "Confirme que c'est toi"
        a.informativeText = reason
        a.addButton(withTitle: "Confirmer")
        a.addButton(withTitle: "Annuler")
        let pw = NSSecureTextField(frame: NSRect(x: 0, y: secretKey ? 32 : 0, width: 280, height: 24))
        pw.placeholderString = "Mot de passe maître"
        let sk = NSTextField(frame: NSRect(x: 0, y: 0, width: 280, height: 24))
        sk.placeholderString = "Clé secrète"
        let box = NSView(frame: NSRect(x: 0, y: 0, width: 280, height: secretKey ? 56 : 24))
        box.addSubview(pw)
        if secretKey { box.addSubview(sk); pw.nextKeyView = sk }
        a.accessoryView = box
        a.window.initialFirstResponder = pw
        defer { pw.stringValue = ""; sk.stringValue = "" }
        guard a.runModal() == .alertFirstButtonReturn else { return nil }
        return (pw.stringValue, sk.stringValue.trimmingCharacters(in: .whitespaces))
    }
}

extension AppModel {
    // MARK: Confirmation du propriétaire

    /// Touch ID ou mot de passe maître avant une action sensible, puis `action` sur le même coffre ouvert.
    func withOwner(_ reason: String, _ action: @escaping @MainActor (Vault) -> Void) {
        guard let v = vault else { return }
        Task { @MainActor in
            if canUseTouchID, Keychain.biometryAvailable, let url = vaultURL {
                var key = await Keychain.confirmedDataKey(for: url, reason: reason)
                let ok = OwnerCheck.matches(key, vaultKey: v.dataKeyForKeychain)
                if key != nil { Bytes.wipe(&key!) }
                guard vault === v else { return }
                if ok { action(v); return }
            }
            let kept = v.secretKeyId.flatMap { Keychain.secretKey(id: $0) }
            var text = reason
            var askKey = v.secretKeyId != nil && kept == nil
            while vault === v {
                guard let typed = Panels.masterPassword(text, secretKey: askKey) else { return }
                let sk = typed.secretKey.isEmpty ? kept : typed.secretKey
                do {
                    if try await v.passwordCheck.verify(typed.password, secretKey: sk) {
                        if vault === v { action(v) }
                        return
                    }
                    text = "Mot de passe maître incorrect."
                } catch {
                    text = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription
                    askKey = v.secretKeyId != nil
                }
            }
        }
    }

    // MARK: Profil

    /// Image choisie pour la photo de profil, au format des photos du coffre.
    func pickPhoto() -> String? {
        let panel = NSOpenPanel()
        panel.title = "Photo de profil"
        panel.message = "Choisis une image (PNG ou JPEG, moins de 400 Ko)."
        panel.allowedContentTypes = [.png, .jpeg, .webP]
        panel.allowsMultipleSelection = false
        guard panel.runModal() == .OK, let url = panel.url, let data = try? Data(contentsOf: url) else { return nil }
        guard data.count <= 400_000 else {
            error = "Cette image est trop lourde (maximum 400 Ko). Choisis une photo plus petite."
            return nil
        }
        let mime: String
        switch url.pathExtension.lowercased() {
        case "png": mime = "image/png"
        case "webp": mime = "image/webp"
        default: mime = "image/jpeg"
        }
        return "data:\(mime);base64,\(data.base64EncodedString())"
    }

    // MARK: Partage

    func shareVault(_ vaultId: String, name: String) {
        let folder = vaultURL?.deletingLastPathComponent()
        let suggested = Vault.freeSharedFile(in: folder ?? FileManager.default.homeDirectoryForCurrentUser, name: name).lastPathComponent
        guard let url = Panels.save(suggested, ext: "coffre-partage", title: "Partager « \(name) »",
                                    message: "Enregistre le coffre partagé dans un dossier synchronisé que les autres membres voient aussi (iCloud Drive, OneDrive, Dropbox…).",
                                    folder: folder) else { return }
        run("« \(name) » est maintenant partagé : invite des membres avec leur code de partage") { try $0.makeShared(vaultId, file: url) }
    }

    func joinShared() {
        guard let v = vault, let url = Panels.open(["coffre-partage"], title: "Rejoindre un coffre partagé",
                                                    message: "Choisis le fichier .coffre-partage que le propriétaire a partagé avec toi.") else { return }
        do {
            let p = try v.previewJoin(url)
            let role = Vault.roleLabels[p.role] ?? p.role
            let text = "Coffre de \(p.owner) · \(p.count) élément\(p.count > 1 ? "s" : "") · \(p.members) membre\(p.members > 1 ? "s" : "") · ton rôle : \(role).\n\nAvant de le rejoindre, vérifie avec \(p.owner) (de vive voix ou par téléphone) que l'empreinte de son identité est bien :\n\n\(p.ownerFingerprint)"
            guard Panels.confirm("Rejoindre « \(p.name) » ?", text, "Rejoindre") else { return }
            run("Coffre partagé « \(p.name) » rejoint") { try $0.join(p) }
        } catch { report(error) }
    }

    func leaveShared(_ vaultId: String, name: String) {
        guard Panels.confirm("Quitter « \(name) » ?", "Ses éléments disparaîtront de ton coffre. Le propriétaire pourra t'inviter de nouveau.", "Quitter", destructive: true) else { return }
        run("Coffre quitté") { try $0.leave(vaultId) }
    }

    func stopSharing(_ vaultId: String, name: String) {
        guard Panels.confirm("Arrêter le partage de « \(name) » ?", "Ses éléments reviennent dans ton coffre personnel et le fichier partagé est supprimé : les autres membres n'y auront plus accès.", "Arrêter le partage", destructive: true) else { return }
        run("Partage arrêté") { try $0.stopSharing(vaultId) }
    }

    func removeMember(_ vaultId: String, _ m: ShareMember) {
        guard Panels.confirm("Retirer \(m.name) ?", "La clé du coffre change : \(m.name) ne pourra plus lire les prochaines modifications. Change aussi les mots de passe qu'il ou elle a pu voir.", "Retirer", destructive: true) else { return }
        run("\(m.name) a été retiré") { try $0.removeMember(vaultId, memberId: m.id) }
    }

    // MARK: Coffres

    func deleteVault(_ vaultId: String, name: String) -> Bool {
        guard Panels.confirm("Supprimer le coffre « \(name) » ?", "Ses éléments passent dans la corbeille d'un autre coffre : tu peux encore les restaurer pendant 30 jours.", "Supprimer", destructive: true) else { return false }
        return run("Coffre supprimé") { try $0.deleteVault(vaultId) }
    }

    // MARK: Import, export, journal

    func importFile(_ format: Importers.Format, into vaultId: String) {
        guard let done = readImport(format, into: vaultId) else { return }
        let n = done.count
        var msg = "\(n) élément\(n > 1 ? "s" : "") importé\(n > 1 ? "s" : "") (tag « importé »)."
        if !done.warnings.isEmpty { msg += "\n\n" + done.warnings.prefix(10).joined(separator: "\n") }
        msg += "\n\nPense à supprimer le fichier exporté : il contient tes mots de passe en clair."
        let a = NSAlert(); a.messageText = "Import terminé"; a.informativeText = msg; a.runModal()
    }

    /// Choix du fichier et import ; nil si rien n'a été importé.
    func readImport(_ format: Importers.Format, into vaultId: String) -> (count: Int, warnings: [String])? {
        let exts = format == .proton ? ["zip", "json"] : [format.fileExtension]
        guard let v = vault, let url = Panels.open(exts, title: "Importer : \(format.label)") else { return nil }
        do {
            let r = try Importers.read(format, file: url)
            guard !r.items.isEmpty else { error = "Aucun élément trouvé dans ce fichier."; return nil }
            let n = try v.importItems(r, into: vaultId)
            refresh()
            return (n, r.warnings)
        } catch { report(error); refresh(); return nil }
    }

    func exportCSV() {
        guard vault != nil, Panels.confirm("Exporter en clair ?", "Le fichier CSV contiendra tes identifiants et mots de passe sans chiffrement. Supprime-le dès que tu n'en as plus besoin.", "Exporter") else { return }
        withOwner("Exporter ton coffre en clair") { [weak self] v in
            guard let self, let url = Panels.save("asukey-export.csv", ext: "csv", title: "Exporter les identifiants"), self.vault === v else { return }
            do { try Data(("\u{FEFF}" + v.exportCSV()).utf8).write(to: url, options: [.atomic]); self.refresh(); self.show("Export enregistré") }
            catch { self.report(error) }
        }
    }

    func exportAudit() {
        guard let v = vault, let url = Panels.save("asukey-journal.csv", ext: "csv", title: "Exporter le journal d'activité") else { return }
        do { try Data(("\u{FEFF}" + v.auditCSV()).utf8).write(to: url, options: [.atomic]); show("Journal exporté") }
        catch { report(error) }
    }

    // MARK: Mode voyage

    func startTravel() {
        guard let v = vault else { return }
        let plan = v.travelPreview()
        let text = "\(plan.leaving.count) coffre\(plan.leaving.count > 1 ? "s" : "") et \(plan.items) élément\(plan.items > 1 ? "s" : "") seront retirés de ce Mac et placés dans une archive chiffrée : \(plan.leaving.map(\.name).joined(separator: ", ")).\n\nRange l'archive ailleurs que sur ce Mac (clé USB restée à la maison, cloud). Sans elle, ces données ne sont plus sur l'appareil ; au retour, réintègre-la."
        guard Panels.confirm("Activer le Mode voyage ?", text, "Créer l'archive…") else { return }
        withOwner("Activer le Mode voyage") { [weak self] v in
            let suggested = Vault.freeTravelArchive(in: FileManager.default.homeDirectoryForCurrentUser).lastPathComponent
            guard let self, let url = Panels.save(suggested, ext: "coffre-voyage", title: "Archive de voyage"), self.vault === v else { return }
            self.run("Mode voyage activé") { try $0.enableTravel(archive: url) }
        }
    }

    func endTravel() {
        guard let url = Panels.open(["coffre-voyage"], title: "Réintégrer l'archive de voyage") else { return }
        var n = 0
        if run(nil, { n = try $0.disableTravel(archive: url) }) { show("Mode voyage désactivé : \(n) élément\(n > 1 ? "s" : "") réintégré\(n > 1 ? "s" : "")") }
    }

    // MARK: Kit d'urgence

    /// `explained` : Suki vient d'expliquer le kit (accueil), pas besoin de confirmer.
    func makeEmergencyKit(explained: Bool = false) {
        guard let v = vault else { return }
        let replace = v.hasRecovery ? "\n\nUne clé de récupération existe déjà : elle sera remplacée et l'ancien kit ne fonctionnera plus." : ""
        guard explained || Panels.confirm("Créer un kit d'urgence ?", "asukey crée une clé de récupération et l'enregistre dans un PDF à imprimer. Avec ce kit et une copie du coffre, on peut ouvrir ton coffre sans le mot de passe maître : range-le en lieu sûr." + replace, "Créer le kit…") else { return }
        if OwnerCheck.kitNeedsCheck(firstLaunch: explained && guiding, hasRecovery: v.hasRecovery) {
            withOwner("Créer un kit d'urgence") { [weak self] v in self?.writeEmergencyKit(v) }
        } else { writeEmergencyKit(v) }
    }

    private func writeEmergencyKit(_ v: Vault) {
        guard let path = vaultURL?.path, let url = Panels.save("Kit d'urgence asukey.pdf", ext: "pdf", title: "Kit d'urgence"), vault === v else { return }
        do {
            let code = try v.setupRecovery()
            let sk = vaultURL.flatMap { Vault.secretKeyId(of: $0) }.flatMap { Keychain.secretKey(id: $0) }
            try EmergencyKitPDF.make(owner: v.profileName, vaultPath: path, recoveryCode: code, secretKey: sk).write(to: url, options: [.atomic])
            refresh()
            NSWorkspace.shared.open(url)
        } catch { report(error) }
    }

    func chooseBackupFolder() {
        if let u = Panels.folder(title: "Dossier des sauvegardes") { backupFolder = u.path; refresh() }
    }
}
