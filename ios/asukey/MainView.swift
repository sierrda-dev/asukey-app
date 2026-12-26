import CoffreKit
import SwiftUI
import UIKit

/// Coffre ouvert : Accueil, Éléments, Sentinelle, et Recherche dans un bouton à part de la barre d'onglets.
/// Compte, réglages, générateur et verrouillage sont sous la photo du profil, en haut à gauche ;
/// « + » crée un élément depuis n'importe quel onglet.
struct MainView: View {
    @EnvironmentObject var model: AppModel
    @State private var tab: TabID = .home
    @State private var pendingCategory: Category?

    enum TabID: Hashable { case home, items, sentinel, search }

    var body: some View {
        TabView(selection: $tab) {
            Tab("Accueil", systemImage: "house.fill", value: .home) {
                NavigationStack { HomeView().itemDestinations().mainToolbar() }
            }
            Tab("Éléments", systemImage: "list.bullet.rectangle.portrait.fill", value: .items) {
                NavigationStack { ItemsHomeView().itemDestinations().mainToolbar() }
            }
            Tab("Sentinelle", systemImage: "shield.lefthalf.filled", value: .sentinel) {
                NavigationStack { SentinelView().itemDestinations().mainToolbar() }
            }
            .badge(sentinelBadge)
            Tab(value: .search, role: .search) {
                NavigationStack { SearchView().itemDestinations() }
            }
        }
        .tabViewStyle(.sidebarAdaptable)
        .tabBarMinimizeBehavior(.onScrollDown)
        .sheet(item: $model.editing) { item in
            ItemEditorView(original: item, isNew: model.editingIsNew).environmentObject(model)
        }
        .sheet(item: $model.versionsFor) { item in
            VersionsView(itemId: item.id).environmentObject(model)
        }
        .sheet(item: $model.passwordChange) { r in
            PasswordChangeView(request: r).environmentObject(model)
        }
        .sheet(item: $model.moving) { item in
            MoveItemSheet(item: item).environmentObject(model)
        }
        .sheet(isPresented: $model.showNewItem, onDismiss: {
            // La fiche de création s'ouvre une fois le choix de la catégorie refermé (une feuille à la fois).
            if let c = pendingCategory { pendingCategory = nil; model.newItem(c) }
        }) {
            NewItemSheet { c in pendingCategory = c; model.showNewItem = false }.environmentObject(model)
        }
        .sheet(isPresented: $model.showSettings) {
            NavigationStack {
                SettingsView()
                    .toolbar { ToolbarItem(placement: .confirmationAction) { Button("Terminé") { model.showSettings = false } } }
            }
            .environmentObject(model)
        }
        .sheet(isPresented: $model.showGenerator) {
            NavigationStack {
                GeneratorPanel(onUse: nil)
                    .navigationTitle("Générateur")
                    .navigationBarTitleDisplayMode(.inline)
                    .toolbar { ToolbarItem(placement: .confirmationAction) { Button("OK", role: .close) { model.showGenerator = false } } }
            }
            .presentationDetents([.medium, .large])
            .environmentObject(model)
        }
        .fullScreenCover(item: $model.largeType) { v in LargeTypeView(value: v).environmentObject(model) }
        .sheet(isPresented: $model.showProfile) { ProfileSheet().environmentObject(model) }
        .onChange(of: model.searchRequested) { _, on in if on { tab = .search; model.searchRequested = false } }
        .onChange(of: model.openSentinel) { _, on in if on { tab = .sentinel; model.openSentinel = false } }
        .onAppear { if model.searchRequested { tab = .search; model.searchRequested = false } }
        .overlay { SukiDock() }
    }

    /// Pastille sur l'onglet Sentinelle : mots de passe compromis, faibles ou réutilisés.
    private var sentinelBadge: Int {
        let r = model.sentinel
        return r.breached.count + r.weak.count + r.reused.count + r.insecure.count
    }
}

/// Destination de navigation : un élément (par son identifiant) ou une rubrique.
enum Route: Hashable {
    case item(String)
    case filter(Filter)
    case sentinel
    case sentinelList(String)
}

