import AppKit
import CoffreKit
import SwiftUI
import UniformTypeIdentifiers

/// Accueil (1.0.1, comme sous Windows) : les champs épinglés, à copier d'un clic, puis favoris et éléments ouverts sur ce Mac.
struct HomeView: View {
    @EnvironmentObject var model: AppModel
    @ObservedObject private var autoFill = AutoFill.shared
    @State private var width: CGFloat = 1000
    @State private var customising = false
    /// Champ ou favori en train d'être déplacé.
    @State private var dragged: String?
    /// À l'ouverture du coffre, une seule fois : les blocs se posent un à un.
    @State private var posed = false
    @MainActor private static var posedSession = -1

    private static let widest: CGFloat = 1320, side: CGFloat = 28, gap: CGFloat = 14

    private var columns: Int {
        let room = min(width, Self.widest) - 2 * Self.side
        return room < 560 ? 1 : room < 860 ? 2 : 3
    }

    var body: some View {
        let layout = model.home
        let pins = layout.pinned(model.items)
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                HStack(spacing: 10) {
                    Text(L("Accueil")).font(.system(size: 26, weight: .semibold)).accessibilityAddTraits(.isHeader)
                    Spacer(minLength: 0)
                    Button(L("Personnaliser")) { customising = true }.buttonStyle(BarButton(tint: Theme.link)).help(L("Choisir ce que montre l'accueil"))
                }
                if !model.items.contains(where: { $0.deletedAt == nil }) {
                    empty.modifier(Posed(at: 0, on: posed))
                    tip.modifier(Posed(at: 1, on: posed))
                } else {
                    let cards = layout.visible.filter { $0 != .pinned && !items($0).isEmpty }
                    if layout.visible.contains(.pinned), !pins.isEmpty { pinned(pins) }
                    toChange.modifier(Posed(at: 1, on: posed))
                    tip.modifier(Posed(at: 1, on: posed))
                    if cards.isEmpty && pins.isEmpty {
                        Text(L("Tes favoris et les éléments que tu ouvres apparaîtront ici.")).font(.system(size: 14)).foregroundStyle(.secondary).padding(.top, 8)
                    }
                    HStack(alignment: .top, spacing: Self.gap) {
                        ForEach(0..<columns, id: \.self) { c in
                            VStack(spacing: Self.gap) {
                                ForEach(Array(cards.enumerated()).filter { $0.offset % columns == c }, id: \.element) { at, section in
                                    card(section).modifier(Posed(at: at + 2, on: posed))
                                }
                            }
                            .frame(maxWidth: .infinity, alignment: .top)
                        }
                    }
                }
            }
            .padding(.horizontal, Self.side).padding(.top, 20).padding(.bottom, 48)
            .frame(maxWidth: Self.widest)
            .frame(maxWidth: .infinity)
            .animation(Motion.move, value: layout)
        }
        .background(Theme.page)
        .background(GeometryReader { g in
            Color.clear.onAppear { width = g.size.width }.onChange(of: g.size.width) { width = $0 }
        })
        .onAppear {
            if Motion.reduced || Self.posedSession == model.session { posed = true; return }
            Self.posedSession = model.session
            DispatchQueue.main.async { posed = true }
        }
        .sheet(isPresented: $customising) { HomeSettings().environmentObject(model).modifier(AccentTint()) }
    }

    private func items(_ section: HomeLayout.Section) -> [Item] { model.home.items(section, model.items, most: columns == 1 ? 4 : 6) }

    // MARK: Messages

    private var empty: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(L("Ton coffre est vide")).font(.system(size: 18, weight: .semibold))
            Text(L("Crée un élément ou importe tes mots de passe depuis un autre gestionnaire.")).font(.system(size: 14)).foregroundStyle(.secondary)
            HStack(spacing: 8) {
                Button(L("Nouvel identifiant")) { model.newItem(.login) }.buttonStyle(PillButton())
                Button(L("Importer…")) { ProfileFooter.openSettings(tab: "import") }.buttonStyle(SoftPillButton(height: 32))
            }
            .padding(.top, 6)
        }
    }

    @ViewBuilder
    private var toChange: some View {
        let n = model.alertIds.count
        if n > 0 {
            HStack(spacing: 12) {
                Circle().fill(Theme.alert).frame(width: 8, height: 8).accessibilityHidden(true)
                Text(n == 1 ? L("1 mot de passe à changer") : L("\(n) mots de passe à changer")).font(.system(size: 14, weight: .medium))
                Button(L("Voir")) { model.go(.sentinel) }.buttonStyle(SoftPillButton()).help(L("Ouvrir la Sentinelle"))
            }
        }
    }

    /// Le remplissage n'est pas activé dans les Réglages Système : dit une fois, jusqu'à ce qu'on le ferme.
    @ViewBuilder
    private var tip: some View {
        if autoFill.available && !autoFill.enabled && !model.home.tipClosed {
            HStack(spacing: 14) {
                Image(systemName: "safari").font(.system(size: 20, weight: .medium))
                VStack(alignment: .leading, spacing: 2) {
                    Text(L("Conseil")).font(.system(size: 12, weight: .medium)).opacity(0.85)
                    Text(L("Active asukey dans Safari et les apps")).font(.system(size: 15, weight: .semibold))
                    Text(L("Tes mots de passe se remplissent sans rien copier.")).font(.system(size: 13)).opacity(0.9)
                }
                .fixedSize(horizontal: false, vertical: true)
                Spacer(minLength: 8)
                Button(L("Activer")) { Task { await autoFill.turnOn() } }.buttonStyle(CardButton())
                Button { model.home.tipClosed = true } label: { Image(systemName: "xmark").font(.system(size: 12, weight: .bold)).frame(width: 28, height: 28).contentShape(Rectangle()) }
                    .buttonStyle(.plain).help(L("Fermer ce conseil")).accessibilityLabel(L("Fermer ce conseil"))
            }
            .foregroundStyle(.white)
            .padding(.horizontal, 18).padding(.vertical, 14)
            .background(RoundedRectangle(cornerRadius: 20, style: .continuous).fill(Theme.idFill))
        }
    }

    // MARK: Champs épinglés

    private func pinned(_ pins: [HomeLayout.Pin]) -> some View {
        let across = columns == 1 ? 2 : max(columns, min(4, pins.count))
        return LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: Self.gap), count: across), spacing: Self.gap) {
            ForEach(Array(pins.enumerated()), id: \.element.id) { at, pin in
                PinCard(pin: pin)
                    .modifier(Reorder(id: pin.id, dragged: $dragged) { from in
                        model.home.pins = Self.moved(from, onto: pin.id, in: model.home.pins, shown: pins.map(\.id))
                    })
                    .modifier(Posed(at: at, on: posed))
            }
        }
    }

    /// `from` prend la place de `onto` parmi les clés affichées ; les autres clés ne bougent pas.
    private static func moved(_ from: String, onto: String, in list: [String], shown: [String]) -> [String] {
        var out = list
        HomeLayout.arrange(&out, swapped(from, onto: onto, shown))
        return out
    }

    private static func swapped(_ from: String, onto: String, _ shown: [String]) -> [String] {
        guard let a = shown.firstIndex(of: from), let b = shown.firstIndex(of: onto) else { return shown }
        var out = shown
        out.remove(at: a)
        out.insert(from, at: b)
        return out
    }

    // MARK: Cartes

    static func title(_ s: HomeLayout.Section) -> String {
        switch s {
        case .pinned: return L("Champs épinglés")
        case .favorites: return L("Favoris")
        case .recent: return L("Récents")
        case .frequent: return L("Souvent utilisés")
        case .created: return L("Créés récemment")
        }
    }

    static func symbol(_ s: HomeLayout.Section) -> String {
        switch s {
        case .pinned: return "pin.fill"
        case .favorites: return "star.fill"
        case .recent: return "clock.fill"
        case .frequent: return "chart.bar.fill"
        case .created: return "plus"
        }
    }

    private func card(_ section: HomeLayout.Section) -> some View {
        let list = items(section), folded = model.home.folded.contains(section)
        let shape = RoundedRectangle(cornerRadius: 20, style: .continuous)
        return VStack(alignment: .leading, spacing: 0) {
            Button { withAnimation(Motion.move) { HomeLayout.flip(&model.home.folded, section) } } label: {
                HStack(spacing: 12) {
                    Image(systemName: Self.symbol(section)).font(.system(size: 14, weight: .bold))
                        .foregroundStyle(section == .favorites ? Theme.sparkInk : .white)
                        .frame(width: 32, height: 32)
                        .background(Circle().fill(section == .favorites ? Theme.spark : Theme.accent))
                    Text(Self.title(section)).font(.system(size: 16, weight: .semibold))
                    Spacer(minLength: 0)
                    Image(systemName: "chevron.down").font(.system(size: 11, weight: .bold)).foregroundStyle(.secondary).rotationEffect(.degrees(folded ? -90 : 0))
                }
                .padding(.horizontal, 14).frame(height: 56)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel(Self.title(section)).accessibilityValue(folded ? L("replié") : L("déplié"))
            if !folded {
                VStack(spacing: 0) {
                    ForEach(list) { item in
                        let row = HomeRow(item: item, issue: model.issues[item.id]) { model.openFromHome(item.id) }.contextMenu { ItemMenu(item: item) }
                        if section == .favorites {
                            row.modifier(Reorder(id: item.id, dragged: $dragged) { from in
                                model.home.arrangeFavorites(model.items, Self.swapped(from, onto: item.id, list.map(\.id)))
                            })
                        } else { row }
                    }
                }
                .padding(.horizontal, 6).padding(.bottom, 6)
                .transition(.opacity)
            }
        }
        .background(shape.fill(Theme.accent.opacity(0.07)))
        .overlay(shape.strokeBorder(Theme.accent.opacity(0.2), lineWidth: 1).allowsHitTesting(false))
        .clipShape(shape)
    }
}

