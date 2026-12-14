import CoffreKit
import SwiftUI
import UIKit

/// Coffre ouvert : onglets en verre (Coffre, Favoris, Générateur, Réglages) et recherche séparée, comme les apps
/// d'iOS 26. L'onglet Coffre reprend la barre latérale de la version Windows.
struct MainView: View {
    @EnvironmentObject var model: AppModel
    @State private var tab: TabID = .vault

    enum TabID: Hashable { case vault, favorites, generator, settings, search }

    var body: some View {
        TabView(selection: $tab) {
            Tab("Coffre", systemImage: "lock.rectangle.stack.fill", value: .vault) {
                NavigationStack { VaultHomeView().itemDestinations() }
            }
            Tab("Favoris", systemImage: "star.fill", value: .favorites) {
                NavigationStack { ItemListView(filter: .favorites).itemDestinations() }
            }
            Tab("Générateur", systemImage: "wand.and.sparkles", value: .generator) {
                NavigationStack { GeneratorScreen() }
            }
            Tab("Réglages", systemImage: "gearshape.fill", value: .settings) {
                NavigationStack { SettingsView() }
            }
            Tab(value: .search, role: .search) {
                NavigationStack { SearchView().itemDestinations() }
            }
        }
        .tabBarMinimizeBehavior(.onScrollDown)
        .sheet(item: $model.editing) { item in
            ItemEditorView(original: item, isNew: model.editingIsNew).environmentObject(model)
        }
    }
}

/// Destination de navigation : un élément (par son identifiant) ou une rubrique.
enum Route: Hashable {
    case item(String)
    case filter(Filter)
}

extension View {
    func itemDestinations() -> some View {
        navigationDestination(for: Route.self) { route in
            switch route {
            case .item(let id): ItemDetailView(itemId: id)
            case .filter(let f): ItemListView(filter: f)
            }
        }
    }
}

/// Bouton « + » : menu des catégories, dans l'ordre de la version Windows.
struct NewItemMenu: View {
    @EnvironmentObject var model: AppModel
    var body: some View {
        Menu {
            ForEach(Category.allCases) { c in
                Button(c.label, systemImage: Theme.symbol(c)) { model.newItem(c) }
            }
        } label: {
            Label("Nouvel élément", systemImage: "plus")
        }
    }
}

// MARK: Accueil du coffre (barre latérale de Windows)

