import AppKit
import CoffreKit
import SwiftUI

/// Coffre ouvert : la barre latérale et la barre du haut partagent un même fond ; la liste et la fiche, ou la Sentinelle
/// sur toute la largeur, sont dans un panneau plein posé dessus.
struct MainView: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("sidebarShown") private var sidebarShown = true
    @AppStorage("sidebarWidth") private var sidebarWidth = 220.0
    @AppStorage("sidebarColor") private var sidebarColor = ""
    @Environment(\.colorScheme) private var scheme
    @State private var windowWidth: CGFloat = 1200

    var body: some View {
        let visible = sidebarShown && !model.sidebarFolded
        HStack(spacing: 0) {
            // Toujours là, même rangée : sa place se referme pendant qu'elle glisse hors de la fenêtre, d'un seul mouvement.
            Sidebar()
                .frame(width: sidebarWidth)
                .environment(\.colorScheme, chromeScheme)
                .opacity(visible ? 1 : 0)
                .frame(width: visible ? sidebarWidth : 0, alignment: .trailing)
                .mask(Rectangle().padding(.vertical, -200))
                .disabled(!visible)
                .allowsHitTesting(visible)
                .accessibilityHidden(!visible)
            VStack(spacing: 0) {
                // Fenêtre étroite : les trois pages restent à portée quand la barre latérale est rangée.
                if !visible && windowWidth < 900 { NarrowNav().environment(\.colorScheme, chromeScheme) }
                Group {
                    if let request = model.passwordChange { PasswordChangePage(request: request).id(request.id) }
                    else if model.filter == .sentinel { SentinelView() }
                    else if model.filter == .home { HomeView() }
                    else { BrowseView(width: windowWidth - (visible ? sidebarWidth : 8) - 8) }
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .modifier(ContentPanel(alone: !visible))
            }
            .overlay(alignment: .leading) {
                if visible { PaneDivider(width: $sidebarWidth, range: 200...320, line: false) }
            }
        }
        .overlayPreferenceValue(MenuAnchors.self) { anchors in
            GeometryReader { g in PillLayer(button: model.openPill.flatMap { anchors[$0] }.map { g[$0] }, size: g.size) }
        }
        // Ici plutôt qu'au clic : un réglage enregistré (AppStorage) change hors de `withAnimation`.
        .animation(Motion.slide, value: visible)
        .background(WindowChrome(hex: sidebarColor).ignoresSafeArea())
        .navigationTitle("")
        .toolbarBackground(.hidden, for: .windowToolbar)
        .toolbar {
            ToolbarItem(placement: .navigation) {
                TopBar(sidebarShown: Binding(get: { visible }, set: { sidebarShown = $0; if $0 { model.sidebarFolded = false } }),
                       sidebarWidth: sidebarWidth, windowWidth: windowWidth)
                    .environment(\.colorScheme, chromeScheme)
            }
            .plain()
            // Pousse « Nouvel élément » à droite, son bord sur celui de Suki : la barre d'outils laisse déjà 8 points.
            if #available(macOS 26, *) { ToolbarSpacer(.flexible) } else { ToolbarItem { Spacer() } }
            ToolbarItem(placement: .primaryAction) { NewItemMenu().padding(.trailing, Theme.dockTrailing - 8) }.plain()
        }
        .sheet(item: Binding(get: { model.editingInSettings ? nil : model.editing }, set: { if $0 == nil && !model.editingInSettings { model.editing = nil } })) { item in
            ItemEditorView(original: item, isNew: model.editingIsNew)
        }
        .sheet(item: $model.versionsFor) { item in VersionsView(item: item) }
        .sheet(item: $model.conflictFor) { item in if let conflict = item.conflicts.last { ConflictView(item: item, conflict: conflict) } }
        .sheet(item: $model.managedVault) { m in VaultSheet(vaultId: m.id) }
        .sheet(item: $model.secureSendItem) { item in SecureSendSheet(item: item) }
        .onAppear {
            if model.selections.isEmpty && model.passwordChange == nil { model.filter = AppModel.opening }
            model.recordPlace()
        }
        .onChange(of: model.filter) { _ in model.recordPlace() }
        .onChange(of: model.selections) { _ in
            model.recordPlace()
            // Autre élément : les options et le conseil de Suki parlaient du précédent.
            model.openPill = nil; model.sukiOpen = nil
        }
        .onChange(of: sidebarShown) { if $0 { model.sidebarFolded = false } }
        .onChange(of: model.search) { q in
            // Le champ annonce « tous les coffres » : une recherche commencée dans la Sentinelle ou la corbeille part de tout.
            if !q.isEmpty && (model.filter == .trash || model.filter == .sentinel || model.filter == .home) { model.filter = .all }
            if !q.isEmpty { model.passwordChange = nil; model.openPill = nil }
            guard !model.selections.isEmpty else { return }
            let kept = model.selections.intersection(model.shownIds)
            if kept != model.selections { model.selections = kept }
        }
        // Fenêtre étroite (0.4.1, comme Windows) : sous 900 points, la barre latérale se range d'elle-même pour laisser
        // la place à la liste et à la fiche ; elle revient quand la fenêtre s'élargit.
        .background(GeometryReader { g in
            Color.clear
                .onAppear { model.sidebarFolded = false; adapt(g.size.width) }
                .onChange(of: g.size.width) { adapt($0) }
        })
    }

    /// Une teinte choisie dans Apparence décide du texte clair ou sombre de la barre latérale et de la barre du haut.
    private var chromeScheme: ColorScheme {
        sidebarColor.isEmpty ? scheme : (Theme.isDark(sidebarColor) ? .dark : .light)
    }

    private func adapt(_ width: CGFloat) {
        windowWidth = width
        let now = width < 900
        guard now != self.wasNarrow else { return }
        wasNarrow = now
        model.sidebarFolded = now
    }

    /// Dernière largeur vue : rouvrir la barre à la main dans une fenêtre étroite reste possible.
    @State private var wasNarrow = false
}