/// Bouton blanc posé sur une carte de couleur.
private struct CardButton: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label.font(.system(size: 13, weight: .semibold)).foregroundStyle(Theme.idFill).lineLimit(1).fixedSize()
            .padding(.horizontal, 16).frame(height: 32).background(Capsule().fill(.white))
            .opacity(configuration.isPressed ? 0.8 : 1).contentShape(Capsule())
    }
}

/// Arrivée d'un bloc de l'accueil, un temps après le précédent.
private struct Posed: ViewModifier {
    let at: Int
    let on: Bool
    func body(content: Content) -> some View {
        content.opacity(on ? 1 : 0).offset(y: on ? 0 : 20)
            .animation(Motion.reduced ? nil : .timingCurve(0.1, 0.9, 0.2, 1, duration: 0.36 * Motion.pace).delay(Double(min(at, 10)) * 0.055), value: on)
    }
}

/// Ranger en glissant : l'élément tiré prend la place de celui qu'il survole.
private struct Reorder: ViewModifier {
    let id: String
    @Binding var dragged: String?
    let place: (String) -> Void

    func body(content: Content) -> some View {
        content
            .onDrag {
                dragged = id
                return NSItemProvider(object: "asukey" as NSString) // rien du coffre ne part avec le glissement
            }
            .onDrop(of: [.text], delegate: Target(id: id, dragged: $dragged, place: place))
    }

