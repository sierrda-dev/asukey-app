import AppKit
import CoffreKit
import SwiftUI

/// Liste des éléments : la rubrique et un filtre en tête, puis les éléments groupés par mois (ou par initiale quand on trie par
/// nom). Sélection système : bleu plein quand la liste a le focus, gris quand il part ailleurs.
struct ItemList: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("density") private var density = "comfortable"
    @AppStorage("listSort") private var sort = ItemSort.updated.rawValue
    @AppStorage("listSortReverse") private var reverse = false
    /// Une seule colonne : ouvre la fiche de l'élément choisi.
    var open: (() -> Void)?

    @State private var scrolled = false

    private struct ItemGroup: Identifiable { let id: String; var items: [Item] }

    var body: some View {
        let list = model.displayed
        VStack(spacing: 0) {
            ListHeader()
            if model.searchQuery.hasFilters { SearchFilterBar() }
            ScrollViewReader { page in
            List(selection: Binding(get: { model.selections }, set: { model.select($0) })) {
                ForEach(grouped(list)) { g in
                    Section {
                        ForEach(g.items) { item in
                            ItemRow(item: item, compact: density == "compact", checking: model.bulkActive, checked: model.bulkActive && model.selections.contains(item.id),
                                    issue: item.isActive ? model.issues[item.id] : nil) {
                                withAnimation(Motion.pop) { model.togglePick(item.id) }
                            }
                                .tag(item.id)
                                .contextMenu { ItemMenu(item: item) }
                                .listRowSeparator(.hidden)
                        }
                    } header: {
                        Text(g.id).font(.system(size: 12, weight: .medium)).foregroundStyle(.secondary)
                    }
                }
            }
            .listStyle(.inset)
            // Changer l'ordre : les lignes glissent à leur place (un réglage enregistré change hors de `withAnimation`).
            .animation(Motion.move, value: sort + String(reverse))
            // Un nouvel ordre se lit depuis le haut : la liste garderait sinon la ligne qu'elle montrait.
            .onChange(of: sort + String(reverse)) { _ in
                DispatchQueue.main.async { if let first = model.displayed.first { page.scrollTo(first.id, anchor: .bottom) } }
            }
            .environment(\.defaultMinListHeaderHeight, 22)
            .scrollContentBackground(.hidden)
            // Suppr dans la liste : à la corbeille, avec « Annuler ». Pas dans la corbeille elle-même : là, c'est définitif.
            .onDeleteCommand {
                guard !model.bulkActive, let it = model.selectedItem, it.deletedAt == nil, model.vault?.canEdit(it.vaultId) == true else { return }
                model.trash(it)
            }
            .background { if let open { ReturnKey { if !model.bulkActive, model.openId != nil { open() } } } }
            // La dernière ligne reste accessible au-dessus de la pilule de sélection, ou de Suki quand la liste est seule.
            .safeAreaInset(edge: .bottom, spacing: 0) { Color.clear.frame(height: model.bulkActive || open != nil ? Theme.dockHeight + 24 : 0) }
            .background(FreeHeaders(scrolled: $scrolled))
            // Les lignes s'effacent en fondu sous l'en-tête, au lieu d'être coupées par un trait. Rien en haut de la liste.
            .overlay(alignment: .top) {
                LinearGradient(colors: [Theme.list, Theme.list.opacity(0)], startPoint: .top, endPoint: .bottom)
                    .frame(height: 28).opacity(scrolled ? 1 : 0)
                    .animation(Motion.reduced ? nil : .easeOut(duration: 0.15), value: scrolled)
                    .allowsHitTesting(false).accessibilityHidden(true)
            }
            .overlay { if list.isEmpty { EmptyList() } }
            }
        }
        .background(Theme.list)
        .onExitCommand { if model.bulkActive { model.clearSelection() } }
    }

    /// Groupes : mois de modification (ou de création), ou initiale du nom.
    private func grouped(_ l: [Item]) -> [ItemGroup] {
        var out: [ItemGroup] = []
        let sort = ItemSort(rawValue: sort) ?? .updated, opened = model.displayedOpened
        let f = DateFormatter()
        f.locale = Lang.locale
        f.dateFormat = L("LLLL yyyy")
        for item in l {
            let key: String
            if sort == .title {
                let first = item.title.folding(options: [.diacriticInsensitive, .caseInsensitive], locale: .current).first
                key = first.map { $0.isLetter ? String($0).uppercased() : "#" } ?? "#"
            } else if sort == .frequent || sort == .recent {
                key = !opened.contains(item.id) ? L("Jamais ouverts sur ce Mac") : sort == .recent ? L("Récemment utilisés") : L("Fréquemment utilisés")
            } else {
                let ms = sort == .created ? item.created : item.updated
                let month = f.string(from: Date(timeIntervalSince1970: Double(ms) / 1000))
                key = ms > 0 ? month.prefix(1).uppercased() + month.dropFirst() : L("Sans date")
            }
            if out.last?.id == key { out[out.count - 1].items.append(item) } else { out.append(ItemGroup(id: key, items: [item])) }
        }
        return out
    }
}

