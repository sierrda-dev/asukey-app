import AppKit
import CoffreKit
import SwiftUI

/// Barre latérale : l'accueil et les rubriques, les coffres (partagés compris), les tags, puis archives et corbeille au-dessus
/// du compte. La rubrique ouverte est une capsule grise, chaque icône a sa couleur. Le fond est celui de la fenêtre (WindowChrome).
struct Sidebar: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("sidebarTags") private var showTags = true
    @AppStorage("sidebarCounts") private var showCounts = false
    @AppStorage("sidebarVaultsOpen") private var vaultsOpen = true
    @AppStorage("sidebarTagsOpen") private var tagsOpen = true
    @FocusState private var focused: Bool
    /// Coffre dont la grille d'icônes est ouverte.
    @State private var pickingIcon: String?
    @AppStorage("density") private var density = "comfortable"
    private var compact: Bool { density == "compact" }
    private var rowHeight: CGFloat { compact ? 28 : 34 }
    private var rowFont: CGFloat { compact ? 13 : 14 }

    var body: some View {
        VStack(spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: 2) {
                    row(L("Accueil"), "house", .home)
                    row(L("Tous les éléments"), "square.grid.2x2", .all)
                    row(L("Favoris"), "star", .favorites)
                    row(L("Sentinelle"), "shield", .sentinel)
                    if let v = model.vault {
                        SidebarSection(title: L("Coffres"), open: $vaultsOpen, addLabel: L("Nouveau coffre…"), add: { ProfileFooter.openSettings(tab: "coffres") }) {
                            ForEach(v.vaults.filter { !$0.shared } + v.vaults.filter(\.shared)) { vaultRow($0) }
                        }
                    }
                    if showTags && !model.tags.isEmpty {
                        SidebarSection(title: L("Tags"), open: $tagsOpen) {
                            ForEach(model.tags, id: \.self) { row($0, "tag", .tag($0)) }
                        }
                    }
                }
                .padding(.horizontal, 10).padding(.top, 6).padding(.bottom, 10)
            }
            VStack(alignment: .leading, spacing: 2) {
                Rectangle().fill(Theme.hairline).frame(height: 1).padding(.horizontal, 10).padding(.bottom, 6)
                row(L("Archives"), "archivebox", .archive)
                row(L("Corbeille"), "trash", .trash)
                account
            }
            .padding(.horizontal, 10).padding(.top, 6)
        }
        // Flèches ↑ ↓ : rubrique précédente ou suivante, comme dans une liste.
        .focusable()
        .withoutFocusRing()
        .focused($focused)
        .onMoveCommand { move($0) }
        .contextMenu {
            Button(L("Nouveau coffre…"), systemImage: "plus") { ProfileFooter.openSettings(tab: "coffres") }
        }
    }

    @ViewBuilder
    private var account: some View {
        if let v = model.vault {
            if v.isTravelMode {
                Button { ProfileFooter.openSettings(tab: "voyage") } label: {
                    Label(L("Mode voyage activé"), systemImage: "airplane").font(.callout.weight(.medium)).foregroundStyle(Theme.warn)
                        .padding(.horizontal, 12).padding(.vertical, 4)
                }
                .buttonStyle(.plain)
                .help(v.travelVaults.count > 1 ? L("\(v.travelVaults.count) coffres retirés de ce Mac. Clique pour les réintégrer.") : L("1 coffre retiré de ce Mac. Clique pour le réintégrer."))
            }
            ProfileFooter(name: v.profileName, photo: v.profilePhoto)
                .padding(.top, 6).padding(.bottom, Theme.dockBottom)
        }
    }

    private func open(_ f: Filter) {
        focused = true
        model.go(f)
    }

    private func move(_ direction: MoveCommandDirection) {
        guard direction == .up || direction == .down else { return }
        var order: [Filter] = [.home, .all, .favorites, .sentinel]
        if vaultsOpen, let v = model.vault { order += (v.vaults.filter { !$0.shared } + v.vaults.filter(\.shared)).map { .vault($0.id) } }
        if showTags && tagsOpen { order += model.tags.map { .tag($0) } }
        order += [.archive, .trash]
        guard let i = order.firstIndex(of: model.filter) else { return }
        let next = i + (direction == .down ? 1 : -1)
        if order.indices.contains(next) { model.go(order[next]) }
    }

    private func row(_ title: String, _ symbol: String, _ f: Filter) -> some View {
        let alerts = f == .sentinel ? model.alertIds.count : 0
        return Button { open(f) } label: {
            HStack(spacing: 10) {
                Image(systemName: symbol).font(.system(size: 14, weight: .medium)).foregroundStyle(Theme.glyph(hue(f))).frame(width: 20)
                Text(title).font(.system(size: rowFont, weight: model.filter == f ? .semibold : .regular)).lineLimit(1).minimumScaleFactor(0.85)
                Spacer(minLength: 4)
                if alerts > 0 {
                    AlertBadge(count: alerts)
                } else { count(f) }
            }
        }
        .buttonStyle(SideRowStyle(selected: model.filter == f, height: rowHeight))
        .accessibilityLabel(alerts > 0 ? N(alerts, "Sentinelle, \(alerts) mot de passe à changer", "Sentinelle, \(alerts) mots de passe à changer") : title)
        .accessibilityAddTraits(model.filter == f ? .isSelected : [])
    }

    @ViewBuilder
    private func count(_ f: Filter) -> some View {
        if showCounts && f != .sentinel && f != .home {
            Text("\(model.count(f))").font(.system(size: 12)).monospacedDigit().foregroundStyle(.secondary)
        }
    }

    private func vaultRow(_ ref: Vault.VaultRef) -> some View {
        let f = Filter.vault(ref.id)
        return Button { open(f) } label: {
            HStack(spacing: 10) {
                VaultPill(ref: ref).frame(width: 20)
                Text(ref.name).font(.system(size: rowFont, weight: model.filter == f ? .semibold : .regular)).lineLimit(1)
                if ref.shared { SharedBadge(status: ref.status).font(.system(size: 11)) }
                Spacer(minLength: 4)
                count(f)
            }
        }
        .buttonStyle(SideRowStyle(selected: model.filter == f, height: rowHeight))
        .help(L("Clic droit : couleur et icône du coffre"))
        .accessibilityAddTraits(model.filter == f ? .isSelected : [])
        .popover(isPresented: Binding(get: { pickingIcon == ref.id }, set: { if !$0 { pickingIcon = nil } }), arrowEdge: .trailing) {
            VaultIconPicker(vaultId: ref.id, name: ref.name, color: ref.color)
        }
        .contextMenu {
            Button(ref.shared ? L("Gérer le coffre partagé…") : L("Gérer le coffre…"), systemImage: "slider.horizontal.3") { model.managedVault = ManagedVault(id: ref.id) }
            if model.vault?.canEdit(ref.id) == true {
                Menu {
                    ForEach(Theme.vaultChoices(ref.color), id: \.self) { p in
                        Toggle(isOn: Binding(get: { ref.color.lowercased() == p.hex.lowercased() }, set: { _ in recolor(ref, p.hex) })) {
                            Label { Text(p.name) } icon: { Image(nsImage: Self.swatch(p.hex)) }
                        }
                    }
                } label: { Label(L("Couleur"), systemImage: "paintpalette") }
            }
            // Après la fermeture du menu : macOS refermerait la grille avec lui.
            Button(L("Icône…"), systemImage: "square.grid.2x2") { DispatchQueue.main.async { pickingIcon = ref.id } }
            Divider()
            if ref.shared { Button(L("Choisir le fichier partagé…"), systemImage: "folder") { model.chooseSharedFile(ref.id) } }
            Divider()
            Button(L("Nouveau coffre…"), systemImage: "plus") { ProfileFooter.openSettings(tab: "coffres") }
        }
    }
}

