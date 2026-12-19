import AppKit
import CoffreKit
import SwiftUI

/// Coffre ouvert : barre latérale (rubriques, catégories, coffres, tags) | liste | fiche.
struct MainView: View {
    @EnvironmentObject var model: AppModel
    @State private var columns: NavigationSplitViewVisibility = .all
    @State private var narrow = false

    var body: some View {
        NavigationSplitView(columnVisibility: $columns) {
            Sidebar()
                .navigationSplitViewColumnWidth(min: 200, ideal: 230, max: 300)
        } content: {
            if model.filter == .sentinel {
                SentinelView().navigationSplitViewColumnWidth(min: 320, ideal: 380)
            } else {
                ItemList().navigationSplitViewColumnWidth(min: 280, ideal: 330)
            }
        } detail: {
            // Transition discrète fiche ↔ vide (wave 3) : fondu + léger décalage, sans bruit.
            Group {
                if model.bulkActive {
                    BulkDetailView()
                        .transition(.opacity)
                } else if let id = model.selections.first, let item = model.items.first(where: { $0.id == id }) {
                    ItemDetailView(item: item)
                        .id(item.id)
                        .transition(.asymmetric(
                            insertion: .opacity.combined(with: .move(edge: .trailing)),
                            removal: .opacity
                        ))
                } else {
                    EmptyDetail()
                        .transition(.opacity.combined(with: .scale(scale: 0.985)))
                }
            }
            .animation(.easeOut(duration: 0.22), value: model.selections)
            .animation(.easeOut(duration: 0.22), value: model.bulkActive)
        }
        // Recherche dans la barre d'outils (Sequoia / NavigationSplitView à 3 colonnes) : plus visible que
        // dans la seule barre latérale, et ⌘F ouvre le champ. Filtres : tag:… cat:… coffre:…
        .searchable(text: $model.search, placement: .toolbar, prompt: searchPrompt)
        .toolbar {
            // Barre du haut : [ Rechercher… ] …… Aide  [+ Nouvel élément] (comme Windows 0.3.1). Le compte et le
            // verrouillage sont dans le profil, en bas de la barre latérale.
            ToolbarItem(placement: .primaryAction) {
                HelpButton()
            }
            ToolbarItem(placement: .primaryAction) {
                Menu {
                    ForEach(Category.allCases) { c in
                        Button { model.newItem(c) } label: { Label(c.label, systemImage: Theme.symbol(c)) }
                    }
                } label: { Label("Nouvel élément", systemImage: "plus").labelStyle(.titleAndIcon) } primaryAction: { model.newItem(.login) }
                .menuStyle(.button)
                .buttonStyle(.borderedProminent)
                .help("Nouvel élément (⌘N : identifiant ; flèche : autres catégories)")
            }
        }
        .sheet(item: $model.editing) { item in
            ItemEditorView(original: item, isNew: model.editingIsNew)
        }
        .sheet(item: $model.versionsFor) { item in VersionsView(item: item) }
        .sheet(item: $model.managedVault) { m in VaultSheet(vaultId: m.id) }
        .onChange(of: model.search) { q in
            if !q.isEmpty && (model.filter == .trash || model.filter == .sentinel) { model.filter = .all }
            // Sélection hors résultats : on retire les éléments qui ne matchent plus.
            let keep = Set(model.filtered.map(\.id))
            model.selections = model.selections.intersection(keep)
        }
        // Fenêtre étroite (0.4.1, comme Windows) : sous 1000 points, la barre latérale se range d'elle-même pour laisser
        // la place à la liste et à la fiche ; elle revient quand la fenêtre s'élargit. Le bouton de la barre d'outils
        // l'ouvre à tout moment.
        .background(GeometryReader { g in
            Color.clear
                .onAppear { adapt(g.size.width) }
                .onChange(of: g.size.width) { adapt($0) }
        })
    }

    /// « Rechercher dans <profil> », comme le champ de la capture de référence.
    private var searchPrompt: String {
        let name = model.vault?.profileName.trimmingCharacters(in: .whitespaces) ?? ""
        return name.isEmpty ? "Rechercher" : "Rechercher dans \(name)"
    }

