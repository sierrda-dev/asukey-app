import AppKit
import CoffreKit
import SwiftUI

/// Menus de la fenêtre (1.0.1, comme ActionList.cs sous Windows) : une liste claire sous son bouton. Elle flotte, la page ne
/// bouge pas. À gauche l'icône en couleur, à droite le raccourci, le nombre ou la coche.
enum MenuRow {
    /// `note` : raccourci ou nombre, en gris. `stay` : la liste reste ouverte.
    case action(_ label: String, symbol: String, note: String? = nil, on: Bool = false, danger: Bool = false, stay: Bool = false, run: @MainActor () -> Void)
    case header(String)
    case rule
}

/// Emplacement des boutons qui ouvrent une liste.
struct MenuAnchors: PreferenceKey {
    static var defaultValue: [OpenPill: Anchor<CGRect>] { [:] }
    static func reduce(value: inout [OpenPill: Anchor<CGRect>], nextValue: () -> [OpenPill: Anchor<CGRect>]) {
        value.merge(nextValue()) { $1 }
    }
}

extension View {
    /// Ce bouton ouvre la liste `pill`, qui se pose à côté de lui.
    func opensMenu(_ pill: OpenPill) -> some View {
        anchorPreference(key: MenuAnchors.self, value: .bounds) { [pill: $0] }
    }
}

struct ActionList: View {
    @EnvironmentObject var model: AppModel
    let rows: [MenuRow]
    @StateObject private var keys = MenuKeys()

    static let width: CGFloat = 296
    private static let rowHeight: CGFloat = 36

    /// Hauteur de la liste, sans défilement.
    static func height(_ rows: [MenuRow]) -> CGFloat {
        rows.reduce(12) { sum, row in
            switch row {
            case .action: return sum + rowHeight
            case .header: return sum + 28
            case .rule: return sum + 11
            }
        }
    }

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 16, style: .continuous)
        ScrollView(showsIndicators: false) {
            VStack(alignment: .leading, spacing: 0) {
                ForEach(rows.indices, id: \.self) { i in
                    switch rows[i] {
                    case let .action(label, symbol, note, on, danger, stay, run):
                        ActionRow(label: label, symbol: symbol, tint: Theme.glyph(Theme.cycle(position(i))), note: note, on: on, danger: danger, lit: keys.at == i,
                                  height: Self.rowHeight) { start(stay, run) } hover: { keys.at = $0 ? i : keys.at == i ? nil : keys.at }
                    case let .header(text):
                        Text(text).font(.system(size: 12, weight: .medium)).foregroundStyle(.secondary).lineLimit(1)
                            .padding(.horizontal, 12).frame(height: 28, alignment: .bottomLeading).padding(.bottom, 0)
                            .accessibilityAddTraits(.isHeader)
                    case .rule:
                        Rectangle().fill(Theme.hairline).frame(height: 1).padding(.horizontal, 10).padding(.vertical, 5)
                    }
                }
            }
            .padding(6)
        }
        .frame(width: Self.width)
        .background(shape.fill(Theme.menuPlate))
        .overlay(shape.strokeBorder(Theme.menuLine, lineWidth: 1).allowsHitTesting(false))
        .shadow(color: .black.opacity(0.18), radius: 18, y: 7)
        .accessibilityElement(children: .contain)
        .onAppear { keys.start() }
        .onDisappear { keys.stop() }
        .onChange(of: keys.move) { _ in step(keys.direction) }
        .onChange(of: keys.enter) { _ in
            if let i = keys.at, rows.indices.contains(i), case let .action(_, _, _, _, _, stay, run) = rows[i] { start(stay, run) }
        }
    }

    /// Rang de l'action, pour alterner les couleurs.
    private func position(_ index: Int) -> Int {
        rows.prefix(index).filter { if case .action = $0 { return true } else { return false } }.count
    }

    private func start(_ stay: Bool, _ run: @MainActor () -> Void) {
        if !stay { withAnimation(Motion.pop) { model.openPill = nil } }
        run()
    }

    private func step(_ by: Int) {
        let actions = rows.indices.filter { if case .action = rows[$0] { return true } else { return false } }
        guard !actions.isEmpty else { return }
        let now = keys.at.flatMap { actions.firstIndex(of: $0) }
        keys.at = actions[now.map { ($0 + by + actions.count) % actions.count } ?? (by > 0 ? 0 : actions.count - 1)]
    }
}

/// Flèches et Entrée dans une liste ouverte, où que soit le focus.
@MainActor
private final class MenuKeys: ObservableObject {
    @Published var at: Int?
    @Published var move = 0
    @Published var enter = 0
    var direction = 1
    private var monitor: Any?

    func start() {
        guard monitor == nil else { return }
        monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            guard let self, event.modifierFlags.intersection([.command, .option, .control, .shift]).isEmpty else { return event }
            switch event.keyCode {
            case 125: self.direction = 1; self.move += 1
            case 126: self.direction = -1; self.move += 1
            case 36, 76:
                guard self.at != nil else { return event }
                self.enter += 1
            default: return event
            }
            return nil
        }
    }

    func stop() {
        if let monitor { NSEvent.removeMonitor(monitor) }
        monitor = nil; at = nil
    }
}

