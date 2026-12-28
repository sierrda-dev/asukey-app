import AppKit
import CoffreKit
import SwiftUI

// Style pilule (1.0.0, mêmes règles que Windows) : les formes sont des capsules ; pilules et boutons principaux sont noirs en
// clair, blancs en sombre. Le bleu reste à « Nouvel élément », à l'élément ouvert et aux liens. Une action = un seul endroit.

extension Theme {
    static let pillFill = dynamic(light: 0x000000, dark: 0xFFFFFF)
    static let pillInk = dynamic(light: 0xFFFFFF, dark: 0x1A1B1F)
    static let pillDanger = dynamic(light: 0xFF9A90, dark: 0xB3261A)
    /// Pilule violette, au violet exact du logo, en clair comme en sombre : ce qui t'identifie (le compte, la sécurité de
    /// connexion d'un élément). Le noir et le blanc restent à Suki et aux pilules d'actions.
    static let idFill = hex("#6A45F5")
    static let idInk = Color.white
    static let idMuted = hex("#F0ECFF")
    /// Interrupteurs et curseurs : neutres. Pas blancs en sombre, le bouton blanc de l'interrupteur s'y perdrait.
    static let control = dynamic(light: 0x1A1B1F, dark: 0x8A8D96)

    /// Pilules posées en bas de la fenêtre (compte à gauche, Suki à droite) : même hauteur, même distance au bord.
    static let dockHeight: CGFloat = 52
    static let dockBottom: CGFloat = 18
    /// Bord droit de Suki, de « Nouvel élément » et de sa pilule, depuis celui de la fenêtre.
    static let dockTrailing: CGFloat = 24

    /// Marge intérieure de la liste : titre, recherche, filtres et lignes partagent ce bord.
    static let gutter: CGFloat = 16
    /// Feuilles : une seule marge, deux largeurs.
    static let sheetPadding: CGFloat = 20
    static let sheetWidth: CGFloat = 480
    static let sheetWide: CGFloat = 560

    /// Hauteur d'une feuille, sans dépasser la fenêtre qui la porte.
    @MainActor
    static func sheetHeight(_ wanted: CGFloat) -> CGFloat {
        guard let front = NSApp.keyWindow ?? NSApp.mainWindow, let content = (front.sheetParent ?? front).contentView else { return wanted }
        return max(400, min(wanted, content.bounds.height - 40))
    }
}

/// Animations courtes, absentes quand macOS demande de réduire les animations.
@MainActor
enum Motion {
    #if CAPTURES
    /// Captures : animations toujours actives, et ralenties `pace` fois pour les photographier en route.
    static var reduced: Bool { false }
    static var pace = 1.0
    #else
    static var reduced: Bool { NSWorkspace.shared.accessibilityDisplayShouldReduceMotion }
    static let pace = 1.0
    #endif

    /// Attente entre deux temps d'une animation, en secondes.
    static func wait(_ seconds: Double) async { try? await Task.sleep(nanoseconds: UInt64(seconds * pace * 1_000_000_000)) }
    static var pop: Animation? { reduced ? nil : .spring(response: 0.32, dampingFraction: 0.86) }

    /// Suki revient des Réglages : elle dépasse un peu sa place, puis s'y pose.
    static var comeBack: Animation? { reduced ? nil : .spring(response: 0.45 * pace, dampingFraction: 0.62) }

    /// Barre latérale qui se range ou revient : départ et arrivée en douceur.
    static var slide: Animation? { reduced ? nil : .timingCurve(0.35, 0, 0.1, 1, duration: 0.42 * pace) }

    static func popping(from anchor: UnitPoint) -> AnyTransition {
        reduced ? .opacity : .scale(scale: 0.72, anchor: anchor).combined(with: .opacity)
    }
}

// MARK: - Boutons