    private func adapt(_ width: CGFloat) {
        let now = width < 1000
        guard now != narrow else { return }
        narrow = now
        withAnimation(.easeOut(duration: 0.22)) { columns = now ? .doubleColumn : .all }
    }
}

/// Barre latérale claire (esprit Réglages / gestionnaires Mac) : rubriques à icônes colorées en haut, Coffres et Tags
/// repliables, Archives et Corbeille épinglées en bas juste au-dessus du profil (le profil reste en bas, choix d'Eric).
/// Les catégories quittent la barre latérale : elles se choisissent dans l'en-tête de la liste.
struct Sidebar: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("sidebarTags") private var showTags = true
    @AppStorage("sidebarCounts") private var showCounts = true
    @AppStorage("sidebarColor") private var sidebarColor = ""
    @AppStorage("sidebarVaultsOpen") private var vaultsOpen = true
    @AppStorage("sidebarTagsOpen") private var tagsOpen = true

    var body: some View {
        List(selection: Binding(get: { model.filter }, set: { if let f = $0 { model.filter = f; model.clearSelection() } })) {
            Section {
                row("Tous les éléments", "square.stack.fill", .all, tint: Theme.dynamic(light: 0x5B6B82, dark: 0xA9B4C6))
                row("Favoris", "star.fill", .favorites, tint: .orange)
                row("Sentinelle", "shield.lefthalf.filled", .sentinel, tint: Theme.dynamic(light: 0x0D9488, dark: 0x2DD4BF))
            }
            if let v = model.vault {
                Section {
                    if vaultsOpen {
                        ForEach(v.vaults) { ref in
                            Label {
                                HStack {
                                    Text(ref.name)
                                    if ref.shared { SharedBadge(status: ref.status) }
                                }
                            } icon: {
                                SidebarGlyph(symbol: ref.shared ? "person.2.fill" : "lock.fill", color: Theme.hex(ref.color))
                            }
                            .badge(showCounts ? model.count(.vault(ref.id)) : 0)
                            .tag(Filter.vault(ref.id))
                            .contextMenu {
                                Button(ref.shared ? "Gérer le coffre partagé…" : "Gérer le coffre…") { model.managedVault = ManagedVault(id: ref.id) }
                                if ref.shared { Button("Choisir le fichier partagé…") { model.chooseSharedFile(ref.id) } }
                            }
                        }
                    }
                } header: {
                    SidebarHeader(title: "Coffres", open: $vaultsOpen) { ProfileFooter.openSettings(tab: "coffres") }
                }
            }
            if showTags && !model.tags.isEmpty {
                Section {
                    if tagsOpen {
                        ForEach(model.tags, id: \.self) { t in
                            Label { Text(t) } icon: { SidebarGlyph(symbol: "tag.fill", color: Theme.dynamic(light: 0x3E9B5F, dark: 0x5CC984)) }
                                .badge(showCounts ? model.count(.tag(t)) : 0)
                                .tag(Filter.tag(t))
                        }
                    }
                } header: {
                    SidebarHeader(title: "Tags", open: $tagsOpen, add: nil)
                }
            }
        }
        .listStyle(.sidebar)
        .safeAreaInset(edge: .bottom, spacing: 0) {
            VStack(alignment: .leading, spacing: 2) {
                if model.count(.archive) > 0 {
                    PinnedSidebarRow(title: "Archives", symbol: "archivebox", filter: .archive)
                }
                PinnedSidebarRow(title: "Corbeille", symbol: "trash", filter: .trash)
                if let v = model.vault, v.isTravelMode {
                    Label("Mode voyage : \(v.travelVaults.count) coffre(s) retiré(s) de ce Mac", systemImage: "airplane")
                        .font(.caption).foregroundStyle(.secondary)
                        .padding(.horizontal, 10).padding(.vertical, 6)
                        .help("Réglages › Outils › Mode voyage pour réintégrer l'archive au retour")
                }
                // Profil en bas de la barre latérale (choix d'interface de la version Windows, gardé sur Mac).
                if let v = model.vault { ProfileFooter(name: v.profileName, photo: v.profilePhoto).padding(.top, 6) }
            }
            .padding(.horizontal, 10).padding(.bottom, 8)
        }
        .modifier(SidebarTint(hex: sidebarColor))
    }

    private func row(_ title: String, _ symbol: String, _ f: Filter, tint: Color) -> some View {
        let n = model.count(f)
        return Label { Text(title) } icon: { Image(systemName: symbol).foregroundStyle(tint) }
            .badge(!showCounts || f == .sentinel ? 0 : n)
            .tag(f)
    }
}

