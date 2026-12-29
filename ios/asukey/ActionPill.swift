import CoffreKit
import SwiftUI

/// Pilule ouverte sous la barre du haut : une seule à la fois. « Filtrer » et « Options » appartiennent à leur écran.
enum OpenPill { case account, newItem, filter, options }

/// Une action d'une pilule : une icône et un mot.
struct PillAction {
    let label: String
    let symbol: String
    /// Lu par VoiceOver quand le mot affiché est abrégé.
    var spoken: String?
    /// Choix en vigueur (catégorie, tri).
    var on = false
    var danger = false
    var disabled = false
    let run: @MainActor () -> Void

    /// La même action, une fois la pilule refermée.
    func after(_ close: @escaping @MainActor () -> Void) -> PillAction {
        PillAction(label: label, symbol: symbol, spoken: spoken, on: on, danger: danger, disabled: disabled) { close(); run() }
    }

    @MainActor static func account(_ model: AppModel) -> [PillAction] {
        [
            PillAction(label: "Compte", symbol: "person.crop.circle") { model.showProfile = true },
            PillAction(label: "Générateur", symbol: "wand.and.sparkles", spoken: "Générateur de mots de passe") { model.showGenerator = true },
            PillAction(label: "Réglages", symbol: "gearshape") { model.showSettings = true },
            PillAction(label: "Verrouiller", symbol: "lock") { model.lock(byHand: true) },
        ]
    }
}

extension AppModel {
    /// Ouvre ou ferme une pilule de la barre du haut. Sur l'accueil, tant que la pilule de Suki est à l'écran, c'est elle qui
    /// s'ouvre avec ces actions : une seconde pilule noire la recouvrirait.
    func toggle(_ pill: OpenPill) {
        if pill == .newItem || pill == .account && !sidebar, sukiInReach { sukiPage = pill == .account ? .account : .add; return }
        withAnimation(Motion.pop) { openPill = openPill == pill ? nil : pill }
    }

    private var sukiInReach: Bool {
        let path = paths[.home] ?? []
        return tab == .home && (split ? ColumnPath.list(path) : path).isEmpty && sukiShown && sukiFrame.maxY > homeTop
    }
}

/// Des icônes avec un mot dessous, sur une ou plusieurs lignes : noir en clair, blanc en sombre.
struct ActionPill: View {
    let rows: [[PillAction]]

    private static let cell: CGFloat = 82

    var body: some View {
        let columns = rows.map(\.count).max() ?? 1
        VStack(spacing: 2) {
            ForEach(rows.indices, id: \.self) { r in
                HStack(spacing: 0) {
                    ForEach(0..<columns, id: \.self) { i in
                        if i < rows[r].count { button(rows[r][i]) } else { Color.clear.frame(maxWidth: .infinity).frame(height: 1) }
                    }
                }
            }
        }
        .padding(.horizontal, 10).padding(.vertical, 7)
        .frame(maxWidth: CGFloat(columns) * Self.cell + 20)
        .background(RoundedRectangle(cornerRadius: 35, style: .continuous).fill(Theme.pillFill))
        .foregroundStyle(Theme.pillInk)
        .shadow(color: .black.opacity(0.18), radius: 14, y: 5)
        .dynamicTypeSize(...DynamicTypeSize.xxLarge)
        .accessibilityElement(children: .contain)
    }

    private func button(_ a: PillAction) -> some View {
        Button(action: a.run) {
            VStack(spacing: 5) {
                Image(systemName: a.symbol).font(.system(size: 19, weight: .medium)).frame(height: 22)
                Text(a.label).font(.caption.weight(a.on ? .bold : .medium)).lineLimit(1).minimumScaleFactor(0.75)
            }
            .foregroundStyle(a.danger ? Theme.pillDanger : Theme.pillInk)
            .padding(.horizontal, 3)
            .frame(maxWidth: .infinity).frame(minHeight: 56)
            .background(RoundedRectangle(cornerRadius: 27, style: .continuous).fill(Theme.pillInk.opacity(a.on ? 0.2 : 0)))
            .opacity(a.disabled ? 0.8 : 1)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .disabled(a.disabled)
        .accessibilityLabel(a.spoken ?? a.label)
        .accessibilityAddTraits(a.on ? .isSelected : [])
    }
}

extension Array {
    /// Lignes de `n` éléments au plus.
    func rows(of n: Int) -> [[Element]] { stride(from: 0, to: count, by: n).map { Array(self[$0..<Swift.min($0 + n, count)]) } }
}

/// Pilules posées sous la barre du haut : compte, « Nouvel élément », et celle de l'écran (« Filtrer » ou « Options »).
/// Un toucher ailleurs les ferme.
private struct PillLayer: ViewModifier {
    @EnvironmentObject var model: AppModel
    @Environment(\.column) private var column
    @Environment(\.barEdge) private var barEdge
    let own: OpenPill?
    let rows: [[PillAction]]

