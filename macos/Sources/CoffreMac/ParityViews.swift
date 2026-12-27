import AppKit
import CoffreKit
import ServiceManagement
import SwiftUI

// MARK: - Envoi sécurisé

struct SecureSendSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let item: Item
    @State private var days = 7
    @State private var recipients = ""
    @State private var package: SecureSend.Package?
    @State private var problem: String?
    @State private var busy = false
    @State private var shown = false

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Envoi sécurisé").font(.title2.bold())
            Text("asukey crée une page HTML chiffrée. Envoie le fichier et le code par deux canaux différents. Le destinataire ouvre la page dans son navigateur, sans compte.")
                .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            Picker("Disponible pendant", selection: $days) {
                Text("1 jour").tag(1); Text("7 jours").tag(7); Text("30 jours").tag(30)
            }
            TextField("Destinataires (facultatif, séparés par des virgules)", text: $recipients)
            if let package {
                Text("Code à transmettre à part").font(.headline)
                ForEach(package.codes.keys.sorted(), id: \.self) { name in
                    HStack {
                        Text(name.isEmpty ? "Code" : name).foregroundStyle(.secondary)
                        Text(package.codes[name] ?? "").font(.body.monospaced()).textSelection(.enabled)
                        Spacer()
                        Button("Copier") { model.copy(package.codes[name] ?? "", secret: true, what: "Code copié") }
                    }
                }
            }
            if let problem { Text(problem).foregroundStyle(.red).font(.callout) }
            HStack {
                if busy { ProgressView().controlSize(.small); Text("Chiffrement…").font(.callout).foregroundStyle(.secondary) }
                Spacer()
                Button("Fermer") { dismiss() }.keyboardShortcut(.cancelAction)
                Button(package == nil ? "Créer la page…" : "Enregistrer la page…") { create() }
                    .keyboardShortcut(.defaultAction).buttonStyle(PillButton()).disabled(busy)
            }
        }
        .buttonStyle(SoftPillButton(height: 32))
        .padding(22)
        .frame(width: 520)
        .onAppear { shown = true }
        .onDisappear { shown = false }
    }

    private func create() {
        guard !busy else { return }
        problem = nil
        busy = true
        let fields = sendFields(item)
        let names = recipients.split(separator: ",").map(String.init)
        let title = item.title, note = item.notes, validity = TimeInterval(days * 86_400)
        let sender = model.vault?.profileName.isEmpty == false ? model.vault!.profileName : "asukey"
        let session = model.session
        Task { @MainActor in
            defer { busy = false }
            do {
                let made = try await Task.detached(priority: .userInitiated) {
                    try SecureSend.create(title: title, fields: fields, note: note, validity: validity, sender: sender, recipients: names)
                }.value
                guard shown, model.session == session else { return }
                package = made
                guard let url = Panels.save("\(item.title)-envoi.html", ext: "html", title: "Enregistrer l'envoi sécurisé") else { return }
                try made.html.write(to: url, atomically: true, encoding: .utf8)
                model.run("Envoi sécurisé enregistré") {
                    try $0.recordSend(itemId: item.id, title: item.title, recipients: names.map { $0.trimmingCharacters(in: .whitespaces) })
                }
            } catch {
                problem = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription
            }
        }
    }

    private func sendFields(_ item: Item) -> [SecureSend.Field] {
        var out: [SecureSend.Field] = []
        for f in item.category.fields where !item.field(f.key).isEmpty {
            out.append(.init(label: f.label, value: item.field(f.key), secret: f.secret))
        }
        for c in item.custom where !c.value.isEmpty {
            out.append(.init(label: c.label, value: c.value, secret: c.isSecret))
        }
        return out
    }
}

