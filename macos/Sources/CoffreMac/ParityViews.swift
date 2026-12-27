import AppKit
import CoffreKit
import ServiceManagement
import SwiftUI

// MARK: - Envoi sécurisé

struct SecureSendSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let item: Item
    @State private var hours = 7 * 24
    @State private var recipients = ""
    @State private var excluded: Set<Int> = []
    @State private var withNotes = false
    @State private var package: SecureSend.Package?
    @State private var saved = false
    @State private var copied: String?
    @State private var problem: String?
    @State private var busy = false
    @State private var shown = false

    private var choices: [SecureSend.Field] { SecureSend.choices(for: item) }
    private var chosen: [SecureSend.Field] { choices.enumerated().filter { !excluded.contains($0.offset) }.map(\.element) }
    private var empty: Bool { chosen.isEmpty && !(withNotes && !item.notes.isEmpty) }

    var body: some View {
        Group {
            if let package { done(package) } else { form }
        }
        .buttonStyle(SoftPillButton(height: 32))
        .onAppear { shown = true }
        .onDisappear { shown = false }
    }

    private var form: some View {
        SheetLayout(title: "Envoi sécurisé", detail: "asukey crée une page HTML chiffrée. Envoie le fichier et le code par deux canaux différents. Le destinataire ouvre la page dans son navigateur, sans compte.") {
            VStack(alignment: .leading, spacing: 14) {
                VStack(alignment: .leading, spacing: 6) {
                    Text("À envoyer").font(.callout.weight(.medium))
                    let list = choices
                    let count = list.count + (item.notes.isEmpty ? 0 : 1)
                    if count == 0 {
                        Text("Cet élément n'a rien à envoyer.").foregroundStyle(.secondary)
                    } else {
                        ScrollView {
                            VStack(alignment: .leading, spacing: 0) {
                                ForEach(list.indices, id: \.self) { i in
                                    Toggle(list[i].label, isOn: Binding(get: { !excluded.contains(i) }, set: { on in
                                        if on { excluded.remove(i) } else { excluded.insert(i) }
                                    }))
                                    .frame(height: 24)
                                }
                                if !item.notes.isEmpty { Toggle("Inclure les notes", isOn: $withNotes).frame(height: 24) }
                            }
                            .toggleStyle(.checkbox).tint(Theme.control).lineLimit(1)
                            .padding(.horizontal, 12).padding(.vertical, 6)
                            .frame(maxWidth: .infinity, alignment: .leading)
                        }
                        .frame(height: min(CGFloat(count) * 24 + 12, 168))
                        .background(RoundedRectangle(cornerRadius: Theme.cardRadius, style: .continuous).fill(Color.primary.opacity(0.05)))
                    }
                }
                SheetField(label: "Destinataires (facultatif)") {
                    TextField("Destinataires", text: $recipients, prompt: Text("Marie, Paul…"))
                }
                VStack(alignment: .leading, spacing: 6) {
                    Text("Disponible pendant").font(.callout.weight(.medium))
                    PillSegments(label: "Disponible pendant", selection: $hours,
                                 options: [(1, "1 heure"), (24, "1 jour"), (168, "7 jours"), (720, "30 jours")])
                }
                if let problem { Text(problem).foregroundStyle(Theme.alert).font(.callout).fixedSize(horizontal: false, vertical: true) }
            }
            .disabled(busy)
        } actions: {
            if busy { ProgressView().controlSize(.small); Text("Chiffrement…").font(.callout).foregroundStyle(.secondary).padding(.trailing, 4) }
            Button("Annuler") { dismiss() }.keyboardShortcut(.cancelAction)
            Button("Créer la page…") { create() }
                .keyboardShortcut(.defaultAction).buttonStyle(PillButton()).disabled(busy || empty)
        }
    }

    private func done(_ package: SecureSend.Package) -> some View {
        let names = package.codes.keys.sorted()
        return SheetLayout(title: saved ? "Page enregistrée" : "Page prête",
                           detail: saved ? "Transmets le code à part, par un autre moyen que le fichier." : "Enregistre la page, puis transmets le code à part.") {
            VStack(alignment: .leading, spacing: 12) {
                ScrollView {
                    VStack(spacing: 0) {
                        ForEach(names, id: \.self) { name in
                            HStack(spacing: 8) {
                                VStack(alignment: .leading, spacing: 1) {
                                    Text(name.isEmpty ? "Code" : name).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                                    Text(package.codes[name] ?? "").font(.body.monospaced()).textSelection(.enabled)
                                }
                                Spacer(minLength: 8)
                                Button(copied == name ? "Copié" : "Copier") {
                                    model.copy(package.codes[name] ?? "", secret: true, what: "Code copié")
                                    copied = name
                                }
                                .buttonStyle(SoftPillButton())
                                .accessibilityLabel(name.isEmpty ? "Copier le code" : "Copier le code de \(name)")
                            }
                            .padding(.horizontal, 12).frame(height: 48)
                        }
                    }
                }
                .frame(height: min(CGFloat(names.count) * 48, 240))
                .background(RoundedRectangle(cornerRadius: Theme.cardRadius, style: .continuous).fill(Color.primary.opacity(0.05)))
                if let problem { Text(problem).foregroundStyle(Theme.alert).font(.callout).fixedSize(horizontal: false, vertical: true) }
            }
        } actions: {
            Button("Fermer") { dismiss() }.keyboardShortcut(.cancelAction)
            if saved {
                Button("Enregistrer une autre copie…") { save(package) }
            } else {
                Button("Enregistrer la page…") { save(package) }.keyboardShortcut(.defaultAction).buttonStyle(PillButton())
            }
        }
    }

    private func create() {
        guard !busy, package == nil, !empty else { return }
        problem = nil
        busy = true
        let fields = chosen
        let names = recipients.split(whereSeparator: { $0 == "," || $0 == ";" }).map(String.init)
        let title = item.title, note = withNotes ? item.notes : "", validity = TimeInterval(hours * 3_600)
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
                save(made)
            } catch {
                problem = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription
            }
        }
    }

    /// Enregistre la page déjà créée : les codes affichés restent les siens.
    private func save(_ made: SecureSend.Package) {
        problem = nil
        guard let url = Panels.save("\(item.title)-envoi.html", ext: "html", title: "Enregistrer l'envoi sécurisé") else { return }
        do { try made.html.write(to: url, atomically: true, encoding: .utf8) }
        catch { problem = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription; return }
        guard !saved else { return }
        saved = true
        model.run("Envoi sécurisé enregistré") {
            try $0.recordSend(itemId: item.id, title: item.title, recipients: made.codes.keys.sorted())
        }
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
        SheetLayout(title: "Ouvrir un envoi reçu", detail: "Saisis le code reçu à part, puis choisis la page HTML.") {
            VStack(alignment: .leading, spacing: 12) {
                SecureField("Code", text: $code).modifier(PillField())
                if let result {
                    ScrollView {
                        Text(result).textSelection(.enabled).font(.callout)
                            .frame(maxWidth: .infinity, alignment: .leading).padding(12)
                    }
                    .frame(height: 200)
                    .background(RoundedRectangle(cornerRadius: Theme.cardRadius, style: .continuous).fill(Color.primary.opacity(0.05)))
                }
                if let problem { Text(problem).font(.callout).foregroundStyle(Theme.alert).fixedSize(horizontal: false, vertical: true) }
            }
        } actions: {
            if busy { ProgressView().controlSize(.small); Text("Ouverture…").font(.callout).foregroundStyle(.secondary).padding(.trailing, 4) }
            Button("Fermer") { dismiss() }.keyboardShortcut(.cancelAction)
            Button("Choisir la page…") { open() }.keyboardShortcut(.defaultAction).buttonStyle(PillButton()).disabled(busy || code.trimmingCharacters(in: .whitespaces).isEmpty)
        }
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
            if stage != .copy { IconButton("doc.on.doc", "Copier à nouveau") { if keep(flow, item) { update(flow) } }.frame(height: 20) }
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
        // Le navigateur va recouvrir la fenêtre : Suki garde les deux mots de passe à portée de main.
        SukiAnywhere.shared.accompany(item, flow.proposed)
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
    @AppStorage(Suki.key) private var suki = Suki.always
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
                    Text(suki == Suki.never ? "Garder asukey dans la barre des menus" : "Garder Suki dans la barre des menus")
                    Text("Un clic, et tu demandes un code, un mot de passe ou une fiche sans quitter ton app.")
                }
                SukiShortcutField()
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
    @AppStorage(SystemReach.key) private var spotlightItems = false
    @State private var openingSend = false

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
            Section {
                Toggle(isOn: $spotlightItems) {
                    Text("Mes fiches dans Spotlight et Siri")
                    Text("Leur titre et leur site, même coffre verrouillé. Jamais un identifiant, un mot de passe ni une note.")
                }
                .onChange(of: spotlightItems) { _ in SystemReach.shared.settingChanged() }
            } header: { Text("Ce que macOS connaît") } footer: {
                Text("Ces titres sont alors gardés par macOS hors du coffre chiffré. Coupe le réglage pour les effacer.")
            }
            Section("Envoi sécurisé") {
                LabeledContent {
                    Button("Ouvrir…") { openingSend = true }.disabled(model.vault == nil)
                } label: {
                    Text("Ouvrir un envoi reçu")
                    Text("La page HTML et le code reçus d'un autre utilisateur d'asukey.")
                }
            }
        }
        .sheet(isPresented: $openingSend) { OpenSendSheet().environmentObject(model).modifier(AccentTint()) }
        .onChange(of: model.phase) { if $0 != .unlocked { openingSend = false } }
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
                        Text(Suki.present ? "En attendant, demande à Suki" : "En attendant, la barre des menus")
                        Text(Suki.present ? "Depuis la barre des menus, elle retrouve un élément et copie son mot de passe ou son code."
                             : "L'icône d'asukey retrouve un élément et copie son mot de passe ou son code.")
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
        ("⌃⌘C", "Copier le code 2FA"), ("⇧⌘O", "Ouvrir le site"),
        ("⌘A", "Tout sélectionner"), ("⇧⌘A", "Tout désélectionner"),
        ("⌘[", "Page précédente"), ("⌘]", "Page suivante"), ("⌃⌘S", "Afficher ou masquer la barre latérale"),
        ("⇧⌘L", "Verrouiller"), ("⇧⌘,", "Compte"), ("⌘,", "Réglages"),
    ]
    /// Mêmes phrases que `AsukeyShortcuts`.
    private let phrases = ["Ouvre Netflix dans asukey", "Demande à asukey", "Génère un mot de passe avec asukey", "Verrouille asukey"]
    /// Dans la pilule de Suki, sur la ligne choisie.
    private let pill: [(String, String)] = [
        ("↩", "Faire ce qui est proposé"), ("⌥↩", "Copier le nom d'utilisateur"), ("⌃↩", "Copier le code 2FA"),
        ("⌘↩", "Ouvrir la fiche"), ("⌘O", "Ouvrir le site"),
    ]

    var body: some View {
        Form {
            Section { list(rows) }
            Section(Suki.present ? "Depuis toutes les apps, avec Suki" : "Depuis toutes les apps") {
                if let call = SukiShortcut.current { list([(call.label, Suki.present ? "Appeler Suki" : "Ouvrir la recherche")]) }
                list(pill)
            }
            Section {
                ForEach(phrases, id: \.self) { Text("« \($0) »") }
                Button("Ouvrir Raccourcis") { if let url = URL(string: "shortcuts://") { NSWorkspace.shared.open(url) } }
            } header: { Text("Avec Siri, Spotlight et Raccourcis") } footer: {
                Text("Pour dire le nom d'une fiche, active « Mes fiches dans Spotlight et Siri » dans Confidentialité. Un secret ne s'affiche jamais hors d'asukey.")
            }
        }
    }

    private func list(_ rows: [(String, String)]) -> some View {
        ForEach(rows, id: \.0) { row in
            LabeledContent(row.1) { Text(row.0).font(.system(.body, design: .rounded).weight(.medium)).tracking(1.5) }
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
                Button("Nouvelle clé SSH") { model.newItem(.sshkey) }.disabled(model.vault == nil)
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
    @State private var received: Received?

    private struct Received: Identifiable {
        let id = UUID()
        let owner: String
        let package: String
        let destination: URL
    }

    var body: some View {
        Form {
            Section("Contact de confiance") {
                Text("Crée un fichier d'accès d'urgence pour un proche. Lui seul pourra ouvrir une copie de ton coffre, avec son propre asukey. Le fichier reste valable tant que tu ne recrées pas ton coffre.")
                    .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                TextField("Code de partage", text: $code, prompt: Text("COFFRE1-…"))
                TextField("Note", text: $note, prompt: Text("Facultatif"))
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
        .sheet(item: $received) { r in
            MasterPasswordSheet(title: "Nouveau mot de passe maître", detail: "Il protège la copie du coffre de \(r.owner).", action: "Ouvrir",
                                asksCurrent: false) { _, next, _ in
                try await model.openEmergency(package: r.package, destination: r.destination, newPassword: next)
            }
            .modifier(AccentTint())
        }
        .onChange(of: model.phase) { if $0 != .unlocked { received = nil } }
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
            received = Received(owner: peek.owner, package: text, destination: dest)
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
                    if let problem { Text(problem).foregroundStyle(Theme.alert).font(.caption) }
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
    @State private var changing = false

    var body: some View {
        Button(model.deriving ? "Changement…" : "Changer…") { changing = true }
            .disabled(model.vault == nil || model.deriving)
            .sheet(isPresented: $changing) {
                let id = model.vault?.secretKeyId
                let kept = id.flatMap { Keychain.secretKey(id: $0) }
                MasterPasswordSheet(title: "Changer le mot de passe maître", detail: "La clé de récupération reste valable.", action: "Changer",
                                    missingSecretKey: id != nil && kept == nil, asksCurrent: true) { current, next, typed in
                    let sk = kept ?? (typed.isEmpty ? nil : typed)
                    try await model.changeMasterPassword(current: current, to: next, secretKey: sk)
                    if kept == nil, let id, let sk { Keychain.storeSecretKey(sk, id: id) }
                }
                .modifier(AccentTint())
            }
            .onChange(of: model.phase) { if $0 != .unlocked { changing = false } }
    }
}