extension View {
    func itemDestinations() -> some View {
        navigationDestination(for: Route.self) { route in
            switch route {
            case .item(let id): ItemDetailView(itemId: id)
            case .filter(let f): ItemListView(filter: f)
            case .sentinel: SentinelView()
            case .sentinelList(let k): SentinelListView(kind: k)
            }
        }
    }

    /// Barre du haut commune aux onglets : photo du profil et chevron à gauche (menu du compte),
    /// boutons ronds en verre à droite (« + » toujours en dernier).
    func mainToolbar() -> some View {
        toolbar {
            ToolbarItem(placement: .topBarLeading) { AccountMenu() }
                .sharedBackgroundVisibility(.hidden)
            ToolbarSpacer(.fixed, placement: .topBarTrailing)
            ToolbarItem(placement: .topBarTrailing) { NewItemButton() }
        }
    }
}

/// Photo du profil et chevron, en haut à gauche : compte, synchronisation, générateur, réglages, verrouillage.
struct AccountMenu: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        Menu {
            Section(model.vault?.profileName.isEmpty == false ? model.vault!.profileName : model.vaultName) {
                Button("Profil…", systemImage: "person.crop.circle") { model.showProfile = true }
                Toggle(isOn: $model.presentationMode) { Label("Mode présentation", systemImage: "eye.slash") }
            }
            Section {
                Button("Synchroniser maintenant", systemImage: "arrow.triangle.2.circlepath") { Task { await model.sync(quiet: false, fetch: true) } }
                Button("Générateur de mots de passe…", systemImage: "wand.and.sparkles") { model.showGenerator = true }
            }
            Section {
                Button("Réglages…", systemImage: "gearshape") { model.showSettings = true }
                Button("Verrouiller", systemImage: "lock.fill") { model.lock() }
            }
        } label: {
            AccountMenuLabel()
        }
        .accessibilityLabel("Compte et réglages")
    }
}

/// Photo du compte dans une barre horizontale. Sur iPhone Duo, une barre verticale ignore les vues
/// personnalisées : l'icône et le titre gardent le menu visible. `toolbarVerticalEdge` n'existe qu'à partir du SDK 27.1.
private struct AccountMenuLabel: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        #if compiler(>=6.4)
        if #available(iOS 27.1, *) {
            DuoAwareAccountMenuLabel()
        } else {
            photo
        }
        #else
        photo
        #endif
    }

    private var photo: some View {
        HStack(spacing: 6) {
            Avatar(name: model.vault?.profileName ?? "", photo: model.vault?.profilePhoto, size: 34)
                .overlay(alignment: .bottomTrailing) {
                    if model.offline || model.pendingSave {
                        Circle().fill(.orange).frame(width: 10, height: 10)
                            .overlay(Circle().stroke(Color(.systemBackground), lineWidth: 1.5))
                            .offset(x: 3, y: 3)
                    }
                }
            Image(systemName: "chevron.down").font(.caption.weight(.bold)).foregroundStyle(.secondary)
        }
    }
}

#if compiler(>=6.4)
@available(iOS 27.1, *)
private struct DuoAwareAccountMenuLabel: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.toolbarVerticalEdge) private var verticalEdge

    var body: some View {
        if verticalEdge != nil {
            Label("Compte", systemImage: "person.crop.circle")
        } else {
            HStack(spacing: 6) {
                Avatar(name: model.vault?.profileName ?? "", photo: model.vault?.profilePhoto, size: 34)
                    .overlay(alignment: .bottomTrailing) {
                        if model.offline || model.pendingSave {
                            Circle().fill(.orange).frame(width: 10, height: 10)
                                .overlay(Circle().stroke(Color(.systemBackground), lineWidth: 1.5))
                                .offset(x: 3, y: 3)
                        }
                    }
                Image(systemName: "chevron.down").font(.caption.weight(.bold)).foregroundStyle(.secondary)
            }
        }
    }
}
#endif

/// « + » : choix de la catégorie dans une feuille (désactivé hors ligne).
struct NewItemButton: View {
    @EnvironmentObject var model: AppModel
    var body: some View {
        Button("Nouvel élément", systemImage: "plus") { model.showNewItem = true }
            .disabled(!model.canCreate)
    }
}

// MARK: Onglet Éléments (barre latérale de Windows)

