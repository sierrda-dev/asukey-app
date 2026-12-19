import AppKit
import CoffreKit
import SwiftUI

/// Sentinelle : score de sécurité, mots de passe faibles, réutilisés, comptes en double.
struct SentinelView: View {
    @EnvironmentObject var model: AppModel
    @State private var repairing = false

    var body: some View {
        let r = report
        let tfa = model.items.filter { $0.isActive && SignInSecurity($0)?.offer(ignored: $0.ignored) == .twoFactor }
        let issues = r.weak.count + r.reused.count + r.duplicates.count + tfa.count + (model.breachCheck ? r.breached.count : 0)
        List(selection: Binding(
            get: { model.selections.first },
            set: { model.selection = $0 }
        )) {
            Section {
                HStack(spacing: 16) {
                    ZStack {
                        Circle().stroke(Color.secondary.opacity(0.15), lineWidth: 8)
                        Circle().trim(from: 0, to: CGFloat(r.score) / 100)
                            .stroke(color(r.score), style: StrokeStyle(lineWidth: 8, lineCap: .round)).rotationEffect(.degrees(-90))
                        Text("\(r.score)").font(.title2.weight(.semibold).monospacedDigit())
                    }
                    .frame(width: 70, height: 70)
                    VStack(alignment: .leading, spacing: 4) {
                        Text(headline(r, issues: issues)).font(.headline)
                        Text(r.total == 0
                             ? "Ajoute des identifiants pour que Sentinelle puisse analyser tes mots de passe, localement sur ce Mac."
                             : "\(r.total) mot\(r.total > 1 ? "s" : "") de passe analysé\(r.total > 1 ? "s" : "") sur ce Mac, sans rien envoyer en ligne.")
                            .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    }
                }
                .padding(.vertical, 6)
            }
            if issues > 0 {
                Section {
                    Button("Réparer les alertes…") { repairing = true }
                        .help("Changer un par un les mots de passe compromis, réutilisés et faibles")
                }
            }
            if r.total > 0 && issues == 0 {
                Section {
                    Label("Rien à corriger pour l'instant : continue comme ça.", systemImage: "checkmark.seal.fill")
                        .foregroundStyle(.green)
                        .padding(.vertical, 2)
                }
            }
            if model.breachCheck {
                group("Mots de passe compromis", "exclamationmark.shield", r.breached, .red)
                if let status = model.breachStatus { Text(status).font(.callout).foregroundStyle(.secondary) }
            } else {
                Section {
                    VStack(alignment: .leading, spacing: 8) {
                        Text("Vérifier si tes mots de passe apparaissent dans des fuites de données connues (Have I Been Pwned). Seuls les 5 premiers caractères d'une empreinte de chaque mot de passe sont envoyés, jamais le mot de passe.")
                            .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                        Button("Activer la vérification des fuites") { model.breachCheck = true; Task { await model.checkBreaches() } }
                    }
                    .padding(.vertical, 4)
                } header: { Label("Mots de passe compromis", systemImage: "exclamationmark.shield") }
            }
            group("Mots de passe faibles", "exclamationmark.triangle", r.weak, .red)
            group("Mots de passe réutilisés", "arrow.triangle.2.circlepath", r.reused, .orange)
            group("Comptes en double", "square.on.square", r.duplicates, .yellow, change: false)
            // Sites qui proposent la double authentification, pas encore activée (comme Windows).
            if !tfa.isEmpty { group("2FA à activer", "lock.shield", tfa, .blue, change: false) }
        }
        .navigationTitle("Sentinelle")
        .task(id: model.items.count) { if model.breachCheck { await model.checkBreaches() } }
        .sheet(isPresented: $repairing) { RepairSheet().environmentObject(model) }
    }

    private func headline(_ r: SentinelReport, issues: Int) -> String {
        if r.total == 0 { return "Sentinelle est prête" }
        if issues == 0 { return "Tout est en ordre" }
        return r.score >= 80 ? "Bonne santé" : r.score >= 50 ? "À améliorer" : "Attention"
    }

