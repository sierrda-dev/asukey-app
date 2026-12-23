import AppKit
import CoffreKit
import SwiftUI

/// Barre latérale épurée : trois rubriques, les coffres (partagés compris), le profil en bas. Les icônes sont neutres, la
/// couleur est réservée aux coffres. Archives et corbeille sont dans le menu du profil ; les tags sont dans le filtre de la
/// liste, et ici seulement si on les demande dans Réglages › Apparence. Le fond est celui de la fenêtre (WindowChrome).
struct Sidebar: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("sidebarTags") private var showTags = false
    @AppStorage("sidebarCounts") private var showCounts = false
    @AppStorage("sidebarVaultsOpen") private var vaultsOpen = true
    @AppStorage("sidebarTagsOpen") private var tagsOpen = true

    var body: some View {
        // Profil sous la liste, pas en surimpression : le verre de macOS 26 laisserait voir les lignes au travers.
        VStack(spacing: 0) {
            list
            footer
        }
    }

    private var list: some View {
        List(selection: Binding(get: { model.filter }, set: { if let f = $0 { model.filter = f; model.clearSelection() } })) {
            Section {
                row("Tous les éléments", "tray", .all)
                row("Favoris", "star", .favorites)
                sentinelRow
            }
            if let v = model.vault {
                SidebarSection(title: "Coffres", open: $vaultsOpen, addLabel: "Nouveau coffre…", add: { ProfileFooter.openSettings(tab: "coffres") }) {
                    ForEach(v.vaults.filter { !$0.shared } + v.vaults.filter(\.shared)) { vaultRow($0) }
                }
            }
            if showTags && !model.tags.isEmpty {
                SidebarSection(title: "Tags", open: $tagsOpen) {
                    ForEach(model.tags, id: \.self) { row($0, "tag", .tag($0)) }
                }
            }
        }
        .listStyle(.sidebar)
        .scrollContentBackground(.hidden)
        .contextMenu {
            Button("Nouveau coffre…", systemImage: "plus") { ProfileFooter.openSettings(tab: "coffres") }
        }
    }

    @ViewBuilder
    private var footer: some View {
        if let v = model.vault {
            VStack(alignment: .leading, spacing: 2) {
                if v.isTravelMode {
                    Button { ProfileFooter.openSettings(tab: "voyage") } label: {
                        Label("Mode voyage activé", systemImage: "airplane").font(.callout.weight(.medium)).foregroundStyle(Theme.warn)
                            .padding(.horizontal, 8).padding(.vertical, 4)
                    }
                    .buttonStyle(.plain)
                    .help("\(v.travelVaults.count) coffre(s) retiré(s) de ce Mac. Clique pour les réintégrer.")
                }
                ProfileFooter(name: v.profileName, photo: v.profilePhoto)
            }
            .padding(.horizontal, 10).padding(.bottom, 10).padding(.top, 12)
        }
    }

    private func label(_ title: String, _ symbol: String) -> some View {
        Label { Text(title).lineLimit(1) } icon: { Image(systemName: symbol).foregroundStyle(.primary) }
            .font(.system(size: 14)).padding(.vertical, 5)
    }

    private func row(_ title: String, _ symbol: String, _ f: Filter) -> some View {
        label(title, symbol)
            .badge(showCounts ? model.count(f) : 0)
            .tag(f)
    }

    /// Sentinelle : le nombre de mots de passe à changer, en gris à droite.
    private var sentinelRow: some View {
        let alerts = model.alertIds.count
        return HStack {
            label("Sentinelle", "shield")
            Spacer(minLength: 4)
            if alerts > 0 {
                Text(alerts > 99 ? "99+" : "\(alerts)").font(.system(size: 13, weight: .medium)).monospacedDigit().foregroundStyle(.secondary)
            }
        }
        .tag(Filter.sentinel)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(alerts > 0 ? "Sentinelle, \(alerts) mot\(alerts > 1 ? "s" : "") de passe à changer" : "Sentinelle")
    }

    private func vaultRow(_ ref: Vault.VaultRef) -> some View {
        Label {
            HStack(spacing: 5) {
                Text(ref.name).lineLimit(1)
                if ref.shared { SharedBadge(status: ref.status) }
            }
        } icon: { VaultDot(ref: ref) }
            .font(.system(size: 14)).padding(.vertical, 5)
            .badge(showCounts ? model.count(.vault(ref.id)) : 0)
            .tag(Filter.vault(ref.id))
            .contextMenu {
                Button(ref.shared ? "Gérer le coffre partagé…" : "Gérer le coffre…", systemImage: "slider.horizontal.3") { model.managedVault = ManagedVault(id: ref.id) }
                if ref.shared { Button("Choisir le fichier partagé…", systemImage: "folder") { model.chooseSharedFile(ref.id) } }
                Divider()
                Button("Nouveau coffre…", systemImage: "plus") { ProfileFooter.openSettings(tab: "coffres") }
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

    var body: some View {
        Section { if open { content } } header: {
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
                .accessibilityValue(open ? "déplié" : "replié")
                Spacer(minLength: 0)
                if let add {
                    Button(action: add) { Image(systemName: "plus").font(.system(size: 12, weight: .semibold)).frame(width: 20, height: 20).contentShape(Rectangle()) }
                        .buttonStyle(.plain).help(addLabel).accessibilityLabel(addLabel).opacity(hover ? 1 : 0)
                }
            }
            .foregroundStyle(.secondary)
            .padding(.top, 10).padding(.bottom, 2)
            .contentShape(Rectangle())
            .onHover { hover = $0 }
        }
    }
}

