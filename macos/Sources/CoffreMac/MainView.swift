import AppKit
import CoffreKit
import SwiftUI

/// Coffre ouvert : barre latérale (rubriques, catégories, coffres, tags) | liste | fiche.
struct MainView: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        NavigationSplitView {
            Sidebar()
                .navigationSplitViewColumnWidth(min: 200, ideal: 230, max: 300)
        } content: {
            if model.filter == .sentinel {
                SentinelView().navigationSplitViewColumnWidth(min: 320, ideal: 380)
            } else {
                ItemList().navigationSplitViewColumnWidth(min: 280, ideal: 330)
            }
        } detail: {
            if let id = model.selection, let item = model.items.first(where: { $0.id == id }) {
                ItemDetailView(item: item)
            } else {
                EmptyDetail()
            }
        }
        .searchable(text: $model.search, placement: .sidebar, prompt: "Rechercher dans asukey")
        .toolbar {
            ToolbarItem(placement: .primaryAction) {
                Menu {
                    ForEach(Category.allCases) { c in
                        Button { model.newItem(c) } label: { Label(c.label, systemImage: Theme.symbol(c)) }
                    }
                } label: { Label("Nouvel élément", systemImage: "plus") } primaryAction: { model.newItem(.login) }
                .help("Nouvel élément (⌘N : identifiant)")
            }
            ToolbarItem(placement: .automatic) {
                Button { model.lock() } label: { Label("Verrouiller", systemImage: "lock") }.help("Verrouiller (⇧⌘L)")
            }
        }
        .sheet(item: $model.editing) { item in
            ItemEditorView(original: item, isNew: model.editingIsNew)
        }
        .sheet(item: $model.versionsFor) { item in VersionsView(item: item) }
        .sheet(item: $model.managedVault) { m in VaultSheet(vaultId: m.id) }
        .onChange(of: model.search) { q in if !q.isEmpty && (model.filter == .trash || model.filter == .sentinel) { model.filter = .all } }
    }
}

struct Sidebar: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("sidebarCategories") private var showCategories = true
    @AppStorage("sidebarTags") private var showTags = true
    @AppStorage("sidebarCounts") private var showCounts = true
    @AppStorage("sidebarColor") private var sidebarColor = ""

    var body: some View {
        List(selection: Binding(get: { model.filter }, set: { if let f = $0 { model.filter = f; model.selection = nil } })) {
            Section {
                row("Tous les éléments", "square.grid.2x2", .all)
                row("Favoris", "star", .favorites)
                row("Sentinelle", "shield.lefthalf.filled", .sentinel)
            }
            if showCategories {
                Section("Catégories") {
                    ForEach(Category.allCases.filter { model.count(.category($0)) > 0 }) { c in
                        row(c.label, Theme.symbol(c), .category(c))
                    }
                }
            }
            if let v = model.vault, v.vaults.count > 1 || v.vaults.contains(where: { $0.shared }) {
                Section("Coffres") {
                    ForEach(v.vaults) { ref in
                        Label {
                            HStack {
                                Text(ref.name)
                                if ref.shared { SharedBadge(status: ref.status) }
                            }
                        } icon: {
                            RoundedRectangle(cornerRadius: Theme.tileRadius(16), style: .continuous).fill(Theme.hex(ref.color)).frame(width: 16, height: 16)
                        }
                        .tag(Filter.vault(ref.id))
                        .contextMenu {
                            Button(ref.shared ? "Gérer le coffre partagé…" : "Gérer le coffre…") { model.managedVault = ManagedVault(id: ref.id) }
                            if ref.shared { Button("Choisir le fichier partagé…") { model.chooseSharedFile(ref.id) } }
                        }
                    }
                }
            }
            if showTags && !model.tags.isEmpty {
                Section("Tags") {
                    ForEach(model.tags, id: \.self) { t in row(t, "tag", .tag(t)) }
                }
            }
            Section {
                if model.count(.archive) > 0 { row("Archives", "archivebox", .archive) }
                row("Corbeille", "trash", .trash)
            }
        }
        .listStyle(.sidebar)
        .modifier(SidebarTint(hex: sidebarColor))
        .safeAreaInset(edge: .bottom) {
            if let v = model.vault, v.isTravelMode {
                Label("Mode voyage : \(v.travelVaults.count) coffre(s) retiré(s) de ce Mac", systemImage: "airplane")
                    .font(.caption).foregroundStyle(.secondary)
                    .padding(.horizontal, 14).padding(.vertical, 8)
                    .help("Réglages › Outils › Mode voyage pour réintégrer l'archive au retour")
            }
        }
        .safeAreaInset(edge: .top) {
            if let v = model.vault {
                HStack(spacing: 10) {
                    Avatar(name: v.profileName, photo: v.profilePhoto, size: 30)
                    Text(v.profileName.isEmpty ? "asukey" : v.profileName).font(.headline).lineLimit(1)
                    Spacer()
                }
                .padding(.horizontal, 14).padding(.vertical, 8)
            }
        }
    }

    private func row(_ title: String, _ symbol: String, _ f: Filter) -> some View {
        let n = model.count(f)
        return Label(title, systemImage: symbol)
            .badge(!showCounts || f == .trash || f == .sentinel ? 0 : n)
            .tag(f)
    }
}