struct OpenSendSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var code = ""
    @State private var result: String?
    @State private var problem: String?
    @State private var busy = false

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Ouvrir un envoi reçu").font(.title2.bold())
            Text("Choisis la page HTML, puis saisis le code reçu à part.").font(.callout).foregroundStyle(.secondary)
            SecureField("Code", text: $code)
            if let result { Text(result).textSelection(.enabled).font(.callout) }
            if let problem { Text(problem).foregroundStyle(.red) }
            HStack {
                if busy { ProgressView().controlSize(.small); Text("Ouverture…").font(.callout).foregroundStyle(.secondary) }
                Spacer()
                Button("Fermer") { dismiss() }
                Button("Choisir la page…") { open() }.keyboardShortcut(.defaultAction).buttonStyle(PillButton()).disabled(busy || code.trimmingCharacters(in: .whitespaces).isEmpty)
            }
        }
        .buttonStyle(SoftPillButton(height: 32))
        .padding(22)
        .frame(width: 460)
    }

    private func open() {
        guard !busy else { return }
        problem = nil
        guard let url = Panels.open(["html", "htm"], title: "Envoi sécurisé reçu") else { return }
        busy = true
        let code = self.code, session = model.session
        Task { @MainActor in
            defer { busy = false }
            do {
                let opened = try await Task.detached(priority: .userInitiated) {
                    try SecureSend.open(html: try String(contentsOf: url, encoding: .utf8), code: code)
                }.value
                guard model.session == session else { return }
                var lines = [opened["title"]?.string ?? "Envoi"]
                for f in opened["fields"]?.array ?? [] {
                    lines.append("\(f["label"]?.string ?? "") : \(f["value"]?.string ?? "")")
                }
                if let note = opened["note"]?.string, !note.isEmpty { lines.append(note) }
                result = lines.joined(separator: "\n")
            } catch {
                problem = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription
            }
        }
    }
}

// MARK: - Changer un mot de passe pas à pas