    func body(content: Content) -> some View {
        content.overlay {
            let open = visible
            ZStack {
                if model.openPill != nil {   // ouverte dans l'autre colonne : un toucher ici la ferme aussi
                    Theme.page.opacity(0.8).contentShape(Rectangle()).ignoresSafeArea()   // écarte ce qui est noir dessous (Sentinelle)
                        .onTapGesture { close() }
                        .accessibilityLabel("Fermer").accessibilityAddTraits(.isButton)
                }
                if let open {
                    // Sous son bouton : du côté de la barre quand iPhone Duo la dresse sur le côté.
                    let edge = column == .list ? nil : barEdge
                    let left = edge.map { $0 == .leading } ?? (open == .account)
                    ActionPill(rows: actions(open).map { $0.map { $0.after(close) } })
                        .transition(Motion.popping(from: left ? .topLeading : .topTrailing))
                        .padding(.horizontal, 12).padding(.top, 6)
                        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: left ? .topLeading : .topTrailing)
                }
            }
            .animation(Motion.pop, value: open)
        }
        .onDisappear { if model.openPill == own, own != nil { model.openPill = nil } }
    }

    private var visible: OpenPill? {
        guard let open = model.openPill else { return nil }
        // En deux colonnes, le compte et « Nouvel élément » sont au-dessus de la liste ; avec la barre latérale, le compte y est.
        return open == own || column != .detail && (open == .account && !model.sidebar || open == .newItem) ? open : nil
    }

    private func close() { withAnimation(Motion.pop) { model.openPill = nil } }

    private func actions(_ open: OpenPill) -> [[PillAction]] {
        switch open {
        case .account: return [PillAction.account(model)]
        case .newItem:
            return Category.allCases.map { c in
                PillAction(label: c.short, symbol: Theme.symbol(c), spoken: c.label) { model.newItem(c) }
            }.rows(of: 4)
        case .filter, .options: return rows
        }
    }
}

extension View {
    /// Compte et « Nouvel élément », plus la pilule propre à l'écran s'il en a une.
    func pills(_ own: OpenPill? = nil, _ rows: [[PillAction]] = []) -> some View { modifier(PillLayer(own: own, rows: rows)).readsBarEdge() }
}

extension Category {
    /// Mot assez court pour une pilule.
    var short: String {
        switch self {
        case .card: return "Carte"
        case .note: return "Note"
        case .bank: return "Banque"
        case .environment: return "Environ."
        default: return label
        }
    }
}

// MARK: - Grande pilule et comptes en ordre

/// Bouton posé sur une pilule : couleurs échangées. `quiet` : texte seul (« Plus tard »).
struct OnPillButton: ButtonStyle {
    var quiet = false

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.subheadline.weight(quiet ? .regular : .semibold))
            .foregroundStyle(quiet ? Theme.pillInk : Theme.pillFill)
            .lineLimit(1).minimumScaleFactor(0.8)
            .padding(.horizontal, quiet ? 12 : 18).frame(minHeight: 40)
            .background(Capsule().fill(quiet ? Color.clear : Theme.pillInk))
            .opacity(configuration.isPressed ? 0.7 : 1)
            .frame(minHeight: 44)
            .contentShape(Capsule())
    }
}