struct ItemList: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("density") private var density = "comfortable"

    var body: some View {
        let list = model.filtered
        List(selection: $model.selection) {
            ForEach(list) { item in
                HStack(spacing: density == "compact" ? 9 : 12) {
                    ItemIcon(item: item, size: density == "compact" ? 24 : 32)
                    if density == "compact" {
                        Text(item.title).font(.body.weight(.medium)).lineLimit(1)
                        Text(item.subtitle).font(.callout).foregroundStyle(.secondary).lineLimit(1)
                    } else {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(item.title).font(.body.weight(.medium)).lineLimit(1)
                            Text(item.subtitle).font(.callout).foregroundStyle(.secondary).lineLimit(1)
                        }
                    }
                }
                .padding(.vertical, density == "compact" ? 0 : 3)
                .tag(item.id)
                .contextMenu { ItemMenu(item: item) }
            }
        }
        .overlay {
            if list.isEmpty {
                VStack(spacing: 8) {
                    Image(systemName: model.search.isEmpty ? "tray" : "magnifyingglass").font(.system(size: 36)).foregroundStyle(.tertiary)
                    Text(model.search.isEmpty ? (model.filter == .trash ? "Rien n'a été supprimé récemment." : model.filter == .archive ? "Aucun élément archivé." : "Aucun élément") : "Aucun résultat").font(.headline)
                    if model.search.isEmpty && model.filter == .all {
                        Text("Crée le premier avec le bouton +.").foregroundStyle(.secondary)
                    }
                }
            }
        }
        .navigationTitle(title)
        .navigationSubtitle(list.count == 1 ? "1 élément" : "\(list.count) éléments")
    }

    private var title: String {
        switch model.filter {
        case .all: return "Tous les éléments"
        case .favorites: return "Favoris"
        case .trash: return "Corbeille"
        case .sentinel: return "Sentinelle"
        case .archive: return "Archives"
        case .category(let c): return c.label
        case .vault(let id): return model.vault?.vaults.first { $0.id == id }?.name ?? "asukey"
        case .tag(let t): return t
        }
    }
}

/// Menu contextuel d'un élément (liste et fiche).
struct ItemMenu: View {
    @EnvironmentObject var model: AppModel
    let item: Item

    var body: some View {
        if item.deletedAt != nil {
            Button("Restaurer") { model.restore(item) }
            Button("Supprimer définitivement", role: .destructive) { model.purge(item) }
        } else {
            if !item.field("username").isEmpty { Button("Copier le nom d'utilisateur") { model.copy(item.field("username"), secret: false, what: "Nom d'utilisateur copié") } }
            if !item.field("password").isEmpty { Button("Copier le mot de passe") { model.copy(item.field("password"), secret: true, what: "Mot de passe copié") } }
            if let code = try? Totp.code(item.field("totp")).code { Button("Copier le code 2FA") { model.copy(code, secret: true, what: "Code copié") } }
            if !item.field("url").isEmpty, let u = URL(string: item.field("url").contains("://") ? item.field("url") : "https://" + item.field("url")) {
                Button("Ouvrir le site") { NSWorkspace.shared.open(u) }
            }
            Divider()
            Button(item.fav ? "Retirer des favoris" : "Ajouter aux favoris") { model.toggleFavorite(item) }
            if model.vault?.canEdit(item.vaultId) ?? false {
                Button("Modifier") { model.edit(item) }
                Button(item.archived ? "Sortir des archives" : "Archiver") { model.archive(item, !item.archived) }
            }
            if !(item.json["versions"]?.array ?? []).isEmpty {
                Button("Historique des versions…") { model.versionsFor = item }
            }
            if model.vault?.canEdit(item.vaultId) ?? false {
                Divider()
                Button("Mettre à la corbeille", role: .destructive) { model.trash(item) }
            }
        }
    }
}

/// Fiche vide : composition abstraite (anneaux, formes arrondies), comme la version Windows.
struct EmptyDetail: View {
    var body: some View {
        VStack(spacing: 18) {
            ZStack {
                Circle().fill(Color.accentColor.opacity(0.07)).frame(width: 230, height: 230)
                RoundedRectangle(cornerRadius: 22, style: .continuous).fill(Color.purple.opacity(0.14)).frame(width: 80, height: 80).rotationEffect(.degrees(-18)).offset(x: -95, y: -55)
                RoundedRectangle(cornerRadius: 18, style: .continuous).fill(Color.teal.opacity(0.16)).frame(width: 60, height: 60).rotationEffect(.degrees(14)).offset(x: 95, y: 70)
                Circle().strokeBorder(Color.accentColor.opacity(0.25), lineWidth: 10).frame(width: 140, height: 140)
                Circle().trim(from: 0, to: 0.25).stroke(LinearGradient(colors: [.accentColor, .purple], startPoint: .leading, endPoint: .trailing), style: StrokeStyle(lineWidth: 6, lineCap: .round))
                    .frame(width: 140, height: 140).rotationEffect(.degrees(-90))
                Circle().fill(LinearGradient(colors: [.accentColor, .purple], startPoint: .topLeading, endPoint: .bottomTrailing)).frame(width: 74, height: 74)
                    .overlay(Image(systemName: "lock.fill").font(.system(size: 28, weight: .semibold)).foregroundStyle(.white))
            }
            Text("Sélectionne un élément").font(.title3).foregroundStyle(.secondary)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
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

/// Couleur de la barre latérale choisie dans Réglages › Apparence (texte clair sur les teintes sombres).
struct SidebarTint: ViewModifier {
    let hex: String

    @ViewBuilder
    func body(content: Content) -> some View {
        if hex.isEmpty {
            content
        } else {
            content
                .scrollContentBackground(.hidden)
                .background(Theme.hex(hex))
                .environment(\.colorScheme, Theme.isDark(hex) ? .dark : .light)
        }
    }
}