/// Trois étapes, une à la fois : copier le nouveau mot de passe, le changer sur le site, confirmer. Suki porte l'étape en cours.
/// L'ancien reste dans la fiche jusqu'à la confirmation ; quitter la page ne perd rien (« Reprendre » dans la fiche et dans la
/// Sentinelle).
struct PasswordChangePage: View {
    @EnvironmentObject var model: AppModel
    let request: PasswordChangeRequest
    @State private var flow: PasswordChangeFlow?
    /// Étape suivante en attente de l'analyse à jour.
    @State private var waiting: PasswordChangeFlow?

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                if let flow {
                    let item = flow.step.flatMap { s in model.items.first { $0.id == s.id } }
                    HStack {
                        Button(action: close) { Label(backTitle, systemImage: "chevron.left").font(.system(size: 14)).foregroundStyle(Theme.link) }
                            .buttonStyle(.plain).keyboardShortcut(.cancelAction).help("Arrêter et revenir (Échap)")
                        Spacer()
                        if item != nil { Text(flow.left == 1 ? "Le dernier" : "Encore \(flow.left)").font(.system(size: 13)).foregroundStyle(.secondary) }
                    }
                    if let step = flow.step, let item { change(flow, step, item) } else { done(flow) }
                }
            }
            .padding(.horizontal, 32).padding(.top, 20).padding(.bottom, 92)
            .frame(maxWidth: 700, alignment: .leading)
            .frame(maxWidth: .infinity)
        }
        .background(Theme.page)
        .disabled(waiting != nil)
        .onAppear {
            guard flow == nil else { return }
            start()
        }
        // L'analyse est refaite en arrière-plan : on reprend quand elle correspond au coffre.
        .onChange(of: model.reportRevision) { _ in
            guard model.phase == .unlocked, !model.reportPending else { return }
            if let next = waiting ?? flow { waiting = nil; update(next) } else { start() }
        }
    }

    private func start() {
        guard !model.reportPending else { return }
        let first = request.itemId.flatMap { id in model.items.first { $0.id == id } }
        update(PasswordChangeFlow(report: model.report, startingWith: first) { model.vault?.canEdit($0.vaultId) ?? false })
    }

    private var backTitle: String { model.filter == .sentinel ? "Sentinelle" : "Retour" }
    private func close() { model.passwordChange = nil }

    private func update(_ value: PasswordChangeFlow) {
        // Coffre tout juste modifié : l'analyse précédente pourrait proposer un élément déjà réglé.
        if model.reportPending { waiting = value; return }
        waiting = nil
        var next = value
        next.settle(report: model.report, items: model.items) { Generator.generate(model.generator) }
        flow = next
    }

    @ViewBuilder
    private func change(_ flow: PasswordChangeFlow, _ step: PasswordChangeFlow.Step, _ item: Item) -> some View {
        let hasSite = ChangePasswordPage.canOpen(item.field("url"))
        let stage = flow.stage(item, hasSite: hasSite)
        HStack(spacing: 14) {
            ItemIcon(item: item, size: 48)
            VStack(alignment: .leading, spacing: 2) {
                Text(item.title).font(.system(size: 26, weight: .semibold)).lineLimit(1).accessibilityAddTraits(.isHeader)
                Text(item.subtitle).font(.system(size: 13)).foregroundStyle(.secondary).lineLimit(1)
            }
        }
        Text(PasswordChangeFlow.why(item, kind: step.kind, items: model.items))
            .font(.system(size: 14)).fixedSize(horizontal: false, vertical: true)
        hero(flow, item, stage, hasSite)
        HStack(spacing: 10) {
            Text(Self.colored(flow.proposed)).font(.system(size: 16, design: .monospaced)).textSelection(.enabled)
                .fixedSize(horizontal: false, vertical: true)
                .accessibilityLabel("Nouveau mot de passe").accessibilityValue(flow.proposed)
            Spacer(minLength: 0)
            if stage != .copy { IconButton("doc.on.doc", "Copier à nouveau") { if keep(flow, item) { update(flow) } } }
        }
        .padding(.horizontal, 20).padding(.vertical, 12).frame(minHeight: 46)
        .background(RoundedRectangle(cornerRadius: 23, style: .circular).fill(Color.primary.opacity(0.07)))
        HStack(spacing: 8) {
            if stage == .copy {
                Button("En proposer un autre") {
                    var f = flow
                    f.propose(Generator.generate(model.generator))
                    update(f)
                }
            } else {
                Button("Copier l'ancien") { model.copy(item.field("password"), secret: true, what: "Ancien mot de passe copié") }
                if stage == .site { Button("C'est déjà fait") { var f = flow; f.siteOpened = true; update(f) } }
                if stage == .confirm && hasSite { Button("Rouvrir le site") { openSite(flow, item) } }
            }
            if item.pendingPassword != nil { Button("Je ne l'ai pas changé") { abandon(flow, item) } }
        }
        .buttonStyle(SoftPillButton())
        Text("Tant que tu n'as pas confirmé, ta fiche garde l'ancien mot de passe : tu ne peux pas te retrouver bloqué dehors.")
            .font(.system(size: 13)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        CardDivider(inset: 0)
        HStack(spacing: 8) {
            Button("Plus tard") { var f = flow; f.next(); update(f) }
            Button("Modifier la fiche…") { model.edit(item) }
            if !step.kind.isEmpty { Button("Ignorer cette alerte") { ignore(flow, item, step.kind) } }
        }
        .buttonStyle(SoftPillButton())
    }

    /// L'étape en cours : ce qu'il faut faire, et le bouton.
    @ViewBuilder
    private func hero(_ flow: PasswordChangeFlow, _ item: Item, _ stage: PasswordChangeFlow.Stage, _ hasSite: Bool) -> some View {
        switch stage {
        case .copy:
            PillHero(mood: .focused, title: "Copie le nouveau mot de passe",
                     detail: "asukey le garde de côté dans la fiche. Tu le colleras ensuite \(hasSite ? "sur le site" : "là où il sert").",
                     step: 1, action: "Copier") { if keep(flow, item) { update(flow) } }
        case .site:
            PillHero(mood: .focused, title: "Change-le sur le site",
                     detail: "asukey ouvre la page de changement. Le site te demandera sans doute l'ancien.",
                     step: 2, action: "Ouvrir le site") { openSite(flow, item) }
        case .confirm:
            PillHero(mood: .curious, title: hasSite ? "C'est changé sur le site ?" : "Change-le là où il sert, puis confirme",
                     detail: hasSite ? "Confirme seulement quand le site a accepté le nouveau mot de passe."
                        : "Dans l'application ou sur l'appareil concerné : cette fiche n'a pas d'adresse de site.",
                     step: 3, action: hasSite ? "Oui, c'est changé" : "C'est changé") { confirm(flow, item) }
        }
    }

    private func done(_ flow: PasswordChangeFlow) -> some View {
        let clear = model.alertIds.isEmpty
        return PillHero(mood: clear || flow.changed > 0 ? .happy : .calm, title: clear ? "Tout est en ordre" : "C'est tout pour cette fois",
                        detail: PasswordChangeFlow.changedText(flow.changed) + " " + PasswordChangeFlow.inOrder(model.report),
                        action: "Terminé", run: close)
    }

    /// Chiffres en bleu, symboles en rouge : plus facile à relire.
    private static func colored(_ password: String) -> AttributedString {
        var out = AttributedString()
        for ch in password {
            var part = AttributedString(String(ch))
            if ch.isNumber { part.foregroundColor = Theme.link } else if !ch.isLetter { part.foregroundColor = Theme.alert }
            out += part
        }
        return out
    }

    // MARK: Actions

    /// Garde le nouveau mot de passe à côté de l'ancien, puis le copie : jamais un mot de passe copié et perdu.
    private func keep(_ flow: PasswordChangeFlow, _ item: Item) -> Bool {
        // Pas encore dans le fichier : on ne le donne pas à coller sur un site.
        guard model.run(nil, { try $0.setPendingPassword(item.id, flow.proposed) }), model.unsaved == nil else { return false }
        model.copy(flow.proposed, secret: true, what: "Nouveau mot de passe copié")
        return true
    }

    private func openSite(_ flow: PasswordChangeFlow, _ item: Item) {
        if item.pendingPassword != flow.proposed && !keep(flow, item) { return }
        var f = flow
        f.siteOpened = true
        update(f)
        model.openChangePassword(item)
    }

    private func confirm(_ flow: PasswordChangeFlow, _ item: Item) {
        guard model.run("\(item.title) est à jour. L'ancien mot de passe reste dans l'historique de la fiche.", { try $0.confirmPendingPassword(item.id) }) else { return }
        model.breached?.remove(item.id)
        var f = flow
        f.confirmed()
        update(f)
    }

    private func abandon(_ flow: PasswordChangeFlow, _ item: Item) {
        guard model.run(nil, { try $0.setPendingPassword(item.id, nil) }) else { return }
        var f = flow
        f.abandoned()
        update(f)
    }

    private func ignore(_ flow: PasswordChangeFlow, _ item: Item, _ kind: String) {
        guard model.run("Alerte ignorée pour « \(item.title) »", { try $0.setAlertIgnored(item.id, kind, true) }) else { return }
        if kind == "breached" { model.breached?.remove(item.id) }
        var f = flow
        f.next()
        update(f)
    }

}

