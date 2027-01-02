import CoffreKit
import SwiftUI
import UIKit

/// Coffre ouvert : Accueil, Éléments, Sentinelle, et Recherche dans un bouton à part de la barre d'onglets.
/// En haut, le compte et « Nouvel élément » (bleu) ouvrent chacun leur liste.
/// Sur iPhone Duo ouvert, chaque onglet montre sa liste et la fiche côte à côte (`Columns`). Sur iPad, une barre latérale comme
/// celle du Mac remplace les onglets (`SideMain`).
struct MainView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.horizontalSizeClass) private var width

    var body: some View {
        Group {
            if width == .regular && UIDevice.current.userInterfaceIdiom == .pad { SideMain() } else { tabs }
        }
        .sheet(item: $model.editing) { item in
            ItemEditorView(original: item, isNew: model.editingIsNew).toasts().environmentObject(model)
        }
        .sheet(item: $model.versionsFor) { item in
            VersionsView(itemId: item.id).toasts().environmentObject(model)
        }
        .sheet(item: $model.passwordChange) { r in
            PasswordChangeView(request: r).toasts().environmentObject(model)
        }
        .sheet(item: $model.moving) { item in
            MoveItemSheet(item: item).toasts().environmentObject(model)
        }
        .sheet(isPresented: $model.showSettings) {
            NavigationStack {
                SettingsView()
                    .toolbar { ToolbarItem(placement: .confirmationAction) { Button(L("OK"), role: .close) { model.showSettings = false } } }
            }
            // La fin de la fermeture, pas son début : sinon elle reviendrait cachée derrière les Réglages.
            .onAppear { model.sukiAway = true }
            // Au tour suivant : iOS retire la feuille sans animation, et Suki apparaîtrait d'un coup avec elle.
            .onDisappear {
                Task { if !model.showSettings { withAnimation(Motion.comeBack) { model.sukiAway = false } } }
            }
            .toasts()
            .environmentObject(model)
        }
        .sheet(isPresented: $model.showGenerator) {
            NavigationStack {
                GeneratorPanel(onUse: nil)
                    .navigationTitle(L("Générateur"))
                    .navigationBarTitleDisplayMode(.inline)
                    .toolbar { ToolbarItem(placement: .confirmationAction) { Button(L("OK"), role: .close) { model.showGenerator = false } } }
            }
            .presentationDetents(GeneratorPanel.detents)
            .toasts()
            .environmentObject(model)
        }
        .fullScreenCover(item: $model.largeType) { v in LargeTypeView(value: v).environmentObject(model) }
        .sheet(isPresented: $model.showProfile) { ProfileSheet().toasts().environmentObject(model) }
        .onChange(of: model.searchRequested) { _, on in if on { model.tab = .search; model.searchRequested = false } }
        .onChange(of: model.tab) { _, _ in model.openPill = nil; model.sukiOpen = nil; model.sukiPage = nil }
        .onAppear { if model.searchRequested { model.tab = .search; model.searchRequested = false } }
        .overlay { SukiPanel() }
        .overlay { SukiDock().readsBarEdge() }
        .onChange(of: width, initial: true) { _, now in model.split = now == .regular }
    }

    private var tabs: some View {
        TabView(selection: $model.tab) {
            Tab(L("Accueil"), systemImage: "house", value: AppModel.TabID.home) {
                Columns(tab: .home) { HomeView().mainToolbar() }
            }
            Tab(L("Éléments"), systemImage: "list.bullet", value: AppModel.TabID.items) {
                Columns(tab: .items) { ItemsHomeView().mainToolbar() }
            }
            Tab(L("Sentinelle"), systemImage: "shield", value: AppModel.TabID.sentinel) {
                Columns(tab: .sentinel) { SentinelView().mainToolbar() }
            }
            .badge(model.alertIds.count)
            Tab(value: AppModel.TabID.search, role: .search) {
                Columns(tab: .search) { SearchView() }
            }
        }
        .tabViewStyle(.sidebarAdaptable)
        .tabBarMinimizeBehavior(.onScrollDown)
    }
}