/// Pastille ronde d'un coffre ou d'un tag dans la barre latérale.
struct SidebarGlyph: View {
    let symbol: String
    let color: Color

    var body: some View {
        Circle().fill(color.gradient)
            .frame(width: 18, height: 18)
            .overlay(Image(systemName: symbol).font(.system(size: 8.5, weight: .bold)).foregroundStyle(.white))
    }
}

/// En-tête de section repliable (chevron à gauche, « + » facultatif à droite), en petites capitales.
struct SidebarHeader: View {
    let title: String
    @Binding var open: Bool
    let add: (() -> Void)?

    var body: some View {
        HStack(spacing: 6) {
            Button {
                withAnimation(.easeOut(duration: 0.18)) { open.toggle() }
            } label: {
                HStack(spacing: 6) {
                    Image(systemName: "chevron.right").font(.system(size: 9, weight: .bold))
                        .rotationEffect(.degrees(open ? 90 : 0))
                    Text(title.uppercased()).font(.caption.weight(.semibold)).tracking(0.4)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel(open ? "Replier \(title)" : "Déplier \(title)")
            Spacer()
            if let add {
                Button(action: add) { Image(systemName: "plus").font(.system(size: 11, weight: .semibold)) }
                    .buttonStyle(.plain)
                    .help("Nouveau coffre")
                    .accessibilityLabel("Nouveau coffre")
            }
        }
        .foregroundStyle(.secondary)
    }
}

/// Rubrique épinglée en bas de la barre latérale (Archives, Corbeille) : même allure qu'une ligne de la liste.
struct PinnedSidebarRow: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("sidebarCounts") private var showCounts = true
    let title: String
    let symbol: String
    let filter: Filter
    @State private var hover = false

    var body: some View {
        let selected = model.filter == filter
        Button {
            model.filter = filter
            model.clearSelection()
        } label: {
            HStack(spacing: 8) {
                Image(systemName: symbol).frame(width: 18).foregroundStyle(.secondary)
                Text(title)
                Spacer(minLength: 4)
                if showCounts && filter == .archive {
                    Text("\(model.count(filter))").font(.callout).foregroundStyle(.secondary)
                }
            }
            .padding(.horizontal, 8).padding(.vertical, 5)
            .background(RoundedRectangle(cornerRadius: 6, style: .continuous)
                .fill(Color.primary.opacity(selected ? 0.10 : hover ? 0.05 : 0)))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}

/// Liste des éléments : en-tête « Toutes les catégories ⌄ » et tri, puis les éléments groupés par mois (ou par
/// initiale quand on trie par nom), avec de grandes tuiles.
struct ItemList: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("density") private var density = "comfortable"
    @AppStorage("listSort") private var sort = "updated"

    private struct ItemGroup: Identifiable { let id: String; let title: String; let items: [Item] }

    var body: some View {
        let list = sorted(model.filtered)
        let groups = grouped(list)
        VStack(spacing: 0) {
            ListHeader(sort: $sort)
            if model.searchQuery.hasFilters {
                SearchFilterBar()
            }
            List(selection: $model.selections) {
                ForEach(groups) { g in
                    Section {
                        ForEach(g.items) { item in
                            ItemRow(item: item, compact: density == "compact")
                                .tag(item.id)
                                .contextMenu { ItemMenu(item: item) }
                        }
                    } header: {
                        Text(g.title).font(.caption.weight(.semibold)).tracking(0.4).foregroundStyle(.secondary)
                    }
                }
            }
            .listStyle(.inset)
            .overlay {
                if list.isEmpty { EmptyList() }
            }
        }
        .navigationTitle(title)
        .navigationSubtitle(subtitle(list.count))
        .onExitCommand {
            if model.bulkActive { model.clearSelection() }
        }
    }

    private func sorted(_ l: [Item]) -> [Item] {
        switch sort {
        case "title": return l
        case "created": return l.sorted { $0.created > $1.created }
        default: return l.sorted { $0.updated > $1.updated }
        }
    }

    /// Groupes : mois de modification (ou de création), ou initiale du nom.
    private func grouped(_ l: [Item]) -> [ItemGroup] {
        var out: [ItemGroup] = []
        let f = DateFormatter()
        f.locale = Locale(identifier: "fr_FR")
        f.dateFormat = "LLLL yyyy"
        for item in l {
            let key: String
            if sort == "title" {
                let first = item.title.folding(options: [.diacriticInsensitive, .caseInsensitive], locale: .current).first
                key = first.map { $0.isLetter ? String($0).uppercased() : "#" } ?? "#"
            } else {
                let ms = sort == "created" ? item.created : item.updated
                key = ms > 0 ? f.string(from: Date(timeIntervalSince1970: Double(ms) / 1000)).uppercased() : "SANS DATE"
            }
            if let last = out.last, last.id == key {
                out[out.count - 1] = ItemGroup(id: key, title: key, items: last.items + [item])
            } else {
                out.append(ItemGroup(id: key, title: key, items: [item]))
            }
        }
        return out
    }

    private func subtitle(_ n: Int) -> String {
        if model.bulkActive {
            return "\(model.selectedItems.count) sélectionnés"
        }
        if !model.search.trimmingCharacters(in: .whitespaces).isEmpty {
            return n == 1 ? "1 résultat" : "\(n) résultats"
        }
        return n == 1 ? "1 élément" : "\(n) éléments"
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

/// Ligne de la liste : grande tuile, titre, puis identifiant en gris.
struct ItemRow: View {
    let item: Item
    let compact: Bool

    var body: some View {
        HStack(spacing: compact ? 9 : 12) {
            ItemIcon(item: item, size: compact ? 24 : 36)
            if compact {
                Text(item.title).font(.body.weight(.medium)).lineLimit(1)
                Text(item.subtitle).font(.callout).foregroundStyle(.secondary).lineLimit(1)
            } else {
                VStack(alignment: .leading, spacing: 2) {
                    Text(item.title).font(.system(size: 14, weight: .medium)).lineLimit(1)
                    Text(item.subtitle).font(.callout).foregroundStyle(.secondary).lineLimit(1)
                }
            }
        }
        .padding(.vertical, compact ? 0 : 5)
    }
}

/// En-tête de la liste : choix de la catégorie (pastille 2×2 colorée) et menu de tri.
struct ListHeader: View {
    @EnvironmentObject var model: AppModel
    @Binding var sort: String

    var body: some View {
        let present = Category.allCases.filter { c in model.list(for: model.filter, query: model.search).contains { $0.category == c } }
        HStack(spacing: 6) {
            if let c = model.listCategory {
                Image(systemName: Theme.symbol(c)).foregroundStyle(Theme.color(c)).frame(width: 18)
            } else {
                CategoriesGlyph().frame(width: 18)
            }
            Menu {
                Button("Toutes les catégories") { model.listCategory = nil }
                Divider()
                ForEach(present) { c in
                    Button { model.listCategory = c } label: { Label(c.label, systemImage: Theme.symbol(c)) }
                }
            } label: {
                Text(model.listCategory?.label ?? "Toutes les catégories").font(.body.weight(.medium))
            }
            .menuStyle(.borderlessButton)
            .fixedSize()
            .help("Filtrer par catégorie")
            Spacer()
            Menu {
                Picker("Trier par", selection: $sort) {
                    Text("Date de modification").tag("updated")
                    Text("Date de création").tag("created")
                    Text("Nom").tag("title")
                }
                .pickerStyle(.inline)
            } label: {
                Image(systemName: "arrow.up.arrow.down")
            }
            .menuStyle(.borderlessButton)
            .menuIndicator(.hidden)
            .fixedSize()
            .help("Trier")
        }
        .padding(.horizontal, 16).padding(.vertical, 10)
        .onChange(of: model.filter) { _ in
            // La catégorie choisie ne survit pas à un changement de rubrique si elle n'y a plus d'éléments.
            if let c = model.listCategory, !model.list(for: model.filter).contains(where: { $0.category == c }) { model.listCategory = nil }
        }
    }
}

/// Quatre carrés arrondis colorés : « toutes les catégories ».
struct CategoriesGlyph: View {
    var body: some View {
        let colors: [Color] = [Theme.color(.login), Theme.color(.card), Theme.color(.identity), Theme.color(.apikey)]
        VStack(spacing: 2) {
            HStack(spacing: 2) { cell(colors[0]); cell(colors[1]) }
            HStack(spacing: 2) { cell(colors[2]); cell(colors[3]) }
        }
        .accessibilityHidden(true)
    }

    private func cell(_ c: Color) -> some View {
        RoundedRectangle(cornerRadius: 2, style: .continuous).fill(c.opacity(0.85)).frame(width: 7, height: 7)
    }
}

/// Puces des filtres avancés présents dans le champ (`tag:`, `cat:`, `coffre:`).
struct SearchFilterBar: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        let q = model.searchQuery
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 6) {
                if let tag = q.tag {
                    chip("tag:\(tag)", systemImage: "tag") { removeToken(prefix: "tag:") }
                }
                if let cat = q.category {
                    chip("cat:\(cat.label.lowercased())", systemImage: Theme.symbol(cat)) {
                        removeToken(prefixes: ["catégorie:", "categorie:", "cat:"])
                    }
                }
                if let vault = q.vault {
                    chip("coffre:\(vault)", systemImage: "archivebox") { removeToken(prefix: "coffre:") }
                }
                Text("⌘-clic pour multi-sélection").font(.caption2).foregroundStyle(.tertiary).padding(.leading, 4)
            }
            .padding(.horizontal, 12).padding(.vertical, 8)
        }
        .background(Color(nsColor: .controlBackgroundColor).opacity(0.6))
    }