/// Liste et fiche côte à côte, avec un filet que l'on tire pour élargir la liste. Quand la place manque, une seule colonne :
/// la liste, ou la fiche de l'élément ouvert.
struct BrowseView: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("listWidth") private var listWidth = 336.0
    /// Largeur du panneau.
    let width: CGFloat
    /// Une seule colonne : la fiche a pris la place de la liste.
    @State private var reading = false

    private static let detailMin: CGFloat = 400
    private var single: Bool { width < 700 }

    var body: some View {
        let most = max(260, min(440, Double(width - Self.detailMin - 1)))
        let list = min(max(listWidth.rounded(), 260), most.rounded(.down))
        let shown = single && reading && model.openItem != nil
        ZStack {
            HStack(spacing: 0) {
                ItemList(open: single ? { reading = true } : nil)
                    .frame(width: single ? nil : list)
                    .frame(maxWidth: single ? .infinity : nil)
                if !single {
                    PaneDivider(width: Binding(get: { list }, set: { listWidth = $0 }), range: 260...most.rounded(.down))
                    detail.frame(maxWidth: .infinity, maxHeight: .infinity)
                }
            }
            .opacity(shown ? 0 : 1)
            .allowsHitTesting(!shown)
            .accessibilityHidden(shown)
            if shown {
                detail.frame(maxWidth: .infinity, maxHeight: .infinity).background(Theme.page)
            }
        }
        .onAppear { reading = single && model.openId != nil && !model.bulkActive }
        .onChange(of: model.openId) { id in
            guard single, !model.bulkActive else { return }
            // Les flèches parcourent la liste ; Entrée ou un clic ouvre la fiche.
            if let e = NSApp.currentEvent, e.type == .keyDown, (123...126).contains(e.keyCode) { return }
            reading = id != nil
        }
        .onChange(of: shown) { now in
            if now, let window = NSApp.keyWindow, window.firstResponder is NSTableView { window.makeFirstResponder(nil) }
        }
        .onChange(of: model.search) { _ in reading = false }
        .onChange(of: single) { now in reading = now && model.openId != nil && !model.bulkActive }
        .onChange(of: single && !shown) { model.listOnly = $0 }
        .onAppear { model.listOnly = single && !shown }
        .onDisappear { model.listOnly = false }
        .overlay(alignment: .bottom) {
            if model.bulkActive { BulkPill().padding(.horizontal, 12).padding(.bottom, Theme.dockBottom - 8).transition(Motion.popping(from: .bottom)) }
        }
        .animation(Motion.pop, value: model.bulkActive)
    }

    private var detail: some View {
        Group {
            if let item = model.openItem {
                VStack(spacing: 0) {
                    DetailBar(item: item, back: single ? { model.openPill = nil; reading = false; model.selections = [] } : nil)
                    ItemDetailView(item: item).id(item.id)
                }
            } else {
                EmptyDetail()
            }
        }
        .transition(.opacity)
        .animation(.easeOut(duration: 0.16), value: model.openId)
    }
}

