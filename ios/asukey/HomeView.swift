import CoffreKit
import SwiftUI

/// Rubriques de l'accueil, à afficher, masquer et réordonner.
enum HomeSection: String, CaseIterable, Identifiable {
    case pinned, favorites, recent, frequent, vaults, created
    var id: String { rawValue }

    var title: String {
        switch self {
        case .pinned: return L("Champs épinglés")
        case .favorites: return L("Favoris")
        case .recent: return L("Récents")
        case .frequent: return L("Souvent utilisés")
        case .vaults: return L("Coffres")
        case .created: return L("Créés récemment")
        }
    }

    var symbol: String {
        switch self {
        case .pinned: return "pin"
        case .favorites: return "star.fill"
        case .recent: return "clock"
        case .frequent: return "arrow.right"
        case .vaults: return "lock"
        case .created: return "plus"
        }
    }

    /// Couleurs de sa pastille : le fond, puis le dessin.
    var tint: (fill: Color, ink: Color) {
        switch self {
        case .pinned, .created: return (Theme.inset, Theme.quiet)
        case .favorites: return (Theme.dynamic(light: 0xFFE9B0, dark: 0x4A3A10), Theme.dynamic(light: 0x8A5A00, dark: 0xFFD15C))
        case .recent: return (Theme.dynamic(light: 0xE6E0FF, dark: 0x332A5C), Theme.dynamic(light: 0x5B3BE0, dark: 0xB7A7FF))
        case .frequent: return (Theme.dynamic(light: 0xD3F3DF, dark: 0x153E27), Theme.dynamic(light: 0x14703A, dark: 0x74DB9C))
        case .vaults: return (Theme.dynamic(light: 0xDCEBFF, dark: 0x17335A), Theme.dynamic(light: 0x0565D6, dark: 0x7DB8FF))
        }
    }

    /// Rubriques écrites en toutes lettres. « handy » (avant la 1.0.1) réunissait les favoris et les récents.
    static func read(_ raw: String) -> [HomeSection] {
        raw.split(separator: ",").flatMap { word -> [HomeSection] in
            word == "handy" ? [.favorites, .recent] : HomeSection(rawValue: String(word)).map { [$0] } ?? []
        }
    }
}

/// Ordre des rubriques de l'accueil, celles qui sont masquées et celles qui sont repliées, gardés sur cet appareil.
struct HomeChoices: DynamicProperty {
    private static let unset = "?"
    @AppStorage("homeOrder4") private var oldOrder = ""
    @AppStorage("homeHidden4") private var oldHidden = "created"
    @AppStorage("homeOrder5") private var orderRaw = HomeChoices.unset
    @AppStorage("homeHidden5") private var hiddenRaw = HomeChoices.unset
    @AppStorage("homeFolded") private var foldedRaw = "frequent"

    var order: [HomeSection] {
        get {
            var list = HomeSection.read(orderRaw == Self.unset ? oldOrder : orderRaw)
            for s in HomeSection.allCases where !list.contains(s) { list.append(s) }   // rubrique ajoutée plus tard
            return list
        }
        nonmutating set { orderRaw = newValue.map(\.rawValue).joined(separator: ",") }
    }

    var hidden: Set<HomeSection> {
        get { Set(HomeSection.read(hiddenRaw == Self.unset ? oldHidden : hiddenRaw)) }
        nonmutating set { hiddenRaw = newValue.map(\.rawValue).sorted().joined(separator: ",") }
    }

    var folded: Set<HomeSection> {
        get { Set(HomeSection.read(foldedRaw)) }
        nonmutating set { foldedRaw = newValue.map(\.rawValue).sorted().joined(separator: ",") }
    }

    var visible: [HomeSection] { order.filter { !hidden.contains($0) } }
}

// MARK: Accueil

/// Accueil : ce qui est à changer, les champs épinglés, puis une carte par rubrique, à replier d'un toucher. Sur iPad, il prend toute la
/// largeur à côté de la barre latérale, où sont déjà les coffres.
struct HomeView: View {
    @EnvironmentObject var model: AppModel
    private var layout = HomeChoices()
    @State private var customize = false
    @State private var width: CGFloat = 0
    /// Le remplissage n'est pas activé dans iOS.
    @State private var tip = false
    @AppStorage(AutoFillTip.closedKey) private var tipClosed = false
    @Environment(\.scenePhase) private var scenePhase
    #if CAPTURES
    @State private var position = ScrollPosition()
    #endif