/// Éléments : « Tous les éléments », puis des cartes repliables (Coffres, Catégories, Tags),
/// puis Archives et Supprimés récemment.
struct ItemsHomeView: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("itemsCollapsed") private var collapsedRaw = ""
    @State private var managing: ManagedVault?

    var body: some View {
        List {
            if model.offline || model.pendingSave {
                Section {
                    SyncBanner().listRowBackground(Color.clear).listRowInsets(EdgeInsets())
                }
            }
            Section {
                row(.all, "Tous les éléments", "tray.full.fill", .gray)
            } header: {
                if let name = model.vault?.profileName, !name.isEmpty {
                    Text(name).font(.title2.weight(.semibold)).foregroundStyle(.secondary).textCase(nil)
                }
            }

            if let vaults = model.vault?.vaults, !vaults.isEmpty {
                card("vaults", "Coffres") {
                    ForEach(vaults) { ref in
                        NavigationLink(value: Route.filter(.vault(ref.id))) {
                            HStack(spacing: 14) {
                                VaultIcon(ref: ref, size: 36)
                                VStack(alignment: .leading, spacing: 2) {
                                    Text(ref.name)
                                    if let s = statusText(ref) { Text(s).font(.caption).foregroundStyle(.secondary) }
                                }
                                Spacer()
                                Text("\(model.count(.vault(ref.id)))").foregroundStyle(.secondary).monospacedDigit()
                            }
                        }
                        .contextMenu {
                            Button("Modifier le coffre…", systemImage: "slider.horizontal.3") { managing = ManagedVault(id: ref.id) }
                        }
                        .swipeActions {
                            Button("Modifier", systemImage: "slider.horizontal.3") { managing = ManagedVault(id: ref.id) }.tint(.gray)
                        }
                    }
                    if !model.offline {
                        Button { managing = ManagedVault(id: "") } label: {
                            HStack(spacing: 14) {
                                Image(systemName: "plus").font(.body.weight(.semibold)).frame(width: 36, height: 36)
                                    .background(Circle().fill(Color(.tertiarySystemFill)))
                                Text("Nouveau coffre")
                            }
                        }
                    }
                }
            }
            let cats = Category.allCases.filter { model.count(.category($0)) > 0 }
            if !cats.isEmpty {
                card("categories", "Catégories") {
                    ForEach(cats) { c in
                        NavigationLink(value: Route.filter(.category(c))) {
                            HStack(spacing: 14) {
                                CategoryIcon(category: c, size: 36)
                                Text(Theme.plural(c))
                                Spacer()
                                Text("\(model.count(.category(c)))").foregroundStyle(.secondary).monospacedDigit()
                            }
                        }
                    }
                }
            }
            if !model.tags.isEmpty {
                card("tags", "Tags") {
                    ForEach(model.tags, id: \.self) { t in
                        NavigationLink(value: Route.filter(.tag(t))) {
                            HStack(spacing: 14) {
                                PastelIcon(symbol: "tag.fill", color: Theme.pastel(t), size: 36, circle: true)
                                Text(t)
                                Spacer()
                                Text("\(model.count(.tag(t)))").foregroundStyle(.secondary).monospacedDigit()
                            }
                        }
                    }
                }
            }
            Section {
                row(.favorites, "Favoris", "star.fill", .orange)
                row(.archive, "Archives", "archivebox.fill", .gray)
                row(.trash, "Supprimés récemment", "trash.fill", .red)
            }
        }
        .listSectionSpacing(18)
        .listStyle(.insetGrouped)
        .navigationTitle("Éléments")
        .sheet(item: $managing) { m in VaultEditSheet(vaultId: m.id).environmentObject(model) }
        .refreshable { await model.sync(quiet: false, fetch: true) }
    }

    /// Carte repliable : titre en gras et chevron au-dessus de la carte.
    @ViewBuilder
    private func card<Content: View>(_ key: String, _ title: String, @ViewBuilder _ content: () -> Content) -> some View {
        let open = Binding(
            get: { !collapsedRaw.split(separator: ",").contains(Substring(key)) },
            set: { v in
                var set = Set(collapsedRaw.split(separator: ",").map(String.init))
                if v { set.remove(key) } else { set.insert(key) }
                collapsedRaw = set.sorted().joined(separator: ",")
            })
        Section {
            if open.wrappedValue { content() }
        } header: {
            CollapsibleHeader(title: title, expanded: open)
                .textCase(nil)
                .padding(.top, 2)
        }
    }

    private func row(_ f: Filter, _ title: String, _ symbol: String, _ color: Color) -> some View {
        NavigationLink(value: Route.filter(f)) {
            HStack(spacing: 14) {
                PastelIcon(symbol: symbol, color: color, size: 36)
                Text(title)
                Spacer()
                Text("\(model.count(f))").foregroundStyle(.secondary).monospacedDigit()
            }
        }
    }

    private func statusText(_ ref: Vault.VaultRef) -> String? {
        guard ref.shared else { return nil }
        switch ref.status {
        case "missing": return "Fichier partagé introuvable sur cet appareil"
        case "revoked": return "Accès retiré"
        case "readonly": return "Lecture seule"
        case "invalid": return "Fichier partagé illisible"
        default: return "Partagé"
        }
    }
}