extension Sidebar {
    /// Couleur d'une rubrique ; les tags se suivent dans les sept teintes.
    static func hue(_ f: Filter) -> UInt32 {
        switch f {
        case .home: return Theme.hueHome
        case .all: return Theme.hueAll
        case .favorites: return Theme.hueFavorites
        case .sentinel: return Theme.hueSentinel
        case .archive: return Theme.hueArchive
        case .trash: return Theme.hueTrash
        default: return Theme.hueOther
        }
    }

    private func hue(_ f: Filter) -> UInt32 {
        if case .tag(let t) = f, let i = model.tags.firstIndex(of: t) { return Theme.cycle(i) }
        return Self.hue(f)
    }

    private func recolor(_ ref: Vault.VaultRef, _ color: String) {
        guard ref.color.lowercased() != color.lowercased() else { return }
        model.run { try $0.renameVault(ref.id, name: ref.name, color: color) }
    }

    /// Pastille de couleur pour un menu : une image en couleurs, sinon macOS la dessinerait en noir ou blanc.
    private static func swatch(_ hex: String) -> NSImage {
        let image = NSImage(size: NSSize(width: 20, height: 14), flipped: false) { rect in
            NSColor(Theme.hex(hex)).setFill()
            NSBezierPath(roundedRect: rect, xRadius: rect.height / 2, yRadius: rect.height / 2).fill()
            return true
        }
        image.isTemplate = false
        return image
    }
}

