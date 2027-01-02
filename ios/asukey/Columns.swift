import CoffreKit
import SwiftUI

// Un même écran sur trois formats. Étroit (iPhone, iPhone Duo fermé, fenêtre réduite sur iPad) : une pile d'écrans. Large (iPad,
// iPhone Duo ouvert) : la liste à gauche, la fiche à droite. Le chemin est gardé dans `AppModel.paths` : plier, déplier ou
// redimensionner ne perd ni la rubrique ni la fiche ouverte.

/// Place de l'écran : seul, dans la colonne de gauche, ou à droite.
enum Column { case single, list, detail }

extension EnvironmentValues {
    @Entry var column = Column.single
    /// Côté où iPhone Duo dresse les barres à la verticale ; nil quand elles sont en haut et en bas.
    @Entry var barEdge: HorizontalEdge?
}

/// Découpe d'un chemin : les écrans avant la première fiche vont à gauche, la fiche et la suite à droite.
enum ColumnPath {
    static func list(_ path: [Route]) -> [Route] { Array(path.prefix { !$0.isItem }) }
    static func detail(_ path: [Route]) -> [Route] { Array(path.drop { !$0.isItem }) }
}

extension Route {
    var isItem: Bool { if case .item = self { return true } else { return false } }
}

/// Un onglet : sa première page, et la navigation qui convient à la largeur.
struct Columns<Root: View>: View {
    @EnvironmentObject var model: AppModel
    let tab: AppModel.TabID
    @ViewBuilder let root: () -> Root
    /// Change une fois l'appareil replié : la pile créée pendant la pliure perd les boutons de la fiche ouverte (iOS 27.1).
    @State private var folded = 0

    var body: some View {
        Group {
            if model.split { split } else {
                NavigationStack(path: Binding { model.paths[tab] ?? [] } set: { model.paths[tab] = $0 }) { root().itemDestinations(in: .single) }
                    .id(folded)
            }
        }
        .onChange(of: model.split) { _, wide in
            guard !wide, !(model.paths[tab] ?? []).isEmpty else { return }
            Task {
                try? await Task.sleep(for: .seconds(0.6))
                if !model.split { folded += 1 }
            }
        }
    }

    private var split: some View {
        NavigationSplitView(columnVisibility: .constant(.all)) {
            NavigationStack(path: Binding { ColumnPath.list(model.paths[tab] ?? []) } set: {
                model.paths[tab] = $0 + ColumnPath.detail(model.paths[tab] ?? [])
            }) { root().itemDestinations(in: .list) }
                .toolbar(removing: .sidebarToggle)
                .navigationSplitViewColumnWidth(min: 320, ideal: 380, max: 440)
        } detail: {
            DetailColumn(tab: tab)
        }
        .navigationSplitViewStyle(.balanced)
    }
}

/// La colonne de droite : la fiche ouverte dans l'onglet.
struct DetailColumn: View {
    @EnvironmentObject var model: AppModel
    let tab: AppModel.TabID

    var body: some View {
        Group {
            if case .item(let id)? = ColumnPath.detail(model.paths[tab] ?? []).first {
                NavigationStack(path: Binding { Array(ColumnPath.detail(model.paths[tab] ?? []).dropFirst()) } set: { rest in
                    let now = model.paths[tab] ?? []
                    guard ColumnPath.detail(now).first == .item(id) else { return }   // une autre fiche vient de s'ouvrir
                    model.paths[tab] = ColumnPath.list(now) + [.item(id)] + rest
                }) { ItemDetailView(itemId: id).itemDestinations(in: .detail) }
                    .id(id)
            } else {
                NothingOpen()
            }
        }
        .environment(\.column, .detail)
    }
}

/// À droite, tant qu'aucune fiche n'est ouverte.
private struct NothingOpen: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        VStack(spacing: 14) {
            LogoMark(size: 64, bare: true).saturation(0).opacity(0.25).accessibilityHidden(true)
            Text(L("Choisis un élément pour l'afficher ici.")).font(.subheadline).foregroundStyle(Theme.quiet)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Theme.page)
        .contentShape(Rectangle())
        .onTapGesture { withAnimation(Motion.pop) { model.openPill = nil } }
    }
}

/// Ouvre une fiche : l'écran suivant sur iPhone, la colonne de droite sinon, où la ligne ouverte reste teintée.
struct ItemOpener<Row: View>: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.column) private var column
    let id: String
    @ViewBuilder let row: () -> Row

    var body: some View {
        if column != .list || model.selecting {
            NavigationLink(value: Route.item(id)) { row() }
        } else {
            Button { model.openPill = nil; model.open(item: id, in: model.tab) } label: {
                row().frame(maxWidth: .infinity, alignment: .leading).contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityAddTraits(model.openedItem == id ? .isSelected : [])
        }
    }
}

/// Même chose pour une ligne qui porte déjà un bouton : le reste de la ligne ouvre la fiche, sans flèche.
struct OpensItem: ViewModifier {
    @EnvironmentObject var model: AppModel
    @Environment(\.column) private var column
    let id: String