/// Bouton principal : capsule noire en clair, blanche en sombre. `inverted` : posé sur une pilule, couleurs échangées.
struct PillButton: ButtonStyle {
    var height: CGFloat = 32
    var inverted = false
    @Environment(\.isEnabled) private var enabled
    /// Désactivé : capsule à peine teintée et texte gris, qui reste lisible.
    private var ground: Color { inverted ? Theme.pillInk : Color.primary }

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: height > 36 ? 14 : 13, weight: .semibold))
            .foregroundStyle(enabled ? (inverted ? Theme.pillFill : Theme.pillInk) : ground.opacity(0.5))
            .lineLimit(1).fixedSize()
            .padding(.horizontal, height > 36 ? 20 : 16)
            .frame(height: height)
            .background(Capsule().fill(enabled ? (inverted ? Theme.pillInk : Theme.pillFill) : ground.opacity(0.1)))
            .opacity(configuration.isPressed ? 0.78 : 1)
            .contentShape(Capsule())
    }
}

/// Bouton secondaire : capsule grise, texte ordinaire (rouge pour une action destructrice).
struct SoftPillButton: ButtonStyle {
    var height: CGFloat = 28
    @Environment(\.isEnabled) private var enabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 13, weight: .medium))
            .foregroundStyle(configuration.role == .destructive ? Theme.alert : Color.primary)
            .lineLimit(1).fixedSize()
            .padding(.horizontal, 13)
            .frame(height: height)
            .background(Capsule().fill(Color.primary.opacity(configuration.isPressed ? 0.15 : 0.08)))
            .opacity(enabled ? 1 : 0.4)
            .contentShape(Capsule())
    }
}

/// Texte seul posé sur une pilule (« Plus tard »).
private struct PillTextButton: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label.font(.system(size: 13)).foregroundStyle(Theme.pillInk).lineLimit(1).fixedSize()
            .padding(.horizontal, 12).frame(height: 36)
            .opacity(configuration.isPressed ? 0.6 : 1)
            .contentShape(Capsule())
    }
}

/// Choix visibles d'un coup d'œil : le choix en vigueur est une capsule pleine.
struct PillSegments<Value: Hashable>: View {
    let label: String
    @Binding var selection: Value
    let options: [(value: Value, title: String)]

    var body: some View {
        HStack(spacing: 0) {
            ForEach(options.indices, id: \.self) { i in
                let on = options[i].value == selection
                Button { withAnimation(Motion.pop) { selection = options[i].value } } label: {
                    Text(options[i].title).font(.system(size: 12.5, weight: .medium))
                        .foregroundStyle(on ? Theme.pillInk : Color.primary)
                        .padding(.horizontal, 13).frame(height: 26)
                        .background(Capsule().fill(on ? Theme.pillFill : Color.clear))
                        .contentShape(Capsule())
                }
                .buttonStyle(.plain)
                .accessibilityAddTraits(on ? .isSelected : [])
            }
        }
        .padding(2)
        .background(Capsule().fill(Color.primary.opacity(0.08)))
        .fixedSize()
        .accessibilityElement(children: .contain)
        .accessibilityLabel(label)
    }
}

// MARK: - Pilule d'actions

/// Pilule ouverte dans la fenêtre : une seule à la fois.
enum OpenPill { case account, filter, newItem, options }

/// Ce que montre une pilule : une action (icône et mot), un texte, ou un trait entre deux groupes.
enum PillPart {
    /// `on` : choix en vigueur (catégorie, tri). `stay` : la pilule reste ouverte.
    case action(_ label: String, tip: String, symbol: String, on: Bool = false, danger: Bool = false, stay: Bool = false, run: @MainActor () -> Void)
    case caption(String, detail: String? = nil)
    case rule
}

/// Des icônes avec un mot dessous, sur une ligne. Quand la place manque, les icônes restent seules (le mot est dans l'infobulle).
struct ActionPill: View {
    @EnvironmentObject var model: AppModel
    let parts: [PillPart]
    var height: CGFloat = 56