    private func chip(_ title: String, systemImage: String, clear: @escaping () -> Void) -> some View {
        Button(action: clear) {
            Label(title, systemImage: systemImage)
                .font(.caption.weight(.semibold))
                .padding(.horizontal, 8).padding(.vertical, 4)
                .background(Capsule().fill(Theme.asukeyBlue.opacity(0.12)))
        }
        .buttonStyle(.plain)
        .help("Retirer ce filtre")
        .accessibilityLabel("Filtre \(title), retirer")
    }

    private func removeToken(prefix: String) { removeToken(prefixes: [prefix]) }

    private func removeToken(prefixes: [String]) {
        let parts = model.search.split(whereSeparator: { $0.isWhitespace }).filter { token in
            let t = SearchText.fold(String(token))
            return !prefixes.contains { t.hasPrefix(SearchText.fold($0)) }
        }
        model.search = parts.joined(separator: " ")
    }
}

/// Actions groupées quand plusieurs éléments sont sélectionnés (favoris, tag, archives, corbeille).
struct BulkDetailView: View {
    @EnvironmentObject var model: AppModel
    @State private var tagDraft = ""
    @State private var confirmPurge = false

    var body: some View {
        let items = model.selectedItems
        let editable = items.filter { model.vault?.canEdit($0.vaultId) ?? false }
        let inTrash = items.allSatisfy { $0.deletedAt != nil }
        let allFav = editable.allSatisfy(\.fav)
        let allArchived = editable.allSatisfy(\.archived)

        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                VStack(alignment: .leading, spacing: 6) {
                    Text("\(items.count) éléments sélectionnés").font(.title2.weight(.bold))
                    Text("⌘-clic : ajouter ou retirer · ⇧-clic : plage · Échap : annuler")
                        .font(.callout).foregroundStyle(.secondary)
                }
                if editable.count < items.count {
                    Label("\(items.count - editable.count) élément(s) en lecture seule ne seront pas modifiés.", systemImage: "exclamationmark.triangle")
                        .font(.callout).foregroundStyle(.orange)
                }
                VStack(alignment: .leading, spacing: 10) {
                    if inTrash {
                        bulkRow("Restaurer", "Les éléments reviennent dans leur coffre.", "arrow.uturn.backward") {
                            model.bulkRestore()
                        }
                        bulkRow("Supprimer définitivement", "Impossible à annuler.", "trash", danger: true) {
                            confirmPurge = true
                        }
                    } else {
                        bulkRow(allFav ? "Retirer des favoris" : "Ajouter aux favoris",
                                "Ils apparaîtront dans Favoris.", allFav ? "star.slash" : "star") {
                            model.bulkFavorite(!allFav)
                        }
                        HStack(spacing: 8) {
                            TextField("Ajouter un tag…", text: $tagDraft)
                                .textFieldStyle(.roundedBorder)
                                .frame(maxWidth: 220)
                            Button("Ajouter") {
                                model.bulkAddTag(tagDraft)
                                tagDraft = ""
                            }
                            .disabled(tagDraft.trimmingCharacters(in: .whitespaces).isEmpty || editable.isEmpty)
                        }
                        .padding(.vertical, 4)
                        bulkRow(allArchived ? "Sortir des archives" : "Archiver",
                                "Les éléments archivés restent dans le coffre.", "archivebox") {
                            model.bulkArchive(!allArchived)
                        }
                        bulkRow("Mettre à la corbeille", "Récupérables dans la corbeille.", "trash", danger: true) {
                            model.bulkTrash()
                        }
                    }
                }
                Button("Tout désélectionner") { model.clearSelection() }
                    .buttonStyle(.borderless)
                    .padding(.top, 8)
            }
            .padding(28)
            .frame(maxWidth: 560, alignment: .leading)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
        .confirmationDialog("Supprimer \(editable.count) éléments définitivement ?", isPresented: $confirmPurge) {
            Button("Supprimer", role: .destructive) { model.bulkPurge() }
            Button("Annuler", role: .cancel) {}
        } message: {
            Text("Ils seront supprimés de ce coffre et de tes autres appareils. Action irréversible.")
        }
        .accessibilityElement(children: .contain)
        .accessibilityLabel("\(items.count) éléments sélectionnés")
    }

    private func bulkRow(_ title: String, _ desc: String, _ symbol: String, danger: Bool = false, action: @escaping () -> Void) -> some View {
        HStack(alignment: .center, spacing: 12) {
            Image(systemName: symbol).font(.system(size: 15)).foregroundStyle(danger ? Color.red : Theme.asukeyBlue)
                .frame(width: 28, height: 28)
                .background(Circle().fill((danger ? Color.red : Theme.asukeyBlue).opacity(0.12)))
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(.body.weight(.semibold))
                Text(desc).font(.caption).foregroundStyle(.secondary)
            }
            Spacer()
            if danger {
                Button("Supprimer", role: .destructive, action: action)
                    .disabled(model.selectedItems.filter { model.vault?.canEdit($0.vaultId) ?? false }.isEmpty)
            } else {
                Button("Appliquer", action: action)
                    .buttonStyle(.borderedProminent)
                    .disabled(model.selectedItems.filter { model.vault?.canEdit($0.vaultId) ?? false }.isEmpty)
            }
        }
        .padding(12)
        .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color(nsColor: .controlBackgroundColor)))
        .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(Color.primary.opacity(0.08)))
    }
}