    @ViewBuilder
    private func group(_ title: String, _ symbol: String, _ items: [Item], _ tint: Color, change: Bool = true) -> some View {
        Section {
            if items.isEmpty {
                Label("Rien à signaler", systemImage: "checkmark.circle").foregroundStyle(.secondary)
            } else {
                ForEach(items) { item in
                    HStack(spacing: 10) {
                        ItemIcon(item: item, size: 26)
                        VStack(alignment: .leading) {
                            Text(item.title).font(.body.weight(.semibold)).lineLimit(1)
                            Text(item.subtitle).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                        }
                        Spacer(minLength: 6)
                        // De l'alerte à l'action en un clic (0.4.1) : la page du site pour changer le mot de passe.
                        if change && ChangePasswordPage.canOpen(item.field("url")) && (model.vault?.canEdit(item.vaultId) ?? false) {
                            Button("Changer") { model.openChangePassword(item) }
                                .controlSize(.small)
                                .help("Ouvrir la page du site pour changer ce mot de passe, puis le modifier ici")
                        }
                    }
                    .tag(item.id)
                    .contextMenu { ItemMenu(item: item) }
                }
            }
        } header: {
            Label("\(title) (\(items.count))", systemImage: symbol).foregroundStyle(items.isEmpty ? Color.secondary : tint)
        }
    }

    private var report: SentinelReport { model.sentinelReport() }

    private func color(_ s: Int) -> Color { s >= 80 ? .green : s >= 50 ? .orange : .red }
}