    private struct Target: DropDelegate {
        let id: String
        @Binding var dragged: String?
        let place: (String) -> Void

        func validateDrop(info: DropInfo) -> Bool { dragged != nil }
        func dropEntered(info: DropInfo) {
            guard let from = dragged, from != id else { return }
            place(from)
        }
        func dropUpdated(info: DropInfo) -> DropProposal? { DropProposal(operation: .move) }
        func performDrop(info: DropInfo) -> Bool { dragged = nil; return true }
    }
}

/// Champ épinglé : une carte pleine, copiée d'un clic. Un code 2FA montre son temps restant en jaune.
private struct PinCard: View {
    @EnvironmentObject var model: AppModel
    let pin: HomeLayout.Pin
    @State private var hover = false

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: 20, style: .continuous)
        let name = pin.item.title.isEmpty ? pin.item.category.label : pin.item.title
        let label = pin.totp ? L("Code à usage unique") : pin.label.prefix(1).uppercased() + pin.label.dropFirst()
        ZStack(alignment: .bottomLeading) {
            VStack(alignment: .leading, spacing: 10) {
                HStack(spacing: 9) {
                    ItemIcon(item: pin.item, size: 24)
                    Text(name).font(.system(size: 13.5, weight: .semibold)).lineLimit(1)
                }
                HStack(alignment: .bottom, spacing: 6) {
                    VStack(alignment: .leading, spacing: 2) {
                        Text(label).font(.system(size: 12)).opacity(0.85).lineLimit(1)
                        value
                    }
                    Spacer(minLength: 0)
                    Group {
                        if let mark = model.copied, mark.key == pin.id { CopyMark(mark: mark, tint: .white) }
                        else { Image(systemName: "doc.on.doc").font(.system(size: 13, weight: .medium)).opacity(hover ? 1 : 0.75) }
                    }
                    .frame(width: 26, height: 26)
                }
            }
            .padding(.horizontal, 16).padding(.top, 14).padding(.bottom, 14)
            if pin.totp { remaining }
        }
        .foregroundStyle(.white)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(shape.fill(hover ? Theme.pinHover : Theme.pinFill))
        .clipShape(shape)
        .contentShape(shape)
        .background(Button(action: copy) { Color.clear }.buttonStyle(.plain).accessibilityHidden(true))
        .onHover { inside in withAnimation(.easeOut(duration: 0.12)) { hover = inside } }
        .onTapGesture(perform: copy)
        .help(L("Copier. Glisse la carte pour la ranger ailleurs."))
        .contextMenu {
            Button(L("Copier"), systemImage: "doc.on.doc", action: copy)
            Button(L("Ouvrir la fiche"), systemImage: "arrow.up.right") { model.openFromHome(pin.item.id) }
            Divider()
            Button(L("Retirer de l'accueil"), systemImage: "pin.slash") { withAnimation(Motion.move) { HomeLayout.flip(&model.home.pins, pin.id) } }
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("\(name), \(label)")
        .accessibilityHint(L("Appuie pour copier"))
        .accessibilityAddTraits(.isButton)
        .accessibilityAction { copy() }
    }

    @ViewBuilder
    private var value: some View {
        if pin.totp {
            TimelineView(.periodic(from: .now, by: 1)) { ctx in
                let code = (try? Totp.code(pin.value, at: ctx.date).code).map(TotpRow.spaced) ?? L("Clé illisible")
                Text(code).font(.system(size: 20, weight: .semibold)).monospacedDigit().lineLimit(1).modifier(RollingDigits(value: code))
            }
        } else {
            Text(pin.secret ? String(repeating: "•", count: 10) : pin.value).font(.system(size: 17, weight: .semibold)).lineLimit(1).truncationMode(.middle)
        }
    }

    private var remaining: some View {
        let period = CGFloat((try? Totp.parse(pin.value).period) ?? 30)
        return TimelineView(.periodic(from: .now, by: 1)) { ctx in
            let left = (try? Totp.code(pin.value, at: ctx.date).secondsLeft) ?? 0
            GeometryReader { g in
                Rectangle().fill(Theme.spark).frame(width: g.size.width * min(1, CGFloat(left) / period))
                    .animation(Motion.reduced ? nil : .linear(duration: 1), value: left)
            }
            .frame(height: 4)
        }
        .accessibilityHidden(true)
    }

    private func copy() {
        if pin.totp {
            if let code = try? Totp.code(pin.value).code { model.copy(code, secret: true, what: L("Code copié"), mark: pin.id) }
        } else {
            model.copy(pin.value, secret: pin.secret, what: L("\(pin.label.prefix(1).uppercased() + String(pin.label.dropFirst())) copié"), mark: pin.id)
        }
    }
}