/// Liste vide : une phrase qui dit pourquoi, et l'action utile tout de suite (Material / gestionnaire moderne).
struct EmptyList: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        VStack(spacing: 12) {
            ZStack {
                RoundedRectangle(cornerRadius: 16, style: .continuous)
                    .fill(Theme.asukeyBlue.opacity(0.08))
                    .frame(width: 56, height: 56)
                Image(systemName: symbol).font(.system(size: 24, weight: .medium)).foregroundStyle(Theme.asukeyBlue.opacity(0.85))
            }
            Text(title).font(.headline)
            if let line { Text(line).font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.center) }
            HStack(spacing: 8) {
                if !model.search.isEmpty {
                    Button("Effacer la recherche") { model.search = "" }
                    if model.filter != .all { Button("Chercher partout") { model.filter = .all } }
                } else if case .category(let c) = model.filter {
                    Button("Nouveau : \(c.label.lowercased())") { model.newItem(c) }.buttonStyle(.borderedProminent)
                } else if model.filter == .all || model.filter == .favorites || isVaultOrTag {
                    Button("Nouvel identifiant") { model.newItem(.login) }.buttonStyle(.borderedProminent)
                    Menu("Autre élément") {
                        ForEach(Category.allCases.filter { $0 != .login }) { c in
                            Button { model.newItem(c) } label: { Label(c.label, systemImage: Theme.symbol(c)) }
                        }
                    }
                    .fixedSize()
                }
            }
            .padding(.top, 4)
        }
        .padding(28)
        .frame(maxWidth: 340)
    }

    private var isVaultOrTag: Bool {
        switch model.filter { case .vault, .tag: return true; default: return false }
    }

    private var symbol: String {
        if !model.search.isEmpty { return "magnifyingglass" }
        switch model.filter {
        case .trash: return "trash"
        case .archive: return "archivebox"
        case .favorites: return "star"
        default: return "tray"
        }
    }

    private var title: String {
        if !model.search.isEmpty { return "Aucun résultat pour « \(model.search.trimmingCharacters(in: .whitespaces)) »" }
        switch model.filter {
        case .trash: return "La corbeille est vide"
        case .archive: return "Aucun élément archivé"
        case .favorites: return "Aucun favori"
        case .all: return "Ton coffre est vide"
        default: return "Aucun élément ici"
        }
    }

    private var line: String? {
        if !model.search.isEmpty { return model.filter == .all ? "Essaie un autre mot : la recherche ignore les accents et les majuscules." : "La recherche ne porte que sur cette rubrique." }
        switch model.filter {
        case .trash: return "Les éléments supprimés restent ici jusqu'à ce que tu les supprimes définitivement."
        case .archive: return "Archiver un élément le retire des listes sans le supprimer."
        case .favorites: return "Ajoute un élément aux favoris avec ⌘D pour le retrouver ici."
        case .all: return "Crée ton premier élément, ou importe tes mots de passe depuis Réglages › Outils."
        default: return nil
        }
    }
}