    func body(content: Content) -> some View {
        if column == .list {
            content.contentShape(Rectangle())
                .onTapGesture { model.openPill = nil; model.open(item: id, in: model.tab) }
                .accessibilityAddTraits(.isButton)
        } else {
            content.background { NavigationLink(value: Route.item(id)) { EmptyView() }.opacity(0) }
        }
    }
}

/// Fond d'une ligne de liste : rien, ou une teinte quand sa fiche est ouverte à droite.
struct OpenRowTint: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.column) private var column
    let id: String

    var body: some View {
        RoundedRectangle(cornerRadius: 22, style: .continuous)
            .fill(Color.primary.opacity(column == .list && !model.selecting && model.openedItem == id ? 0.07 : 0))
            .padding(.horizontal, 8)
    }
}

extension AppModel {
    /// Fiche ouverte dans l'onglet affiché.
    var openedItem: String? {
        if case .item(let id)? = ColumnPath.detail(paths[tab] ?? []).first { return id }
        return nil
    }

    /// Affiche une fiche dans un onglet, sans quitter la rubrique ouverte à gauche ; `alone` : comme si on arrivait dans l'onglet.
    func open(item id: String, in tab: TabID, alone: Bool = false) {
        let now = alone ? [] : paths[tab] ?? []
        paths[tab] = (split ? ColumnPath.list(now) : now) + [.item(id)]
    }

    /// Ouvre une rubrique depuis une fiche : à gauche si la fiche reste à droite.
    func open(filter: Filter) {
        let now = paths[tab] ?? []
        if sidebar {   // la rubrique est dans la barre latérale : on y va, sans fermer la fiche
            paths[.items] = [.filter(filter)] + ColumnPath.detail(now)
            tab = .items
            return
        }
        paths[tab] = split ? [.filter(filter)] + ColumnPath.detail(now) : now + [.filter(filter)]
    }

    /// La colonne de gauche montre déjà le visage de Suki (accueil ou Sentinelle) : la fiche de droite n'en ajoute pas un.
    /// Sur iPad, l'accueil prend toute la largeur et la fiche s'ouvre à sa place.
    var sukiInList: Bool {
        guard split, !(sidebar && tab == .home) else { return false }
        let last = ColumnPath.list(paths[tab] ?? []).last
        return last == .sentinel || last == nil && (tab == .home || tab == .sentinel)
    }
}

/// Dit aux écrans si iPhone Duo dresse les barres sur le côté. `toolbarVerticalEdge` n'existe qu'à partir du SDK 27.1.
private struct BarEdgeReader: ViewModifier {
    func body(content: Content) -> some View {
        #if compiler(>=6.4)
        if #available(iOS 27.1, *) { content.modifier(DuoBarEdge()) } else { content }
        #else
        content
        #endif
    }
}

#if compiler(>=6.4)
@available(iOS 27.1, *)
private struct DuoBarEdge: ViewModifier {
    @Environment(\.toolbarVerticalEdge) private var edge
    func body(content: Content) -> some View { content.environment(\.barEdge, edge) }
}
#endif

extension View {
    func readsBarEdge() -> some View { modifier(BarEdgeReader()) }
}

/// Bouton de barre écrit en toutes lettres ; une barre verticale n'accepte que des icônes.
struct BarButton: View {
    let title: String
    let symbol: String
    let action: () -> Void

    var body: some View { Face(title: title, symbol: symbol, action: action).readsBarEdge() }

    private struct Face: View {
        @Environment(\.barEdge) private var edge
        let title: String
        let symbol: String
        let action: () -> Void

        var body: some View {
            if edge == nil { Button(title, action: action) } else { Button(title, systemImage: symbol, action: action) }
        }
    }
}

// MARK: - Pliure d'iPhone Duo

/// À demi plié, le contenu tient d'un seul côté de la pliure : à gauche en livre, en haut posé sur une table. À plat, fermé ou sur
/// un autre appareil, il garde tout l'écran.
struct FoldAware<Content: View>: View {
    @ViewBuilder let content: () -> Content

    var body: some View {
        #if compiler(>=6.4)
        if #available(iOS 27.1, *) { FoldReader(content: content) } else { content() }
        #else
        content()
        #endif
    }
}

#if compiler(>=6.4)
@available(iOS 27.1, *)
private struct FoldReader<Content: View>: View {
    let content: () -> Content

    var body: some View {
        GeometryReader { g in
            let room = Self.room(g.size, g.reservedRegions(kind: .division).first?.frame)
            content().frame(width: room.width, height: room.height)
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
                .animation(Motion.reduced ? nil : .easeInOut(duration: 0.3), value: room)
        }
    }

    private static func room(_ size: CGSize, _ fold: CGRect?) -> CGSize {
        guard let fold, !fold.isEmpty else { return size }
        if fold.height > fold.width { return fold.minX > 240 ? CGSize(width: fold.minX, height: size.height) : size }
        return fold.minY > 240 ? CGSize(width: size.width, height: fold.minY) : size
    }
}
#endif