// MARK: Liste d'éléments

/// Liste d'une rubrique. « Sélectionner » passe en sélection multiple (actions groupées de Windows 0.1.9) :
/// favoris, tag, déplacement, archives, corbeille ; restauration et suppression définitive dans la corbeille.
struct ItemListView: View {
    @EnvironmentObject var model: AppModel
    let filter: Filter
    @State private var query = ""
    @State private var editMode: EditMode = .inactive
    @State private var selection = Set<String>()
    @State private var askTag = false
    @State private var newTag = ""
    @State private var confirmPurge = false
    @State private var category: Category?
    @State private var sort: ItemSort = .updated

    var body: some View {
        let list = visibleItems
        List(selection: $selection) {
            ForEach(monthGroups(list)) { group in
                Section(group.title) {
                    ForEach(group.items) { item in
                        NavigationLink(value: Route.item(item.id)) { ItemRow(item: item) }
                            .listRowInsets(EdgeInsets(top: 4, leading: 16, bottom: 4, trailing: 16))
                            .listRowSeparatorTint(Color(.separator))
                            .swipeActions(edge: .leading) {
                                if !item.field("password").isEmpty {
                                    Button { model.copy(item.field("password"), secret: true, what: "Mot de passe copié") } label: {
                                        Label("Copier le mot de passe", systemImage: "key.fill")
                                    }
                                    .tint(Theme.accent)
                                }
                                if item.deletedAt == nil && !model.offline {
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
                                } else if model.canEdit(item) {
                                    Button { model.restore(item) } label: { Label("Restaurer", systemImage: "arrow.uturn.backward") }.tint(.green)
                                }
                            }
                            .contextMenu { ItemMenu(item: item) }
                    }
                }
            }
        }
        .listStyle(.insetGrouped)
        .listSectionSpacing(8)
        .environment(\.editMode, $editMode)
        .navigationBarTitleDisplayMode(.inline)
        .overlay {
            if list.isEmpty { emptyState }
        }
        .navigationTitle(editMode.isEditing ? selectionTitle : title)
        .refreshable { await model.sync(quiet: false, fetch: true) }
        .toolbar {
            if editMode.isEditing {
                ToolbarItem(placement: .topBarTrailing) {
                    Button("OK", systemImage: "checkmark") {
                        withAnimation { editMode = .inactive; selection.removeAll() }
                    }
                    .fontWeight(.semibold)
                }
                ToolbarItem(placement: .topBarLeading) {
                    Button(selection.count == list.count ? "Tout désélectionner" : "Tout sélectionner",
                           systemImage: selection.count == list.count ? "circle" : "checkmark.circle") {
                        selection = selection.count == list.count ? [] : Set(list.map(\.id))
                    }
                }
                bulkBar
            } else {
                ToolbarItem(placement: .topBarTrailing) {
                    Menu {
                        Menu("Catégorie", systemImage: "square.grid.2x2") {
                            Button("Toutes les catégories") { category = nil }
                            ForEach(Category.allCases.filter { model.count(.category($0)) > 0 }) { c in
                                Button(Theme.plural(c)) { category = c }
                            }
                        }
                        Menu("Trier", systemImage: "arrow.up.arrow.down") {
                            Button("Date de modification") { sort = .updated }
                            Button("Date de création") { sort = .created }
                            Button("Titre") { sort = .title }
                        }
                        if !list.isEmpty && !model.offline {
                            Divider()
                            Button("Sélectionner", systemImage: "checkmark.circle") {
                                withAnimation { editMode = .active; selection.removeAll() }
                            }
                        }
                    } label: {
                        Image(systemName: "ellipsis")
                    }
                    .accessibilityLabel("Catégorie, tri et actions")
                }
                if filter != .trash && filter != .archive {
                    ToolbarSpacer(.fixed, placement: .topBarTrailing)
                    ToolbarItem(placement: .topBarTrailing) { NewItemButton() }
                }
            }
        }
        .toolbar(editMode.isEditing ? .hidden : .visible, for: .tabBar)
        .alert("Ajouter un tag", isPresented: $askTag) {
            TextField("Tag", text: $newTag).textInputAutocapitalization(.never)
            Button("Annuler", role: .cancel) { newTag = "" }
            Button("Ajouter") { apply(.tag(newTag.trimmingCharacters(in: .whitespaces))); newTag = "" }
        } message: { Text("Le tag est ajouté aux \(selection.count) éléments sélectionnés.") }
        .confirmationDialog("Supprimer définitivement \(selection.count) élément\(selection.count > 1 ? "s" : "") ?", isPresented: $confirmPurge, titleVisibility: .visible) {
            Button("Supprimer définitivement", role: .destructive) { apply(.purge) }
        } message: { Text("Ils disparaissent aussi de tes autres appareils. Cette action est irréversible.") }
        .onChange(of: model.revision) { _, _ in
            // Éléments supprimés ou déplacés sur un autre appareil : la sélection ne garde que ceux encore listés.
            let ids = Set(model.list(for: filter, query: query).map(\.id))
            selection = selection.intersection(ids)
        }
    }