/// Destination de navigation : un élément (par son identifiant) ou une rubrique.
enum Route: Hashable {
    case item(String)
    case filter(Filter)
    case sentinel
    case sentinelList(SentinelKind)
}

extension View {
    /// L'environnement ne passe pas de la pile à ses écrans : chacun reçoit sa colonne ici.
    func itemDestinations(in column: Column) -> some View {
        environment(\.column, column).navigationDestination(for: Route.self) { route in
            Group {
                switch route {
                case .item(let id): ItemDetailView(itemId: id)
                case .filter(let f): ItemListView(filter: f)
                case .sentinel: SentinelView()
                case .sentinelList(let k): SentinelListView(kind: k)
                }
            }
            .environment(\.column, column)
            .toolbar(removing: column == .list ? .sidebarToggle : nil)
        }
    }

    /// Barre du haut commune aux onglets : le compte à gauche, « Nouvel élément » à droite.
    func mainToolbar() -> some View { modifier(MainToolbar()) }
}

private struct MainToolbar: ViewModifier {
    @EnvironmentObject var model: AppModel

    func body(content: Content) -> some View {
        content.pills()
            .toolbar {
                if !model.sidebar {   // sur iPad, le compte est en bas de la barre latérale
                    ToolbarItem(placement: .topBarLeading) { AccountButton() }
                        .sharedBackgroundVisibility(.hidden)
                }
                ToolbarItem(placement: .topBarTrailing) { NewItemButton() }
            }
    }
}

/// Le compte : photo et prénom. Ouvre la liste du compte.
struct AccountButton: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        Button { model.toggle(.account) } label: { AccountMenuLabel() }
            .buttonStyle(.plain)
            .accessibilityLabel(L("Compte, générateur et réglages"))
    }
}

/// Photo et prénom dans une barre horizontale. Sur iPhone Duo, une barre verticale ignore les vues
/// personnalisées : l'icône et le titre gardent le bouton visible. `toolbarVerticalEdge` n'existe qu'à partir du SDK 27.1.
private struct AccountMenuLabel: View {
    var body: some View {
        #if compiler(>=6.4)
        if #available(iOS 27.1, *) {
            DuoAwareAccountMenuLabel()
        } else {
            AccountCapsule()
        }
        #else
        AccountCapsule()
        #endif
    }
}

private struct AccountCapsule: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        let first = model.vault?.profileFirstName ?? ""
        HStack(spacing: 8) {
            Avatar(name: model.vault?.profileName ?? "", photo: model.vault?.profilePhoto, size: 36, tint: Theme.idFill)
                .overlay(alignment: .bottomTrailing) {
                    if model.offline || model.pendingSave {
                        Circle().fill(Theme.waiting).frame(width: 11, height: 11)
                            .overlay(Circle().stroke(Theme.page, lineWidth: 2))
                            .offset(x: 2, y: 2)
                            .accessibilityLabel(model.offline ? L("Hors ligne") : L("Enregistrement en attente"))
                    }
                }
            if !first.isEmpty { Text(first).font(.body.weight(.semibold)).lineLimit(1).frame(maxWidth: 120).fixedSize() }
            Image(systemName: "chevron.down").font(.caption.weight(.bold)).foregroundStyle(Theme.quiet)
        }
        .foregroundStyle(Color.primary)
        .frame(height: 42)
        .contentShape(Rectangle())
        .dynamicTypeSize(...DynamicTypeSize.xxLarge)
    }
}

#if compiler(>=6.4)
@available(iOS 27.1, *)
private struct DuoAwareAccountMenuLabel: View {
    @Environment(\.toolbarVerticalEdge) private var verticalEdge

    var body: some View {
        if verticalEdge != nil { Label(L("Compte"), systemImage: "person.crop.circle") } else { AccountCapsule() }
    }
}
#endif