// MARK: - Réglages ajoutés

struct GeneralMacTab: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("menuBarIcon") private var menuBar = true
    @AppStorage("launchAtLogin") private var launchAtLogin = false
    @AppStorage("markdownNotes") private var markdownNotes = true
    @AppStorage("prefillUsername") private var prefillUsername = true
    @AppStorage("defaultVaultId") private var defaultVaultId = ""
    @AppStorage("openFilter") private var openFilter = "all"
    @AppStorage("updatesCheck") private var updatesCheck = true

    var body: some View {
        Form {
            Section {
                Toggle(isOn: $launchAtLogin) { Text("Ouvrir asukey à la connexion") }
                    .onChange(of: launchAtLogin) { on in setLaunch(on) }
                Toggle(isOn: $menuBar) {
                    Text("Garder asukey dans la barre des menus")
                    Text("L'icône ouvre l'accès rapide : chercher un élément et copier son mot de passe.")
                }
            }
            Section("Éléments") {
                Toggle(isOn: $prefillUsername) {
                    Text("Préremplir le nom d'utilisateur")
                    Text("Avec le plus souvent utilisé, sinon l'e-mail du profil.")
                }
                Toggle(isOn: $markdownNotes) {
                    Text("Mettre en forme les notes")
                    Text("Gras, italique et liens écrits en Markdown.")
                }
            }
            Section("Par défaut") {
                if let v = model.vault {
                    Picker("Enregistrer les nouveaux éléments dans", selection: $defaultVaultId) {
                        Text("Suggérer un coffre").tag("")
                        ForEach(v.vaults.filter { !$0.shared }) { ref in Text(ref.name).tag(ref.id) }
                    }
                }
                Picker("Ouvrir asukey sur", selection: $openFilter) {
                    Text("Tous les éléments").tag("all")
                    Text("Favoris").tag("favorites")
                }
            }
            Section("Mises à jour") {
                Toggle("Rechercher les mises à jour automatiquement", isOn: $updatesCheck)
                LabeledContent("Version", value: UpdateInfo.current)
                Button("Rechercher maintenant") { Task { await model.checkForUpdates(manual: true) } }
            }
        }
    }

    private func setLaunch(_ on: Bool) {
        do {
            if on { try SMAppService.mainApp.register() }
            else { try SMAppService.mainApp.unregister() }
        } catch {
            model.error = "Le démarrage à la connexion n'a pas pu être modifié : \(error.localizedDescription)"
        }
    }
}