    /// Actions groupées, dans la barre du bas (la barre d'onglets se retire pendant la sélection, comme dans Fichiers).
    @ToolbarContentBuilder private var bulkBar: some ToolbarContent {
        let none = selection.isEmpty
        if filter == .trash {
            ToolbarItem(placement: .bottomBar) {
                Button("Restaurer", systemImage: "arrow.uturn.backward") { apply(.restore) }.disabled(none)
            }
            ToolbarSpacer(.flexible, placement: .bottomBar)
            ToolbarItem(placement: .bottomBar) {
                Button("Supprimer", systemImage: "trash.slash", role: .destructive) { confirmPurge = true }.disabled(none)
            }
        } else {
            ToolbarItem(placement: .bottomBar) {
                Menu {
                    Button("Ajouter aux favoris", systemImage: "star") { apply(.favorite(true)) }
                    Button("Retirer des favoris", systemImage: "star.slash") { apply(.favorite(false)) }
                } label: { Label("Favoris", systemImage: "star") }
                .disabled(none)
            }
            ToolbarItem(placement: .bottomBar) {
                Button("Tag", systemImage: "tag") { askTag = true }.disabled(none)
            }
            ToolbarItem(placement: .bottomBar) {
                Menu {
                    ForEach(model.editableVaults) { ref in
                        Button(ref.name, systemImage: Theme.vaultSymbol(ref)) { apply(.move(ref.id)) }
                    }
                } label: { Label("Déplacer", systemImage: "folder") }
                .disabled(none || model.editableVaults.count < 2)
            }
            ToolbarSpacer(.flexible, placement: .bottomBar)
            ToolbarItem(placement: .bottomBar) {
                Button(filter == .archive ? "Désarchiver" : "Archiver", systemImage: "archivebox") { apply(.archive(filter != .archive)) }.disabled(none)
            }
            ToolbarItem(placement: .bottomBar) {
                Button("Corbeille", systemImage: "trash", role: .destructive) { apply(.trash) }.disabled(none)
            }
        }
    }

    private func apply(_ action: AppModel.BulkAction) {
        if case .tag(let t) = action, t.isEmpty { return }
        model.bulk(selection, action)
        withAnimation { selection.removeAll(); editMode = .inactive }
    }