/// Les mois défilent avec leurs éléments. macOS les colle sinon en haut de la liste, soulignés d'un trait que SwiftUI ne laisse pas
/// retirer : on règle donc le tableau que la liste utilise. S'il est introuvable, la liste garde l'aspect du système.
private struct FreeHeaders: NSViewRepresentable {
    @Binding var scrolled: Bool

    func makeCoordinator() -> Coordinator { Coordinator() }
    func makeNSView(context: Context) -> NSView { NSView() }

    func updateNSView(_ view: NSView, context: Context) {
        let coordinator = context.coordinator
        coordinator.changed = { value in if scrolled != value { scrolled = value } }
        // La liste n'est pas encore posée dans la fenêtre au premier passage.
        DispatchQueue.main.async { coordinator.attach(from: view) }
    }

    static func dismantleNSView(_ view: NSView, coordinator: Coordinator) { coordinator.detach() }

    @MainActor
    final class Coordinator: NSObject {
        var changed: (Bool) -> Void = { _ in }
        private weak var table: NSTableView?
        private var waiting = false
        private var detached = false

        func detach() {
            detached = true
            NotificationCenter.default.removeObserver(self)
        }

        /// SwiftUI pose parfois le tableau un peu après : on le cherche de nouveau, deux secondes au plus.
        func attach(from view: NSView, tries: Int = 20) {
            guard !detached else { return }
            if table?.window == nil || table?.window !== view.window { find(from: view) }
            refresh()
            guard tries > 0, table?.window == nil || table?.window !== view.window else { return }
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.1) { [weak self, weak view] in
                if let view { self?.attach(from: view, tries: tries - 1) }
            }
        }

        private func find(from view: NSView) {
            func tables(_ v: NSView) -> [NSTableView] { ((v as? NSTableView).map { [$0] } ?? []) + v.subviews.flatMap(tables) }
            guard let root = view.window?.contentView else { return }
            let here = view.convert(view.bounds, to: nil)
            let center = NSPoint(x: here.midX, y: here.midY)
            guard let found = tables(root).first(where: { t in t.enclosingScrollView.map { $0.convert($0.bounds, to: nil).contains(center) } ?? false }),
                  let clip = found.enclosingScrollView?.contentView else { return }
            NotificationCenter.default.removeObserver(self)
            table = found
            clip.postsBoundsChangedNotifications = true
            NotificationCenter.default.addObserver(self, selector: #selector(moved), name: NSView.boundsDidChangeNotification, object: clip)
        }

        /// Le défilement peut être annoncé pendant que SwiftUI met la liste en place : on répond au tour suivant, jamais au milieu.
        @objc private func moved() {
            guard !waiting else { return }
            waiting = true
            DispatchQueue.main.async { [weak self] in self?.waiting = false; self?.refresh() }
        }

        private func refresh() {
            guard !detached, let table, let scroll = table.enclosingScrollView else { return }
            if table.floatsGroupRows { table.floatsGroupRows = false }
            changed(scroll.contentView.bounds.minY > 1 - scroll.contentInsets.top)
        }
    }
}