private struct HomeRow: View {
    let item: Item
    let issue: ListIssue?
    let open: () -> Void
    @State private var hover = false

    var body: some View {
        HStack(spacing: 12) {
            ItemIcon(item: item, size: 36)
            VStack(alignment: .leading, spacing: 1) {
                Text(item.title.isEmpty ? item.category.label : item.title).font(.system(size: 14.5, weight: .medium)).lineLimit(1)
                Text(item.subtitle).font(.system(size: 12)).foregroundStyle(.secondary).lineLimit(1)
            }
            Spacer(minLength: 0)
            if let issue { Circle().fill(issue.color).frame(width: 7, height: 7).help(issue.word).accessibilityLabel(issue.word) }
        }
        .padding(.horizontal, 10).frame(height: 54)
        .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(Color.primary.opacity(hover ? 0.05 : 0)))
        .contentShape(Rectangle())
        .background(Button(action: open) { Color.clear }.buttonStyle(.plain).accessibilityHidden(true))
        .onHover { hover = $0 }
        .onTapGesture(perform: open)
        .accessibilityElement(children: .combine)
        .accessibilityAddTraits(.isButton)
        .accessibilityAction { open() }
    }
}

/// « Personnaliser l'accueil » : rubriques affichées, leur ordre, et les champs épinglés.
struct HomeSettings: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss

    var body: some View {
        let pins = model.home.pinned(model.items)
        SheetLayout(title: L("Personnaliser l'accueil"), detail: L("Rubriques affichées, et dans quel ordre.")) {
            ScrollView {
                VStack(alignment: .leading, spacing: 0) {
                    ForEach(Array(model.home.order.enumerated()), id: \.element) { at, section in
                        HStack(spacing: 6) {
                            Toggle(isOn: Binding(get: { !model.home.hidden.contains(section) }, set: { _ in HomeLayout.flip(&model.home.hidden, section) })) {
                                Label(HomeView.title(section), systemImage: HomeView.symbol(section)).frame(maxWidth: .infinity, alignment: .leading)
                            }
                            .toggleStyle(.switch)
                            IconButton("chevron.up", L("Monter \(HomeView.title(section))")) { withAnimation(Motion.move) { _ = HomeLayout.move(&model.home.order, section, by: -1) } }.disabled(at == 0)
                            IconButton("chevron.down", L("Descendre \(HomeView.title(section))")) { withAnimation(Motion.move) { _ = HomeLayout.move(&model.home.order, section, by: 1) } }
                                .disabled(at == model.home.order.count - 1)
                        }
                        .frame(height: 40)
                        CardDivider(inset: 0)
                    }
                    Text(L("Champs épinglés")).font(.system(size: 14, weight: .semibold)).padding(.top, 18).padding(.bottom, 6).accessibilityAddTraits(.isHeader)
                    if pins.isEmpty {
                        Text(L("Pour copier un champ depuis l'accueil, ouvre une fiche, passe la souris sur le champ et clique sur l'épingle."))
                            .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    }
                    ForEach(Array(pins.enumerated()), id: \.element.id) { at, pin in
                        HStack(spacing: 10) {
                            ItemIcon(item: pin.item, size: 26)
                            VStack(alignment: .leading, spacing: 0) {
                                Text(pin.item.title).lineLimit(1)
                                Text(pin.label).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                            }
                            Spacer(minLength: 0)
                            IconButton("chevron.up", L("Monter")) { swap(pins, at, -1) }.disabled(at == 0)
                            IconButton("chevron.down", L("Descendre")) { swap(pins, at, 1) }.disabled(at == pins.count - 1)
                            IconButton("pin.slash", L("Retirer de l'accueil")) { withAnimation(Motion.move) { HomeLayout.flip(&model.home.pins, pin.id) } }
                        }
                        .frame(height: 44)
                    }
                }
                .padding(.trailing, 4)
            }
            // Hauteur donnée : une feuille prendrait sinon la plus petite, et la liste disparaîtrait.
            .frame(height: min(440, CGFloat(model.home.order.count) * 41 + 48 + max(44, CGFloat(pins.count) * 44)))
            .tint(Theme.control)
        } actions: {
            Button(L("Oublier les éléments ouverts récemment")) { withAnimation(Motion.move) { model.home.forgetViewed() } }
                .disabled(model.home.recentItems.isEmpty && model.home.usage.isEmpty)
            Spacer()
            Button(L("Terminer")) { dismiss() }.buttonStyle(PillButton()).keyboardShortcut(.defaultAction)
        }
    }

    private func swap(_ pins: [HomeLayout.Pin], _ at: Int, _ by: Int) {
        var ids = pins.map(\.id)
        guard ids.indices.contains(at + by) else { return }
        ids.swapAt(at, at + by)
        withAnimation(Motion.move) { HomeLayout.arrange(&model.home.pins, ids) }
    }
}