    /// Éléments par ligne.
    private var columns: Int { width < 600 ? 1 : width < 860 ? 2 : 3 }

    var body: some View {
        let empty = model.count(.all) == 0 && model.count(.archive) == 0
        let sections = empty ? [] : layout.visible.filter(hasContent)
        ScrollView {
            VStack(spacing: 14) {
                if model.offline || model.pendingSave { SyncBanner() }
                if model.sidebar { title } else if Suki.available { SukiBar() } else { ToChange() }
                if empty {
                    ContentUnavailableView {
                        Label(L("Ton coffre est vide"), systemImage: "tray")
                    } description: {
                        Text(L("Ajoute un identifiant, une carte bancaire, une note… avec le bouton +."))
                    }
                    .padding(.top, 40)
                } else {
                    ForEach(sections) { section in
                        if section == .pinned { PinnedCards(width: width) } else { card(section) }
                    }
                    if sections.isEmpty {
                        Text(L("Tes favoris et les éléments que tu ouvres apparaîtront ici.")).font(.subheadline).foregroundStyle(Theme.quiet)
                            .frame(maxWidth: .infinity, alignment: .leading)
                    }
                    let bottom = columns > 1 ? AnyLayout(HStackLayout(alignment: .top, spacing: 14)) : AnyLayout(VStackLayout(spacing: 14))
                    bottom {
                        if tip && !tipClosed { AutoFillTip { Task { await checkAutoFill() } } }
                        Button { customize = true } label: { Label(L("Personnaliser l'accueil"), systemImage: "pencil").foregroundStyle(Theme.accent) }
                            .buttonStyle(AnswerButton())
                            .frame(maxWidth: columns > 1 ? 340 : .infinity)
                    }
                }
            }
            .frame(maxWidth: .infinity)
            .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { width = $0 }
            .padding(.horizontal, 20).padding(.top, 4)
        }
        .contentMargins(.bottom, 32, for: .scrollContent)
        #if CAPTURES
        .scrollPosition($position)
        .onReceive(NotificationCenter.default.publisher(for: Captures.bottom)) { if $0.object as? Bool == true { position.scrollTo(edge: .bottom) } else { position.scrollTo(edge: .top) } }
        #endif
        .background(Theme.page)
        .onGeometryChange(for: CGFloat.self) { $0.frame(in: .global).minY } action: { model.homeTop = $0 }
        .navigationTitle(L("Accueil"))
        .toolbar(removing: model.sidebar ? .title : nil)   // sur iPad, il est dans la page
        .toolbarTitleDisplayMode(model.sidebar ? .inline : .large)
        .refreshable { await model.sync(quiet: false, fetch: true) }
        .sheet(isPresented: $customize) { CustomizeHomeView().environmentObject(model) }
        // Au retour des Réglages d'iOS aussi : activé là-bas, le conseil n'a plus lieu d'être.
        .task(id: scenePhase) { await checkAutoFill() }
    }

    private func checkAutoFill() async {
        #if AUTOFILL
        tip = await !model.autoFillEnabled()
        #endif
    }

    /// Sur iPad : le titre et ce qui est à changer sur une même ligne, si elle est assez large.
    private var title: some View {
        let line = width > 620 ? AnyLayout(HStackLayout(alignment: .bottom, spacing: 24)) : AnyLayout(VStackLayout(alignment: .leading, spacing: 10))
        return line {
            Text(L("Accueil")).font(.largeTitle.weight(.bold)).accessibilityAddTraits(.isHeader)
                .frame(maxWidth: .infinity, minHeight: Suki.available ? SukiBar.height : 52, alignment: .leading)
            Group { if Suki.available { SukiBar() } else { ToChange() } }.frame(maxWidth: width > 620 ? 400 : .infinity)
        }
    }

    // MARK: Rubriques

    private func hasContent(_ section: HomeSection) -> Bool {
        switch section {
        case .pinned: return !model.pinnedFields.isEmpty
        case .vaults: return !model.sidebar && (model.vault?.vaults.count ?? 0) > 1
        default: return !items(section).isEmpty
        }
    }