private struct ActionRow: View {
    let label: String
    let symbol: String
    let tint: Color
    let note: String?
    let on: Bool
    let danger: Bool
    let lit: Bool
    let height: CGFloat
    let run: () -> Void
    let hover: (Bool) -> Void

    var body: some View {
        Button(action: run) {
            HStack(spacing: 12) {
                Image(systemName: symbol).font(.system(size: 14, weight: .medium)).foregroundStyle(danger ? Theme.alert : tint).frame(width: 20)
                Text(label).font(.system(size: 13.5, weight: on ? .semibold : .regular)).foregroundStyle(danger ? Theme.alert : Color.primary).lineLimit(1)
                Spacer(minLength: 8)
                if on { Image(systemName: "checkmark").font(.system(size: 12, weight: .bold)).foregroundStyle(Theme.link) }
                else if let note { Text(note).font(.system(size: 12)).monospacedDigit().foregroundStyle(.secondary) }
            }
            .padding(.horizontal, 10)
            .frame(height: height)
            .background(RoundedRectangle(cornerRadius: 11, style: .continuous).fill(Color.primary.opacity(lit ? 0.07 : 0)))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover(perform: hover)
        .accessibilityLabel(label)
        .accessibilityValue(note ?? "")
        .accessibilityAddTraits(on ? .isSelected : [])
    }
}

/// La liste ouverte, au-dessus de la fenêtre. Un clic ailleurs ou Échap la ferme.
struct PillLayer: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("listSort") private var sort = ItemSort.updated.rawValue
    @AppStorage("listSortReverse") private var reverse = false
    /// Bouton de la liste ouverte, dans les mesures de la fenêtre ; nil pour « Nouvel élément », dans la barre d'outils.
    let button: CGRect?
    let size: CGSize
    /// « Autres catégories » : les catégories restantes, dans la même liste.
    @State private var more = false

    var body: some View {
        ZStack(alignment: .topLeading) {
            if let open = model.openPill {
                Button(L("Fermer")) { close() }.keyboardShortcut(.cancelAction).opacity(0).frame(width: 0, height: 0).accessibilityHidden(true)
                Color.clear.contentShape(Rectangle()).onTapGesture { close() }.accessibilityHidden(true)
                let rows = self.rows(open), place = self.place(open, rows)
                ActionList(rows: rows)
                    .frame(height: place.height)
                    .offset(x: place.minX, y: place.minY)
                    .transition(.opacity.combined(with: .offset(y: Motion.reduced ? 0 : open == .account ? 8 : -8)))
                    .id(open)
            }
        }
        .frame(width: size.width, height: size.height, alignment: .topLeading)
        .onChange(of: model.openPill) { _ in more = false }
    }

    private func close() { withAnimation(Motion.pop) { model.openPill = nil } }

    /// Sous le bouton, ou au-dessus de lui pour le compte ; toujours en entier dans la fenêtre.
    private func place(_ open: OpenPill, _ rows: [MenuRow]) -> CGRect {
        let gap: CGFloat = 6, edge: CGFloat = 10, wide = ActionList.width
        let from = button ?? CGRect(x: size.width - Theme.dockTrailing - wide, y: -2, width: wide, height: 0)
        let wanted = ActionList.height(rows)
        let x = open == .options || open == .newItem ? from.maxX - wide : from.minX
        let left = min(max(x, edge), max(edge, size.width - wide - edge))
        if open == .account {
            let height = min(wanted, from.minY - gap - edge)
            return CGRect(x: left, y: from.minY - gap - height, width: wide, height: height)
        }
        return CGRect(x: left, y: from.maxY + gap, width: wide, height: max(80, min(wanted, size.height - from.maxY - gap - edge)))
    }

    private func rows(_ open: OpenPill) -> [MenuRow] {
        switch open {
        case .account: return account
        case .filter: return filters
        case .sort: return sorts
        case .newItem: return categories
        case .options: return model.openItem.map(options) ?? []
        }
    }

    // MARK: Contenus

    /// Rien ici qui soit déjà dans la barre latérale.
    private var account: [MenuRow] {
        [
            .action(L("Gérer le compte…"), symbol: "person.crop.circle", note: "⇧⌘,") { ProfileFooter.openSettings(tab: "compte") },
            .action(L("Coffres et partage…"), symbol: "person.2") { ProfileFooter.openSettings(tab: "coffres") },
            .action(L("Ouvrir un autre coffre…"), symbol: "arrow.left.arrow.right") { model.forgetVault() },
            .rule,
            .action(L("Réglages"), symbol: "gearshape", note: "⌘,") { ProfileFooter.openSettings(tab: "securite") },
            .action(L("Raccourcis clavier"), symbol: "command") { ProfileFooter.openSettings(tab: "raccourcis") },
            .action(L("À propos"), symbol: "info.circle") { ProfileFooter.openSettings(tab: "apropos") },
            .rule,
            .action(L("Verrouiller"), symbol: "lock", note: "⇧⌘L") { model.lock() },
            .action(L("Quitter asukey"), symbol: "power", note: "⌘Q") { NSApp.terminate(nil) },
        ]
    }