/// Nombre de mots de passe à changer, blanc sur rouge.
struct AlertBadge: View {
    let count: Int
    var body: some View {
        Text(count > 99 ? "99+" : "\(count)").font(.system(size: 11, weight: .bold)).monospacedDigit().foregroundStyle(.white)
            .padding(.horizontal, 6).frame(minWidth: 19, minHeight: 19).background(Capsule().fill(Theme.alert))
    }
}

/// Ligne d'une barre latérale (fenêtre et Réglages) : capsule grise quand elle est ouverte, plus légère au survol.
struct SideRowStyle: ButtonStyle {
    let selected: Bool
    var height: CGFloat = 34

    func makeBody(configuration: Configuration) -> some View { Row(configuration: configuration, selected: selected, height: height) }

    private struct Row: View {
        let configuration: Configuration
        let selected: Bool
        let height: CGFloat
        @State private var hover = false

        var body: some View {
            configuration.label
                .padding(.leading, 10).padding(.trailing, 10)
                .frame(maxWidth: .infinity, alignment: .leading)
                .frame(height: height)
                .background(Capsule().fill(Color.primary.opacity(selected ? 0.1 : configuration.isPressed ? 0.09 : hover ? 0.05 : 0)))
                .contentShape(Capsule())
                .onHover { hover = $0 }
        }
    }
}

/// Section repliable : un titre discret ; le chevron et le bouton d'ajout apparaissent au survol.
struct SidebarSection<Content: View>: View {
    let title: String
    @Binding var open: Bool
    var addLabel = ""
    var add: (() -> Void)?
    @ViewBuilder let content: Content
    @State private var hover = false
    @AppStorage("density") private var density = "comfortable"

    var body: some View {
        VStack(alignment: .leading, spacing: 2) {
            HStack(spacing: 7) {
                Button { withAnimation(.easeOut(duration: 0.18)) { open.toggle() } } label: {
                    HStack(spacing: 7) {
                        Text(title).font(.system(size: 12, weight: .medium))
                        Image(systemName: "chevron.down").font(.system(size: 8, weight: .bold)).rotationEffect(.degrees(open ? 0 : -90))
                            .opacity(hover || !open ? 1 : 0)
                    }
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel(title)
                .accessibilityValue(open ? L("déplié") : L("replié"))
                Spacer(minLength: 0)
                if let add {
                    Button(action: add) { Image(systemName: "plus").font(.system(size: 12, weight: .semibold)).frame(width: 20, height: 20).contentShape(Rectangle()) }
                        .buttonStyle(.plain).help(addLabel).accessibilityLabel(addLabel).opacity(hover ? 1 : 0)
                }
            }
            .frame(height: 20)
            .foregroundStyle(.secondary)
            .padding(.horizontal, 10).padding(.top, density == "compact" ? 10 : 16).padding(.bottom, 4)
            .contentShape(Rectangle())
            .onHover { hover = $0 }
            if open { content }
        }
    }
}

/// Compte en bas de la barre latérale : la photo, le nom et l'endroit où est le coffre, sans cadre. Un clic ouvre son menu.
struct ProfileFooter: View {
    @EnvironmentObject var model: AppModel
    let name: String
    let photo: String?
    @State private var hover = false

