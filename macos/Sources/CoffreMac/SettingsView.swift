import AppKit
import CoffreKit
import SwiftUI

/// Réglages (⌘,), présentés comme Réglages Système : rubriques à tuiles colorées dans une barre latérale, formulaire
/// groupé à droite. Mêmes groupes que la version Windows.
struct SettingsView: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("settingsTab") private var tab = "general"

    struct Pane: Identifiable {
        let id: String
        let title: String
        let symbol: String
        let color: UInt32
    }

    static let groups: [(title: String?, panes: [Pane])] = [
        (nil, [
            Pane(id: "general", title: "Général", symbol: "gearshape.fill", color: 0x7D828C),
            Pane(id: "compte", title: "Compte", symbol: "person.crop.circle.fill", color: 0x0570EB),
            Pane(id: "apparence", title: "Apparence", symbol: "paintpalette.fill", color: 0xC239B3),
        ]),
        ("Protection", [
            Pane(id: "securite", title: "Sécurité", symbol: "lock.fill", color: 0xE8830C),
            Pane(id: "confidentialite", title: "Confidentialité", symbol: "hand.raised.fill", color: 0x138A72),
            Pane(id: "urgence", title: "Accès d'urgence", symbol: "cross.case.fill", color: 0xD93A34),
        ]),
        ("Données", [
            Pane(id: "coffres", title: "Coffres et partage", symbol: "person.2.fill", color: 0x7C4DDB),
            Pane(id: "sauvegardes", title: "Sauvegardes", symbol: "externaldrive.fill", color: 0x5B5FC7),
            Pane(id: "import", title: "Importer et exporter", symbol: "arrow.up.arrow.down", color: 0x1F9D3A),
            Pane(id: "voyage", title: "Mode voyage", symbol: "airplane", color: 0x0E94D6),
        ]),
        ("Application", [
            Pane(id: "navigateur", title: "Navigateur", symbol: "globe", color: 0x2F6FDE),
            Pane(id: "generateur", title: "Générateur et alias", symbol: "wand.and.stars", color: 0xD6336C),
            Pane(id: "raccourcis", title: "Raccourcis clavier", symbol: "command", color: 0x5F6470),
        ]),
        ("Avancé", [
            Pane(id: "developpeur", title: "Clés SSH et API", symbol: "terminal.fill", color: 0x3A4250),
            Pane(id: "journal", title: "Journal d'activité", symbol: "clock.arrow.circlepath", color: 0x8A6D3B),
            Pane(id: "apropos", title: "À propos", symbol: "info", color: 0x0570EB),
        ]),
    ]

    /// Anciens identifiants encore enregistrés dans les préférences.
    private static let renamed = ["outils": "import", "partage": "coffres", "sync": "coffres", "remplissage": "navigateur", "ssh": "developpeur"]

    private var current: Pane {
        let id = Self.renamed[tab] ?? tab
        return Self.groups.flatMap(\.panes).first { $0.id == id } ?? Self.groups[0].panes[0]
    }

    var body: some View {
        NavigationSplitView(columnVisibility: .constant(.all)) {
            List(selection: Binding(get: { current.id }, set: { if let id = $0 { tab = id } })) {
                ForEach(Self.groups.indices, id: \.self) { i in
                    Section {
                        ForEach(Self.groups[i].panes) { p in
                            Label { Text(p.title) } icon: { SettingsTile(symbol: p.symbol, color: p.color) }.tag(p.id)
                        }
                    } header: { if let t = Self.groups[i].title { Text(t) } }
                }
            }
            .listStyle(.sidebar)
            .modifier(NoSidebarToggle())
            .frame(minWidth: 225)
            .navigationSplitViewColumnWidth(min: 225, ideal: 230, max: 260)
        } detail: {
            pane.formStyle(.grouped).navigationTitle(current.title)
        }
        .frame(width: 900, height: 640)
        .modifier(AccentTint())
        .onAppear { CapturePrivacy.apply() }
    }

    @ViewBuilder
    private var pane: some View {
        switch current.id {
        case "apparence": AppearanceTab()
        case "securite": SecuritySettingsTab()
        case "confidentialite": PrivacyTab()
        case "urgence": EmergencyTab()
        case "coffres": VaultsTab()
        case "sauvegardes": BackupsTab()
        case "import": ImportTab()
        case "voyage": TravelTab()
        case "navigateur": BrowserTab()
        case "generateur": GeneratorTab()
        case "raccourcis": ShortcutsTab()
        case "developpeur": DeveloperTab()
        case "journal": JournalTab()
        case "apropos": AboutSettingsTab()
        case "compte": AccountTab()
        default: GeneralMacTab()
        }
    }
}