    private func items(_ section: HomeSection) -> [Item] {
        let list: [Item]
        switch section {
        case .favorites: list = model.homeFavorites
        case .recent: list = model.recentItems
        case .frequent: list = model.frequentItems
        case .created: list = model.list(for: .all).sorted { $0.created > $1.created }
        case .pinned, .vaults: list = []
        }
        return Array(list.prefix(columns > 1 ? 6 : section == .favorites ? 6 : 4))
    }

    private func card(_ section: HomeSection) -> some View {
        let open = !layout.folded.contains(section)
        return VStack(spacing: 0) {
            header(section, open: open)
            if open {
                Group { if section == .vaults { vaults } else { grid(items(section), favorites: section == .favorites) } }
                    .transition(.opacity)
            }
        }
        .card()
        .clipped()
    }

    private func header(_ section: HomeSection, open: Bool) -> some View {
        HStack(spacing: 0) {
            Button { fold(section) } label: {
                HStack(spacing: 12) {
                    Circle().fill(section.tint.fill).frame(width: 32, height: 32)
                        .overlay { Image(systemName: section.symbol).font(.system(size: 14, weight: .semibold)).foregroundStyle(section.tint.ink) }
                    Text(section.title).font(.headline)
                    Spacer(minLength: 8)
                }
                .padding(.leading, 16).frame(minHeight: 56).contentShape(Rectangle())
            }
            .accessibilityAddTraits(.isHeader)
            .accessibilityValue(open ? L("déplié") : L("replié"))
            if section == .favorites {
                Menu {
                    Button(L("Voir tous les favoris"), systemImage: "star") { model.open(filter: .favorites) }
                    Button(L("Personnaliser l'accueil"), systemImage: "pencil") { customize = true }
                } label: {
                    Image(systemName: "ellipsis").font(.footnote.weight(.bold)).foregroundStyle(Theme.quiet)
                        .frame(width: 28, height: 28).background(Circle().fill(Theme.inset))
                        .frame(width: 44, height: 44).contentShape(Rectangle())
                }
                .accessibilityLabel(L("Options des favoris"))
            }
            Button { fold(section) } label: {
                Image(systemName: "chevron.down").font(.subheadline.weight(.bold)).foregroundStyle(Theme.accent)
                    .rotationEffect(.degrees(open ? 0 : -90))
                    .frame(width: 44, height: 44).contentShape(Rectangle())
            }
            .accessibilityHidden(true)
        }
        .buttonStyle(.plain)
        .padding(.trailing, 6)
    }

    private func fold(_ section: HomeSection) {
        withAnimation(Motion.pop) { layout.folded.formSymmetricDifference([section]) }
    }

    private func grid(_ items: [Item], favorites: Bool) -> some View {
        LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 12), count: columns), spacing: 0) {
            ForEach(items) { item in
                ItemOpener(id: item.id) {
                    HStack(spacing: 8) {
                        ItemRow(item: item)
                        Spacer(minLength: 0)
                        if columns == 1 { Image(systemName: "chevron.right").font(.footnote.weight(.semibold)).foregroundStyle(Theme.quiet.opacity(0.7)) }
                    }
                    .frame(minHeight: 60).contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .overlay(alignment: .bottom) {
                    if columns == 1 && item.id != items.last?.id { Rectangle().fill(Theme.hairline).frame(height: 1).padding(.leading, 54) }
                }
                .background { OpenRowTint(id: item.id).padding(.horizontal, -16) }
                .contextMenu { ItemMenu(item: item) }
                .modifier(Rearranging(key: item.id, on: favorites) { model.moveFavorite($0, onto: item.id) })
            }
        }
        .padding(.horizontal, 16).padding(.bottom, 6)
    }

    private var vaults: some View {
        LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 8), count: max(2, columns + 1)), spacing: 8) {
            ForEach(model.vault?.vaults ?? []) { ref in
                NavigationLink(value: Route.filter(.vault(ref.id))) {
                    HStack(spacing: 11) {
                        Group {
                            if Vault.vaultIcons.contains(ref.icon) { Image(systemName: Theme.vaultSymbol(ref.icon)) }
                            else { Text(ref.name.first(where: \.isLetter).map { String($0).uppercased() } ?? "•").font(.system(.title3, design: .rounded, weight: .bold)) }
                        }
                        .frame(width: 24)
                        .accessibilityHidden(true)
                        Text(ref.name).lineLimit(2).multilineTextAlignment(.leading).minimumScaleFactor(0.8)
                        Spacer(minLength: 0)
                        if let fault = model.fault(ref) { Image(systemName: "exclamationmark.triangle.fill").accessibilityLabel(fault) }
                    }
                    .font(.body.weight(.semibold))
                    .foregroundStyle(Theme.ink(on: ref.color))
                    .padding(.horizontal, 14).frame(maxWidth: .infinity, minHeight: 64)
                    .background(Theme.hex(ref.color), in: .rect(cornerRadius: 18, style: .continuous))
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
            }
        }
        .padding(.horizontal, 12).padding(.bottom, 12)
    }
}