/// En tête de la Sentinelle et du changement pas à pas : le visage de Suki, ce qu'il faut faire, et le bouton.
/// `step` : étape en cours sur trois.
struct PillHero: View {
    @EnvironmentObject var model: AppModel
    @AppStorage(Suki.key) private var suki = Suki.always
    let mood: Mood
    let title: String
    let detail: String
    var step = 0
    var action: String?
    var run: () -> Void = {}

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack(spacing: 14) {
                if suki != Suki.never {
                    SukiFace(mood: mood, width: 66)
                        // Pas de Suki pendant les Réglages ; sa place reste, la page ne bouge pas.
                        .opacity(model.sukiAway ? 0 : 1)
                        .animation(model.sukiAway ? Motion.pop : Motion.comeBack, value: model.sukiAway)
                }
                VStack(alignment: .leading, spacing: 4) {
                    Text(title).font(.title3.weight(.semibold))
                        .accessibilityAddTraits(.isHeader)
                        .accessibilityLabel(step > 0 ? "Étape \(step) sur 3, en cours : \(title)" : title)
                    Text(detail).font(.subheadline)
                }
                .fixedSize(horizontal: false, vertical: true)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            if step > 0 || action != nil {
                HStack {
                    if step > 0 {
                        HStack(spacing: 4) {
                            ForEach(1...3, id: \.self) { i in
                                Capsule().fill(Theme.pillInk.opacity(i <= step ? 1 : 0.35)).frame(width: i == step ? 28 : 10, height: 5)
                            }
                        }
                        .padding(.leading, 8).accessibilityHidden(true)
                    }
                    Spacer(minLength: 8)
                    if let action { Button(action, action: run).buttonStyle(OnPillButton()) }
                }
            }
        }
        .foregroundStyle(Theme.pillInk)
        .padding(.leading, suki == Suki.never ? 24 : 14).padding(.trailing, 18).padding(.top, 20).padding(.bottom, action == nil ? 20 : 14)
        .background(RoundedRectangle(cornerRadius: 40, style: .continuous).fill(Theme.pillFill))
    }
}

/// Un bloc par compte, plein s'il est en ordre. Au-delà de 40 comptes, une seule barre à la même proportion.
struct AccountBlocks: View {
    let ok: Int
    let total: Int

    var body: some View {
        let on = Theme.pillFill, off = Color.primary.opacity(0.15)
        GeometryReader { g in
            if total <= 40 {
                HStack(spacing: total <= 20 ? 5 : 3) {
                    ForEach(0..<total, id: \.self) { i in
                        RoundedRectangle(cornerRadius: 4, style: .continuous).fill(i < ok ? on : off)
                    }
                }
            } else {
                HStack(spacing: 3) {
                    if ok > 0 { Capsule().fill(on).frame(width: max(6, (g.size.width - 3) * CGFloat(ok) / CGFloat(total))) }
                    if ok < total { Capsule().fill(off) }
                }
            }
        }
        .frame(height: 18)
        .padding(.horizontal, 6)
        .accessibilityElement()
        .accessibilityLabel("Comptes en ordre : \(ok) sur \(total).")
    }
}

/// Bulle de Suki : le visage, une phrase, et au plus deux boutons dessous.
struct PillBubble: View {
    var mood = Mood.calm
    var face = true
    let title: String
    var detail: String?
    var action: String?
    var run: () -> Void = {}
    var later: String?
    var postpone: () -> Void = {}

    var body: some View {
        VStack(alignment: .trailing, spacing: 4) {
            HStack(spacing: 6) {
                if face { SukiFace(mood: mood, width: 52) }
                VStack(alignment: .leading, spacing: 2) {
                    Text(title).font(.subheadline.weight(detail == nil ? .medium : .semibold))
                    if let detail { Text(detail).font(.footnote) }
                }
                .fixedSize(horizontal: false, vertical: true)
                .accessibilityElement(children: .combine)
            }
            if action != nil || later != nil {
                HStack(spacing: 2) {
                    if let later { Button(later, action: postpone).buttonStyle(OnPillButton(quiet: true)) }
                    if let action { Button(action, action: run).buttonStyle(OnPillButton()) }
                }
            }
        }
        .foregroundStyle(Theme.pillInk)
        .padding(.leading, face ? 8 : 20).padding(.trailing, action == nil && later == nil ? 20 : 12)
        .padding(.top, 10).padding(.bottom, action == nil && later == nil ? 10 : 5)
        .frame(minHeight: 48)
        .background(RoundedRectangle(cornerRadius: 28, style: .continuous).fill(Theme.pillFill))
        .shadow(color: .black.opacity(0.14), radius: 12, y: 4)
    }
}

/// Messages courts (« Mot de passe copié ») dans une feuille, qui recouvre Suki.
private struct ToastBubble: ViewModifier {
    @EnvironmentObject var model: AppModel

    func body(content: Content) -> some View {
        content
            .overlay(alignment: .bottom) {
                if let text = model.toast {
                    let undo = model.toastUndo != nil
                    PillBubble(face: false, title: text, action: undo ? "Annuler" : nil, run: { model.undoToast() }).id(text)
                        .padding(.horizontal, 20).padding(.bottom, 14)
                        .transition(Motion.popping(from: .bottom))
                        .allowsHitTesting(undo)
                }
            }
            .animation(Motion.pop, value: model.toast)
    }
}

extension View {
    func toasts() -> some View { modifier(ToastBubble()) }
}