/// Réglages (⌘,) : fenêtre à rubriques latérales, tuiles colorées, comme la fenêtre de référence.
/// Les rubriques reprennent aussi celles de la version Windows.
struct SettingsView: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("settingsTab") private var tab = "general"

    struct Pane: Identifiable {
        let id: String
        let title: String
        let symbol: String
        let color: Color
    }

    static let panes: [Pane] = [
        Pane(id: "general", title: "Général", symbol: "gearshape.fill", color: Color(red: 0.20, green: 0.48, blue: 0.96)),
        Pane(id: "apparence", title: "Apparence", symbol: "paintpalette.fill", color: Color(red: 0.86, green: 0.28, blue: 0.55)),
        Pane(id: "securite", title: "Sécurité", symbol: "lock.fill", color: Color(red: 0.95, green: 0.62, blue: 0.12)),
        Pane(id: "confidentialite", title: "Confidentialité", symbol: "hand.raised.fill", color: Color(red: 0.20, green: 0.70, blue: 0.40)),
        Pane(id: "navigateur", title: "Navigateur", symbol: "globe", color: Color(red: 0.45, green: 0.48, blue: 0.55)),
        Pane(id: "remplissage", title: "Remplissage automatique", symbol: "rectangle.and.hand.point.up.left.fill", color: Color(red: 0.95, green: 0.55, blue: 0.15)),
        Pane(id: "raccourcis", title: "Raccourcis clavier", symbol: "keyboard", color: Color(red: 0.40, green: 0.42, blue: 0.48)),
        Pane(id: "developpeur", title: "Développeur", symbol: "chevron.left.forwardslash.chevron.right", color: Color(red: 0.18, green: 0.72, blue: 0.45)),
        Pane(id: "compte", title: "Compte", symbol: "person.crop.circle.fill", color: Theme.asukeyBlue),
        Pane(id: "coffres", title: "Coffres", symbol: "square.stack.3d.up.fill", color: Color(red: 0.49, green: 0.33, blue: 0.93)),
        Pane(id: "sync", title: "Synchronisation", symbol: "arrow.triangle.2.circlepath", color: Color(red: 0.15, green: 0.55, blue: 0.85)),
        Pane(id: "sauvegardes", title: "Sauvegardes", symbol: "externaldrive.fill", color: Color(red: 0.35, green: 0.40, blue: 0.50)),
        Pane(id: "import", title: "Importer et exporter", symbol: "square.and.arrow.down.fill", color: Color(red: 0.05, green: 0.58, blue: 0.53)),
        Pane(id: "partage", title: "Partage", symbol: "person.2.fill", color: Color(red: 0.30, green: 0.45, blue: 0.90)),
        Pane(id: "urgence", title: "Accès d'urgence", symbol: "cross.case.fill", color: Color(red: 0.85, green: 0.25, blue: 0.30)),
        Pane(id: "ssh", title: "Clés SSH", symbol: "terminal.fill", color: Color(red: 0.25, green: 0.28, blue: 0.36)),
        Pane(id: "voyage", title: "Mode voyage", symbol: "airplane", color: Color(red: 0.20, green: 0.55, blue: 0.80)),
        Pane(id: "journal", title: "Journal", symbol: "list.bullet.rectangle", color: Color(red: 0.45, green: 0.40, blue: 0.35)),
        Pane(id: "generateur", title: "Générateur", symbol: "key.fill", color: Color(red: 0.55, green: 0.35, blue: 0.85)),
        Pane(id: "apropos", title: "À propos", symbol: "info.circle.fill", color: Color(red: 0.20, green: 0.58, blue: 0.92)),
    ]

    var body: some View {
        HStack(spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: 2) {
                    ForEach(Self.panes) { p in
                        if p.id == "compte" || p.id == "apropos" { Divider().padding(.vertical, 6) }
                        Button { tab = p.id } label: {
                            HStack(spacing: 8) {
                                SettingsTile(symbol: p.symbol, color: p.color)
                                Text(p.title).lineLimit(1)
                                Spacer(minLength: 0)
                            }
                            .padding(.horizontal, 8).padding(.vertical, 5)
                            .background(RoundedRectangle(cornerRadius: 6, style: .continuous).fill(tab == p.id ? Color.accentColor : Color.clear))
                            .foregroundStyle(tab == p.id ? Color.white : Color.primary)
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                    }
                }
                .padding(8)
            }
            .frame(width: 248)
            .frame(maxHeight: .infinity)
            .background(Color(nsColor: .windowBackgroundColor))

            Divider()

            Group {
                switch tab {
                case "general", "outils": GeneralMacTab()
                case "apparence": AppearanceTab()
                case "securite": SecuritySettingsTab()
                case "confidentialite": PrivacyTab()
                case "navigateur", "remplissage": BrowserTab()
                case "raccourcis": ShortcutsTab()
                case "developpeur", "ssh": DeveloperTab()
                case "coffres", "partage", "sync": VaultsTab()
                case "sauvegardes", "import", "voyage", "journal": ToolsTab()
                case "urgence": EmergencyTab()
                case "generateur": GeneratorTab()
                case "apropos": AboutSettingsTab()
                default: AccountTab()
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .frame(minWidth: 800, idealWidth: 880, minHeight: 620, idealHeight: 680)
        .navigationTitle("Réglages")
        .onAppear { CapturePrivacy.apply() }
    }
}

/// Tuile colorée d'une rubrique des Réglages : carré arrondi en dégradé, symbole blanc.
struct SettingsTile: View {
    let symbol: String
    let color: Color

    var body: some View {
        RoundedRectangle(cornerRadius: 6, style: .continuous)
            .fill(color.gradient)
            .frame(width: 24, height: 24)
            .overlay(Image(systemName: symbol).font(.system(size: 12, weight: .semibold)).foregroundStyle(.white))
            .accessibilityHidden(true)
    }
}

/// Réglages › Sécurité : verrouillage, presse-papiers, Sentinelle, kit d'urgence.
struct SecuritySettingsTab: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("autoLockMinutes") private var autoLockMinutes = 10
    @AppStorage("clipboardSeconds") private var clipboardSeconds = 30
    @AppStorage("lockOnSleep") private var lockOnSleep = true
    @AppStorage("touchID") private var touchID = false
    @AppStorage("breachCheck") private var breachCheck = false

    var body: some View {
        Form {
            Section("Verrouillage") {
                Picker("Verrouiller après", selection: $autoLockMinutes) {
                    Text("1 minute").tag(1); Text("5 minutes").tag(5); Text("10 minutes").tag(10)
                    Text("30 minutes").tag(30); Text("1 heure").tag(60); Text("Jamais").tag(0)
                }
                Toggle("Verrouiller quand le Mac se met en veille", isOn: $lockOnSleep)
                Toggle("Déverrouiller avec Touch ID", isOn: $touchID)
                    .disabled(!Keychain.biometryAvailable && !touchID)
                    .onChange(of: touchID) { on in
                        guard let url = model.vaultURL else { return }
                        if on, let v = model.vault { Keychain.storeDataKey(v.dataKeyForKeychain, for: url) }
                        if !on { Keychain.removeDataKey(for: url) }
                    }
                if !Keychain.biometryAvailable {
                    Text("Touch ID n'est pas disponible sur ce Mac.").font(.caption).foregroundStyle(.secondary)
                } else if touchID && model.vault == nil {
                    Text("Touch ID sera actif après le prochain déverrouillage avec le mot de passe.").font(.caption).foregroundStyle(.secondary)
                }
            }
            Section("Presse-papiers") {
                Picker("Effacer les secrets copiés après", selection: $clipboardSeconds) {
                    Text("15 secondes").tag(15); Text("30 secondes").tag(30); Text("1 minute").tag(60)
                    Text("2 minutes").tag(120); Text("Jamais").tag(0)
                }
                Text("Les secrets copiés sont marqués comme confidentiels : ils ne sont ni gardés par l'historique du presse-papiers ni envoyés à tes autres appareils.")
                    .font(.caption).foregroundStyle(.secondary)
            }
            Section("Sentinelle") {
                Toggle("Vérifier les fuites de mots de passe", isOn: $breachCheck)
                Text("Have I Been Pwned, par k-anonymat : seuls les 5 premiers caractères d'une empreinte SHA-1 sont envoyés.")
                    .font(.caption).foregroundStyle(.secondary)
            }
            Section("Mot de passe maître") {
                MasterPasswordRow()
            }
            Section("Kit d'urgence") {
                Text("Une page à imprimer avec une clé de récupération : elle permet de rouvrir ton coffre si tu oublies ton mot de passe maître. Créer un nouveau kit rend l'ancien inutilisable.")
                    .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                Button(model.vault?.hasRecovery == true ? "Créer un nouveau kit d'urgence…" : "Créer un kit d'urgence…") { model.makeEmergencyKit() }
                    .disabled(model.vault == nil)
            }
        }
        .formStyle(.grouped)
    }
}