/// « 3 mots de passe à changer », et de quoi y aller ; un changement commencé passe devant. Rien quand tout va bien.
private struct ToChange: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        let n = model.alertIds.count, started = SukiBar.resume(model)
        if started != nil || n > 0 {
            Button { if let started { model.passwordChange = PasswordChangeRequest(itemId: started.id) } else { model.tab = .sentinel } } label: {
                HStack(spacing: 12) {
                    Circle().fill(started == nil ? Theme.alert : Theme.waiting).frame(width: 9, height: 9).accessibilityHidden(true)
                    VStack(alignment: .leading, spacing: 1) {
                        Text(started == nil ? N(n, "\(n) mot de passe à changer", "\(n) mots de passe à changer") : L("Changement commencé")).font(.body.weight(.semibold))
                        if let started { Text(started.title).font(.footnote).foregroundStyle(Theme.quiet).lineLimit(1) }
                    }
                    Spacer(minLength: 8)
                    Text(started == nil ? L("Voir") : L("Reprendre")).font(.subheadline.weight(.semibold)).foregroundStyle(Theme.accent)
                        .padding(.horizontal, 16).frame(minHeight: 34).background(Capsule().fill(Color.primary.opacity(0.07)))
                }
                .multilineTextAlignment(.leading)
                .padding(.leading, 18).padding(.trailing, 9).padding(.vertical, 9)
                .background(Capsule().fill(Theme.tile))
                .contentShape(Capsule())
            }
            .buttonStyle(.plain)
            .accessibilityElement(children: .combine)
            .accessibilityHint(started == nil ? L("Ouvre la Sentinelle") : L("Reprend le changement de mot de passe"))
        }
    }
}

/// Ranger à la main : garder le doigt sur une carte ou une ligne, puis la glisser à la place d'une autre.
private struct Rearranging: ViewModifier {
    let key: String
    let on: Bool
    let drop: (String) -> Void
    @State private var over = false

    func body(content: Content) -> some View {
        if on {
            content
                .draggable(key)
                .dropDestination(for: String.self) { keys, _ in
                    guard let moved = keys.first, moved != key else { return false }
                    drop(moved)
                    return true
                } isTargeted: { over = $0 }
                .opacity(over ? 0.55 : 1)
                .animation(Motion.pop, value: over)
        } else { content }
    }
}

// MARK: Champs épinglés

/// Les champs épinglés, côte à côte : ils défilent s'ils ne tiennent pas.
private struct PinnedCards: View {
    @EnvironmentObject var model: AppModel
    let width: CGFloat

    var body: some View {
        let fields = model.pinnedFields, n = CGFloat(fields.count)
        let share = (width - 10 * (n - 1)) / max(1, n)
        ScrollView(.horizontal) {
            HStack(spacing: 10) {
                ForEach(fields) { f in
                    PinnedFieldCard(item: f.item, field: f.field, label: f.label, secret: f.secret)
                        .frame(width: max(158, min(share, 300)))
                        .modifier(Rearranging(key: f.key, on: fields.count > 1) { model.movePin($0, onto: f.key) })
                }
            }
        }
        .scrollIndicators(.hidden)
        .scrollBounceBehavior(.basedOnSize, axes: .horizontal)
        .contentMargins(.horizontal, 20, for: .scrollContent)
        .padding(.horizontal, -20)   // les cartes glissent jusqu'au bord de l'écran
    }
}