/// « Nouvel élément » : le seul bouton bleu de l'écran, il ouvre la liste des catégories (désactivé hors ligne).
struct NewItemButton: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.column) private var column

    var body: some View {
        Group {
            // iPadOS retire le fond des boutons au-dessus de la liste : il est dessiné ici.
            if column == .list && UIDevice.current.userInterfaceIdiom == .pad {
                Button(action: toggle) {
                    Image(systemName: "plus").font(.body.weight(.semibold)).foregroundStyle(.white)
                        .frame(width: 38, height: 38)
                        .background(Circle().fill(Theme.accentFill))
                        .opacity(model.canCreate ? 1 : 0.4)
                        .contentShape(Circle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L("Nouvel élément"))
            } else {
                Button(L("Nouvel élément"), systemImage: "plus", action: toggle)
                    .buttonStyle(.glassProminent)
                    .tint(Theme.accentFill)
            }
        }
        .disabled(!model.canCreate)
    }

    private func toggle() { model.toggle(.newItem) }
}

// MARK: Onglet Éléments (barre latérale de Windows)

/// Éléments : tous, favoris, coffres, tags, archives et corbeille. Les catégories sont dans « Filtrer ».
struct ItemsHomeView: View {
    @EnvironmentObject var model: AppModel
    @State private var managing: ManagedVault?

    var body: some View {
        List {
            if model.offline || model.pendingSave { SyncBanner() }
            row(.all, L("Tous les éléments"), "square.grid.2x2", Theme.hueAll)
            row(.favorites, L("Favoris"), "star", Theme.hueFavorites)
            if let vaults = model.vault?.vaults, vaults.count > 1 {
                Section {
                    ForEach(vaults) { ref in
                        line(.vault(ref.id)) {
                            VaultPill(ref: ref)
                            VStack(alignment: .leading, spacing: 2) {
                                Text(ref.name)
                                if let fault = model.fault(ref) {
                                    Label(fault, systemImage: "exclamationmark.triangle.fill").labelStyle(TightLabel())
                                        .font(.footnote.weight(.medium)).foregroundStyle(Theme.alert)
                                } else if let s = statusText(ref) { Text(s).font(.footnote).foregroundStyle(Theme.quiet) }
                            }
                            if model.fault(ref) != nil {
                                Spacer(minLength: 8)
                                Button(L("Réparer")) { managing = ManagedVault(id: ref.id) }.buttonStyle(SoftPillButton()).fixedSize()
                                    .accessibilityLabel(L("Réparer \(ref.name)"))
                            }
                        }
                        .contextMenu { Button(L("Modifier le coffre…"), systemImage: "slider.horizontal.3") { managing = ManagedVault(id: ref.id) } }
                    }
                } header: { GroupTitle(L("Coffres")) }
            }
            if !model.tags.isEmpty {
                Section {
                    ForEach(Array(model.tags.enumerated()), id: \.element) { i, t in row(.tag(t), t, "tag", Theme.cycle(i)) }
                } header: { GroupTitle(L("Tags")) }
            }
            Section {
                row(.archive, L("Archives"), "archivebox", Theme.hueArchive)
                row(.trash, L("Supprimés récemment"), "trash", Theme.hueTrash)
            }
        }
        .quietList()
        .navigationTitle(L("Éléments"))
        .sheet(item: $managing) { m in VaultEditSheet(vaultId: m.id).environmentObject(model) }
        .refreshable { await model.sync(quiet: false, fetch: true) }
    }

    private func line<Content: View>(_ f: Filter, @ViewBuilder _ content: () -> Content) -> some View {
        NavigationLink(value: Route.filter(f)) { HStack(spacing: 14) { content() }.frame(minHeight: 40) }
            .listRowSeparator(.hidden)
            .listRowBackground(Color.clear)
    }

    private func row(_ f: Filter, _ title: String, _ symbol: String, _ hue: UInt32) -> some View {
        line(f) { SoftIcon(symbol: symbol, hue: hue); Text(title) }
    }

    private func statusText(_ ref: Vault.VaultRef) -> String? {
        guard ref.shared else { return nil }
        switch ref.status {
        case "revoked": return L("Accès retiré")
        case "readonly": return L("Lecture seule")
        default: return L("Partagé")
        }
    }
}

/// Icône et texte serrés, sur une ligne de liste.
private struct TightLabel: LabelStyle {
    func makeBody(configuration: Configuration) -> some View {
        HStack(spacing: 5) { configuration.icon.imageScale(.small); configuration.title }
    }
}

// MARK: Liste d'éléments