/// Ligne de la liste : tuile, grand titre, identifiant nettement plus petit et gris, et le problème en un mot à côté de son
/// point. Un clic sur la tuile coche l'élément.
struct ItemRow: View {
    let item: Item
    let compact: Bool
    /// Des éléments sont en cours de sélection.
    let checking: Bool
    let checked: Bool
    let issue: ListIssue?
    let toggle: () -> Void
    @State private var hover = false

    var body: some View {
        HStack(spacing: compact ? 9 : 12) {
            tile
            VStack(alignment: .leading, spacing: compact ? 0 : 1) {
                Text(item.title).font(.system(size: compact ? 14 : 16, weight: .medium)).lineLimit(1)
                Text(item.subtitle).font(.system(size: compact ? 11.5 : 12)).foregroundStyle(.secondary).lineLimit(1)
            }
            Spacer(minLength: 0)
            if let issue {
                HStack(spacing: 5) {
                    Text(issue.word).font(.system(size: 12)).foregroundStyle(.secondary).lineLimit(1).fixedSize()
                    Circle().fill(issue.color).frame(width: 7, height: 7).accessibilityHidden(true)
                }
            }
        }
        .padding(.vertical, compact ? 3 : 8)
    }

    /// Logo ou initiale ; coche pleine quand l'élément est sélectionné avec d'autres, case vide au survol.
    private var tile: some View {
        let size: CGFloat = compact ? 28 : 38
        let shape = RoundedRectangle(cornerRadius: Theme.tileRadius(size), style: .continuous)
        return Button(action: toggle) {
            ZStack {
                ItemIcon(item: item, size: size).opacity(checked || hover ? 0 : 1)
                if checked {
                    shape.fill(Theme.pillFill)
                    Image(systemName: "checkmark").font(.system(size: size * 0.4, weight: .bold)).foregroundStyle(Theme.pillInk)
                } else if hover {
                    shape.fill(Theme.tile)
                    shape.strokeBorder(Color.primaryInk.opacity(0.4), lineWidth: 1.5)
                    Image(systemName: "checkmark").font(.system(size: size * 0.4, weight: .bold)).foregroundStyle(Color.primaryInk.opacity(0.4))
                }
            }
            .frame(width: size, height: size)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
        .help(checked ? L("Retirer de la sélection") : checking ? L("Ajouter à la sélection") : L("Sélectionner cet élément"))
        .accessibilityLabel(checked ? L("Retirer \(item.title) de la sélection") : L("Sélectionner \(item.title)"))
    }
}

/// En-tête de la liste : le nom de la rubrique, « Filtrer » et le tri, chacun avec sa liste.
struct ListHeader: View {
    @EnvironmentObject var model: AppModel
    /// Même hauteur que la barre d'actions de la fiche, à côté.
    static let height: CGFloat = 54

    var body: some View {
        let count = model.shownCount
        HStack(spacing: 8) {
            Text(model.filterTitle).font(.system(size: 16, weight: .semibold)).lineLimit(1).minimumScaleFactor(0.85).layoutPriority(1)
                .accessibilityAddTraits(.isHeader)
                .help(N(count, "\(count) élément", "\(count) éléments"))
            Spacer(minLength: 0)
            Button(model.filterName ?? L("Filtrer")) { toggle(.filter) }
                .buttonStyle(BarButton(on: model.openPill == .filter, tint: model.filterName == nil ? .primary : Theme.link))
                .opensMenu(.filter)
                .modifier(Capped(120))
                .help(L("Filtrer"))
                .accessibilityLabel(model.filterName.map { L("Filtre : \($0)") } ?? L("Filtrer"))
            Button { toggle(.sort) } label: { Image(systemName: "arrow.up.arrow.down").font(.system(size: 12.5, weight: .medium)) }
                .buttonStyle(BarButton(on: model.openPill == .sort))
                .opensMenu(.sort)
                .help(L("Trier la liste")).accessibilityLabel(L("Trier la liste"))
                .padding(.leading, -6)
        }
        .padding(.horizontal, Theme.gutter)
        .frame(height: Self.height)
        .onChange(of: model.filter) { _ in
            // La catégorie choisie ne survit pas à un changement de rubrique si elle n'y a plus d'éléments.
            let list = model.matching(model.filter)
            if let c = model.listCategory, !list.contains(where: { $0.category == c }) { model.listCategory = nil }
            if let need = model.listNeed, !list.contains(where: { model.meets($0, need) }) { model.listNeed = nil }
        }
    }

