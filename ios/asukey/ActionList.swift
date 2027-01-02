import CoffreKit
import SwiftUI

/// Liste ouverte sous la barre du haut : une seule à la fois. « Filtrer », « Trier » et « Options » appartiennent à leur écran.
enum OpenPill: Hashable { case account, newItem, filter, sort, options }

/// Menus de l'app (1.0.1, comme sous Windows et sur Mac) : une liste claire sous son bouton. Elle flotte, la page ne bouge pas.
/// À gauche l'icône en couleur, à droite le nombre ou la coche.
enum MenuRow {
    /// `note` : nombre, en gris. `stay` : la liste reste ouverte.
    case action(_ label: String, symbol: String, note: String? = nil, on: Bool = false, danger: Bool = false, disabled: Bool = false, stay: Bool = false,
                run: @MainActor () -> Void)
    case header(String)
    case rule

    @MainActor static func account(_ model: AppModel) -> [MenuRow] {
        [
            .action(L("Mon compte"), symbol: "person.crop.circle") { model.showProfile = true },
            .action(L("Générateur de mots de passe"), symbol: "wand.and.sparkles") { model.showGenerator = true },
            .action(L("Synchroniser"), symbol: "arrow.triangle.2.circlepath", disabled: model.syncing) { Task { await model.sync(quiet: false, fetch: true) } },
            .action(L("Réglages"), symbol: "gearshape") { model.showSettings = true },
            .rule,
            .action(L("Verrouiller"), symbol: "lock") { model.lock(byHand: true) },
        ]
    }
}

struct ActionList: View {
    let rows: [MenuRow]
    let close: @MainActor () -> Void

    static let width: CGFloat = 308

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 24, style: .continuous)
        // Trop haute pour l'écran (paysage, grands textes) : elle défile.
        ViewThatFits(in: .vertical) {
            list
            ScrollView { list }.scrollIndicators(.hidden)
        }
        .frame(maxWidth: Self.width)
        .background(shape.fill(Theme.menuPlate))
        .clipShape(shape)
        .overlay(shape.strokeBorder(Theme.menuLine, lineWidth: 1).allowsHitTesting(false))
        .shadow(color: .black.opacity(0.2), radius: 22, y: 8)
        .dynamicTypeSize(...DynamicTypeSize.accessibility2)
        .accessibilityElement(children: .contain)
        .accessibilityAction(.escape) { close() }
    }

    private var list: some View {
        VStack(alignment: .leading, spacing: 0) {
            ForEach(rows.indices, id: \.self) { i in
                switch rows[i] {
                case let .action(label, symbol, note, on, danger, disabled, stay, run):
                    Button { if !stay { close() }; run() } label: {
                        HStack(spacing: 14) {
                            Image(systemName: symbol).font(.system(size: 18, weight: .medium))
                                .foregroundStyle(danger ? Theme.alert : Theme.glyph(Theme.cycle(position(i)))).frame(width: 26)
                                .accessibilityHidden(true)
                            Text(label).font(.body.weight(on ? .semibold : .regular)).foregroundStyle(danger ? Theme.alert : Color.primary)
                                .multilineTextAlignment(.leading).fixedSize(horizontal: false, vertical: true)
                            Spacer(minLength: 8)
                            if on { Image(systemName: "checkmark").font(.subheadline.weight(.bold)).foregroundStyle(Theme.accent).accessibilityHidden(true) }
                            else if let note { Text(note).font(.subheadline).monospacedDigit().foregroundStyle(Theme.quiet) }
                        }
                        .padding(.horizontal, 12).padding(.vertical, 6)
                        .frame(maxWidth: .infinity, minHeight: 46)
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(MenuRowStyle())
                    .disabled(disabled)
                    .accessibilityLabel(label)
                    .accessibilityValue(note ?? "")
                    .accessibilityAddTraits(on ? .isSelected : [])
                case let .header(text):
                    Text(text).font(.footnote.weight(.medium)).foregroundStyle(Theme.quiet)
                        .padding(.horizontal, 14).padding(.top, 10).padding(.bottom, 4)
                        .accessibilityAddTraits(.isHeader)
                case .rule:
                    Rectangle().fill(Theme.hairline).frame(height: 1).padding(.horizontal, 12).padding(.vertical, 5)
                }
            }
        }
        .padding(7)
    }

    /// Rang de l'action, pour alterner les couleurs.
    private func position(_ index: Int) -> Int {
        rows.prefix(index).filter { if case .action = $0 { return true } else { return false } }.count
    }
}

