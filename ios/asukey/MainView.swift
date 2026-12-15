import CoffreKit
import SwiftUI
import UIKit

/// Coffre ouvert, organisé comme 1Password pour iPhone : Accueil (favoris, champs épinglés, récents, à personnaliser),
/// Éléments (catégories, coffres, tags, archives, corbeille), Sentinelle, et Recherche séparée dans la barre d'onglets
/// en verre d'iOS 26. Compte, réglages, générateur et verrouillage sont sous la photo du profil, en haut à gauche ;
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
        .tabBarMinimizeBehavior(.onScrollDown)
        .sheet(item: $model.editing) { item in
            ItemEditorView(original: item, isNew: model.editingIsNew).environmentObject(model)
        }
        .sheet(item: $model.versionsFor) { item in
            VersionsView(itemId: item.id).environmentObject(model)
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
        .onAppear { if model.searchRequested { tab = .search; model.searchRequested = false } }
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

    /// Barre du haut commune aux onglets, comme 1Password : photo du profil et chevron à gauche (menu du compte),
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
            Section {
                Button {} label: {
                    Label(model.vault?.profileName.isEmpty == false ? model.vault!.profileName : model.vaultName, systemImage: "checkmark")
                }
                .disabled(true)
            }
            Section {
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
        .accessibilityLabel("Compte et réglages")
    }
}

/// « + » : choix de la catégorie dans une feuille (désactivé hors ligne).
struct NewItemButton: View {
    @EnvironmentObject var model: AppModel
    var body: some View {
        Button("Nouvel élément", systemImage: "plus") { model.showNewItem = true }
            .disabled(!model.canCreate)
    }
}

// MARK: Onglet Éléments (barre latérale de Windows)

/// Éléments façon 1Password : « Tous les éléments », puis des cartes repliables (Coffres, Catégories, Tags),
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
        .navigationTitle("Éléments")
        .sheet(item: $managing) { m in VaultEditSheet(vaultId: m.id).environmentObject(model) }
        .refreshable { await model.sync(quiet: false, fetch: true) }
    }

    /// Carte repliable : titre en gras et chevron bleu au-dessus de la carte, comme 1Password.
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
                .padding(.top, 6)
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
        case "missing": return "Fichier partagé introuvable sur cet iPhone"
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

    var body: some View {
        let list = model.list(for: filter, query: query)
        List(selection: $selection) {
            ForEach(list) { item in
                NavigationLink(value: Route.item(item.id)) { ItemRow(item: item) }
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
        .environment(\.editMode, $editMode)
        .overlay {
            if list.isEmpty {
                if query.isEmpty { emptyState } else { ContentUnavailableView.search(text: query) }
            }
        }
        .navigationTitle(editMode.isEditing ? selectionTitle : title)
        .searchable(text: $query, prompt: "Rechercher dans \(title.lowercased())")
        .refreshable { await model.sync(quiet: false, fetch: true) }
        .toolbar {
            if !list.isEmpty && !model.offline {
                ToolbarItem(placement: .topBarTrailing) {
                    Button(editMode.isEditing ? "OK" : "Sélectionner") {
                        withAnimation { editMode = editMode.isEditing ? .inactive : .active; selection.removeAll() }
                    }
                    .fontWeight(editMode.isEditing ? .semibold : .regular)
                }
            }
            if editMode.isEditing {
                ToolbarItem(placement: .topBarLeading) {
                    Button(selection.count == list.count ? "Tout désélectionner" : "Tout sélectionner") {
                        selection = selection.count == list.count ? [] : Set(list.map(\.id))
                    }
                }
                bulkBar
            } else if filter != .trash && filter != .archive {
                ToolbarSpacer(.fixed, placement: .topBarTrailing)
                ToolbarItem(placement: .topBarTrailing) { NewItemButton() }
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
        HStack(spacing: 14) {
            ItemIcon(item: item, size: 44)
            VStack(alignment: .leading, spacing: 2) {
                Text(item.title).font(.body).lineLimit(1)
                Text(item.subtitle.isEmpty ? "—" : item.subtitle).font(.subheadline).foregroundStyle(.secondary).lineLimit(1)
            }
        }
        .padding(.vertical, 3)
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

    /// Recherche façon 1Password : éléments, catégories, coffres et tags.
    var body: some View {
        let q = query.trimmingCharacters(in: .whitespaces)
        let list = q.isEmpty ? [] : model.list(for: .all, query: q)
        // Sans accents ni casse : « eleve » trouve « Élève », « cles » trouve « Clés d'API ».
        let fq = SearchText.fold(q)
        let cats = q.isEmpty ? [] : Category.allCases.filter { SearchText.fold(Theme.plural($0)).contains(fq) && model.count(.category($0)) > 0 }
        let vaults = q.isEmpty ? [] : (model.vault?.vaults ?? []).filter { SearchText.fold($0.name).contains(fq) }
        let tags = q.isEmpty ? [] : model.tags.filter { SearchText.fold($0).contains(fq) }
        List {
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
        .overlay {
            if q.isEmpty {
                ContentUnavailableView("Rechercher", systemImage: "magnifyingglass",
                                       description: Text("Recherche un élément, une catégorie, un coffre ou un tag."))
            } else if list.isEmpty && cats.isEmpty && vaults.isEmpty && tags.isEmpty {
                ContentUnavailableView.search(text: q)
            }
        }
        .navigationTitle("Rechercher")
        .navigationBarTitleDisplayMode(.inline)
        .toolbar { ToolbarItem(placement: .topBarLeading) { AccountMenu() }.sharedBackgroundVisibility(.hidden) }
        .searchable(text: $query, prompt: prompt)
    }

    private var prompt: String {
        let name = model.vault?.profileName ?? ""
        return name.isEmpty ? "Rechercher dans le coffre" : "Rechercher dans \(name)"
    }
}