    private func toggle(_ pill: OpenPill) { withAnimation(Motion.pop) { model.openPill = model.openPill == pill ? nil : pill } }
}

/// Puces des filtres avancés présents dans le champ (`tag:`, `cat:`, `coffre:`).
struct SearchFilterBar: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        let q = model.searchQuery
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 6) {
                if let tag = q.tag {
                    chip("tag:\(tag)", systemImage: "tag") { removeToken(prefixes: ["tag:", "etiqueta:"]) }
                }
                if let cat = q.category {
                    chip("cat:\(cat.label.lowercased())", systemImage: Theme.symbol(cat)) {
                        removeToken(prefixes: ["catégorie:", "categorie:", "category:", "categoría:", "categoria:", "cat:"])
                    }
                }
                if let vault = q.vault {
                    chip("coffre:\(vault)", systemImage: "archivebox") { removeToken(prefixes: ["coffre:", "vault:", "caja:"]) }
                }
            }
            .padding(.horizontal, Theme.gutter).padding(.bottom, 8)
        }
    }

    private func chip(_ title: String, systemImage: String, clear: @escaping () -> Void) -> some View {
        Button(action: clear) {
            Label(title, systemImage: systemImage)
                .font(.caption.weight(.semibold))
                .padding(.horizontal, 8).padding(.vertical, 4)
                .background(Capsule().fill(Color.primary.opacity(0.08)))
        }
        .buttonStyle(.plain)
        .help(L("Retirer ce filtre"))
        .accessibilityLabel(L("Filtre \(title), retirer"))
    }

    private func removeToken(prefixes: [String]) {
        let parts = model.search.split(whereSeparator: { $0.isWhitespace }).filter { token in
            let t = SearchText.fold(String(token))
            return !prefixes.contains { t.hasPrefix(SearchText.fold($0)) }
        }
        model.search = parts.joined(separator: " ")
    }
}