    private var selectionTitle: String {
        selection.isEmpty ? "Sélectionner" : "\(selection.count) sélectionné\(selection.count > 1 ? "s" : "")"
    }

    private var title: String {
        if case .vault(let id) = filter { return model.vaultRef(id)?.name ?? "Coffre" }
        if filter == .all, let vaults = model.vault?.vaults, vaults.count == 1 { return vaults[0].name }
        return filter.title
    }

    private var visibleItems: [Item] {
        var list = model.list(for: filter, query: query)
        if let category { list = list.filter { $0.category == category } }
        switch sort {
        case .title: list.sort { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending }
        case .updated: list.sort { $0.updated > $1.updated }
        case .created: list.sort { $0.created > $1.created }
        }
        return list
    }

    private func monthGroups(_ items: [Item]) -> [MonthGroup] {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "fr_FR")
        formatter.dateFormat = "LLLL yyyy"
        var order: [String] = []
        var groups: [String: [Item]] = [:]
        for item in items {
            let ms = sort == .created ? item.created : item.updated
            let title = formatter.string(from: Date(timeIntervalSince1970: Double(ms) / 1000)).uppercased()
            if groups[title] == nil { order.append(title) }
            groups[title, default: []].append(item)
        }
        return order.map { MonthGroup(title: $0, items: groups[$0] ?? []) }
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

/// Ordre de la liste d'éléments.
enum ItemSort { case title, updated, created }

/// Mois d'une liste, par exemple « DÉCEMBRE 2026 ».
struct MonthGroup: Identifiable {
    var id: String { title }
    let title: String
    let items: [Item]
}

/// Ligne de liste : tuile, titre, sous-titre (nom d'utilisateur, carte masquée…).
struct ItemRow: View {
    let item: Item
    var body: some View {
        HStack(spacing: 12) {
            ItemIcon(item: item, size: 32)
            VStack(alignment: .leading, spacing: 1) {
                Text(item.title).font(.body).lineLimit(1)
                Text(item.subtitle.isEmpty ? "—" : item.subtitle).font(.subheadline).foregroundStyle(.secondary).lineLimit(1)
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
        if item.deletedAt == nil && !model.offline {
            Divider()
            Button(item.fav ? "Retirer des favoris" : "Ajouter aux favoris", systemImage: item.fav ? "star.slash" : "star") { model.toggleFavorite(item) }
            if model.canEdit(item) {
                Button("Modifier", systemImage: "pencil") { model.edit(item) }
                Button("Dupliquer", systemImage: "plus.square.on.square") { model.duplicate(item) }
                if !model.destinations(for: item).isEmpty {
                    Button("Déplacer…", systemImage: "folder") { model.moving = item }
                }
            }
            if model.canChangePassword(item) {
                Button("Changer le mot de passe sur le site", systemImage: "key.viewfinder") { model.openChangePassword(item) }
            }
            if !(item.json["versions"]?.array ?? []).isEmpty {
                Button("Historique des versions…", systemImage: "clock.arrow.circlepath") { model.versionsFor = item }
            }
            if model.canEdit(item) {
                Divider()
                Button(item.archived ? "Sortir des archives" : "Archiver", systemImage: "archivebox") { model.archive(item, !item.archived) }
                Button("Supprimer", systemImage: "trash", role: .destructive) { model.trash(item) }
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
    @FocusState private var searchFocused: Bool
    @State private var recentSearches: [String] = UserDefaults.standard.stringArray(forKey: "recentSearches") ?? []

    /// Recherche : éléments, catégories, coffres et tags. Sans texte, les éléments consultés récemment.
    var body: some View {
        let q = query.trimmingCharacters(in: .whitespaces)
        let list = q.isEmpty ? [] : model.list(for: .all, query: q)
        let recents = model.recentItems
        // Sans accents ni casse : « eleve » trouve « Élève », « cles » trouve « Clés d'API ».
        let fq = SearchText.fold(q)
        let cats = q.isEmpty ? [] : Category.allCases.filter { SearchText.fold(Theme.plural($0)).contains(fq) && model.count(.category($0)) > 0 }
        let vaults = q.isEmpty ? [] : (model.vault?.vaults ?? []).filter { SearchText.fold($0.name).contains(fq) }
        let tags = q.isEmpty ? [] : model.tags.filter { SearchText.fold($0).contains(fq) }
        List {
            if q.isEmpty, !recents.isEmpty {
                Section {
                    ForEach(recents) { item in
                        NavigationLink(value: Route.item(item.id)) { ItemRow(item: item) }
                            .contextMenu { ItemMenu(item: item) }
                    }
                }
            }
            if q.isEmpty, !recentSearches.isEmpty {
                Section("Recherches récentes") {
                    ForEach(recentSearches, id: \.self) { term in
                        Button {
                            query = term
                        } label: {
                            HStack(spacing: 12) {
                                Image(systemName: "clock.arrow.circlepath").foregroundStyle(.secondary)
                                Text(term).foregroundStyle(.primary)
                                Spacer()
                            }
                        }
                    }
                    .onDelete { idx in
                        recentSearches.remove(atOffsets: idx)
                        UserDefaults.standard.set(recentSearches, forKey: "recentSearches")
                    }
                }
            }
            if !cats.isEmpty || !vaults.isEmpty || !tags.isEmpty {
                Section {
                    ForEach(vaults) { ref in
                        NavigationLink(value: Route.filter(.vault(ref.id))) {
                            HStack(spacing: 14) { VaultIcon(ref: ref, size: 32); Text(ref.name) }
                        }
                    }
                    ForEach(cats) { c in
                        NavigationLink(value: Route.filter(.category(c))) {
                            HStack(spacing: 14) { CategoryIcon(category: c, size: 32); Text(Theme.plural(c)) }
                        }
                    }
                    ForEach(tags, id: \.self) { t in
                        NavigationLink(value: Route.filter(.tag(t))) {
                            HStack(spacing: 14) { PastelIcon(symbol: "tag.fill", color: Theme.pastel(t), size: 32, circle: true); Text(t) }
                        }
                    }
                }
            }
            if !list.isEmpty {
                Section("Éléments") {
                    ForEach(list) { item in
                        NavigationLink(value: Route.item(item.id)) { ItemRow(item: item) }.contextMenu { ItemMenu(item: item) }
                    }
                }
            }
        }
        .listStyle(.insetGrouped)
        .overlay {
            if q.isEmpty && recents.isEmpty && recentSearches.isEmpty {
                ContentUnavailableView("Récent", systemImage: "magnifyingglass",
                                       description: Text("Les éléments que tu ouvres apparaîtront ici."))
            } else if !q.isEmpty && list.isEmpty && cats.isEmpty && vaults.isEmpty && tags.isEmpty {
                ContentUnavailableView.search(text: q)
            }
        }
        .navigationTitle(q.isEmpty ? "Récent" : "Rechercher")
        .navigationBarTitleDisplayMode(.inline)
        .searchable(text: $query, placement: .toolbar, prompt: prompt)
        .searchFocused($searchFocused)
        .toolbar {
            ToolbarItem(placement: .topBarLeading) { AccountMenu() }
                .sharedBackgroundVisibility(.hidden)
            if q.isEmpty, !recents.isEmpty || !recentSearches.isEmpty {
                ToolbarItem(placement: .topBarTrailing) {
                    Button("Effacer", systemImage: "xmark.circle") {
                        model.clearRecentItems()
                        recentSearches = []
                        UserDefaults.standard.removeObject(forKey: "recentSearches")
                    }
                }
            } else {
                ToolbarItem(placement: .topBarTrailing) { NewItemButton() }
            }
        }
        .onAppear { searchFocused = true }
        .onSubmit(of: .search) { remember(query) }
        .onDisappear { remember(query) }
    }

    private func remember(_ raw: String) {
        let term = raw.trimmingCharacters(in: .whitespaces)
        guard term.count >= 2 else { return }
        recentSearches.removeAll { $0.caseInsensitiveCompare(term) == .orderedSame }
        recentSearches.insert(term, at: 0)
        recentSearches = Array(recentSearches.prefix(8))
        UserDefaults.standard.set(recentSearches, forKey: "recentSearches")
    }

    private var prompt: String {
        let name = model.vault?.profileName ?? ""
        return name.isEmpty ? "Rechercher dans le coffre" : "Rechercher dans \(name)"
    }
}