struct PrivacyTab: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("breachCheck") private var breachCheck = false
    @AppStorage("updatesCheck") private var updatesCheck = true
    @AppStorage(SiteLogos.settingKey) private var siteLogos = true

    var body: some View {
        Form {
            Section {
                Toggle(isOn: $siteLogos) {
                    Text("Logos des sites")
                    Text("Demandés directement à chaque site enregistré. Seul le nom du site est envoyé.")
                }
                .onChange(of: siteLogos) { on in if !on { SiteLogos.shared.clear() } }
                Toggle(isOn: $breachCheck) {
                    Text("Vérifier les fuites de mots de passe")
                    Text("Have I Been Pwned ne reçoit que les 5 premiers caractères d'une empreinte, jamais le mot de passe.")
                }
                Toggle(isOn: $updatesCheck) {
                    Text("Rechercher les mises à jour")
                    Text("Une fois par jour, sur le site d'asukey.")
                }
            } header: { Text("Ce qui peut sortir de ce Mac") } footer: {
                Text("asukey n'a ni compte en ligne ni statistiques d'utilisation.")
            }
            Section("Envoi sécurisé") {
                LabeledContent {
                    Button("Ouvrir…") { model.openingSend = true }.disabled(model.vault == nil)
                } label: {
                    Text("Ouvrir un envoi reçu")
                    Text("La page HTML et le code reçus d'un autre utilisateur d'asukey.")
                }
            }
        }
    }
}

enum CapturePrivacy {
    static func apply() {
        let hide = UserDefaults.standard.bool(forKey: "hideFromCapture")
        for window in NSApp.windows {
            window.sharingType = hide ? .none : .readOnly
        }
    }
}

struct BrowserTab: View {
    var body: some View {
        Form {
            Section {
                Label {
                    VStack(alignment: .leading, spacing: 4) {
                        Text("Remplissage dans Safari et les apps")
                        Text("Pas encore disponible : l'extension est prête, mais son installation demande une signature d'Apple.")
                            .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    }
                } icon: { Image(systemName: "safari").foregroundStyle(.secondary) }
                Label {
                    VStack(alignment: .leading, spacing: 4) {
                        Text("En attendant, l'accès rapide")
                        Text("L'icône d'asukey dans la barre des menus retrouve un élément et copie son mot de passe.")
                            .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    }
                } icon: { Image(systemName: "menubar.rectangle").foregroundStyle(.secondary) }
            } footer: {
                Text("L'extension Chrome, Edge et Firefox fonctionne pour l'instant avec la version Windows.")
            }
        }
    }
}