/// Actions de l'élément affiché, en haut à droite de la fiche.
struct DetailBar: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    /// Une seule colonne : revenir à la liste.
    var back: (() -> Void)?
    @State private var confirmPurge = false

    var body: some View {
        let live = item.deletedAt == nil
        let editable = live && (model.vault?.canEdit(item.vaultId) ?? false)
        HStack(spacing: 4) {
            if let back {
                IconButton("chevron.left", L("Revenir à la liste (Échap)"), tint: Theme.link, action: back)
                    .background {
                        if model.openPill == nil && !model.sukiTalking {
                            Button(L("Revenir à la liste"), action: back).keyboardShortcut(.cancelAction).opacity(0).frame(width: 0, height: 0).accessibilityHidden(true)
                        }
                    }
            }
            Spacer(minLength: 0)
            if !live {
                let canEdit = model.vault?.canEdit(item.vaultId) ?? false
                HStack(spacing: 8) {
                    Button(L("Supprimer définitivement"), role: .destructive) { confirmPurge = true }
                    Button(L("Restaurer")) { model.restore(item) }
                }
                .buttonStyle(SoftPillButton())
                .disabled(!canEdit)
            }
            if live {
                IconButton(item.fav ? "star.fill" : "star", item.fav ? L("Retirer des favoris (⌘D)") : L("Ajouter aux favoris (⌘D)"),
                           tint: item.fav ? Theme.hex("#F5B301") : .secondary) { model.toggleFavorite(item) }
                QuietButton(L("Modifier")) { model.openPill = nil; model.edit(item) }
                    .disabled(!editable)
                    .help(editable ? L("Modifier (⌘E)") : L("Coffre partagé en lecture seule pour toi"))
            }
            if live {
                let open = model.openPill == .options
                Button(L("Options")) { withAnimation(Motion.pop) { model.openPill = open ? nil : .options } }
                    .buttonStyle(BarButton(on: open))
                    .opensMenu(.options)
                    .help(open ? L("Refermer les options") : L("Changer, envoyer, joindre un fichier, dupliquer, archiver, supprimer"))
                    .accessibilityValue(open ? L("ouvert") : L("fermé"))
            }
        }
        .padding(.horizontal, Theme.gutter)
        .frame(height: ListHeader.height)
        .confirmationDialog(L("Supprimer « \(item.title) » définitivement ?"), isPresented: $confirmPurge) {
            Button(L("Supprimer"), role: .destructive) { model.purge(item) }
            Button(L("Annuler"), role: .cancel) {}
        } message: {
            Text(L("Il sera supprimé de ce coffre et de tes autres appareils. Action irréversible."))
        }
    }
}

/// « Nouvel élément », à droite de la barre du haut : ouvre la pilule des catégories (⌘N crée directement un identifiant).
struct NewItemMenu: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        // Bouton dessiné par nous : la barre d'outils ramène les styles pleins du système à des boutons ordinaires.
        Button { withAnimation(Motion.pop) { model.openPill = model.openPill == .newItem ? nil : .newItem } } label: { Label(L("Nouvel élément"), systemImage: "plus") }
            .buttonStyle(FilledToolbarButton())
            .help(L("Nouvel élément (⌘N : identifiant)"))
    }
}