/// Profil en bas de la barre latérale : photo ronde, nom, et un menu ⌃⌄ avec les actions du compte (le profil reste
/// en bas, à l'inverse de la référence où il est en haut).
struct ProfileFooter: View {
    @EnvironmentObject var model: AppModel
    let name: String
    let photo: String?
    @State private var hover = false

    var body: some View {
        HStack(spacing: 10) {
            Button { Self.openSettings(tab: "compte") } label: {
                HStack(spacing: 10) {
                    Avatar(name: name, photo: photo, size: 30, round: true)
                    Text(name.isEmpty ? "Mon compte" : name).font(.body.weight(.medium)).lineLimit(1)
                    Spacer(minLength: 0)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .help("Ouvrir le compte (⇧⌘,)")
            Menu {
                Button("Compte…") { Self.openSettings(tab: "compte") }
                Button("Réglages…") { Self.openSettings(tab: "general") }
                Button("Rechercher une mise à jour…") { Task { await model.checkForUpdates(manual: true) } }
                Divider()
                Button("Verrouiller") { model.lock() }
                Button("Ouvrir un autre coffre…") { model.forgetVault() }
            } label: { Image(systemName: "chevron.up.chevron.down") }
            .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize()
            .help("Compte, réglages, mises à jour, verrouillage")
        }
        .padding(.horizontal, 8).padding(.vertical, 7)
        .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Color.primary.opacity(hover ? 0.06 : 0)))
        .onHover { hover = $0 }
    }