    var body: some View {
        ViewThatFits(in: .horizontal) {
            row(labels: true, width: 46)
            row(labels: false, width: 44)
            row(labels: false, width: 32)
        }
        .padding(.horizontal, 9).padding(.vertical, 4)
        .background(Capsule().fill(Theme.pillFill))
        .foregroundStyle(Theme.pillInk)
        .accessibilityElement(children: .contain)
    }

    private func row(labels: Bool, width: CGFloat) -> some View {
        HStack(spacing: 1) {
            ForEach(parts.indices, id: \.self) { i in
                switch parts[i] {
                case let .action(label, tip, symbol, on, danger, stay, run):
                    PillAction(label: labels ? label : nil, tip: tip, symbol: symbol, on: on, danger: danger, width: width, height: height - 8) {
                        if !stay { withAnimation(Motion.pop) { model.openPill = nil } }
                        run()
                    }
                case let .caption(text, detail):
                    VStack(alignment: .leading, spacing: 1) {
                        Text(text).font(.system(size: 13, weight: .semibold))
                        if let detail { Text(detail).font(.system(size: 11)).opacity(0.75) }
                    }
                    .lineLimit(1).fixedSize().padding(.leading, 12).padding(.trailing, 8)
                case .rule:
                    Capsule().fill(Theme.pillInk.opacity(0.2)).frame(width: 1, height: 30).padding(.horizontal, 4)
                }
            }
        }
    }
}

private struct PillAction: View {
    let label: String?
    let tip: String
    let symbol: String
    let on: Bool
    let danger: Bool
    let width: CGFloat
    let height: CGFloat
    let run: () -> Void
    @State private var hover = false

    var body: some View {
        Button(action: run) {
            VStack(spacing: 4) {
                Image(systemName: symbol).font(.system(size: 16, weight: .medium)).frame(height: 19)
                if let label { Text(label).font(.system(size: 11.5, weight: on ? .semibold : .regular)).lineLimit(1).fixedSize() }
            }
            .foregroundStyle(danger ? Theme.pillDanger : Theme.pillInk)
            .padding(.horizontal, label == nil ? 0 : 9)
            .frame(minWidth: width).frame(height: height)
            .background(Capsule().fill(Theme.pillInk.opacity(on ? 0.2 : hover ? 0.13 : 0)))
            .contentShape(Capsule())
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
        .help(tip)
        .accessibilityLabel(tip)
        .accessibilityAddTraits(on ? .isSelected : [])
    }
}

/// Pilules qui flottent au-dessus de la fenêtre : compte, « Filtrer », « Nouvel élément ». Un clic ailleurs ou Échap les ferme.
/// Celle des options de la fiche s'ouvre dans la fiche, qui descend pour lui faire place.
struct PillLayer: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("listSort") private var sort = "updated"
    /// Bord gauche de la liste dans la fenêtre.
    let listLeading: CGFloat
    /// « Autres » : les catégories restantes, dans la même pilule.
    @State private var more = false

    var body: some View {
        ZStack {
            if let open = model.openPill {
                Button("Fermer") { close() }.keyboardShortcut(.cancelAction).opacity(0).frame(width: 0, height: 0).accessibilityHidden(true)
                if open != .options {
                    Color.clear.contentShape(Rectangle()).onTapGesture { close() }.accessibilityHidden(true)
                }
            }
            switch model.openPill {
            case .account:
                floating(account, .bottomLeading).padding(.leading, 10).padding(.bottom, Theme.dockBottom + Theme.dockHeight + 8)
            case .filter:
                floating(filters, .topLeading).padding(.leading, listLeading + Theme.gutter).padding(.top, ListHeader.height - 4)
            case .newItem:
                floating(categories, .topTrailing).padding(.trailing, Theme.dockTrailing).padding(.top, 4)
            default: EmptyView()
            }
        }
        .onChange(of: model.openPill) { _ in more = false }
    }