/// Accueil, Liste et Sentinelle, sous la barre du haut d'une fenêtre étroite.
struct NarrowNav: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        let list = model.filter != .home && model.filter != .sentinel
        HStack(spacing: 4) {
            tab(L("Accueil"), "house", .home, on: model.filter == .home)
            tab(L("Liste"), "square.grid.2x2", .all, on: list)
            tab(L("Sentinelle"), "shield", .sentinel, on: model.filter == .sentinel, alerts: model.alertIds.count)
        }
        .padding(.horizontal, 8).padding(.bottom, 8)
        .accessibilityElement(children: .contain).accessibilityLabel(L("Pages"))
    }

    private func tab(_ title: String, _ symbol: String, _ to: Filter, on: Bool, alerts: Int = 0) -> some View {
        // Une rubrique ouverte (coffre, tag…) est déjà « Liste » : le bouton revient à tous les éléments.
        Button { model.go(to) } label: {
            HStack(spacing: 7) {
                Image(systemName: symbol).font(.system(size: 13, weight: .medium)).foregroundStyle(Theme.glyph(Sidebar.hue(to)))
                Text(title).font(.system(size: 13, weight: on ? .semibold : .regular)).lineLimit(1)
                if alerts > 0 { AlertBadge(count: alerts) }
            }
            .frame(maxWidth: .infinity).frame(height: 32)
            .background(Capsule().fill(Color.primary.opacity(on ? 0.1 : 0)))
            .contentShape(Capsule())
        }
        .buttonStyle(.plain)
        .accessibilityLabel(alerts > 0 ? title + ", " + N(alerts, "\(alerts) mot de passe à changer", "\(alerts) mots de passe à changer") : title)
        .accessibilityAddTraits(on ? .isSelected : [])
    }
}

/// Filet vertical entre la liste et la fiche : on le tire pour changer la largeur, retenue d'une fois sur l'autre.
struct PaneDivider: View {
    @Binding var width: Double
    let range: ClosedRange<Double>
    /// Faux entre la barre latérale et le contenu, où le bord du panneau suffit.
    var line = true
    @State private var start: Double?

    var body: some View {
        Rectangle().fill(line ? Theme.hairline : Color.clear).frame(width: 1)
            .overlay {
                Color.clear.frame(width: 9).contentShape(Rectangle())
                    .onHover { inside in if inside { NSCursor.resizeLeftRight.push() } else { NSCursor.pop() } }
                    .gesture(DragGesture(minimumDistance: 1, coordinateSpace: .global)
                        .onChanged { g in
                            let from = start ?? width
                            start = from
                            width = min(max((from + g.translation.width).rounded(), range.lowerBound), range.upperBound)
                        }
                        .onEnded { _ in start = nil })
            }
            .zIndex(1)
            .accessibilityHidden(true)
    }
}

/// Fiche vide : une invitation, deux raccourcis et les éléments ouverts récemment, sans illustration.
struct EmptyDetail: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        // Liste vide ou recherche sans résultat : la fiche le dit aussi, sans inviter à choisir un élément.
        if model.shownCount == 0 {
            VStack(spacing: 10) {
                Image(systemName: EmptyList.symbol(model)).font(.system(size: 36, weight: .light)).foregroundStyle(.tertiary)
                Text(EmptyList.title(model)).font(.system(size: 18, weight: .semibold)).multilineTextAlignment(.center)
            }
            .padding(24)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else { choose }
    }

    private var choose: some View {
        let recent = model.home.items(.recent, model.items, most: 4)
        return VStack(spacing: 18) {
            Text(L("Sélectionne un élément")).font(.system(size: 18, weight: .semibold))
            HStack(spacing: 8) {
                shortcut("⌘N", L("Nouvel identifiant")) { model.newItem(.login) }
                shortcut("⌘F", L("Rechercher")) { NotificationCenter.default.post(name: .asukeySearch, object: nil) }
            }
            if !recent.isEmpty {
                VStack(alignment: .leading, spacing: 2) {
                    Text(L("Ouverts récemment")).font(.system(size: 12)).foregroundStyle(.secondary).padding(.leading, 10).padding(.bottom, 4)
                    ForEach(recent) { item in
                        Button { model.selection = item.id } label: {
                            HStack(spacing: 12) {
                                ItemIcon(item: item, size: 24)
                                Text(item.title.isEmpty ? item.category.label : item.title).font(.system(size: 14)).lineLimit(1)
                            }
                            .padding(.horizontal, 10).frame(height: 36).contentShape(Rectangle())
                        }
                        .buttonStyle(.plain)
                    }
                }
            }
        }
        .padding(24)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }

    private func shortcut(_ keys: String, _ label: String, _ run: @escaping () -> Void) -> some View {
        Button(action: run) {
            VStack(spacing: 6) {
                Text(keys).font(.system(size: 13)).padding(.horizontal, 12).frame(height: 26).background(Capsule().fill(Color.primary.opacity(0.08)))
                Text(label).font(.system(size: 12)).foregroundStyle(.secondary)
            }
            .frame(minWidth: 104).contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }
}