/// Champ épinglé, en bleu : un toucher copie la valeur. Une ligne jaune montre le temps restant d'un code 2FA.
private struct PinnedFieldCard: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    let field: String
    let label: String
    let secret: Bool

    var body: some View {
        let raw = model.value(item, field)
        let isTotp = field == "totp" || item.custom.first { $0.id == field }?.type == "totp"
        TimelineView(.periodic(from: .now, by: isTotp ? 1 : 3600)) { ctx in
            let now = isTotp ? try? Totp.code(raw, at: ctx.date) : nil
            let code = now?.code
            Button { copy(code ?? raw) } label: {
                VStack(alignment: .leading, spacing: 9) {
                    HStack(spacing: 8) {
                        ItemIcon(item: item, size: 24)
                        Text(item.title).font(.subheadline.weight(.semibold))
                    }
                    HStack(alignment: .bottom, spacing: 6) {
                        VStack(alignment: .leading, spacing: 3) {
                            Text(isTotp && label.hasPrefix(L("Code 2FA")) ? L("Code 2FA") : Theme.capitalized(label)).font(.caption.weight(.medium)).opacity(0.88)
                            ZStack(alignment: .leading) {
                                Text("0").font(.title3.weight(.semibold)).hidden()   // toutes les cartes ont la hauteur d'un code
                                if let code { Text(model.hidesSecrets ? "••• •••" : Theme.spaced(code)).modifier(RollingDigits(value: code)) }
                                else if isTotp { Text(L("Clé illisible")) }
                                else if item.category == .card && field == "number" { Text(item.subtitle) }   // les quatre derniers chiffres
                                else if secret { Text("••••••••••") }
                                else { Text(raw) }
                            }
                            .font(code != nil ? .title3.weight(.semibold).monospacedDigit() : .body.weight(.semibold))
                        }
                        Spacer(minLength: 0)
                        CopyHint(key: model.pinKey(item.id, field), tint: .white.opacity(0.85), done: .white).font(.footnote).padding(.trailing, -6)
                    }
                }
                .lineLimit(1)
                .foregroundStyle(.white)
                .padding(14)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(Theme.pinFill)
                .overlay(alignment: .bottomLeading) { if let now { remaining(now.secondsLeft, of: (try? Totp.parse(raw).period) ?? 30) } }
                .clipShape(.rect(cornerRadius: 20, style: .continuous))
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L("Copier \(label) de \(item.title)"))
            .contextMenu {
                Button(L("Copier"), systemImage: "doc.on.doc") { copy(code ?? raw) }
                if !model.hidesSecrets || (!secret && code == nil) {
                    Button(L("Afficher en grand"), systemImage: "textformat.size") {
                        model.largeType = .init(label: "\(Theme.capitalized(label)) · \(item.title)", value: code ?? raw)
                    }
                }
                Button(L("Retirer de l'accueil"), systemImage: "pin.slash", role: .destructive) { model.togglePin(item.id, field) }
            }
        }
    }

    private func remaining(_ left: Int, of period: Int) -> some View {
        Rectangle().fill(Theme.spark).frame(height: 4)
            .scaleEffect(x: min(1, CGFloat(left) / CGFloat(max(1, period))), anchor: .leading)
            .animation(Motion.reduced ? nil : .linear(duration: 1), value: left)
            .accessibilityHidden(true)
    }

    private func copy(_ v: String) { model.copy(v, secret: secret, what: L("\(Theme.capitalized(label)) copié"), mark: model.pinKey(item.id, field)) }
}

// MARK: Conseil

/// Le seul conseil de l'accueil : activer le remplissage dans Safari et les apps, tant que ce n'est pas fait. Fermé, il ne revient pas.
private struct AutoFillTip: View {
    @EnvironmentObject var model: AppModel
    static let closedKey = "autoFillTipClosed"
    @SukiMode private var suki
    @AppStorage(AutoFillTip.closedKey) private var closed = false
    /// La demande d'iOS vient d'avoir sa réponse.
    let answered: () -> Void