/// Réglages › Général : mises à jour.
struct GeneralSettingsTab: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("updatesCheck") private var updatesCheck = true

    var body: some View {
        Form {
            Section("Mises à jour") {
                Toggle("Rechercher les mises à jour automatiquement", isOn: $updatesCheck)
                LabeledContent("Version", value: UpdateInfo.current)
                Button("Rechercher maintenant") { Task { await model.checkForUpdates(manual: true) } }
            }
        }
        .formStyle(.grouped)
    }
}

/// Réglages › À propos : logo, version, licence.
struct AboutSettingsTab: View {
    var body: some View {
        VStack(spacing: 12) {
            LogoTile(size: 88)
            Text("asukey").font(.title.weight(.bold))
            Text("Version \(UpdateInfo.current)").foregroundStyle(.secondary)
            Text("asukey chiffre tes mots de passe sur ton Mac. Aucun compte en ligne.")
                .multilineTextAlignment(.center).foregroundStyle(.secondary)
                .frame(maxWidth: 360)
            HStack(spacing: 16) {
                Link("Code source (GPLv3)", destination: URL(string: "https://github.com/sierrda-dev/asukey-app")!)
                Link("Notes de version", destination: UpdateInfo.releasesURL)
            }
            .padding(.top, 6)
        }
        .padding(32)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}