/// Plusieurs éléments sélectionnés : leurs actions, dans une pilule en bas de la liste et de la fiche. La fiche reste ouverte.
struct BulkPill: View {
    @EnvironmentObject var model: AppModel
    /// Les coffres où déplacer, dans la même pilule.
    @State private var moving = false
    @State private var tagging = false
    @State private var tag = ""
    @State private var confirmPurge = false

    var body: some View {
        let editable = model.selectedItems.filter { model.vault?.canEdit($0.vaultId) ?? false }
        ActionPill(parts: parts, height: Theme.dockHeight)
            .shadow(color: .black.opacity(0.18), radius: 14, y: 5)
            .background {
                // Échap : comme « Fermer », sauf quand une pilule ouverte le prend déjà.
                if model.openPill == nil { Button(L("Fermer")) { close() }.keyboardShortcut(.cancelAction).opacity(0).accessibilityHidden(true) }
            }
            .alert(L("Ajouter un tag"), isPresented: $tagging) {
                TextField(L("Tag"), text: $tag)
                Button(L("Ajouter")) { model.bulkAddTag(tag); tag = "" }
                Button(L("Annuler"), role: .cancel) { tag = "" }
            }
            .confirmationDialog(editable.count == 1 ? L("Supprimer 1 élément définitivement ?") : L("Supprimer \(editable.count) éléments définitivement ?"), isPresented: $confirmPurge) {
                Button(L("Supprimer"), role: .destructive) { model.bulkPurge() }
                Button(L("Annuler"), role: .cancel) {}
            } message: {
                Text(L("Ils seront supprimés de ce coffre et de tes autres appareils. Action irréversible."))
            }
    }

    private func close() { withAnimation(Motion.pop) { model.clearSelection() } }

