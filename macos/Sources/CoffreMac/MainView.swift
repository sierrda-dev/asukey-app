import AppKit
import CoffreKit
import SwiftUI

/// Coffre ouvert : la barre latérale et la barre du haut partagent un même fond ; la liste et la fiche, ou la Sentinelle
/// sur toute la largeur, sont dans un panneau plein posé dessus.
struct MainView: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("sidebarShown") private var sidebarShown = true
    @AppStorage("sidebarWidth") private var sidebarWidth = 236.0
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
                if model.filter == .sentinel { SentinelView() } else { BrowseView() }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .modifier(ContentPanel(rounded: visible))
            .overlay(alignment: .leading) {
                if visible { PaneDivider(width: $sidebarWidth, range: 210...320, line: false) }
            }
        }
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
            // Pousse « Nouvel élément » contre le bord droit.
            if #available(macOS 26, *) { ToolbarSpacer(.flexible) } else { ToolbarItem { Spacer() } }
            ToolbarItem(placement: .primaryAction) { NewItemMenu() }.plain()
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
        .onChange(of: model.selections) { _ in model.recordPlace() }
        .onChange(of: sidebarShown) { if $0 { narrow = false } }
        .onChange(of: model.search) { q in
            // Le champ annonce « tous les coffres » : une recherche commencée dans la Sentinelle ou la corbeille part de tout.
            if !q.isEmpty && (model.filter == .trash || model.filter == .sentinel) { model.filter = .all }
            let keep = Set(model.filtered.map(\.id))
            model.selections = model.selections.intersection(keep)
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
    @AppStorage("listWidth") private var listWidth = 320.0

    var body: some View {
        HStack(spacing: 0) {
            ItemList().frame(width: listWidth)
            PaneDivider(width: $listWidth, range: 260...440)
            detail.frame(minWidth: 320, maxWidth: .infinity, maxHeight: .infinity)
        }
    }

    private var detail: some View {
        Group {
            if model.bulkActive {
                BulkDetailView()
            } else if let item = shown {
                VStack(spacing: 0) {
                    DetailBar(item: item)
                    ItemDetailView(item: item).id(item.id)
                }
            } else {
                EmptyDetail()
            }
        }
        .transition(.opacity)
        .animation(.easeOut(duration: 0.16), value: model.selections)
    }

    private var shown: Item? { model.selections.first.flatMap { id in model.items.first { $0.id == id } } }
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
                           tint: item.fav ? .yellow : .secondary) { model.toggleFavorite(item) }
                IconButton("square.and.arrow.up", "Envoi sécurisé : une page chiffrée, ouvrable avec un code envoyé à part") { model.secureSendItem = item }
                Button { model.edit(item) } label: { Label("Modifier", systemImage: "pencil").labelStyle(.titleAndIcon) }
                    .controlSize(.large)
                    .disabled(!editable)
                    .help(editable ? "Modifier (⌘E)" : "Coffre partagé en lecture seule pour toi")
                    .padding(.horizontal, 4)
            }
            Menu { ItemMenu(item: item) } label: {
                Image(systemName: "ellipsis").font(.system(size: 13, weight: .medium)).foregroundStyle(.secondary)
                    .frame(width: 28, height: 26).contentShape(Rectangle())
            }
            .menuStyle(.button).buttonStyle(.plain).menuIndicator(.hidden).fixedSize()
            .help("Plus d'actions")
            .accessibilityLabel("Plus d'actions")
        }
        .padding(.horizontal, 16)
        .frame(height: ListHeader.height)
    }
}

/// « Nouvel élément », à droite de la barre du haut : toutes les catégories, l'identifiant d'abord (⌘N le crée directement).
struct NewItemMenu: View {
    @State private var open = false