/// Les Réglages gardent toujours leurs rubriques visibles.
private struct NoSidebarToggle: ViewModifier {
    @ViewBuilder
    func body(content: Content) -> some View {
        if #available(macOS 14, *) { content.toolbar(removing: .sidebarToggle) } else { content }
    }
}

/// Tuile colorée d'une rubrique des Réglages : carré arrondi en léger dégradé, symbole blanc.
struct SettingsTile: View {
    let symbol: String
    let color: UInt32

    var body: some View {
        RoundedRectangle(cornerRadius: 5.5, style: .continuous)
            .fill(Theme.dynamic(light: color, dark: color).gradient)
            .frame(width: 21, height: 21)
            .overlay(Image(systemName: symbol).font(.system(size: 11, weight: .semibold)).foregroundStyle(.white))
            .accessibilityHidden(true)
    }
}

/// Réglages › Sécurité : verrouillage, Touch ID, presse-papiers, mot de passe maître et kit d'urgence.
struct SecuritySettingsTab: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("autoLockMinutes") private var autoLockMinutes = 10
    @AppStorage("clipboardSeconds") private var clipboardSeconds = 30
    @AppStorage("lockOnSleep") private var lockOnSleep = true
    @AppStorage("lockShowPhoto") private var lockShowPhoto = true
    @AppStorage("hideFromCapture") private var hideFromCapture = false
    @AppStorage("touchID") private var touchID = false

    var body: some View {
        Form {
            Section("Verrouillage") {
                Picker(selection: $autoLockMinutes) {
                    Text("1 minute").tag(1); Text("5 minutes").tag(5); Text("10 minutes").tag(10)
                    Text("30 minutes").tag(30); Text("1 heure").tag(60); Text("Jamais").tag(0)
                } label: {
                    Text("Verrouillage automatique")
                    Text("Après une période sans activité dans asukey.")
                }
                Toggle(isOn: $lockOnSleep) {
                    Text("Verrouiller avec le Mac")
                    Text("À la mise en veille et au changement d'utilisateur.")
                }
                Toggle(isOn: $touchID) {
                    Text("Touch ID")
                    Text(!Keychain.biometryAvailable ? "Touch ID n'est pas disponible sur ce Mac."
                         : touchID && model.vault == nil ? "Actif après le prochain déverrouillage avec le mot de passe."
                         : "Déverrouille sans saisir le mot de passe maître.")
                }
                .disabled(!Keychain.biometryAvailable && !touchID)
                .onChange(of: touchID) { on in
                    guard let url = model.vaultURL else { return }
                    if on, let v = model.vault { Keychain.storeDataKey(v.dataKeyForKeychain, for: url) }
                    if !on { Keychain.removeDataKey(for: url) }
                }
                Toggle(isOn: $lockShowPhoto) {
                    Text("Photo sur l'écran de verrouillage")
                    Text("Une copie de ta photo de profil est gardée hors du coffre, sur ce Mac.")
                }
                .onChange(of: lockShowPhoto) { on in model.lockPhoto = on ? (model.vault?.profilePhoto ?? "") : "" }
            }
            Section("Affichage et copie") {
                Picker(selection: $clipboardSeconds) {
                    Text("15 secondes").tag(15); Text("30 secondes").tag(30); Text("1 minute").tag(60)
                    Text("2 minutes").tag(120); Text("Jamais").tag(0)
                } label: {
                    Text("Effacer le presse-papiers")
                    Text("Les secrets copiés sont marqués confidentiels pour les historiques de presse-papiers.")
                }
                Toggle(isOn: $hideFromCapture) {
                    Text("Masquer asukey des captures d'écran")
                    Text("La fenêtre n'apparaît pas dans les captures, partages d'écran et enregistrements.")
                }
                .onChange(of: hideFromCapture) { _ in CapturePrivacy.apply() }
            }
            Section("Accès au coffre") {
                LabeledContent {
                    MasterPasswordRow()
                } label: {
                    Text("Mot de passe maître")
                    Text("La clé de récupération reste valable.")
                }
                LabeledContent {
                    Button(model.vault?.hasRecovery == true ? "Recréer le kit…" : "Créer le kit…") { model.makeEmergencyKit() }
                        .disabled(model.vault == nil)
                } label: {
                    Text("Kit d'urgence")
                    Text(model.vault?.hasRecovery == true
                         ? "Une page à imprimer pour rouvrir ton coffre. En créer un nouveau rend l'ancien inutilisable."
                         : "Aucune clé de récupération : un mot de passe maître oublié serait irrécupérable.")
                }
            }
        }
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