/// Liste vide : une phrase qui dit pourquoi, et l'action utile tout de suite.
struct EmptyList: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        VStack(spacing: 12) {
            Image(systemName: Self.symbol(model)).font(.system(size: 32, weight: .light)).foregroundStyle(.tertiary)
            Text(Self.title(model)).font(.headline)
            if let line { Text(line).font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.center) }
            ViewThatFits(in: .horizontal) {
                HStack(spacing: 8) { actions }
                VStack(spacing: 8) { actions }
            }
            .buttonStyle(SoftPillButton(height: 32))
            .padding(.top, 4)
        }
        .padding(Theme.gutter)
        .frame(maxWidth: 340)
    }

    @ViewBuilder
    private var actions: some View {
        if !model.search.isEmpty {
            Button(L("Effacer la recherche")) { model.search = "" }
            if model.filter != .all { Button(L("Chercher partout")) { model.filter = .all } }
        } else if model.filterName != nil {
            Button(L("Retirer le filtre")) { withAnimation(Motion.move) { model.listCategory = nil; model.listNeed = nil } }
        } else if case .category(let c) = model.filter {
            Button(L("Nouveau : \(c.label.lowercased())")) { model.newItem(c) }.buttonStyle(PillButton())
        } else if model.filter == .all || model.filter == .favorites || isVaultOrTag {
            Button(L("Nouvel identifiant")) { model.newItem(.login) }.buttonStyle(PillButton())
            Menu(L("Autre élément")) {
                ForEach(Category.allCases.filter { $0 != .login }) { c in
                    Button { model.newItem(c) } label: { Label(c.label, systemImage: Theme.symbol(c)) }
                }
            }
            .fixedSize()
        }
    }

    private var isVaultOrTag: Bool {
        switch model.filter { case .vault, .tag: return true; default: return false }
    }

    static func symbol(_ model: AppModel) -> String {
        if !model.search.isEmpty { return "magnifyingglass" }
        switch model.filter {
        case .trash: return "trash"
        case .archive: return "archivebox"
        case .expiring: return "clock"
        case .favorites: return "star"
        default: return "tray"
        }
    }

    static func title(_ model: AppModel) -> String {
        if !model.search.isEmpty { return L("Aucun résultat pour « \(model.search.trimmingCharacters(in: .whitespaces)) »") }
        if model.filterName != nil { return L("Rien ne correspond à ce filtre") }
        switch model.filter {
        case .trash: return L("La corbeille est vide")
        case .archive: return L("Aucun élément archivé")
        case .favorites: return L("Aucun favori")
        case .expiring: return L("Rien n'expire bientôt")
        case .all: return L("Ton coffre est vide")
        default: return L("Aucun élément ici")
        }
    }

    private var line: String? {
        if !model.search.isEmpty { return model.filter == .all ? L("Essaie un autre mot : la recherche ignore les accents et les majuscules.") : L("La recherche ne porte que sur cette rubrique.") }
        if model.filterName != nil { return nil }
        switch model.filter {
        case .trash: return L("Les éléments supprimés restent ici jusqu'à ce que tu les supprimes définitivement.")
        case .archive: return L("Archiver un élément le retire des listes sans le supprimer.")
        case .favorites: return L("Ajoute un élément aux favoris avec ⌘D pour le retrouver ici.")
        case .all: return L("Crée ton premier élément, ou importe tes mots de passe depuis Réglages › Importer et exporter.")
        default: return nil
        }
    }
}

/// Entrée dans la liste : ouvre la fiche quand la fenêtre n'a qu'une colonne.
private struct ReturnKey: NSViewRepresentable {
    let action: @MainActor () -> Void

    func makeCoordinator() -> Coordinator { Coordinator() }
    func makeNSView(context: Context) -> NSView { NSView() }
    func updateNSView(_ view: NSView, context: Context) {
        context.coordinator.action = action
        context.coordinator.attach(view)
    }
    static func dismantleNSView(_ view: NSView, coordinator: Coordinator) { coordinator.detach() }

    @MainActor
    final class Coordinator {
        var action: @MainActor () -> Void = {}
        private var monitor: Any?

        func attach(_ view: NSView) {
            guard monitor == nil else { return }
            monitor = NSEvent.addLocalMonitorForEvents(matching: [.keyDown, .leftMouseUp]) { [weak self, weak view] event in
                if event.type == .leftMouseUp {
                    // Clic sur une ligne déjà choisie avec les flèches : la sélection ne change pas, la fiche s'ouvre quand même.
                    if let self, let view, let window = view.window, event.window === window,
                       event.modifierFlags.intersection([.command, .option, .control, .shift]).isEmpty,
                       view.bounds.contains(view.convert(event.locationInWindow, from: nil)) {
                        let point = event.locationInWindow
                        DispatchQueue.main.async {
                            guard let table = window.firstResponder as? NSTableView else { return }
                            let row = table.row(at: table.convert(point, from: nil))
                            if row >= 0, table.selectedRowIndexes.contains(row) { self.action() }
                        }
                    }
                    return event
                }
                guard let self, let window = view?.window, event.window === window, event.keyCode == 36 || event.keyCode == 76,
                      event.modifierFlags.intersection([.command, .option, .control, .shift]).isEmpty,
                      window.firstResponder is NSTableView else { return event }
                self.action()
                return nil
            }
        }

        func detach() {
            if let monitor { NSEvent.removeMonitor(monitor) }
            monitor = nil
        }
    }
}