struct VaultHomeView: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        List {
            Section {
                profileCard
                    .listRowBackground(Color.clear)
                    .listRowInsets(EdgeInsets(top: 4, leading: 0, bottom: 8, trailing: 0))
            }
            Section {
                row(.all, "Tous les éléments", "square.grid.2x2.fill", Theme.accent)
                row(.favorites, "Favoris", "star.fill", .yellow)
            }
            let cats = Category.allCases.filter { model.count(.category($0)) > 0 }
            if !cats.isEmpty {
                Section("Catégories") {
                    ForEach(cats) { c in
                        NavigationLink(value: Route.filter(.category(c))) {
                            HStack(spacing: 12) {
                                CategoryIcon(category: c)
                                Text(Theme.plural(c))
                                Spacer()
                                Text("\(model.count(.category(c)))").foregroundStyle(.secondary).monospacedDigit()
                            }
                        }
                    }
                }
            }
            if let vaults = model.vault?.vaults, vaults.count > 1 || vaults.contains(where: { $0.shared }) {
                Section("Coffres") {
                    ForEach(vaults) { ref in
                        NavigationLink(value: Route.filter(.vault(ref.id))) {
                            HStack(spacing: 12) {
                                RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Theme.hex(ref.color).gradient)
                                    .frame(width: 30, height: 30)
                                    .overlay(Image(systemName: ref.shared ? "person.2.fill" : "lock.fill").font(.system(size: 13, weight: .semibold)).foregroundStyle(.white))
                                VStack(alignment: .leading, spacing: 2) {
                                    Text(ref.name)
                                    if let s = statusText(ref) { Text(s).font(.caption).foregroundStyle(.secondary) }
                                }
                                Spacer()
                                Text("\(model.count(.vault(ref.id)))").foregroundStyle(.secondary).monospacedDigit()
                            }
                        }
                    }
                }
            }
            if !model.tags.isEmpty {
                Section("Tags") {
                    ForEach(model.tags, id: \.self) { t in
                        NavigationLink(value: Route.filter(.tag(t))) {
                            Label(t, systemImage: "tag").badge(model.count(.tag(t)))
                        }
                    }
                }
            }
            Section {
                row(.archive, "Archives", "archivebox.fill", .gray)
                row(.trash, "Supprimés récemment", "trash.fill", .red)
            }
        }
        .scrollContentBackground(.hidden)
        .background(AmbientBackground())
        .navigationTitle("asukey")
        .refreshable { model.syncNow(quiet: false) }
        .toolbar {
            ToolbarItem(placement: .topBarLeading) {
                Button("Verrouiller", systemImage: "lock.fill") { model.lock() }
            }
            ToolbarItem(placement: .topBarTrailing) { NewItemMenu() }
        }
    }

    private var profileCard: some View {
        HStack(spacing: 14) {
            Avatar(name: model.vault?.profileName ?? "", photo: model.vault?.profilePhoto, size: 52)
            VStack(alignment: .leading, spacing: 3) {
                Text(model.vault?.profileName.isEmpty == false ? model.vault!.profileName : "Mon coffre").font(.headline)
                Text("\(model.count(.all)) éléments · \(model.vaultName)").font(.subheadline).foregroundStyle(.secondary).lineLimit(1)
            }
            Spacer()
            if model.vault?.isTravelMode == true {
                Image(systemName: "airplane").foregroundStyle(.orange).accessibilityLabel("Mode voyage activé")
            }
        }
        .padding(16)
        .glassCard(cornerRadius: 24)
    }

    private func row(_ f: Filter, _ title: String, _ symbol: String, _ color: Color) -> some View {
        NavigationLink(value: Route.filter(f)) {
            HStack(spacing: 12) {
                RoundedRectangle(cornerRadius: Theme.tileRadius(30), style: .continuous).fill(color.gradient)
                    .frame(width: 30, height: 30)
                    .overlay(Image(systemName: symbol).font(.system(size: 14, weight: .semibold)).foregroundStyle(.white))
                Text(title)
                Spacer()
                Text("\(model.count(f))").foregroundStyle(.secondary).monospacedDigit()
            }
        }
    }

    private func statusText(_ ref: Vault.VaultRef) -> String? {
        guard ref.shared else { return nil }
        switch ref.status {
        case "missing": return "Fichier partagé introuvable sur cet iPhone"
        case "revoked": return "Accès retiré"
        case "readonly": return "Lecture seule"
        case "invalid": return "Fichier partagé illisible"
        default: return "Partagé"
        }
    }
}

// MARK: Liste d'éléments

struct ItemListView: View {
    @EnvironmentObject var model: AppModel
    let filter: Filter
    @State private var query = ""

    var body: some View {
        let list = model.list(for: filter, query: query)
        List {
            ForEach(list) { item in
                NavigationLink(value: Route.item(item.id)) { ItemRow(item: item) }
                    .swipeActions(edge: .leading) {
                        if item.deletedAt == nil {
                            Button { model.toggleFavorite(item) } label: {
                                Label(item.fav ? "Retirer des favoris" : "Favori", systemImage: item.fav ? "star.slash" : "star.fill")
                            }
                            .tint(.yellow)
                        }
                    }
                    .swipeActions(edge: .trailing) {
                        if item.deletedAt == nil {
                            if model.canEdit(item) {
                                Button(role: .destructive) { model.trash(item) } label: { Label("Corbeille", systemImage: "trash") }
                            }
                        } else {
                            Button { model.restore(item) } label: { Label("Restaurer", systemImage: "arrow.uturn.backward") }.tint(.green)
                        }
                    }
                    .contextMenu { ItemMenu(item: item) }
            }
        }
        .scrollContentBackground(.hidden)
        .background(AmbientBackground())
        .overlay {
            if list.isEmpty {
                if query.isEmpty { emptyState } else { ContentUnavailableView.search(text: query) }
            }
        }
        .navigationTitle(title)
        .searchable(text: $query, prompt: "Rechercher dans \(title.lowercased())")
        .refreshable { model.syncNow(quiet: false) }
        .toolbar {
            if filter != .trash && filter != .archive {
                ToolbarItem(placement: .topBarTrailing) { NewItemMenu() }
            }
        }
    }