    private func close() { withAnimation(Motion.pop) { model.openPill = nil } }

    private func floating(_ parts: [PillPart], _ corner: Alignment) -> some View {
        let anchor: UnitPoint = corner == .bottomLeading ? .bottomLeading : corner == .topLeading ? .topLeading : .topTrailing
        return ActionPill(parts: parts)
            .shadow(color: .black.opacity(0.18), radius: 14, y: 5)
            .transition(Motion.popping(from: anchor))
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: corner)
            .padding(.trailing, corner == .topTrailing ? 0 : 14)
    }

    // MARK: Contenus

    /// Rien ici qui soit déjà dans la barre latérale ou dans les Réglages.
    private var account: [PillPart] {
        [
            .action("Compte", tip: "Compte (⇧⌘,)", symbol: "person.crop.circle") { ProfileFooter.openSettings(tab: "compte") },
            .action("Partage", tip: "Coffres et partage", symbol: "person.2") { ProfileFooter.openSettings(tab: "coffres") },
            .action("Changer", tip: "Ouvrir un autre coffre…", symbol: "arrow.left.arrow.right") { model.forgetVault() },
            .rule,
            .action("Réglages", tip: "Réglages (⌘,)", symbol: "gearshape") { ProfileFooter.openSettings(tab: "general") },
            .action("Aide", tip: "À propos d'asukey", symbol: "questionmark.circle") { ProfileFooter.openSettings(tab: "apropos") },
            .rule,
            .action("Verrouiller", tip: "Verrouiller (⇧⌘L)", symbol: "lock") { model.lock() },
        ]
    }

    private func short(_ c: Category) -> String {
        switch c {
        case .card: return "Carte"
        case .note: return "Note"
        case .bank: return "Banque"
        case .environment: return "Environ."
        default: return c.label
        }
    }

    private var back: PillPart { .action("Retour", tip: "Retour", symbol: "chevron.left", stay: true) { withAnimation(Motion.pop) { more = false } } }

    private func others(_ tip: String) -> PillPart {
        .action("Autres", tip: tip, symbol: "ellipsis", stay: true) { withAnimation(Motion.pop) { more = true } }
    }

    private var categories: [PillPart] {
        let main: [Category] = [.login, .card, .identity, .note, .wifi]
        func add(_ c: Category) -> PillPart {
            .action(short(c), tip: "\(c.label)\(c == .login ? " (⌘N)" : "")", symbol: Theme.symbol(c)) { model.newItem(c) }
        }
        if more { return [back, .rule] + Category.allCases.filter { !main.contains($0) }.map(add) }
        return main.map(add) + [others("Autres catégories")]
    }

    /// Les catégories présentes, les plus fournies d'abord dans la limite de cinq (le reste derrière « Autres »), puis le tri.
    private var filters: [PillPart] {
        let counts = Dictionary(grouping: model.matching(model.filter, query: model.search), by: \.category).mapValues(\.count)
        let present = Category.allCases.filter { counts[$0] != nil }
        let chosen = model.listCategory
        let ranked = present.sorted { a, b in
            if (a == chosen) != (b == chosen) { return a == chosen }
            return counts[a, default: 0] > counts[b, default: 0]
        }
        let shown = Set(present.count <= 6 ? present : Array(ranked.prefix(5)))
        func pick(_ c: Category) -> PillPart {
            .action(short(c), tip: "\(c.label) (\(counts[c, default: 0]))", symbol: Theme.symbol(c), on: chosen == c) { model.listCategory = c }
        }
        if more { return [back, .rule] + present.filter { !shown.contains($0) }.map(pick) }
        var out: [PillPart] = [.action("Tout", tip: "Toutes les catégories", symbol: "square.grid.2x2", on: chosen == nil) { model.listCategory = nil }]
        out += present.filter { shown.contains($0) }.map(pick)
        if shown.count < present.count { out.append(others("Autres catégories")) }
        out.append(.rule)
        out.append(.action("Modifié", tip: "Trier par date de modification", symbol: "clock.arrow.circlepath", on: sort == "updated") { sort = "updated" })
        out.append(.action("Créé", tip: "Trier par date de création", symbol: "calendar", on: sort == "created") { sort = "created" })
        out.append(.action("Nom", tip: "Trier par nom", symbol: "textformat", on: sort == "title") { sort = "title" })
        return out
    }
}