    var body: some View {
        VStack(alignment: .leading, spacing: 5) {
            Text(suki == Suki.never ? L("Conseil") : L("Le conseil de Suki")).font(.footnote.weight(.semibold))
            Text(L("Remplis tes mots de passe dans Safari")).font(.title3.weight(.bold)).fixedSize(horizontal: false, vertical: true).padding(.trailing, 34)
            Button { turnOn() } label: {
                Text(L("Activer")).font(.subheadline.weight(.semibold)).foregroundStyle(Theme.hex("#3A2AA8"))
                    .padding(.horizontal, 20).frame(minHeight: 44).background(Capsule().fill(.white)).contentShape(Capsule())
            }
            .buttonStyle(.plain)
            .padding(.top, 8)
        }
        .foregroundStyle(.white)
        .padding(18)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(alignment: .bottomTrailing) {
            if suki != Suki.never {
                SukiFace(mood: .happy, width: 116, whole: true)
                    .environment(\.colorScheme, .light)   // noire sur ce fond, en sombre aussi
                    .opacity(model.sukiAway ? 0 : 1)
                    .offset(x: -14, y: 14)
            }
        }
        .background(LinearGradient(colors: [Theme.hex("#2563EB"), Theme.idFill], startPoint: .topLeading, endPoint: .bottomTrailing))
        .clipShape(.rect(cornerRadius: 24, style: .continuous))
        .overlay(alignment: .topTrailing) {
            Button { withAnimation(Motion.pop) { closed = true } } label: {
                Image(systemName: "xmark").font(.subheadline.weight(.bold)).foregroundStyle(.white).frame(width: 44, height: 44).contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .padding(4)
            .accessibilityLabel(L("Ne plus afficher ce conseil"))
        }
    }

    private func turnOn() {
        #if AUTOFILL
        Task { await model.turnOnAutoFill(); answered() }
        #endif
    }
}

// MARK: Personnaliser l'accueil

struct CustomizeHomeView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    private var layout = HomeChoices()
    @State private var order: [HomeSection] = []
    @State private var hidden: Set<HomeSection> = []

    var body: some View {
        NavigationStack {
            List {
                Section {
                    ForEach(order) { s in
                        Button {
                            if hidden.contains(s) { hidden.remove(s) } else { hidden.insert(s) }
                        } label: {
                            HStack(spacing: 12) {
                                Image(systemName: hidden.contains(s) ? "circle" : "checkmark.circle.fill")
                                    .font(.title3)
                                    .foregroundStyle(hidden.contains(s) ? Theme.quiet : Color.primary)
                                SoftIcon(symbol: s.symbol, size: 32)
                                Text(s.title).foregroundStyle(.primary)
                            }
                        }
                        .buttonStyle(.plain)
                    }
                    .onMove { order.move(fromOffsets: $0, toOffset: $1) }
                } header: { Text(L("Rubriques")) } footer: {
                    Text(L("Touche une rubrique pour l'afficher ou la masquer, fais-la glisser pour changer l'ordre."))
                }
                if !model.pinnedFields.isEmpty {
                    Section {
                        ForEach(model.pinnedFields) { f in
                            HStack(spacing: 12) {
                                ItemIcon(item: f.item, size: 28)
                                Text("\(Theme.capitalized(f.label)) · \(f.item.title)").lineLimit(1)
                            }
                        }
                        .onMove { model.movePinned(from: $0, to: $1) }
                        .onDelete { idx in
                            let fields = model.pinnedFields
                            for i in idx { model.togglePin(fields[i].item.id, fields[i].field) }
                        }
                    } header: { Text(L("Champs épinglés")) }
                }
                if model.homeFavorites.count > 1 {
                    Section {
                        ForEach(model.homeFavorites) { item in
                            HStack(spacing: 12) {
                                ItemIcon(item: item, size: 28)
                                Text(item.title).lineLimit(1)
                            }
                        }
                        .onMove { model.moveFavorites(from: $0, to: $1) }
                    } header: { Text(L("Favoris")) } footer: { Text(L("Sur l'accueil aussi : garde le doigt sur un favori ou un champ épinglé, puis glisse-le.")) }
                }
            }
            .environment(\.editMode, .constant(.active))
            .environment(\.onCard, true)
            .navigationTitle(L("Personnaliser l'accueil"))
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button(L("Annuler"), role: .cancel) { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    Button(role: .confirm) { layout.order = order; layout.hidden = hidden; dismiss() } label: { Text(L("OK")).foregroundStyle(.white) }
                        .buttonStyle(.glassProminent).tint(Theme.accentFill)
                }
            }
            .onAppear { order = layout.order; hidden = layout.hidden }
        }
    }
}
