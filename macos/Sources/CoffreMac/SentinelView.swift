import AppKit
import CoffreKit
import SwiftUI

/// Sentinelle : score de sécurité, mots de passe faibles, réutilisés, comptes en double.
struct SentinelView: View {
    @EnvironmentObject var model: AppModel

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

    private var report: SentinelReport {
        var r = Sentinel.analyse(model.items)
        r.breached = model.items.filter { $0.isActive && model.breached?.contains($0.id) == true }
        return r
    }

    private func color(_ s: Int) -> Color { s >= 80 ? .green : s >= 50 ? .orange : .red }
}

/// Réglages (⌘,) : compte, sécurité, apparence, coffres, outils.
struct SettingsView: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("settingsTab") private var tab = "compte"
    @AppStorage("autoLockMinutes") private var autoLockMinutes = 10
    @AppStorage("clipboardSeconds") private var clipboardSeconds = 30
    @AppStorage("lockOnSleep") private var lockOnSleep = true
    @AppStorage("touchID") private var touchID = false
    @AppStorage("updatesCheck") private var updatesCheck = true
    @AppStorage("breachCheck") private var breachCheck = false

    var body: some View {
        TabView(selection: $tab) {
            AccountTab()
                .tabItem { Label("Compte", systemImage: "person.crop.circle") }
                .tag("compte")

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
                Section("Kit d'urgence") {
                    Text("Une page à imprimer avec une clé de récupération : elle permet de rouvrir ton coffre si tu oublies ton mot de passe maître. Créer un nouveau kit rend l'ancien inutilisable.")
                        .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    Button(model.vault?.hasRecovery == true ? "Créer un nouveau kit d'urgence…" : "Créer un kit d'urgence…") { model.makeEmergencyKit() }
                        .disabled(model.vault == nil)
                }
            }
            .formStyle(.grouped)
            .tabItem { Label("Sécurité", systemImage: "lock.shield") }
            .tag("securite")

            Form {
                Section("Mises à jour") {
                    Toggle("Rechercher les mises à jour automatiquement", isOn: $updatesCheck)
                    LabeledContent("Version", value: UpdateInfo.current)
                    Button("Rechercher maintenant") { Task { await model.checkForUpdates(manual: true) } }
                }
                Section("À propos") {
                    Text("asukey chiffre tes mots de passe sur ton Mac. Aucun compte en ligne.")
                        .font(.caption).foregroundStyle(.secondary)
                }
            }
            .formStyle(.grouped)
            .tabItem { Label("Général", systemImage: "gearshape") }
            .tag("general")

            AppearanceTab()
                .tabItem { Label("Apparence", systemImage: "paintpalette") }
                .tag("apparence")

            VaultsTab()
                .tabItem { Label("Coffres", systemImage: "square.stack.3d.up") }
                .tag("coffres")

            ToolsTab()
                .tabItem { Label("Outils", systemImage: "wrench.and.screwdriver") }
                .tag("outils")
        }
        .frame(width: 640, height: 620)
    }
}