// MARK: - Grande pilule et comptes en ordre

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
    @State private var narrow = false

    var body: some View {
        HStack(spacing: 14) {
            if suki != Suki.never {
                SukiFace(mood: mood, width: narrow ? 88 : 112)
                    // Pas de Suki pendant les Réglages ; sa place reste, la page ne bouge pas.
                    .opacity(model.settingsInFront ? 0 : 1)
                    .animation(model.settingsInFront ? Motion.pop : Motion.comeBack, value: model.settingsInFront)
            }
            VStack(alignment: .leading, spacing: 4) {
                Text(title).font(.system(size: 19, weight: .semibold))
                    .accessibilityAddTraits(.isHeader)
                    .accessibilityLabel(step > 0 ? "Étape \(step) sur 3, en cours : \(title)" : title)
                Text(detail).font(.system(size: 14))
                if step > 0 {
                    HStack(spacing: 4) {
                        ForEach(1...3, id: \.self) { i in
                            Capsule().fill(Theme.pillInk.opacity(i <= step ? 1 : 0.35)).frame(width: i == step ? 28 : 10, height: 5)
                        }
                    }
                    .padding(.top, 6).accessibilityHidden(true)
                }
                if narrow, let action { button(action).padding(.top, 10) }
            }
            .fixedSize(horizontal: false, vertical: true)
            .frame(maxWidth: .infinity, alignment: .leading)
            if !narrow, let action { button(action) }
        }
        .foregroundStyle(Theme.pillInk)
        .padding(.leading, suki == Suki.never ? (narrow ? 28 : 40) : 12).padding(.trailing, narrow ? 24 : 30).padding(.vertical, 18)
        .frame(minHeight: 112)
        .background(RoundedRectangle(cornerRadius: narrow ? 36 : 56, style: .circular).fill(Theme.pillFill))
        .background(GeometryReader { g in
            Color.clear.onAppear { narrow = g.size.width < 560 }.onChange(of: g.size.width) { narrow = $0 < 560 }
        })
    }

    private func button(_ action: String) -> some View {
        Button(action, action: run).buttonStyle(PillButton(height: 40, inverted: true)).keyboardShortcut(.defaultAction)
    }
}

/// Un bloc par compte, plein s'il est en ordre. Au-delà de 60 comptes, une seule barre à la même proportion.
struct AccountBlocks: View {
    let ok: Int
    let total: Int