    var body: some View {
        // Bouton dessiné par nous : la barre d'outils ramène les styles pleins du système à des boutons ordinaires.
        Button { open.toggle() } label: { Label("Nouvel élément", systemImage: "plus") }
            .buttonStyle(FilledToolbarButton())
            .help("Nouvel élément (⌘N : identifiant)")
            .popover(isPresented: $open, arrowEdge: .bottom) { NewItemPanel(open: $open) }
    }
}

/// Types d'éléments à créer, avec les mêmes tuiles que dans la liste.
struct NewItemPanel: View {
    @EnvironmentObject var model: AppModel
    @Binding var open: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text("Nouvel élément").font(.headline).padding(.horizontal, 8)
            LazyVGrid(columns: [GridItem(.flexible(), spacing: 4), GridItem(.flexible(), spacing: 4)], spacing: 2) {
                ForEach(Category.allCases) { c in
                    NewItemRow(category: c) {
                        open = false
                        // La feuille d'édition s'ouvre une fois le popover refermé.
                        DispatchQueue.main.async { model.newItem(c) }
                    }
                }
            }
        }
        .padding(12)
        .frame(width: 400)
    }
}

private struct NewItemRow: View {
    let category: Category
    let action: () -> Void
    @State private var hover = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 10) {
                Image(systemName: Theme.symbol(category)).font(.system(size: 13, weight: .medium)).foregroundStyle(.white)
                    .frame(width: 28, height: 28)
                    .background(RoundedRectangle(cornerRadius: Theme.tileRadius(28), style: .continuous).fill(Theme.color(category).gradient))
                Text(category.label).lineLimit(1)
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 8).padding(.vertical, 5)
            .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Color.primary.opacity(hover ? 0.07 : 0)))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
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

/// Fiche vide : la serrure du logo en transparence, une invitation et les deux raccourcis les plus utiles.
struct EmptyDetail: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        VStack(spacing: 22) {
            KeyholeMark(size: 176).opacity(0.28)
            VStack(spacing: 5) {
                Text("Sélectionne un élément").font(.title3.weight(.semibold))
                Text("Ou commence par l'un de ces raccourcis.").foregroundStyle(.secondary)
            }
            HStack(spacing: 8) {
                KeyHint(keys: ["⌘", "N"], label: "Nouvel élément") { model.newItem(.login) }
                KeyHint(keys: ["⌘", "F"], label: "Rechercher") { NotificationCenter.default.post(name: .asukeySearch, object: nil) }
            }
        }
        .padding(24)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

/// Raccourci cliquable : les touches dessinées, puis l'action.
struct KeyHint: View {
    let keys: [String]
    let label: String
    let action: () -> Void
    @State private var hover = false

    var body: some View {
        Button(action: action) {
            VStack(spacing: 8) {
                HStack(spacing: 4) {
                    ForEach(keys, id: \.self) { k in
                        Text(k).font(.system(size: 13, weight: .medium, design: .rounded))
                            .frame(width: 26, height: 24)
                            .background(RoundedRectangle(cornerRadius: 6, style: .continuous).fill(Theme.card))
                            .overlay(RoundedRectangle(cornerRadius: 6, style: .continuous).strokeBorder(Color.primary.opacity(0.14)))
                    }
                }
                Text(label).font(.callout).foregroundStyle(.secondary)
            }
            .frame(width: 124).padding(.vertical, 12)
            .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color.primary.opacity(hover ? 0.05 : 0)))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
    }
}

/// Actions groupées quand plusieurs éléments sont sélectionnés (favoris, tag, archives, corbeille).
struct BulkDetailView: View {
    @EnvironmentObject var model: AppModel
    @State private var tagDraft = ""
    @State private var confirmPurge = false