    var body: some View {
        let open = model.openPill == .account
        Button { withAnimation(Motion.pop) { model.openPill = open ? nil : .account } } label: {
            HStack(spacing: 10) {
                Avatar(name: name, photo: photo, size: 38)
                VStack(alignment: .leading, spacing: 1) {
                    Text(name.isEmpty ? L("Mon compte") : name).font(.system(size: 13.5, weight: .semibold))
                    HStack(spacing: 5) {
                        // Vert : dans un dossier synchronisé ; orange : pas encore enregistré ; gris : sur ce Mac seulement.
                        Circle().fill(model.unsaved != nil ? Theme.warn : place == Self.local ? Color.secondary.opacity(0.6) : Theme.stepPasskey).frame(width: 7, height: 7)
                        Text(model.unsaved == nil ? place : L("Pas encore enregistré")).font(.system(size: 11.5)).foregroundStyle(.secondary)
                    }
                }
                .lineLimit(1)
                .frame(maxWidth: .infinity, alignment: .leading)
                Image(systemName: "chevron.up").font(.system(size: 10, weight: .bold)).foregroundStyle(.secondary).rotationEffect(.degrees(open ? 180 : 0))
            }
            .padding(.leading, 7).padding(.trailing, 12)
            .frame(height: Theme.dockHeight)
            .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(Color.primary.opacity(open ? 0.1 : hover ? 0.05 : 0)))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
        .opensMenu(.account)
        .help(L("Compte, partage, réglages, verrouillage"))
        .accessibilityLabel(L("Compte de \(name.isEmpty ? L("ce coffre") : name), \(place)"))
    }

    /// Dossier où se trouve le coffre, d'après son chemin.
    private var place: String {
        let path = model.vaultPath
        for (part, label) in [("/Mobile Documents/", L("Dans iCloud Drive")), ("OneDrive", L("Dans OneDrive")), ("Dropbox", L("Dans Dropbox")),
                              ("GoogleDrive", L("Dans Google Drive")), ("Google Drive", L("Dans Google Drive")), ("pCloud", L("Dans pCloud"))] where path.contains(part) {
            return label
        }
        return Self.local
    }
    private static let local = L("Sur ce Mac")

    @MainActor static var opener: (() -> Void)?

    /// Fenêtre Réglages (macOS 13 : showPreferencesWindow, macOS 14 et plus : showSettingsWindow).
    /// macOS 26 ignore ce sélecteur privé : `opener` (action `openSettings` de SwiftUI, posée par la fenêtre) passe d'abord.
    /// `tab` : identifiant de rubrique (`compte`, `securite`, `general`, `apparence`, `coffres`, …).
    static func openSettings(tab: String? = nil) {
        if let tab { UserDefaults.standard.set(tab, forKey: "settingsTab") }
        if let opener { opener(); return }
        if #available(macOS 14, *) { NSApp.sendAction(Selector(("showSettingsWindow:")), to: nil, from: nil) }
        else { NSApp.sendAction(Selector(("showPreferencesWindow:")), to: nil, from: nil) }
    }
}

/// État d'un coffre partagé dans la barre latérale.
struct SharedBadge: View {
    let status: String?

    var body: some View {
        switch status {
        case "ok": Image(systemName: "person.2").foregroundStyle(.secondary).help(L("Coffre partagé"))
        case "readonly": Image(systemName: "person.2").foregroundStyle(.secondary).help(L("Coffre partagé, en lecture seule pour toi"))
        case "revoked": Image(systemName: "person.2.slash").foregroundStyle(.secondary).help(L("Tu ne fais plus partie de ce coffre partagé"))
        case "invalid": Image(systemName: "exclamationmark.triangle").foregroundStyle(Theme.warn).help(L("Fichier partagé illisible : clic droit › Choisir le fichier partagé…"))
        default: Image(systemName: "questionmark.folder").foregroundStyle(Theme.warn).help(L("Fichier partagé introuvable sur ce Mac : clic droit › Choisir le fichier partagé…"))
        }
    }
}

/// Donne à `ProfileFooter.openSettings` l'action officielle d'ouverture des Réglages (macOS 14 et plus).
struct SettingsOpener: ViewModifier {
    func body(content: Content) -> some View {
        if #available(macOS 14, *) { content.modifier(Catch()) } else { content }
    }

    @available(macOS 14, *)
    private struct Catch: ViewModifier {
        @Environment(\.openSettings) private var openSettings
        func body(content: Content) -> some View {
            content.onAppear { ProfileFooter.opener = { openSettings() } }
        }
    }
}
