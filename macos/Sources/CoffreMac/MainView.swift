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
    @State private var narrow = false
    @State private var windowWidth: CGFloat = 1200

    var body: some View {
        let visible = sidebarShown && !narrow
        HStack(spacing: 0) {
            if visible {
                Sidebar()
                    .frame(width: sidebarWidth)
                    .environment(\.colorScheme, chromeScheme)
                    .transition(.move(edge: .leading))
            }
            Group {
                if let request = model.passwordChange { PasswordChangePage(request: request).id(request.id) }
                else if model.filter == .sentinel { SentinelView() }
                else { BrowseView() }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .modifier(ContentPanel(alone: !visible))
            .overlay(alignment: .leading) {
                if visible { PaneDivider(width: $sidebarWidth, range: 200...320, line: false) }
            }
        }
        .overlay { PillLayer(listLeading: visible ? sidebarWidth : 8) }
        .background(WindowChrome(hex: sidebarColor).ignoresSafeArea())
        .navigationTitle("")
        .toolbarBackground(.hidden, for: .windowToolbar)
        .toolbar {
            ToolbarItem(placement: .navigation) {
                TopBar(sidebarShown: Binding(get: { visible }, set: { sidebarShown = $0; if $0 { narrow = false } }),
                       sidebarWidth: sidebarWidth, windowWidth: windowWidth)
                    .environment(\.colorScheme, chromeScheme)
            }
            .plain()
            // Pousse « Nouvel élément » à droite, son bord sur celui de Suki : la barre d'outils laisse déjà 8 points.
            if #available(macOS 26, *) { ToolbarSpacer(.flexible) } else { ToolbarItem { Spacer() } }
            ToolbarItem(placement: .primaryAction) { NewItemMenu().padding(.trailing, Theme.dockTrailing - 8) }.plain()
        }
        .sheet(item: $model.editing) { item in
            ItemEditorView(original: item, isNew: model.editingIsNew)
        }
        .sheet(item: $model.versionsFor) { item in VersionsView(item: item) }
        .sheet(item: $model.managedVault) { m in VaultSheet(vaultId: m.id) }
        .sheet(item: $model.secureSendItem) { item in SecureSendSheet(item: item) }
        .sheet(isPresented: $model.openingSend) { OpenSendSheet() }
        .onAppear {
            if UserDefaults.standard.string(forKey: "openFilter") == "favorites" { model.filter = .favorites }
            model.recordPlace()
        }
        .onChange(of: model.filter) { _ in model.recordPlace() }
        .onChange(of: model.selections) { _ in
            model.recordPlace()
            // Autre élément : les options et le conseil de Suki parlaient du précédent.
            model.openPill = nil; model.sukiOpen = nil
        }
        .onChange(of: sidebarShown) { if $0 { narrow = false } }
        .onChange(of: model.search) { q in
            // Le champ annonce « tous les coffres » : une recherche commencée dans la Sentinelle ou la corbeille part de tout.
            if !q.isEmpty && (model.filter == .trash || model.filter == .sentinel) { model.filter = .all }
            if !q.isEmpty { model.passwordChange = nil; model.openPill = nil }
            guard !model.selections.isEmpty else { return }
            let kept = model.selections.intersection(model.shownIds)
            if kept != model.selections { model.selections = kept }
        }
        // Fenêtre étroite (0.4.1, comme Windows) : sous 900 points, la barre latérale se range d'elle-même pour laisser
        // la place à la liste et à la fiche ; elle revient quand la fenêtre s'élargit.
        .background(GeometryReader { g in
            Color.clear
                .onAppear { adapt(g.size.width) }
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
        withAnimation(.easeOut(duration: 0.22)) { narrow = now }
    }

    /// Dernière largeur vue : rouvrir la barre à la main dans une fenêtre étroite reste possible.
    @State private var wasNarrow = false
}

/// Liste et fiche côte à côte, avec un filet que l'on tire pour élargir la liste.
struct BrowseView: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("listWidth") private var listWidth = 336.0

    var body: some View {
        HStack(spacing: 0) {
            ItemList().frame(width: listWidth)
            PaneDivider(width: $listWidth, range: 260...440)
            detail.frame(minWidth: 280, maxWidth: .infinity, maxHeight: .infinity)
        }
        .overlay(alignment: .bottom) {
            if model.bulkActive { BulkPill().padding(.horizontal, 12).padding(.bottom, Theme.dockBottom - 8).transition(Motion.popping(from: .bottom)) }
        }
        .animation(Motion.pop, value: model.bulkActive)
    }

    private var detail: some View {
        Group {
            if let item = model.openItem {
                VStack(spacing: 0) {
                    DetailBar(item: item)
                    if model.openPill == .options { OptionsPill(item: item).transition(Motion.popping(from: .topTrailing)) }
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

    var body: some View {
        let live = item.deletedAt == nil
        let editable = live && (model.vault?.canEdit(item.vaultId) ?? false)
        HStack(spacing: 4) {
            Spacer(minLength: 0)
            if live {
                IconButton(item.fav ? "star.fill" : "star", item.fav ? "Retirer des favoris (⌘D)" : "Ajouter aux favoris (⌘D)",
                           tint: item.fav ? Theme.hex("#F5B301") : .secondary) { model.toggleFavorite(item) }
                QuietButton("Modifier") { model.openPill = nil; model.edit(item) }
                    .disabled(!editable)
                    .help(editable ? "Modifier (⌘E)" : "Coffre partagé en lecture seule pour toi")
            }
            if live {
                let open = model.openPill == .options
                Button { withAnimation(Motion.pop) { model.openPill = open ? nil : .options } } label: {
                    Text("Options").font(.system(size: 14, weight: open ? .semibold : .regular)).padding(.horizontal, 10).frame(height: 28).contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .help(open ? "Refermer les options" : "Changer, envoyer, joindre un fichier, archiver, supprimer")
                .accessibilityValue(open ? "ouvert" : "fermé")
            }
        }
        .padding(.horizontal, 16)
        .frame(height: ListHeader.height)
    }
}

/// Options de l'élément, sous la barre de la fiche : seulement ce qui n'est pas déjà sur la fiche.
struct OptionsPill: View {
    @EnvironmentObject var model: AppModel
    let item: Item

    var body: some View {
        ActionPill(parts: parts).padding(.horizontal, 14).padding(.bottom, 10).frame(maxWidth: .infinity, alignment: .trailing)
    }

    private var parts: [PillPart] {
        let editable = model.vault?.canEdit(item.vaultId) ?? false
        var out: [PillPart] = []
        if editable && item.pendingPassword == nil && !item.field("password").isEmpty {
            out.append(.action("Changer", tip: "Changer le mot de passe pas à pas", symbol: "arrow.triangle.2.circlepath") { model.startPasswordChange(item.id) })
        }
        out.append(.action("Envoyer", tip: "Envoi sécurisé…", symbol: "paperplane") { model.secureSendItem = item })
        if editable {
            out.append(.action("Fichier", tip: "Ajouter une pièce jointe…", symbol: "paperclip") { model.addAttachment(to: item) })
            out.append(.action(item.archived ? "Désarchiver" : "Archiver", tip: item.archived ? "Sortir des archives" : "Archiver", symbol: "archivebox") { model.archive(item, !item.archived) })
            out.append(.action("Corbeille", tip: "Mettre à la corbeille", symbol: "trash", danger: true) { model.trash(item) })
        }
        return out
    }
}

/// « Nouvel élément », à droite de la barre du haut : ouvre la pilule des catégories (⌘N crée directement un identifiant).
struct NewItemMenu: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        // Bouton dessiné par nous : la barre d'outils ramène les styles pleins du système à des boutons ordinaires.
        Button { withAnimation(Motion.pop) { model.openPill = model.openPill == .newItem ? nil : .newItem } } label: { Label("Nouvel élément", systemImage: "plus") }
            .buttonStyle(FilledToolbarButton())
            .help("Nouvel élément (⌘N : identifiant)")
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
                            width = min(max(from + g.translation.width, range.lowerBound), range.upperBound)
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
        let recent = model.recentIds.compactMap { id in model.items.first { $0.id == id && $0.isActive } }.prefix(4)
        VStack(spacing: 18) {
            Text("Sélectionne un élément").font(.system(size: 18, weight: .semibold))
            HStack(spacing: 8) {
                shortcut("⌘N", "Nouvel élément") { withAnimation(Motion.pop) { model.openPill = .newItem } }
                shortcut("⌘F", "Rechercher") { NotificationCenter.default.post(name: .asukeySearch, object: nil) }
            }
            if !recent.isEmpty {
                VStack(alignment: .leading, spacing: 2) {
                    Text("Ouverts récemment").font(.system(size: 12)).foregroundStyle(.secondary).padding(.leading, 10).padding(.bottom, 4)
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
        ActionPill(parts: parts)
            .shadow(color: .black.opacity(0.18), radius: 14, y: 5)
            .background {
                // Échap : comme « Fermer », sauf quand une pilule ouverte le prend déjà.
                if model.openPill == nil { Button("Fermer") { close() }.keyboardShortcut(.cancelAction).opacity(0).accessibilityHidden(true) }
            }
            .alert("Ajouter un tag", isPresented: $tagging) {
                TextField("Tag", text: $tag)
                Button("Ajouter") { model.bulkAddTag(tag); tag = "" }
                Button("Annuler", role: .cancel) { tag = "" }
            }
            .confirmationDialog(editable.count == 1 ? "Supprimer 1 élément définitivement ?" : "Supprimer \(editable.count) éléments définitivement ?", isPresented: $confirmPurge) {
                Button("Supprimer", role: .destructive) { model.bulkPurge() }
                Button("Annuler", role: .cancel) {}
            } message: {
                Text("Ils seront supprimés de ce coffre et de tes autres appareils. Action irréversible.")
            }
    }

    private func close() { withAnimation(Motion.pop) { model.clearSelection() } }

    private var parts: [PillPart] {
        let items = model.selectedItems
        let editable = items.filter { model.vault?.canEdit($0.vaultId) ?? false }
        let locked = items.count - editable.count
        let targets = (model.vault?.vaults ?? []).filter { model.vault?.canEdit($0.id) ?? false }
        if moving {
            return [.action("Retour", tip: "Retour", symbol: "chevron.left", stay: true) { withAnimation(Motion.pop) { moving = false } }, .rule]
                + targets.map { v in .action(v.name, tip: "Déplacer dans \(v.name)", symbol: Theme.vaultSymbol(v)) { moving = false; model.bulkMove(to: v.id, name: v.name) } }
        }
        var out: [PillPart] = [.caption(items.count == 1 ? "1 élément" : "\(items.count) éléments", detail: locked > 0 ? "dont \(locked) en lecture seule" : nil)]
        if editable.isEmpty {
            // Rien à modifier : seulement « Fermer ».
        } else if items.allSatisfy({ $0.deletedAt != nil }) {
            out.append(.action("Restaurer", tip: "Les éléments reviennent dans leur coffre", symbol: "arrow.uturn.backward") { model.bulkRestore() })
            out.append(.action("Supprimer", tip: "Supprimer définitivement", symbol: "trash", danger: true) { confirmPurge = true })
        } else {
            let fav = editable.allSatisfy(\.fav), archived = editable.allSatisfy(\.archived)
            if targets.count > 1 { out.append(.action("Déplacer", tip: "Déplacer vers un autre coffre", symbol: "folder", stay: true) { withAnimation(Motion.pop) { moving = true } }) }
            out.append(.action("Tag", tip: "Ajouter un tag", symbol: "tag") { tagging = true })
            out.append(.action("Favoris", tip: fav ? "Retirer des favoris" : "Ajouter aux favoris", symbol: fav ? "star.slash" : "star") { model.bulkFavorite(!fav) })
            out.append(.action(archived ? "Désarchiver" : "Archiver", tip: "Les éléments archivés restent dans le coffre", symbol: "archivebox") { model.bulkArchive(!archived) })
            out.append(.action("Corbeille", tip: "Mettre à la corbeille", symbol: "trash", danger: true) { model.bulkTrash() })
        }
        out.append(.rule)
        out.append(.action("Fermer", tip: "Tout désélectionner (Échap)", symbol: "xmark") { close() })
        return out
    }
}

/// Menu contextuel d'un élément (liste et fiche).
struct ItemMenu: View {
    @EnvironmentObject var model: AppModel
    let item: Item

    var body: some View {
        if item.deletedAt != nil {
            Button("Restaurer", systemImage: "arrow.uturn.backward") { model.restore(item) }
            Button("Supprimer définitivement", systemImage: "trash", role: .destructive) { model.purge(item) }
        } else {
            if !item.field("username").isEmpty { Button("Copier le nom d'utilisateur", systemImage: "person") { model.copy(item.field("username"), secret: false, what: "Nom d'utilisateur copié") } }
            if !item.field("password").isEmpty { Button("Copier le mot de passe", systemImage: "key") { model.copy(item.field("password"), secret: true, what: "Mot de passe copié") } }
            if let code = try? Totp.code(item.field("totp")).code { Button("Copier le code 2FA", systemImage: "clock") { model.copy(code, secret: true, what: "Code copié") } }
            if let u = CoffreMacApp.siteURL(item) {
                Button("Ouvrir le site", systemImage: "safari") { NSWorkspace.shared.open(u) }
            }
            if !item.field("password").isEmpty && ChangePasswordPage.canOpen(item.field("url")) {
                Button("Changer le mot de passe sur le site", systemImage: "arrow.triangle.2.circlepath") { model.openChangePassword(item) }
            }
            if model.vault?.canEdit(item.vaultId) ?? false {
                Button("Ajouter une pièce jointe…", systemImage: "paperclip") { model.addAttachment(to: item) }
            }
            Button("Envoi sécurisé…", systemImage: "square.and.arrow.up") { model.secureSendItem = item }
            Divider()
            Button(item.fav ? "Retirer des favoris" : "Ajouter aux favoris", systemImage: item.fav ? "star.slash" : "star") { model.toggleFavorite(item) }
            if model.vault?.canEdit(item.vaultId) ?? false {
                Button("Modifier", systemImage: "pencil") { model.edit(item) }
                Button(item.archived ? "Sortir des archives" : "Archiver", systemImage: "archivebox") { model.archive(item, !item.archived) }
            }
            if !(item.json["versions"]?.array ?? []).isEmpty {
                Button("Historique des versions…", systemImage: "clock.arrow.circlepath") { model.versionsFor = item }
            }
            if model.vault?.canEdit(item.vaultId) ?? false {
                Divider()
                Button("Mettre à la corbeille", systemImage: "trash", role: .destructive) { model.trash(item) }
            }
        }
    }
}
