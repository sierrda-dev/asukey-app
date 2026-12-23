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
                Spacer()
                Button("Fermer") { dismiss() }.keyboardShortcut(.cancelAction)
                Button(package == nil ? "Créer la page…" : "Enregistrer la page…") { create() }
                    .keyboardShortcut(.defaultAction)
            }
        }
        .padding(22)
        .frame(width: 520)
    }

    private func create() {
        problem = nil
        do {
            let fields = sendFields(item)
            let names = recipients.split(separator: ",").map(String.init)
            let made = try SecureSend.create(
                title: item.title, fields: fields, note: item.notes,
                validity: TimeInterval(days * 86_400),
                sender: model.vault?.profileName.isEmpty == false ? model.vault!.profileName : "asukey",
                recipients: names)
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

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Ouvrir un envoi reçu").font(.title2.bold())
            Text("Choisis la page HTML, puis saisis le code reçu à part.").font(.callout).foregroundStyle(.secondary)
            SecureField("Code", text: $code)
            if let result { Text(result).textSelection(.enabled).font(.callout) }
            if let problem { Text(problem).foregroundStyle(.red) }
            HStack {
                Spacer()
                Button("Fermer") { dismiss() }
                Button("Choisir la page…") { open() }.keyboardShortcut(.defaultAction).disabled(code.trimmingCharacters(in: .whitespaces).isEmpty)
            }
        }
        .padding(22)
        .frame(width: 460)
    }

    private func open() {
        problem = nil
        guard let url = Panels.open(["html", "htm"], title: "Envoi sécurisé reçu") else { return }
        do {
            let html = try String(contentsOf: url, encoding: .utf8)
            let opened = try SecureSend.open(html: html, code: code)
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

// MARK: - Réparation Sentinelle

struct RepairSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var queue: [(id: String, kind: String)] = []
    @State private var index = 0
    @State private var proposed = ""
    @State private var fixed = 0

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack {
                Text("Réparer ma sécurité").font(.title2.bold())
                Spacer()
                Text(queue.isEmpty ? "" : "\(min(index + 1, queue.count)) sur \(queue.count)").foregroundStyle(.secondary)
            }
            Text("Les mots de passe compromis d'abord, puis les réutilisés, puis les faibles.").font(.callout).foregroundStyle(.secondary)
            if index >= queue.count {
                Text(fixed == 0 ? "Réparation terminée." : "\(fixed) mot\(fixed > 1 ? "s" : "") de passe réparé\(fixed > 1 ? "s" : "").")
                HStack { Spacer(); Button("Fermer") { dismiss() }.keyboardShortcut(.defaultAction) }
            } else if let item = current {
                HStack(spacing: 12) {
                    ItemIcon(item: item, size: 40)
                    VStack(alignment: .leading) {
                        Text(item.title).font(.headline)
                        Text(kindLabel(queue[index].kind)).foregroundStyle(.secondary)
                    }
                }
                Text(proposed).font(.system(.title3, design: .monospaced)).textSelection(.enabled)
                StrengthBadge(password: proposed)
                HStack {
                    Button("Nouveau") { proposed = Generator.generate(GeneratorOptions()) }
                    Button("Copier") { model.copy(proposed, secret: true, what: "Mot de passe copié") }
                    if ChangePasswordPage.canOpen(item.field("url")) {
                        Button("Ouvrir le site") { model.openChangePassword(item) }
                    }
                    Spacer()
                    Button("Passer") { advance(saved: false) }
                    Button("Enregistrer") { save(item) }.keyboardShortcut(.defaultAction)
                        .disabled(!(model.vault?.canEdit(item.vaultId) ?? false))
                }
            }
        }
        .padding(22)
        .frame(width: 560)
        .onAppear { start() }
    }

    private var current: Item? {
        guard index < queue.count else { return nil }
        return model.items.first { $0.id == queue[index].id }
    }

    private func kindLabel(_ kind: String) -> String {
        switch kind {
        case "breached": return "Mot de passe compromis"
        case "reused": return "Mot de passe réutilisé"
        default: return "Mot de passe faible"
        }
    }

    private func start() {
        let report = model.report
        var seen = Set<String>()
        var built: [(String, String)] = []
        func add(_ items: [Item], _ kind: String) {
            for it in items where seen.insert(it.id).inserted && !it.field("password").isEmpty && (model.vault?.canEdit(it.vaultId) ?? false) {
                built.append((it.id, kind))
            }
        }
        add(report.breached, "breached")
        add(report.reused, "reused")
        add(report.weak, "weak")
        queue = built
        proposed = Generator.generate(GeneratorOptions())
        skipResolved()
    }

    private func skipResolved() {
        let live = model.report
        while index < queue.count {
            let id = queue[index].id
            let still = live.breached.contains { $0.id == id } || live.reused.contains { $0.id == id } || live.weak.contains { $0.id == id }
            if model.items.contains(where: { $0.id == id }) && still { break }
            index += 1
        }
        proposed = Generator.generate(GeneratorOptions())
    }

    private func save(_ item: Item) {
        var next = item
        next.setField("password", proposed)
        if model.run(nil, { try $0.upsert(next) }) {
            fixed += 1
            advance(saved: true)
        }
    }

    private func advance(saved: Bool) {
        index += 1
        skipResolved()
        _ = saved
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
                Button("Ouvrir…") { openReceived() }.disabled(model.vault == nil)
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
        guard let contact = model.vault, let url = Panels.open(["coffre-secours"], title: "Accès d'urgence reçu") else { return }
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
            _ = try Vault.openEmergency(package: text, contact: contact, destination: dest, newPassword: field.stringValue)
            model.show("Copie enregistrée. Ouvre-la avec « Ouvrir un autre coffre ».")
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
        Button("Changer…") { change() }
            .disabled(model.vault == nil)
    }

    private func change() {
        guard let v = model.vault else { return }
        let alert = NSAlert()
        alert.messageText = "Nouveau mot de passe maître"
        alert.informativeText = "Au moins 10 caractères. La clé de récupération reste valable."
        let field = NSSecureTextField(frame: NSRect(x: 0, y: 0, width: 260, height: 24))
        alert.accessoryView = field
        alert.addButton(withTitle: "Changer")
        alert.addButton(withTitle: "Annuler")
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        let sk = model.vaultURL.flatMap { Vault.secretKeyId(of: $0) }.flatMap { Keychain.secretKey(id: $0) }
        model.run("Mot de passe maître changé") { try $0.changeMasterPassword(field.stringValue, secretKey: sk) }
        _ = v
    }
}