    private var parts: [PillPart] {
        let items = model.selectedItems
        let editable = items.filter { model.vault?.canEdit($0.vaultId) ?? false }
        let locked = items.count - editable.count
        let targets = (model.vault?.vaults ?? []).filter { model.vault?.canEdit($0.id) ?? false }
        if moving {
            return [.action(L("Retour"), tip: L("Retour"), symbol: "chevron.left", stay: true) { withAnimation(Motion.pop) { moving = false } }, .rule]
                + targets.map { v in .action(v.name, tip: L("Déplacer dans \(v.name)"), symbol: Theme.vaultSymbol(v)) { moving = false; model.bulkMove(to: v.id, name: v.name) } }
        }
        var out: [PillPart] = [.caption(items.count == 1 ? L("1 élément") : L("\(items.count) éléments"), detail: locked > 0 ? L("dont \(locked) en lecture seule") : nil)]
        if editable.isEmpty {
            // Rien à modifier : seulement « Fermer ».
        } else if items.allSatisfy({ $0.deletedAt != nil }) {
            out.append(.action(L("Restaurer"), tip: L("Les éléments reviennent dans leur coffre"), symbol: "arrow.uturn.backward") { model.bulkRestore() })
            out.append(.action(L("Supprimer"), tip: L("Supprimer définitivement"), symbol: "trash", danger: true) { confirmPurge = true })
        } else {
            let fav = editable.allSatisfy(\.fav), archived = editable.allSatisfy(\.archived)
            if targets.count > 1 { out.append(.action(L("Déplacer"), tip: L("Déplacer vers un autre coffre"), symbol: "folder", stay: true) { withAnimation(Motion.pop) { moving = true } }) }
            out.append(.action(L("Tag"), tip: L("Ajouter un tag"), symbol: "tag") { tagging = true })
            out.append(.action(L("Favoris"), tip: fav ? L("Retirer des favoris") : L("Ajouter aux favoris"), symbol: fav ? "star.slash" : "star") { model.bulkFavorite(!fav) })
            out.append(.action(archived ? L("Désarchiver") : L("Archiver"), tip: L("Les éléments archivés restent dans le coffre"), symbol: "archivebox") { model.bulkArchive(!archived) })
            out.append(.action(L("Corbeille"), tip: L("Mettre à la corbeille"), symbol: "trash", danger: true) { model.bulkTrash() })
        }
        out.append(.rule)
        out.append(.action(L("Fermer"), tip: L("Tout désélectionner (Échap)"), symbol: "xmark") { close() })
        return out
    }
}

/// Menu contextuel d'un élément (liste et fiche).
struct ItemMenu: View {
    @EnvironmentObject var model: AppModel
    let item: Item

    var body: some View {
        if item.deletedAt != nil {
            Button(L("Restaurer"), systemImage: "arrow.uturn.backward") { model.restore(item) }
            Button(L("Supprimer définitivement"), systemImage: "trash", role: .destructive) { model.purge(item) }
        } else {
            if !item.field("username").isEmpty { Button(L("Copier le nom d'utilisateur"), systemImage: "person") { model.copy(item.field("username"), secret: false, what: L("Nom d'utilisateur copié")) } }
            if !item.field("password").isEmpty { Button(L("Copier le mot de passe"), systemImage: "key") { model.copy(item.field("password"), secret: true, what: L("Mot de passe copié")) } }
            if let code = try? Totp.code(item.field("totp")).code { Button(L("Copier le code 2FA"), systemImage: "clock") { model.copy(code, secret: true, what: L("Code copié")) } }
            if let u = CoffreMacApp.siteURL(item) {
                Button(L("Ouvrir le site"), systemImage: "safari") { NSWorkspace.shared.open(u) }
            }
            if !item.field("password").isEmpty && ChangePasswordPage.canOpen(item.field("url")) {
                Button(L("Changer le mot de passe sur le site"), systemImage: "arrow.triangle.2.circlepath") { model.openChangePassword(item) }
            }
            if model.vault?.canEdit(item.vaultId) ?? false {
                Button(L("Ajouter une pièce jointe…"), systemImage: "paperclip") { model.addAttachment(to: item) }
            }
            Button(L("Envoi sécurisé…"), systemImage: "square.and.arrow.up") { model.secureSendItem = item }
            Divider()
            Button(item.fav ? L("Retirer des favoris") : L("Ajouter aux favoris"), systemImage: item.fav ? "star.slash" : "star") { model.toggleFavorite(item) }
            if model.vault?.canEdit(item.vaultId) ?? false {
                Button(L("Modifier"), systemImage: "pencil") { model.edit(item) }
                Button(L("Dupliquer"), systemImage: "plus.square.on.square") { model.duplicate(item) }
                Button(item.archived ? L("Sortir des archives") : L("Archiver"), systemImage: "archivebox") { model.archive(item, !item.archived) }
            }
            if !(item.json["versions"]?.array ?? []).isEmpty {
                Button(L("Historique des versions…"), systemImage: "clock.arrow.circlepath") { model.versionsFor = item }
            }
            if model.vault?.canEdit(item.vaultId) ?? false {
                Divider()
                Button(L("Mettre à la corbeille"), systemImage: "trash", role: .destructive) { model.trash(item) }
            }
        }
    }
}