/// Liste d'une rubrique. « Filtrer » et « Trier » ouvrent chacun leur liste ; les actions sur plusieurs éléments sont dans une
/// pilule en bas, à la place de la barre d'onglets.
struct ItemListView: View {
    @EnvironmentObject var model: AppModel
    let filter: Filter
    @State private var selection = Set<String>()
    @State private var askTag = false
    @State private var askVault = false
    @State private var newTag = ""
    @State private var confirmPurge = false
    @State private var category: Category?
    @State private var need: ListNeed?
    @AppStorage("listSort") private var sort = ItemSort.updated
    @AppStorage("listSortReverse") private var reverse = false
    /// Ce qui a été ouvert, au moment où la liste est apparue : la ligne qu'on ouvre ne change pas de place aussitôt.
    @State private var seen: HomeLayout?

    var body: some View {
        let list = visibleItems
        // Hors sélection multiple, la liste ne garde rien : la fiche ouverte à droite est teintée par `OpenRowTint`.
        List(selection: Binding { model.selecting ? selection : [] } set: { if model.selecting { selection = $0 } }) {
            if category != nil || need != nil { chips }
            if sort == .title {
                ForEach(list) { row($0) }
            } else {
                ForEach(groups(list)) { group in
                    Section { ForEach(group.items) { row($0) } } header: { GroupTitle(group.title) }
                }
            }
        }
        .quietList()
        .environment(\.editMode, .constant(model.selecting ? .active : .inactive))
        .navigationBarTitleDisplayMode(.inline)
        .overlay { if list.isEmpty { emptyState } }
        .navigationTitle(model.selecting ? selectionTitle : title)
        .navigationBarBackButtonHidden(model.selecting)
        .refreshable { await model.sync(quiet: false, fetch: true) }
        .pills([.filter, .sort]) { $0 == .sort ? sortRows(list.count) : filterRows }
        .onAppear { seen = model.seen }
        .toolbar {
            if model.selecting {
                ToolbarItem(placement: .topBarLeading) {
                    Button(selection.count == list.count ? L("Aucun") : L("Tout")) { selection = selection.count == list.count ? [] : Set(list.map(\.id)) }
                        .accessibilityLabel(selection.count == list.count ? L("Tout désélectionner") : L("Tout sélectionner"))
                }
                ToolbarItem(placement: .topBarTrailing) { Button(L("OK")) { stopSelecting() }.fontWeight(.semibold) }
            } else {
                ToolbarItem(placement: .topBarTrailing) {
                    Button(L("Filtrer"), systemImage: "line.3.horizontal.decrease") { model.toggle(.filter) }
                        .tint(category == nil && need == nil ? Color.primary : Theme.accent)
                        .accessibilityValue(filterName ?? "")
                }
                ToolbarItem(placement: .topBarTrailing) {
                    Button(L("Trier"), systemImage: "arrow.up.arrow.down") { model.toggle(.sort) }
                }
                if filter != .trash && filter != .archive {
                    ToolbarSpacer(.fixed, placement: .topBarTrailing)
                    ToolbarItem(placement: .topBarTrailing) { NewItemButton() }
                }
            }
        }
        .toolbar(model.selecting ? .hidden : .visible, for: .tabBar)
        .overlay(alignment: .bottom) {
            if model.selecting {
                ActionPill(rows: [bulkActions(list)]).padding(.horizontal, 12).padding(.bottom, 8)
                    .transition(Motion.popping(from: .bottom))
            }
        }
        .animation(Motion.pop, value: model.selecting)
        .alert(L("Ajouter un tag"), isPresented: $askTag) {
            TextField(L("Tag"), text: $newTag).textInputAutocapitalization(.never)
            Button(L("Annuler"), role: .cancel) { newTag = "" }
            Button(L("Ajouter")) { apply(.tag(newTag.trimmingCharacters(in: .whitespaces))); newTag = "" }
        } message: { Text(L("Le tag est ajouté aux éléments sélectionnés.")) }
        .confirmationDialog(L("Déplacer vers"), isPresented: $askVault, titleVisibility: .visible) {
            ForEach(model.editableVaults) { ref in Button(ref.name) { apply(.move(ref.id)) } }
        }
        .confirmationDialog(N(selection.count, "Supprimer définitivement \(selection.count) élément ?", "Supprimer définitivement \(selection.count) éléments ?"), isPresented: $confirmPurge, titleVisibility: .visible) {
            Button(L("Supprimer définitivement"), role: .destructive) { apply(.purge) }
        } message: { Text(L("Ils disparaissent aussi de tes autres appareils. Cette action est irréversible.")) }
        .onChange(of: model.revision) { _, _ in
            // Éléments supprimés ou déplacés sur un autre appareil : la sélection ne garde que ceux encore listés.
            selection = selection.intersection(Set(model.list(for: filter).map(\.id)))
        }
        .onDisappear { model.selecting = false }
    }