/// Profil en bas de la barre latérale : photo, nom, et le menu du compte.
struct ProfileFooter: View {
    @EnvironmentObject var model: AppModel
    let name: String
    let photo: String?
    @State private var hover = false

    var body: some View {
        Menu {
            Button("Archives", systemImage: "archivebox") { model.filter = .archive; model.clearSelection() }
            Button("Corbeille", systemImage: "trash") { model.filter = .trash; model.clearSelection() }
            Divider()
            Button("Compte…", systemImage: "person.crop.circle") { Self.openSettings(tab: "compte") }
            Button("Réglages…", systemImage: "gearshape") { Self.openSettings(tab: "general") }
            Button("Rechercher une mise à jour…", systemImage: "arrow.down.circle") { Task { await model.checkForUpdates(manual: true) } }
            Divider()
            Button("Ouvrir un autre coffre…", systemImage: "folder") { model.forgetVault() }
            Button("Verrouiller", systemImage: "lock") { model.lock() }
        } label: {
            HStack(spacing: 10) {
                Avatar(name: name, photo: photo, size: 28).clipShape(Circle())
                Text(name.isEmpty ? "Mon compte" : name).font(.system(size: 14)).lineLimit(1)
                Spacer(minLength: 0)
                Image(systemName: "chevron.up.chevron.down").font(.system(size: 10, weight: .semibold)).foregroundStyle(.secondary)
            }
            .padding(.horizontal, 8).padding(.vertical, 6)
            .background(RoundedRectangle(cornerRadius: 9, style: .continuous).fill(Color.primary.opacity(hover ? 0.07 : 0)))
            .contentShape(Rectangle())
        }
        .menuStyle(.button)
        .buttonStyle(.plain)
        .menuIndicator(.hidden)
        .onHover { hover = $0 }
        .help("Archives, corbeille, compte, réglages, verrouillage")
        .accessibilityLabel("Compte de \(name.isEmpty ? "ce coffre" : name)")
    }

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
        case "ok": Image(systemName: "person.2").foregroundStyle(.secondary).help("Coffre partagé")
        case "readonly": Image(systemName: "person.2").foregroundStyle(.secondary).help("Coffre partagé, en lecture seule pour toi")
        case "revoked": Image(systemName: "person.2.slash").foregroundStyle(.secondary).help("Tu ne fais plus partie de ce coffre partagé")
        case "invalid": Image(systemName: "exclamationmark.triangle").foregroundStyle(.orange).help("Fichier partagé illisible : clic droit › Choisir le fichier partagé…")
        default: Image(systemName: "questionmark.folder").foregroundStyle(.orange).help("Fichier partagé introuvable sur ce Mac : clic droit › Choisir le fichier partagé…")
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