    /// Fenêtre Réglages (macOS 13 : showPreferencesWindow, macOS 14 et plus : showSettingsWindow).
    /// `tab` : identifiant d'onglet (`compte`, `securite`, `general`, `apparence`, `coffres`, `outils`).
    static func openSettings(tab: String? = nil) {
        if let tab { UserDefaults.standard.set(tab, forKey: "settingsTab") }
        if #available(macOS 14, *) { NSApp.sendAction(Selector(("showSettingsWindow:")), to: nil, from: nil) }
        else { NSApp.sendAction(Selector(("showPreferencesWindow:")), to: nil, from: nil) }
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
            if let u = CoffreMacApp.siteURL(item) {
                Button("Ouvrir le site") { NSWorkspace.shared.open(u) }
            }
            if !item.field("password").isEmpty && ChangePasswordPage.canOpen(item.field("url")) {
                Button("Changer le mot de passe sur le site") { model.openChangePassword(item) }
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

/// Fiche vide : grande illustration au trait, très pâle (serrure d'asukey dans un cadran), sans texte superflu.
struct EmptyDetail: View {
    @State private var appeared = false

    var body: some View {
        let ink = Color.primary.opacity(0.07)
        ZStack {
            Circle().strokeBorder(ink, lineWidth: 10).frame(width: 300, height: 300)
            Circle().strokeBorder(ink, lineWidth: 3).frame(width: 236, height: 236)
            ForEach(0..<4, id: \.self) { i in
                Capsule().fill(ink).frame(width: 14, height: 70)
                    .offset(y: -80)
                    .rotationEffect(.degrees(45 + Double(i) * 90))
            }
            Circle().strokeBorder(ink, lineWidth: 6).frame(width: 110, height: 110)
            VStack(spacing: -4) {
                Circle().fill(ink).frame(width: 30, height: 30)
                Capsule().fill(ink).frame(width: 16, height: 34)
            }
        }
        .rotationEffect(.degrees(appeared ? 0 : -8))
        .opacity(appeared ? 1 : 0)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Aucun élément sélectionné")
        .onAppear {
            appeared = false
            withAnimation(.easeOut(duration: 0.45)) { appeared = true }
        }
        .onDisappear { appeared = false }
    }
}

/// « Aide » dans la barre du haut : lien texte dans la couleur d'accent, qui ouvre les raccourcis et astuces.
struct HelpButton: View {
    @State private var open = false

    var body: some View {
        Button("Aide") { open.toggle() }
            .buttonStyle(.borderless)
            .foregroundStyle(Color.accentColor)
            .help("Aide : raccourcis et astuces")
            .popover(isPresented: $open, arrowEdge: .bottom) {
                VStack(alignment: .leading, spacing: 10) {
                    Text("Raccourcis").font(.headline)
                    Grid(alignment: .leading, horizontalSpacing: 14, verticalSpacing: 6) {
                        shortcut("⌘N", "Nouvel identifiant")
                        shortcut("⌘F", "Rechercher (tag: cat: coffre:)")
                        shortcut("⌘E", "Modifier l'élément")
                        shortcut("⌘D", "Ajouter ou retirer des favoris")
                        shortcut("⌥⌘C", "Copier le nom d'utilisateur")
                        shortcut("⇧⌘C", "Copier le mot de passe")
                        shortcut("⌃⌘C", "Copier le code 2FA")
                        shortcut("⇧⌘O", "Ouvrir le site")
                        shortcut("⇧⌘L", "Verrouiller")
                    }
                    Divider()
                    Text("Un clic sur un champ de la fiche le copie. Les secrets copiés s'effacent seuls du presse-papiers.")
                        .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    Link("Guide en ligne", destination: URL(string: "https://github.com/sierrda-dev/asukey-app/tree/main/docs")!)
                }
                .padding(16)
                .frame(width: 320)
            }
    }

    private func shortcut(_ keys: String, _ what: String) -> some View {
        GridRow {
            Text(keys).font(.system(.callout, design: .rounded).weight(.semibold)).foregroundStyle(.secondary)
            Text(what).font(.callout)
        }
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