    private var filterName: String? {
        let names = [category.map(Theme.plural), need?.label].compactMap { $0 }
        return names.isEmpty ? nil : names.joined(separator: ", ")
    }

    /// Filtres en place : un toucher les retire.
    private var chips: some View {
        HStack(spacing: 8) {
            if let category { chip(Theme.plural(category)) { self.category = nil } }
            if let need { chip(need.label) { self.need = nil } }
        }
        .buttonStyle(SoftPillButton())
        .listRowSeparator(.hidden).listRowBackground(Color.clear)
    }

    private func chip(_ title: String, _ remove: @escaping () -> Void) -> some View {
        Button { withAnimation(Motion.move) { remove() } } label: {
            HStack(spacing: 7) { Text(title); Image(systemName: "xmark").font(.caption2.weight(.bold)) }
        }
        .accessibilityLabel(L("Retirer le filtre \(title)"))
    }

    private func row(_ item: Item) -> some View {
        ItemLink(item: item)
            .swipeActions(edge: .trailing) {
                if item.deletedAt == nil {
                    if model.canEdit(item) {
                        Button(role: .destructive) { model.trash(item) } label: { Label(L("Corbeille"), systemImage: "trash") }
                    }
                } else if model.canEdit(item) {
                    Button { model.restore(item) } label: { Label(L("Restaurer"), systemImage: "arrow.uturn.backward") }.tint(Theme.control)
                }
            }
    }

    // MARK: Listes et pilule

    private var filterRows: [MenuRow] {
        let list = model.list(for: filter)
        let counts = Dictionary(grouping: list, by: \.category).mapValues(\.count)
        func pick(_ c: Category?) { withAnimation(Motion.move) { category = c } }
        var out: [MenuRow] = [.action(L("Toutes les catégories"), symbol: "square.grid.2x2", note: "\(list.count)", on: category == nil) { pick(nil) }]
        out += Category.allCases.filter { counts[$0] != nil || $0 == category }.map { c in
            .action(Theme.plural(c), symbol: Theme.symbol(c), note: "\(counts[c, default: 0])", on: category == c) { pick(c) }
        }
        out += [.rule, .header(L("Seulement"))]
        out += ListNeed.allCases.map { n in
            let on = need == n
            return .action(n.label, symbol: n.symbol, note: "\(list.filter { model.meets($0, n) }.count)", on: on) { withAnimation(Motion.move) { need = on ? nil : n } }
        }
        out += [.rule, .action(L("Sélectionner…"), symbol: "checkmark.circle", disabled: model.offline || list.isEmpty) {
            selection = []
            model.selecting = true
        }]
        return out
    }

    private func sortRows(_ count: Int) -> [MenuRow] {
        ItemSort.menu(sort, reverse: reverse, count: count) { by, down in
            withAnimation(Motion.move) { sort = by; reverse = down }
        }
    }