struct ShortcutsTab: View {
    private let rows: [(String, String)] = [
        ("⌘F", "Rechercher"), ("⌘N", "Nouvel identifiant"), ("⌘E", "Modifier"),
        ("⌘D", "Favori"), ("⇧⌘C", "Copier le mot de passe"), ("⌥⌘C", "Copier le nom d'utilisateur"),
        ("⌃⌘C", "Copier le code 2FA"), ("⇧⌘L", "Verrouiller"), ("⇧⌘,", "Compte"), ("⌘,", "Réglages"),
    ]

    var body: some View {
        Form {
            Section {
                ForEach(rows, id: \.0) { row in
                    LabeledContent(row.1) { Text(row.0).font(.system(.body, design: .rounded).weight(.medium)).tracking(1.5) }
                }
            }
        }
    }
}

struct DeveloperTab: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        Form {
            Section("Clés SSH et clés d'API") {
                let keys = model.items.filter { $0.isActive && ($0.category == .sshkey || $0.category == .apikey || $0.category == .environment) }
                if keys.isEmpty {
                    Text("Aucune clé pour l'instant.").foregroundStyle(.secondary)
                }
                ForEach(keys) { item in
                    HStack {
                        ItemIcon(item: item, size: 24)
                        VStack(alignment: .leading) {
                            Text(item.title)
                            Text(item.subtitle).font(.caption).foregroundStyle(.secondary)
                        }
                        Spacer()
                        if !item.field("publicKey").isEmpty {
                            Button("Copier la clé publique") { model.copy(item.field("publicKey"), secret: false, what: "Clé publique copiée") }
                        }
                    }
                }
                Button("Nouvelle clé SSH") { model.newItem(.sshkey) }
                Text("L'agent SSH de la version Windows (ssh et git sans fichier sur le disque) n'est pas encore disponible sur Mac. Les clés restent dans le coffre et se copient depuis la fiche.")
                    .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
        }
    }
}

struct EmergencyTab: View {
    @EnvironmentObject var model: AppModel
    @State private var code = ""
    @State private var note = ""

    var body: some View {
        Form {
            Section("Contact de confiance") {
                Text("Crée un fichier d'accès d'urgence pour un proche. Lui seul pourra ouvrir une copie de ton coffre, avec son propre asukey. Le fichier reste valable tant que tu ne recrées pas ton coffre.")
                    .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                TextField("Code de partage du contact", text: $code)
                    .textFieldStyle(.roundedBorder)
                TextField("Note (facultatif)", text: $note)
                    .textFieldStyle(.roundedBorder)
                Button("Créer le fichier…") { grant() }.disabled(code.trimmingCharacters(in: .whitespaces).isEmpty || model.vault == nil)
                ForEach(model.vault?.emergencyContacts ?? []) { c in
                    HStack {
                        VStack(alignment: .leading) {
                            Text(c.name)
                            Text(c.fingerprint).font(.caption.monospaced()).foregroundStyle(.secondary)
                        }
                        Spacer()
                        Button("Retirer de la liste") { model.run("Contact retiré") { try $0.forgetEmergencyContact(c.id) } }
                    }
                }
            }
            Section("Ouvrir un accès reçu") {
                Text("Ouvre le fichier .coffre-secours d'un proche. asukey crée une copie de son coffre, protégée par un mot de passe que tu choisis.")
                    .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                Button(model.deriving ? "Ouverture…" : "Ouvrir…") { openReceived() }.disabled(model.vault == nil || model.deriving)
            }
        }
    }

    private func grant() {
        guard let v = model.vault else { return }
        do {
            let text = try v.createEmergencyAccess(contactShareCode: code, note: note)
            model.refresh()
            guard let url = Panels.save("acces-urgence.coffre-secours", ext: "coffre-secours", title: "Accès d'urgence") else { return }
            try text.write(to: url, atomically: true, encoding: .utf8)
            model.show("Accès d'urgence enregistré")
        } catch { model.report(error) }
    }