    var body: some View {
        let items = model.selectedItems
        let editable = items.filter { model.vault?.canEdit($0.vaultId) ?? false }
        let inTrash = items.allSatisfy { $0.deletedAt != nil }
        let allFav = editable.allSatisfy(\.fav)
        let allArchived = editable.allSatisfy(\.archived)

        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                VStack(alignment: .leading, spacing: 6) {
                    Text("\(items.count) éléments sélectionnés").font(.title2.weight(.bold))
                    Text("⌘-clic : ajouter ou retirer · ⇧-clic : plage · Échap : annuler")
                        .font(.callout).foregroundStyle(.secondary)
                }
                if editable.count < items.count {
                    Label("\(items.count - editable.count) élément(s) en lecture seule ne seront pas modifiés.", systemImage: "exclamationmark.triangle")
                        .font(.callout).foregroundStyle(.orange)
                }
                Card {
                    if inTrash {
                        bulkRow("Restaurer", "Les éléments reviennent dans leur coffre.", "arrow.uturn.backward") {
                            model.bulkRestore()
                        }
                        CardDivider(inset: 56)
                        bulkRow("Supprimer définitivement", "Impossible à annuler.", "trash", danger: true) {
                            confirmPurge = true
                        }
                    } else {
                        bulkRow(allFav ? "Retirer des favoris" : "Ajouter aux favoris",
                                "Ils apparaîtront dans Favoris.", allFav ? "star.slash" : "star") {
                            model.bulkFavorite(!allFav)
                        }
                        CardDivider(inset: 56)
                        HStack(spacing: 8) {
                            TextField("Ajouter un tag…", text: $tagDraft)
                                .textFieldStyle(.roundedBorder)
                                .frame(maxWidth: 220)
                            Button("Ajouter") {
                                model.bulkAddTag(tagDraft)
                                tagDraft = ""
                            }
                            .disabled(tagDraft.trimmingCharacters(in: .whitespaces).isEmpty || editable.isEmpty)
                        }
                        .padding(.leading, 56).padding(.trailing, 16).padding(.vertical, 12)
                        CardDivider(inset: 56)
                        bulkRow(allArchived ? "Sortir des archives" : "Archiver",
                                "Les éléments archivés restent dans le coffre.", "archivebox") {
                            model.bulkArchive(!allArchived)
                        }
                        CardDivider(inset: 56)
                        bulkRow("Mettre à la corbeille", "Récupérables dans la corbeille.", "trash", danger: true) {
                            model.bulkTrash()
                        }
                    }
                }
                Button("Tout désélectionner") { model.clearSelection() }
                    .buttonStyle(.borderless)
                    .padding(.top, 8)
            }
            .padding(28)
            .frame(maxWidth: 560, alignment: .leading)
            .frame(maxWidth: .infinity)
        }
        .confirmationDialog("Supprimer \(editable.count) éléments définitivement ?", isPresented: $confirmPurge) {
            Button("Supprimer", role: .destructive) { model.bulkPurge() }
            Button("Annuler", role: .cancel) {}
        } message: {
            Text("Ils seront supprimés de ce coffre et de tes autres appareils. Action irréversible.")
        }
        .accessibilityElement(children: .contain)
        .accessibilityLabel("\(items.count) éléments sélectionnés")
    }

    private func bulkRow(_ title: String, _ desc: String, _ symbol: String, danger: Bool = false, action: @escaping () -> Void) -> some View {
        HStack(alignment: .center, spacing: 12) {
            Image(systemName: symbol).font(.system(size: 15)).foregroundStyle(danger ? Theme.alert : Theme.accent)
                .frame(width: 28, height: 28)
                .background(Circle().fill((danger ? Theme.alert : Theme.accent).opacity(0.12)))
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(.body.weight(.semibold))
                Text(desc).font(.caption).foregroundStyle(.secondary)
            }
            Spacer()
            if danger {
                Button("Supprimer", role: .destructive, action: action)
                    .disabled(model.selectedItems.filter { model.vault?.canEdit($0.vaultId) ?? false }.isEmpty)
            } else {
                Button("Appliquer", action: action)
                    .disabled(model.selectedItems.filter { model.vault?.canEdit($0.vaultId) ?? false }.isEmpty)
            }
        }
        .padding(.horizontal, 16).padding(.vertical, 12)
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