    private func bulkActions(_ list: [Item]) -> [PillAction] {
        let none = selection.isEmpty
        if filter == .trash {
            return [
                PillAction(label: L("Restaurer"), symbol: "arrow.uturn.backward", disabled: none) { apply(.restore) },
                PillAction(label: L("Supprimer"), symbol: "trash.slash", danger: true, disabled: none) { confirmPurge = true },
            ]
        }
        let allFav = !none && list.filter { selection.contains($0.id) }.allSatisfy(\.fav)
        return [
            PillAction(label: L("Favoris"), symbol: allFav ? "star.slash" : "star", spoken: allFav ? L("Retirer des favoris") : L("Ajouter aux favoris"), disabled: none) { apply(.favorite(!allFav)) },
            PillAction(label: L("Tag"), symbol: "tag", disabled: none) { askTag = true },
            PillAction(label: L("Déplacer"), symbol: "folder", disabled: none || model.editableVaults.count < 2) { askVault = true },
            PillAction(label: filter == .archive ? L("Sortir") : L("Archiver"), symbol: "archivebox", disabled: none) { apply(.archive(filter != .archive)) },
            PillAction(label: L("Corbeille"), symbol: "trash", danger: true, disabled: none) { apply(.trash) },
        ]
    }

    private func apply(_ action: AppModel.BulkAction) {
        if case .tag(let t) = action, t.isEmpty { return }
        model.bulk(selection, action)
        stopSelecting()
    }

    private func stopSelecting() { selection = []; model.selecting = false }

    private var selectionTitle: String {
        selection.isEmpty ? L("Sélectionner") : N(selection.count, "\(selection.count) sélectionné", "\(selection.count) sélectionnés")
    }

    private var title: String {
        if case .vault(let id) = filter { return model.vaultRef(id)?.name ?? L("Coffre") }
        return filter == .all ? L("Éléments") : filter.title   // « Tous les éléments » serait coupé à côté du tri
    }

    private var visibleItems: [Item] {
        var list = model.list(for: filter)
        if let category { list = list.filter { $0.category == category } }
        if let need { list = list.filter { model.meets($0, need) } }
        return sort.apply(list, reverse: reverse, seen: seen ?? model.seen)
    }

    /// Par mois ; pour les tris par usage, ce qui a déjà été ouvert ici puis le reste.
    private func groups(_ items: [Item]) -> [ItemGroup] {
        let formatter = DateFormatter()
        formatter.locale = Lang.locale
        formatter.dateFormat = L("LLLL yyyy")
        let opened = sort.opened(seen ?? model.seen)
        var groups: [ItemGroup] = []
        for item in items {
            let title: String
            if sort == .frequent || sort == .recent {
                title = !opened.contains(item.id) ? L("Jamais ouverts sur cet appareil") : sort == .recent ? L("Récemment utilisés") : L("Fréquemment utilisés")
            } else {
                let ms = sort == .created ? item.created : item.updated
                title = ms > 0 ? Theme.capitalized(formatter.string(from: Date(timeIntervalSince1970: Double(ms) / 1000))) : L("Sans date")
            }
            if groups.last?.title == title { groups[groups.count - 1].items.append(item) } else { groups.append(ItemGroup(title: title, items: [item])) }
        }
        return groups
    }

    @ViewBuilder private var emptyState: some View {
        if let filterName {
            ContentUnavailableView {
                Label(L("Aucun résultat"), systemImage: "line.3.horizontal.decrease")
            } description: { Text(filterName) } actions: {
                Button(L("Retirer les filtres")) { withAnimation(Motion.move) { category = nil; need = nil } }.buttonStyle(SoftPillButton())
            }
        } else { emptyPlace }
    }

    @ViewBuilder private var emptyPlace: some View {
        switch filter {
        case .favorites:
            ContentUnavailableView(L("Aucun favori"), systemImage: "star", description: Text(L("Touche l'étoile d'un élément pour le retrouver ici.")))
        case .trash:
            ContentUnavailableView(L("Corbeille vide"), systemImage: "trash", description: Text(L("Les éléments supprimés restent ici 30 jours.")))
        case .archive:
            ContentUnavailableView(L("Aucune archive"), systemImage: "archivebox", description: Text(L("Les éléments archivés sont gardés dans le coffre, hors des listes.")))
        default:
            ContentUnavailableView(L("Aucun élément"), systemImage: "tray", description: Text(L("Touche + pour ajouter un identifiant, une carte, une note…")))
        }
    }
}

/// Groupe d'une liste, par exemple « Décembre 2026 ».
struct ItemGroup: Identifiable {
    var id: String { title }
    let title: String
    var items: [Item]
}