    private var back: MenuRow { .action(L("Retour"), symbol: "chevron.left", stay: true) { more = false } }
    private var others: MenuRow { .action(L("Autres catégories"), symbol: "ellipsis", stay: true) { more = true } }

    private var categories: [MenuRow] {
        let main: [Category] = [.login, .card, .identity, .note, .wifi]
        func add(_ c: Category) -> MenuRow { .action(c.label, symbol: Theme.symbol(c), note: c == .login ? "⌘N" : nil) { model.newItem(c) } }
        if more { return [back, .rule] + Category.allCases.filter { !main.contains($0) }.map(add) }
        return main.map(add) + [others]
    }

    /// Les catégories présentes, les plus fournies d'abord dans la limite de cinq, puis ce que les éléments ont ou demandent.
    private var filters: [MenuRow] {
        let list = model.matching(model.filter, query: model.search)
        let counts = Dictionary(grouping: list, by: \.category).mapValues(\.count)
        let present = Category.allCases.filter { counts[$0] != nil }
        let chosen = model.listCategory
        let ranked = present.sorted { a, b in
            if (a == chosen) != (b == chosen) { return a == chosen }
            return counts[a, default: 0] > counts[b, default: 0]
        }
        let shown = Set(present.count <= 6 ? present : Array(ranked.prefix(5)))
        func pick(_ c: Category) -> MenuRow {
            .action(c.label, symbol: Theme.symbol(c), note: "\(counts[c, default: 0])", on: chosen == c) { withAnimation(Motion.move) { model.listCategory = c } }
        }
        if more { return [back, .rule] + present.filter { !shown.contains($0) }.map(pick) }
        var out: [MenuRow] = [.action(L("Toutes les catégories"), symbol: "square.grid.2x2", note: "\(list.count)", on: chosen == nil) { withAnimation(Motion.move) { model.listCategory = nil } }]
        out += present.filter { shown.contains($0) }.map(pick)
        if shown.count < present.count { out.append(others) }
        out += [.rule, .header(L("Seulement"))]
        out += ListNeed.allCases.map { need in
            let on = model.listNeed == need
            return .action(need.label, symbol: need.symbol, note: "\(list.filter { model.meets($0, need) }.count)", on: on) {
                withAnimation(Motion.move) { model.listNeed = on ? nil : need }
            }
        }
        return out
    }

    private var sorts: [MenuRow] {
        let now = ItemSort(rawValue: sort) ?? .updated, n = model.shownCount
        func by(_ s: ItemSort, _ label: String, _ symbol: String) -> MenuRow { .action(label, symbol: symbol, on: s == now, stay: true) { sort = s.rawValue } }
        let ways: (String, String)
        switch now {
        case .title: ways = (L("De A à Z"), L("De Z à A"))
        case .frequent: ways = (L("Le plus utilisé en premier"), L("Le moins utilisé en premier"))
        default: ways = (L("Le plus récent en premier"), L("Le plus ancien en premier"))
        }
        return [
            .header(n == 1 ? L("1 élément classé par") : L("\(n) éléments classés par")),
            by(.title, L("Titre"), "textformat"),
            by(.created, L("Date de création"), "calendar"),
            by(.updated, L("Date de modification"), "clock.arrow.circlepath"),
            by(.frequent, L("Fréquemment utilisé"), "chart.bar"),
            by(.recent, L("Récemment utilisé"), "clock"),
            .rule,
            .action(ways.0, symbol: "arrow.down", on: !reverse, stay: true) { reverse = false },
            .action(ways.1, symbol: "arrow.up", on: reverse, stay: true) { reverse = true },
        ]
    }

    /// Options de l'élément : seulement ce qui n'est pas déjà sur la fiche.
    private func options(_ item: Item) -> [MenuRow] {
        let editable = model.vault?.canEdit(item.vaultId) ?? false
        var out: [MenuRow] = []
        if editable && item.pendingPassword == nil && !item.field("password").isEmpty {
            out.append(.action(L("Changer le mot de passe"), symbol: "arrow.triangle.2.circlepath") { model.startPasswordChange(item.id) })
        }
        out.append(.action(L("Envoi sécurisé…"), symbol: "paperplane") { model.secureSendItem = item })
        if editable {
            out.append(.action(L("Ajouter une pièce jointe…"), symbol: "paperclip") { model.addAttachment(to: item) })
            out.append(.action(L("Dupliquer"), symbol: "plus.square.on.square") { model.duplicate(item) })
        }
        if !(item.json["versions"]?.array ?? []).isEmpty {
            out.append(.action(L("Historique des versions…"), symbol: "clock.arrow.circlepath") { model.versionsFor = item })
        }
        if editable {
            out.append(.action(item.archived ? L("Sortir des archives") : L("Archiver"), symbol: "archivebox") { model.archive(item, !item.archived) })
            out.append(.rule)
            out.append(.action(L("Mettre à la corbeille"), symbol: "trash", danger: true) { model.trash(item) })
        }
        return out
    }
}