private struct MenuRowStyle: ButtonStyle {
    @Environment(\.isEnabled) private var enabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .background(RoundedRectangle(cornerRadius: 17, style: .continuous).fill(Color.primary.opacity(configuration.isPressed ? 0.08 : 0)))
            .opacity(enabled ? 1 : 0.4)
            .hoverEffect(.highlight)
    }
}

/// Listes posées sous la barre du haut : compte, « Nouvel élément », et celles de l'écran. Un toucher ailleurs les ferme.
private struct PillLayer: ViewModifier {
    @EnvironmentObject var model: AppModel
    @Environment(\.column) private var column
    @Environment(\.barEdge) private var barEdge
    let own: Set<OpenPill>
    let rows: (OpenPill) -> [MenuRow]
    /// « Autres catégories » : les catégories restantes, dans la même liste.
    @State private var more = false

    func body(content: Content) -> some View {
        content.overlay {
            let open = visible
            ZStack {
                if model.openPill != nil {   // ouverte dans l'autre colonne : un toucher ici la ferme aussi
                    Color.clear.contentShape(Rectangle()).ignoresSafeArea()
                        .onTapGesture { close() }
                        .accessibilityLabel(L("Fermer")).accessibilityAddTraits(.isButton)
                }
                if let open {
                    // Sous son bouton : du côté de la barre quand iPhone Duo la dresse sur le côté.
                    let edge = column == .list ? nil : barEdge
                    let left = edge.map { $0 == .leading } ?? (open == .account)
                    ActionList(rows: actions(open), close: close)
                        .id(open)
                        .transition(Motion.reduced ? AnyTransition.opacity : AnyTransition.opacity.combined(with: .offset(y: -8)))
                        .padding(.horizontal, 12).padding(.top, 4).padding(.bottom, 12)
                        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: left ? .topLeading : .topTrailing)
                }
            }
            .animation(Motion.pop, value: open)
        }
        .onChange(of: model.openPill) { _, _ in more = false }
        .onDisappear { if let open = model.openPill, own.contains(open) { model.openPill = nil } }
    }

    private var visible: OpenPill? {
        guard let open = model.openPill else { return nil }
        // En deux colonnes, le compte et « Nouvel élément » sont au-dessus de la liste ; avec la barre latérale, le compte y est.
        return own.contains(open) || column != .detail && (open == .account && !model.sidebar || open == .newItem) ? open : nil
    }

    private func close() { withAnimation(Motion.pop) { model.openPill = nil } }

    private func actions(_ open: OpenPill) -> [MenuRow] {
        switch open {
        case .account: return MenuRow.account(model)
        case .newItem: return categories
        case .filter, .sort, .options: return rows(open)
        }
    }

    private var categories: [MenuRow] {
        let main: [Category] = [.login, .card, .identity, .note, .wifi]
        func add(_ c: Category) -> MenuRow { .action(c.label, symbol: Theme.symbol(c)) { model.newItem(c) } }
        if more {
            return [.action(L("Retour"), symbol: "chevron.left", stay: true) { more = false }, .rule] + Category.allCases.filter { !main.contains($0) }.map(add)
        }
        return main.map(add) + [.action(L("Autres catégories"), symbol: "ellipsis", stay: true) { more = true }]
    }
}

extension View {
    /// Compte et « Nouvel élément », plus les listes propres à l'écran s'il en a.
    func pills(_ own: Set<OpenPill> = [], _ rows: @escaping (OpenPill) -> [MenuRow] = { _ in [] }) -> some View {
        modifier(PillLayer(own: own, rows: rows)).readsBarEdge()
    }
}