/// Ligne de liste : tuile, titre, sous-titre (nom d'utilisateur, carte masquée…). À droite, en un mot, ce que la
/// Sentinelle signale.
struct ItemRow: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    /// Remplace le sous-titre (raison d'une alerte, échéance).
    var note: String?

    var body: some View {
        HStack(spacing: 14) {
            ItemIcon(item: item, size: 40)
            VStack(alignment: .leading, spacing: 2) {
                Text(item.title).font(.body.weight(.medium)).lineLimit(1)
                Text(note ?? item.subtitle).font(.subheadline).foregroundStyle(Theme.quiet).lineLimit(note == nil ? 1 : 2)
            }
            if note == nil, item.isActive, let issue = model.issues[item.id] {
                Spacer(minLength: 8)
                HStack(spacing: 5) {
                    Circle().fill(issue.color).frame(width: 7, height: 7)
                    Text(issue.word).font(.footnote.weight(.medium)).foregroundStyle(issue.color)
                }
                .fixedSize()
                .accessibilityElement(children: .ignore)
                .accessibilityLabel("À surveiller : \(issue.word)")
            }
        }
        .padding(.vertical, 4)
    }
}

/// Ligne qui ouvre la fiche, avec ses gestes : balayer vers la droite copie le mot de passe, appui long pour le reste.
struct ItemLink: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    var note: String?

    var body: some View {
        ItemOpener(id: item.id) { ItemRow(item: item, note: note) }
            .listRowSeparator(.hidden)
            .listRowBackground(OpenRowTint(id: item.id))
            .contextMenu { ItemMenu(item: item) }
            .swipeActions(edge: .leading) {
                if !item.field("password").isEmpty {
                    Button { model.copy(item.field("password"), secret: true, what: L("Mot de passe copié")) } label: {
                        Label(L("Copier le mot de passe"), systemImage: "key")
                    }
                    .tint(Theme.control)
                }
            }
    }
}

/// Actions d'un élément, au toucher long dans une liste.
struct ItemMenu: View {
    @EnvironmentObject var model: AppModel
    let item: Item

    var body: some View {
        let user = item.field("username").isEmpty ? item.field("email") : item.field("username")
        if !user.isEmpty {
            Button(L("Copier le nom d'utilisateur"), systemImage: "person") { model.copy(user, secret: false, what: L("Nom d'utilisateur copié")) }
        }
        if !item.field("password").isEmpty {
            Button(L("Copier le mot de passe"), systemImage: "key") { model.copy(item.field("password"), secret: true, what: L("Mot de passe copié")) }
        }
        if !item.field("totp").isEmpty, let c = try? Totp.code(item.field("totp")) {
            Button(L("Copier le code 2FA"), systemImage: "clock.badge.checkmark") { model.copy(c.code, secret: true, what: L("Code copié")) }
        }
        if item.deletedAt == nil && !model.offline {
            Divider()
            Button(item.fav ? L("Retirer des favoris") : L("Ajouter aux favoris"), systemImage: item.fav ? "star.slash" : "star") { model.toggleFavorite(item) }
            if model.canEdit(item) {
                Button(L("Modifier"), systemImage: "pencil") { model.edit(item) }
                Button(L("Dupliquer"), systemImage: "plus.square.on.square") { model.duplicate(item) }
                if !model.destinations(for: item).isEmpty {
                    Button(L("Déplacer…"), systemImage: "folder") { model.moving = item }
                }
            }
            if !(item.json["versions"]?.array ?? []).isEmpty {
                Button(L("Historique des versions…"), systemImage: "clock.arrow.circlepath") { model.versionsFor = item }
            }
            if model.canEdit(item) {
                Divider()
                Button(item.archived ? L("Sortir des archives") : L("Archiver"), systemImage: "archivebox") { model.archive(item, !item.archived) }
                Button(L("Supprimer"), systemImage: "trash", role: .destructive) { model.trash(item) }
            }
        } else if model.canEdit(item) {
            Divider()
            Button(L("Restaurer"), systemImage: "arrow.uturn.backward") { model.restore(item) }
            Button(L("Supprimer définitivement"), systemImage: "trash.slash", role: .destructive) { model.purge(item) }
        }
    }
}