    private func openReceived() {
        guard model.vault != nil, let url = Panels.open(["coffre-secours"], title: "Accès d'urgence reçu") else { return }
        do {
            let text = try String(contentsOf: url, encoding: .utf8)
            let peek = try Vault.peekEmergency(text)
            guard Panels.confirm("Ouvrir l'accès de \(peek.owner) ?", "asukey crée une copie du coffre. Tu choisiras ensuite un nouveau mot de passe maître.", "Continuer") else { return }
            guard let dest = Panels.save("coffre-\(peek.owner).vault", ext: "vault", title: "Enregistrer la copie du coffre") else { return }
            let alert = NSAlert()
            alert.messageText = "Nouveau mot de passe maître"
            alert.informativeText = "Au moins 10 caractères. Il protège la copie du coffre de \(peek.owner)."
            let field = NSSecureTextField(frame: NSRect(x: 0, y: 0, width: 260, height: 24))
            alert.accessoryView = field
            alert.addButton(withTitle: "Ouvrir")
            alert.addButton(withTitle: "Annuler")
            guard alert.runModal() == .alertFirstButtonReturn else { return }
            let password = field.stringValue
            Task { await model.openEmergency(package: text, destination: dest, newPassword: password) }
        } catch { model.report(error) }
    }
}

struct GeneratorTab: View {
    @AppStorage("aliasService") private var service = ""
    @AppStorage("aliasToken") private var token = ""
    @AppStorage("aliasServer") private var server = ""
    @AppStorage("aliasDomain") private var domain = ""
    @State private var site = ""
    @State private var created = ""
    @State private var problem: String?

    var body: some View {
        Form {
            Section("Générateur") {
                Text("Le générateur s'ouvre depuis l'éditeur d'un élément, bouton à côté du mot de passe.")
                    .font(.callout).foregroundStyle(.secondary)
            }
            Section("Alias e-mail") {
                Picker("Service", selection: $service) {
                    Text("Aucun").tag("")
                    ForEach(EmailAliases.services, id: \.self) { s in Text(EmailAliases.label(s)).tag(s) }
                }
                if !service.isEmpty {
                    SecureField("Jeton d'API", text: $token)
                    TextField("Serveur (laisser vide pour le service)", text: $server)
                    if service == EmailAliases.addy { TextField("Domaine addy.io", text: $domain) }
                    if let url = URL(string: EmailAliases.tokenPage(service)) {
                        Link("Créer un jeton chez \(EmailAliases.label(service))", destination: url)
                    }
                    TextField("Site", text: $site)
                    Button("Créer un alias") { Task { await make() } }
                    if !created.isEmpty { Text(created).textSelection(.enabled) }
                    if let problem { Text(problem).foregroundStyle(.red).font(.caption) }
                }
            }
        }
    }

    private func make() async {
        problem = nil
        do {
            created = try await EmailAliases.create(service: service, token: token, site: site, domain: domain, server: server)
        } catch {
            problem = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription
        }
    }
}

struct MasterPasswordRow: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        Button(model.deriving ? "Changement…" : "Changer…") { change() }
            .disabled(model.vault == nil || model.deriving)
    }

    private func change() {
        guard model.vault != nil else { return }
        let alert = NSAlert()
        alert.messageText = "Nouveau mot de passe maître"
        alert.informativeText = "Au moins 10 caractères. La clé de récupération reste valable."
        let field = NSSecureTextField(frame: NSRect(x: 0, y: 0, width: 260, height: 24))
        alert.accessoryView = field
        alert.addButton(withTitle: "Changer")
        alert.addButton(withTitle: "Annuler")
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        let sk = model.vaultURL.flatMap { Vault.secretKeyId(of: $0) }.flatMap { Keychain.secretKey(id: $0) }
        let password = field.stringValue
        Task { await model.changeMasterPassword(password, secretKey: sk) }
    }
}