    private var title: String {
        if case .vault(let id) = filter { return model.vaultRef(id)?.name ?? "Coffre" }
        return filter.title
    }

    @ViewBuilder private var emptyState: some View {
        switch filter {
        case .favorites:
            ContentUnavailableView("Aucun favori", systemImage: "star", description: Text("Touche l'étoile d'un élément pour le retrouver ici."))
        case .trash:
            ContentUnavailableView("Corbeille vide", systemImage: "trash", description: Text("Les éléments supprimés restent ici 30 jours."))
        case .archive:
            ContentUnavailableView("Aucune archive", systemImage: "archivebox", description: Text("Les éléments archivés sont gardés dans le coffre, hors des listes."))
        default:
            ContentUnavailableView("Aucun élément", systemImage: "tray", description: Text("Touche + pour ajouter un identifiant, une carte, une note…"))
        }
    }
}

/// Ligne de liste : tuile, titre, sous-titre (nom d'utilisateur, carte masquée…).
struct ItemRow: View {
    let item: Item
    var body: some View {
        HStack(spacing: 12) {
            ItemIcon(item: item, size: 40)
            VStack(alignment: .leading, spacing: 2) {
                Text(item.title).font(.body.weight(.medium)).lineLimit(1)
                Text(item.subtitle).font(.subheadline).foregroundStyle(.secondary).lineLimit(1)
            }
        }
        .padding(.vertical, 2)
    }
}

/// Actions d'un élément (menu contextuel et menu « … » de la fiche).
struct ItemMenu: View {
    @EnvironmentObject var model: AppModel
    let item: Item

    var body: some View {
        let user = item.field("username").isEmpty ? item.field("email") : item.field("username")
        if !user.isEmpty {
            Button("Copier le nom d'utilisateur", systemImage: "person") { model.copy(user, secret: false, what: "Nom d'utilisateur copié") }
        }
        if !item.field("password").isEmpty {
            Button("Copier le mot de passe", systemImage: "key") { model.copy(item.field("password"), secret: true, what: "Mot de passe copié") }
        }
        if !item.field("totp").isEmpty, let c = try? Totp.code(item.field("totp")) {
            Button("Copier le code 2FA", systemImage: "clock.badge.checkmark") { model.copy(c.code, secret: true, what: "Code copié") }
        }
        if item.deletedAt == nil {
            Divider()
            Button(item.fav ? "Retirer des favoris" : "Ajouter aux favoris", systemImage: item.fav ? "star.slash" : "star") { model.toggleFavorite(item) }
            if model.canEdit(item) {
                Button("Modifier", systemImage: "pencil") { model.edit(item) }
                Button(item.archived ? "Sortir des archives" : "Archiver", systemImage: "archivebox") { model.archive(item, !item.archived) }
                Button("Mettre à la corbeille", systemImage: "trash", role: .destructive) { model.trash(item) }
            }
        } else if model.canEdit(item) {
            Divider()
            Button("Restaurer", systemImage: "arrow.uturn.backward") { model.restore(item) }
            Button("Supprimer définitivement", systemImage: "trash.slash", role: .destructive) { model.purge(item) }
        }
    }
}

// MARK: Recherche

struct SearchView: View {
    @EnvironmentObject var model: AppModel
    @State private var query = ""

    var body: some View {
        let list = model.list(for: .all, query: query)
        List {
            if query.isEmpty {
                let recent = model.list(for: .all).sorted { $0.updated > $1.updated }.prefix(8)
                if !recent.isEmpty {
                    Section("Modifiés récemment") {
                        ForEach(Array(recent)) { item in
                            NavigationLink(value: Route.item(item.id)) { ItemRow(item: item) }.contextMenu { ItemMenu(item: item) }
                        }
                    }
                }
            } else {
                ForEach(list) { item in
                    NavigationLink(value: Route.item(item.id)) { ItemRow(item: item) }.contextMenu { ItemMenu(item: item) }
                }
            }
        }
        .scrollContentBackground(.hidden)
        .background(AmbientBackground())
        .overlay { if !query.isEmpty && list.isEmpty { ContentUnavailableView.search(text: query) } }
        .navigationTitle("Rechercher")
        .searchable(text: $query, prompt: "Titre, site, nom d'utilisateur, tag…")
    }
}
