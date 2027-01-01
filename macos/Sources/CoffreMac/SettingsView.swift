import AppKit
import CoffreKit
import SwiftUI

/// Réglages (⌘,), présentés comme Réglages Système : rubriques dans une barre latérale, une couleur par icône, formulaire
/// groupé à droite. Mêmes groupes que la version Windows.
struct SettingsView: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("settingsTab") private var tab = "securite"
    /// La capsule de la rubrique ouverte glisse d'une ligne à l'autre.
    @Namespace private var capsule
    @FocusState private var focused: Bool
    @AppStorage("density") private var density = "comfortable"

    struct Pane: Identifiable {
        let id: String
        let title: String
        let symbol: String
    }

    /// Le plus utile d'abord (1.0.1, comme sous Windows).
    static let groups: [(title: String?, panes: [Pane])] = [
        (nil, [
            Pane(id: "securite", title: L("Sécurité"), symbol: "lock"),
            Pane(id: "confidentialite", title: L("Confidentialité"), symbol: "hand.raised"),
            Pane(id: "navigateur", title: L("Navigateur"), symbol: "globe"),
            Pane(id: "general", title: L("Général"), symbol: "gearshape"),
            Pane(id: "apparence", title: L("Apparence"), symbol: "paintpalette"),
        ]),
        (L("Compte et données"), [
            Pane(id: "compte", title: L("Compte"), symbol: "person.crop.circle"),
            Pane(id: "coffres", title: L("Coffres et partage"), symbol: "person.2"),
            Pane(id: "appareils", title: L("Appareils"), symbol: "laptopcomputer.and.iphone"),
            Pane(id: "sauvegardes", title: L("Sauvegardes"), symbol: "externaldrive"),
            Pane(id: "import", title: L("Importer et exporter"), symbol: "arrow.up.arrow.down"),
            Pane(id: "urgence", title: L("Accès d'urgence"), symbol: "cross.case"),
            Pane(id: "voyage", title: L("Mode voyage"), symbol: "airplane"),
        ]),
        (L("Outils"), [
            Pane(id: "generateur", title: L("Générateur et alias"), symbol: "wand.and.stars"),
            Pane(id: "raccourcis", title: L("Raccourcis clavier"), symbol: "command"),
            Pane(id: "developpeur", title: L("Clés SSH et API"), symbol: "terminal"),
            Pane(id: "journal", title: L("Journal d'activité"), symbol: "clock.arrow.circlepath"),
        ]),
        (nil, [Pane(id: "apropos", title: L("À propos"), symbol: "info")]),
    ]

    /// Anciens identifiants encore enregistrés dans les préférences.
    private static let renamed = ["outils": "import", "partage": "coffres", "sync": "coffres", "remplissage": "navigateur", "ssh": "developpeur"]

    private var current: Pane {
        let id = Self.renamed[tab] ?? tab
        return Self.groups.flatMap(\.panes).first { $0.id == id } ?? Self.groups[0].panes[0]
    }

    var body: some View {
        NavigationSplitView(columnVisibility: .constant(.all)) {
            ScrollView {
                VStack(alignment: .leading, spacing: 2) {
                    ForEach(Self.groups.indices, id: \.self) { i in
                        if let t = Self.groups[i].title {
                            Text(t).font(.system(size: 12, weight: .medium)).foregroundStyle(.secondary)
                                .padding(.horizontal, 10).padding(.top, density == "compact" ? 8 : 12).padding(.bottom, 2)
                                .accessibilityAddTraits(.isHeader)
                        } else if i > 0 {
                            CardDivider(inset: 0).padding(.horizontal, 10).padding(.vertical, 8)
                        }
                        ForEach(Self.groups[i].panes) { row($0) }
                    }
                }
                .padding(.horizontal, 10).padding(.vertical, 6)
            }
            // Flèches ↑ ↓ : rubrique précédente ou suivante, comme dans une liste.
            .focusable()
            .withoutFocusRing()
            .focused($focused)
            .onMoveCommand { move($0) }
            .modifier(NoSidebarToggle())
            .frame(minWidth: 225)
            .navigationSplitViewColumnWidth(min: 225, ideal: 230, max: 260)
        } detail: {
            pane.modifier(Arriving()).id(current.id).formStyle(.grouped).buttonStyle(SoftPillButton()).tint(Theme.control).navigationTitle(current.title)
        }
        .frame(width: 900, height: 700)
        .modifier(SettingsFeedback())
        .modifier(AccentTint())
        .onAppear { CapturePrivacy.apply() }
    }

    private func row(_ p: Pane) -> some View {
        let selected = p.id == current.id
        let at = Self.groups.flatMap(\.panes).firstIndex { $0.id == p.id } ?? 0
        return Button { focused = true; tab = p.id } label: {
            HStack(spacing: 9) {
                Image(systemName: p.symbol).font(.system(size: 13, weight: .medium)).foregroundStyle(Theme.glyph(Theme.cycle(at))).frame(width: 20)
                Text(p.title).font(.system(size: 13, weight: selected ? .semibold : .regular)).lineLimit(1).minimumScaleFactor(0.85)
            }
        }
        .buttonStyle(SideRowStyle(selected: false, height: density == "compact" ? 24 : 28))
        .background { if selected { Capsule().fill(Color.primary.opacity(0.1)).matchedGeometryEffect(id: "capsule", in: capsule) } }
        .animation(Motion.move, value: current.id)
        .accessibilityAddTraits(selected ? .isSelected : [])
    }

    private func move(_ direction: MoveCommandDirection) {
        guard direction == .up || direction == .down else { return }
        let ids = Self.groups.flatMap(\.panes).map(\.id)
        guard let i = ids.firstIndex(of: current.id) else { return }
        let next = i + (direction == .down ? 1 : -1)
        if ids.indices.contains(next) { tab = ids[next] }
    }

    @ViewBuilder
    private var pane: some View {
        switch current.id {
        case "apparence": AppearanceTab()
        case "securite": SecuritySettingsTab()
        case "confidentialite": PrivacyTab()
        case "urgence": EmergencyTab()
        case "coffres": VaultsTab()
        case "appareils": DevicesTab()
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

/// Contenu d'une rubrique qui arrive : un fondu et un court déplacement.
private struct Arriving: ViewModifier {
    @State private var here = false
    func body(content: Content) -> some View {
        content.opacity(here ? 1 : 0).offset(y: here ? 0 : 10)
            .onAppear {
                if Motion.reduced { here = true; return }
                withAnimation(.timingCurve(0.1, 0.9, 0.2, 1, duration: 0.2 * Motion.pace)) { here = true }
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
            Section(L("Verrouillage")) {
                Picker(selection: $autoLockMinutes) {
                    Text(L("1 minute")).tag(1); Text(L("5 minutes")).tag(5); Text(L("10 minutes")).tag(10)
                    Text(L("30 minutes")).tag(30); Text(L("1 heure")).tag(60); Text(L("Jamais")).tag(0)
                } label: {
                    Text(L("Verrouillage automatique"))
                    Text(L("Après une période sans activité dans asukey."))
                }
                Toggle(isOn: $lockOnSleep) {
                    Text(L("Verrouiller avec le Mac"))
                    Text(L("À la mise en veille et au changement d'utilisateur."))
                }
                Toggle(isOn: $touchID) {
                    Text("Touch ID")
                    Text(!Keychain.biometryAvailable ? L("Touch ID n'est pas disponible sur ce Mac.")
                         : touchID && model.vault == nil ? L("Actif après le prochain déverrouillage avec le mot de passe.")
                         : L("Déverrouille sans saisir le mot de passe maître."))
                }
                .disabled(!Keychain.biometryAvailable && !touchID)
                .onChange(of: touchID) { on in
                    guard let url = model.vaultURL else { return }
                    if on, let v = model.vault { Keychain.storeDataKey(v.dataKeyForKeychain, for: url) }
                    if !on { Keychain.removeDataKey(for: url) }
                }
                Toggle(isOn: $lockShowPhoto) {
                    Text(L("Photo sur l'écran de verrouillage"))
                    Text(L("Une copie de ta photo de profil est gardée hors du coffre, sur ce Mac."))
                }
                .onChange(of: lockShowPhoto) { on in model.lockPhoto = on ? (model.vault?.profilePhoto ?? "") : "" }
            }
            Section(L("Affichage et copie")) {
                Picker(selection: $clipboardSeconds) {
                    Text(L("15 secondes")).tag(15); Text(L("30 secondes")).tag(30); Text(L("1 minute")).tag(60)
                    Text(L("2 minutes")).tag(120); Text(L("Jamais")).tag(0)
                } label: {
                    Text(L("Effacer le presse-papiers"))
                    Text(L("Les secrets copiés sont marqués confidentiels pour les historiques de presse-papiers."))
                }
                Toggle(isOn: $hideFromCapture) {
                    Text(L("Masquer asukey des captures d'écran"))
                    Text(L("La fenêtre n'apparaît pas dans les captures, partages d'écran et enregistrements."))
                }
                .onChange(of: hideFromCapture) { _ in CapturePrivacy.apply() }
            }
            Section(L("Accès au coffre")) {
                LabeledContent {
                    MasterPasswordRow()
                } label: {
                    Text(L("Mot de passe maître"))
                    Text(L("La clé de récupération reste valable."))
                }
                LabeledContent {
                    Button(model.vault?.hasRecovery == true ? L("Recréer le kit…") : L("Créer le kit…")) { model.makeEmergencyKit() }
                        .disabled(model.vault == nil)
                } label: {
                    Text(L("Kit d'urgence"))
                    Text(model.vault?.hasRecovery == true
                         ? L("Une page à imprimer pour rouvrir ton coffre avec « Mot de passe oublié ? ». En créer un nouveau rend l'ancien inutilisable.")
                         : L("Aucune clé de récupération : un mot de passe maître oublié serait irrécupérable."))
                }
            }
        }
    }
}

/// Réglages › À propos : logo, version, licence.
struct AboutSettingsTab: View {
    @State private var showingLicense = false

    var body: some View {
        VStack(spacing: 12) {
            LogoTile(size: 88)
            Text("asukey").font(.title.weight(.bold))
            Text(L("Version \(UpdateInfo.current)")).foregroundStyle(.secondary)
            Text(L("asukey chiffre tes mots de passe sur ton Mac. Aucun compte en ligne."))
                .multilineTextAlignment(.center).foregroundStyle(.secondary)
                .frame(maxWidth: 360)
            HStack(spacing: 16) {
                Link(L("Code source (GPLv3)"), destination: URL(string: "https://github.com/sierrda-dev/asukey-app")!)
                Link(L("Notes de version"), destination: UpdateInfo.releasesURL)
                Link(L("Politique de confidentialité"), destination: ThirdPartyNotices.privacyURL)
            }
            .tint(Theme.link)
            .padding(.top, 6)
            Button(ThirdPartyNotices.appleResourcesTitle) { showingLicense = true }
                .buttonStyle(.link)
                .font(.callout)
                .multilineTextAlignment(.center)
                .frame(maxWidth: 420)
                .tint(Theme.link)
        }
        .padding(32)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .sheet(isPresented: $showingLicense) {
            VStack(alignment: .leading, spacing: 14) {
                Text(ThirdPartyNotices.appleResourcesTitle).font(.headline)
                ScrollView {
                    Text(ThirdPartyNotices.appleResourcesLicense)
                        .font(.callout).textSelection(.enabled)
                        .frame(maxWidth: .infinity, alignment: .leading)
                }
                HStack {
                    Link(L("Voir le projet"), destination: ThirdPartyNotices.appleResourcesURL).tint(Theme.link)
                    Spacer()
                    Button(L("Fermer")) { showingLicense = false }.keyboardShortcut(.defaultAction)
                }
            }
            .padding(20)
            .frame(width: 520, height: 400)
        }
    }
}