// MARK: Recherche

struct SearchView: View {
    @EnvironmentObject var model: AppModel
    @FocusState private var searchFocused: Bool
    @State private var recentSearches: [String] = UserDefaults.standard.stringArray(forKey: "recentSearches") ?? []

    /// Recherche : éléments, catégories, coffres et tags. Sans texte, les éléments consultés récemment.
    var body: some View {
        let q = model.searchQuery.trimmingCharacters(in: .whitespaces)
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
                    ForEach(recents) { ItemLink(item: $0) }
                } header: { clearable(L("Consultés récemment")) { model.clearRecentItems() } }
            }
            if q.isEmpty, !recentSearches.isEmpty {
                Section {
                    ForEach(recentSearches, id: \.self) { term in
                        Button {
                            model.searchQuery = term
                        } label: {
                            HStack(spacing: 12) {
                                Image(systemName: "clock.arrow.circlepath").foregroundStyle(Theme.quiet)
                                Text(term).foregroundStyle(.primary)
                                Spacer()
                            }
                        }
                    }
                    .onDelete { idx in
                        recentSearches.remove(atOffsets: idx)
                        UserDefaults.standard.set(recentSearches, forKey: "recentSearches")
                    }
                    .listRowSeparator(.hidden)
                    .listRowBackground(Color.clear)
                } header: {
                    clearable(L("Recherches récentes")) {
                        recentSearches = []
                        UserDefaults.standard.removeObject(forKey: "recentSearches")
                    }
                }
            }
            if !cats.isEmpty || !vaults.isEmpty || !tags.isEmpty {
                Section {
                    ForEach(vaults) { ref in
                        NavigationLink(value: Route.filter(.vault(ref.id))) {
                            HStack(spacing: 14) { VaultPill(ref: ref).frame(height: 36); Text(ref.name) }
                        }
                    }
                    ForEach(cats) { c in
                        NavigationLink(value: Route.filter(.category(c))) {
                            HStack(spacing: 14) { CategoryIcon(category: c, size: 36); Text(Theme.plural(c)) }
                        }
                    }
                    ForEach(tags, id: \.self) { t in
                        NavigationLink(value: Route.filter(.tag(t))) {
                            HStack(spacing: 14) { SoftIcon(symbol: "tag", hue: Theme.hueOther); Text(t) }
                        }
                    }
                }
                .listRowSeparator(.hidden)
                .listRowBackground(Color.clear)
            }
            if !list.isEmpty {
                Section { ForEach(list) { ItemLink(item: $0) } }
            }
        }
        .quietList()
        .overlay {
            if q.isEmpty && recents.isEmpty && recentSearches.isEmpty {
                ContentUnavailableView(L("Récent"), systemImage: "magnifyingglass",
                                       description: Text(L("Les éléments que tu ouvres apparaîtront ici.")))
            } else if !q.isEmpty && list.isEmpty && cats.isEmpty && vaults.isEmpty && tags.isEmpty {
                ContentUnavailableView.search(text: q)
            }
        }
        .navigationTitle(L("Rechercher"))
        .navigationBarTitleDisplayMode(.inline)
        .searchable(text: $model.searchQuery, placement: .toolbar, prompt: prompt)
        .searchFocused($searchFocused)
        .onAppear { searchFocused = true }
        // « Rechercher » sur le clavier ouvre le premier résultat.
        .onSubmit(of: .search) {
            remember(model.searchQuery)
            if let first = list.first { model.open(item: first.id, in: .search) }
        }
        .onDisappear { remember(model.searchQuery) }
    }

    /// Titre d'une liste récente, avec « Effacer » pour cette liste seulement.
    private func clearable(_ title: String, _ clear: @escaping () -> Void) -> some View {
        HStack {
            GroupTitle(title)
            Button(L("Effacer")) { withAnimation { clear() } }
                .font(.subheadline).foregroundStyle(Theme.accent).textCase(nil).buttonStyle(.plain)
                .accessibilityLabel(L("Effacer") + " : \(title)")
        }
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
        return name.isEmpty ? L("Rechercher dans le coffre") : L("Rechercher dans \(name)")
    }
}