    var body: some View {
        let off = Color.primary.opacity(0.15)
        GeometryReader { g in
            if total <= 60 {
                HStack(spacing: total <= 30 ? 6 : 3) {
                    ForEach(0..<total, id: \.self) { i in
                        RoundedRectangle(cornerRadius: 5, style: .continuous).fill(i < ok ? Theme.pillFill : off)
                    }
                }
            } else {
                HStack(spacing: 3) {
                    if ok > 0 { Capsule().fill(Theme.pillFill).frame(width: max(6, (g.size.width - 3) * CGFloat(ok) / CGFloat(total))) }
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

// MARK: - Suki dans la fenêtre

/// Bulle de Suki : le visage, une phrase, et au plus deux boutons.
struct PillBubble: View {
    let mood: Mood
    let face: Bool
    let title: String
    var detail: String?
    var action: String?
    var run: () -> Void = {}
    var later: String?
    var postpone: () -> Void = {}
    /// Conseil demandé : le clavier passe sur son bouton principal.
    var takesFocus = false
    private enum Spot: Hashable { case later, action }
    @FocusState private var spot: Spot?

    var body: some View {
        HStack(spacing: 4) {
            if face { SukiFace(mood: mood, width: 66) }
            VStack(alignment: .leading, spacing: 1) {
                Text(title).font(.system(size: 13.5, weight: detail == nil ? .medium : .semibold))
                if let detail { Text(detail).font(.system(size: 12)) }
            }
            .fixedSize(horizontal: false, vertical: true)
            .padding(.trailing, 12)
            .accessibilityElement(children: .combine)
            if let later {
                Button(later, action: postpone).buttonStyle(PillTextButton())
                    .focused($spot, equals: .later)
            }
            if let action {
                Button(action, action: run).buttonStyle(PillButton(height: 36, inverted: true))
                    .focused($spot, equals: .action)
            }
        }
        .onAppear { if takesFocus { DispatchQueue.main.async { spot = action == nil ? .later : .action } } }
        .foregroundStyle(Theme.pillInk)
        .padding(.leading, face ? 6 : 20).padding(.trailing, action == nil && later == nil ? 10 : 8).padding(.vertical, 7)
        .frame(minHeight: Theme.dockHeight)
        .background(RoundedRectangle(cornerRadius: Theme.dockHeight / 2, style: .circular).fill(Theme.pillFill))
        .shadow(color: .black.opacity(0.14), radius: 12, y: 4)
    }
}

/// Largeur au plus `limit`, sans occuper plus que son contenu.
struct Capped: ViewModifier {
    let limit: CGFloat
    init(_ limit: CGFloat) { self.limit = limit }
    func body(content: Content) -> some View { CappedLayout(limit: limit) { content } }

    private struct CappedLayout: Layout {
        let limit: CGFloat
        func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
            guard let s = subviews.first else { return .zero }
            let most = min(limit, proposal.width ?? limit)
            let ideal = s.sizeThatFits(ProposedViewSize(width: nil, height: proposal.height))
            return ideal.width <= most ? ideal : s.sizeThatFits(ProposedViewSize(width: most, height: proposal.height))
        }
        func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
            subviews.first?.place(at: bounds.origin, proposal: ProposedViewSize(bounds.size))
        }
    }
}

/// Éléments posés à la suite, qui passent à la ligne quand la place manque.
struct FlowLayout: Layout {
    var spacing: CGFloat = 6
    var lineSpacing: CGFloat = 6

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let width = proposal.width ?? .infinity
        let rows = arrange(width, subviews)
        return CGSize(width: width.isFinite ? width : rows.width, height: rows.height)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        let rows = arrange(bounds.width, subviews)
        for (s, at) in zip(subviews, rows.places) {
            s.place(at: CGPoint(x: bounds.minX + at.minX, y: bounds.minY + at.minY), proposal: ProposedViewSize(at.size))
        }
    }

    private func arrange(_ width: CGFloat, _ subviews: Subviews) -> (places: [CGRect], width: CGFloat, height: CGFloat) {
        var places: [CGRect] = []
        var x: CGFloat = 0, y: CGFloat = 0, line: CGFloat = 0, widest: CGFloat = 0, first = 0
        func center() {
            for i in first..<places.count { places[i].origin.y = y + (line - places[i].height) / 2 }
        }
        for s in subviews {
            var size = s.sizeThatFits(.unspecified)
            if size.width > width { size = s.sizeThatFits(ProposedViewSize(width: width, height: nil)) }
            if x > 0 && x + size.width > width { center(); first = places.count; x = 0; y += line + lineSpacing; line = 0 }
            places.append(CGRect(origin: CGPoint(x: x, y: y), size: size))
            x += size.width + spacing
            line = max(line, size.height)
            widest = max(widest, x - spacing)
        }
        center()
        return (places, widest, y + line)
    }
}
