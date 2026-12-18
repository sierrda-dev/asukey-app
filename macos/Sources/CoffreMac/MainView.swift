import AppKit
import CoffreKit
import SwiftUI

/// Coffre ouvert : barre latérale (rubriques, catégories, coffres, tags) | liste | fiche.
struct MainView: View {
    @EnvironmentObject var model: AppModel
    @State private var columns: NavigationSplitViewVisibility = .all
    @State private var narrow = false

    var body: some View {
        NavigationSplitView(columnVisibility: $columns) {
            Sidebar()
                .navigationSplitViewColumnWidth(min: 200, ideal: 230, max: 300)
        } content: {
            if model.filter == .sentinel {
                SentinelView().navigationSplitViewColumnWidth(min: 320, ideal: 380)
            } else {
                ItemList().navigationSplitViewColumnWidth(min: 280, ideal: 330)
            }
        } detail: {
            // Transition discrète fiche ↔ vide (wave 3) : fondu + léger décalage, sans bruit.
            Group {
                if model.bulkActive {
                    BulkDetailView()
                        .transition(.opacity)
                } else if let id = model.selections.first, let item = model.items.first(where: { $0.id == id }) {
                    ItemDetailView(item: item)
                        .id(item.id)
                        .transition(.asymmetric(
                            insertion: .opacity.combined(with: .move(edge: .trailing)),
                            removal: .opacity
                        ))
                } else {
                    EmptyDetail()
                        .transition(.opacity.combined(with: .scale(scale: 0.985)))
                }
            }
            .animation(.easeOut(duration: 0.22), value: model.selections)
            .animation(.easeOut(duration: 0.22), value: model.bulkActive)
        }
        // Recherche dans la barre d'outils (Sequoia / NavigationSplitView à 3 colonnes) : plus visible que
        // dans la seule barre latérale, et ⌘F ouvre le champ. Filtres : tag:… cat:… coffre:…
        .searchable(text: $model.search, placement: .toolbar, prompt: "Rechercher · tag: · cat: · coffre:")
        .toolbar {
            ToolbarItem(placement: .primaryAction) {
                Menu {
                    ForEach(Category.allCases) { c in
                        Button { model.newItem(c) } label: { Label(c.label, systemImage: Theme.symbol(c)) }
                    }
                } label: { Label("Nouvel élément", systemImage: "plus") } primaryAction: { model.newItem(.login) }
                .help("Nouvel élément (⌘N : identifiant)")
            }
            ToolbarItem(placement: .automatic) {
                Button { ProfileFooter.openSettings(tab: "compte") } label: {
                    Label("Compte", systemImage: "person.crop.circle")
                }.help("Compte et coffre (⇧⌘,)")
            }
            ToolbarItem(placement: .automatic) {
                Button { model.lock() } label: { Label("Verrouiller", systemImage: "lock") }.help("Verrouiller (⇧⌘L)")
            }
        }
        .sheet(item: $model.editing) { item in
            ItemEditorView(original: item, isNew: model.editingIsNew)
        }
        .sheet(item: $model.versionsFor) { item in VersionsView(item: item) }
        .sheet(item: $model.managedVault) { m in VaultSheet(vaultId: m.id) }
        .onChange(of: model.search) { q in
            if !q.isEmpty && (model.filter == .trash || model.filter == .sentinel) { model.filter = .all }
            // Sélection hors résultats : on retire les éléments qui ne matchent plus.
            let keep = Set(model.filtered.map(\.id))
            model.selections = model.selections.intersection(keep)
        }
        // Fenêtre étroite (0.4.1, comme Windows) : sous 1000 points, la barre latérale se range d'elle-même pour laisser
        // la place à la liste et à la fiche ; elle revient quand la fenêtre s'élargit. Le bouton de la barre d'outils
        // l'ouvre à tout moment.
        .background(GeometryReader { g in
            Color.clear
                .onAppear { adapt(g.size.width) }
                .onChange(of: g.size.width) { adapt($0) }
        })
    }

    private func adapt(_ width: CGFloat) {
        let now = width < 1000
        guard now != narrow else { return }
        narrow = now
        withAnimation(.easeOut(duration: 0.22)) { columns = now ? .doubleColumn : .all }
    }
}

struct Sidebar: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("sidebarCategories") private var showCategories = true
    @AppStorage("sidebarTags") private var showTags = true
    @AppStorage("sidebarCounts") private var showCounts = true
    @AppStorage("sidebarColor") private var sidebarColor = ""

    var body: some View {
        List(selection: Binding(get: { model.filter }, set: { if let f = $0 { model.filter = f; model.clearSelection() } })) {
            Section("Bibliothèque") {
                row("Tous les éléments", "square.grid.2x2", .all)
                row("Favoris", "star", .favorites)
                row("Sentinelle", "shield.lefthalf.filled", .sentinel)
            }
            if showCategories {
                Section("Catégories") {
                    ForEach(Category.allCases.filter { model.count(.category($0)) > 0 }) { c in
                        row(c.label, Theme.symbol(c), .category(c))
                    }
                }
            }
            if let v = model.vault, v.vaults.count > 1 || v.vaults.contains(where: { $0.shared }) {
                Section("Coffres") {
                    ForEach(v.vaults) { ref in
                        Label {
                            HStack {
                                Text(ref.name)
                                if ref.shared { SharedBadge(status: ref.status) }
                            }
                        } icon: {
                            RoundedRectangle(cornerRadius: Theme.tileRadius(16), style: .continuous).fill(Theme.hex(ref.color)).frame(width: 16, height: 16)
                        }
                        .tag(Filter.vault(ref.id))
                        .contextMenu {
                            Button(ref.shared ? "Gérer le coffre partagé…" : "Gérer le coffre…") { model.managedVault = ManagedVault(id: ref.id) }
                            if ref.shared { Button("Choisir le fichier partagé…") { model.chooseSharedFile(ref.id) } }
                        }
                    }
                }
            }
            if showTags && !model.tags.isEmpty {
                Section("Tags") {
                    ForEach(model.tags, id: \.self) { t in row(t, "tag", .tag(t)) }
                }
            }
            Section {
                if model.count(.archive) > 0 { row("Archives", "archivebox", .archive) }
                row("Corbeille", "trash", .trash)
            }
        }
        .listStyle(.sidebar)
        .safeAreaInset(edge: .bottom, spacing: 0) {
            VStack(alignment: .leading, spacing: 0) {
                if let v = model.vault, v.isTravelMode {
                    Label("Mode voyage : \(v.travelVaults.count) coffre(s) retiré(s) de ce Mac", systemImage: "airplane")
                        .font(.caption).foregroundStyle(.secondary)
                        .padding(.horizontal, 14).padding(.vertical, 8)
                        .help("Réglages › Outils › Mode voyage pour réintégrer l'archive au retour")
                }
                // Profil en bas de la barre latérale (choix d'interface de la version Windows).
                if let v = model.vault { ProfileFooter(name: v.profileName, photo: v.profilePhoto) }
            }
        }
        .modifier(SidebarTint(hex: sidebarColor))
    }

    private func row(_ title: String, _ symbol: String, _ f: Filter) -> some View {
        let n = model.count(f)
        return Label(title, systemImage: symbol)
            .badge(!showCounts || f == .trash || f == .sentinel ? 0 : n)
            .tag(f)
    }
}

struct ItemList: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("density") private var density = "comfortable"

    var body: some View {
        let list = model.filtered
        VStack(spacing: 0) {
            if model.searchQuery.hasFilters {
                SearchFilterBar()
            }
            List(selection: $model.selections) {
                ForEach(list) { item in
                    HStack(spacing: density == "compact" ? 9 : 12) {
                        ItemIcon(item: item, size: density == "compact" ? 24 : 32)
                        if density == "compact" {
                            Text(item.title).font(.body.weight(.semibold)).lineLimit(1)
                            Text(item.subtitle).font(.callout).foregroundStyle(.secondary).lineLimit(1)
                        } else {
                            VStack(alignment: .leading, spacing: 2) {
                                Text(item.title).font(.body.weight(.semibold)).lineLimit(1)
                                Text(item.subtitle).font(.callout).foregroundStyle(.secondary).lineLimit(1)
                            }
                        }
                    }
                    .padding(.vertical, density == "compact" ? 0 : 3)
                    .tag(item.id)
                    .contextMenu { ItemMenu(item: item) }
                }
            }
            .overlay {
                if list.isEmpty { EmptyList() }
            }
        }
        .navigationTitle(title)
        .navigationSubtitle(subtitle(list.count))
        .onExitCommand {
            if model.bulkActive { model.clearSelection() }
        }
    }

    private func subtitle(_ n: Int) -> String {
        if model.bulkActive {
            return "\(model.selectedItems.count) sélectionnés"
        }
        if !model.search.trimmingCharacters(in: .whitespaces).isEmpty {
            return n == 1 ? "1 résultat" : "\(n) résultats"
        }
        return n == 1 ? "1 élément" : "\(n) éléments"
    }

    private var title: String {
        switch model.filter {
        case .all: return "Tous les éléments"
        case .favorites: return "Favoris"
        case .trash: return "Corbeille"
        case .sentinel: return "Sentinelle"
        case .archive: return "Archives"
        case .category(let c): return c.label
        case .vault(let id): return model.vault?.vaults.first { $0.id == id }?.name ?? "asukey"
        case .tag(let t): return t
        }
    }
}

/// Puces des filtres avancés présents dans le champ (`tag:`, `cat:`, `coffre:`).
struct SearchFilterBar: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        let q = model.searchQuery
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 6) {
                if let tag = q.tag {
                    chip("tag:\(tag)", systemImage: "tag") { removeToken(prefix: "tag:") }
                }
                if let cat = q.category {
                    chip("cat:\(cat.label.lowercased())", systemImage: Theme.symbol(cat)) {
                        removeToken(prefixes: ["catégorie:", "categorie:", "cat:"])
                    }
                }
                if let vault = q.vault {
                    chip("coffre:\(vault)", systemImage: "archivebox") { removeToken(prefix: "coffre:") }
                }
                Text("⌘-clic pour multi-sélection").font(.caption2).foregroundStyle(.tertiary).padding(.leading, 4)
            }
            .padding(.horizontal, 12).padding(.vertical, 8)
        }
        .background(Color(nsColor: .controlBackgroundColor).opacity(0.6))
    }

    private func chip(_ title: String, systemImage: String, clear: @escaping () -> Void) -> some View {
        Button(action: clear) {
            Label(title, systemImage: systemImage)
                .font(.caption.weight(.semibold))
                .padding(.horizontal, 8).padding(.vertical, 4)
                .background(Capsule().fill(Theme.asukeyBlue.opacity(0.12)))
        }
        .buttonStyle(.plain)
        .help("Retirer ce filtre")
        .accessibilityLabel("Filtre \(title), retirer")
    }

    private func removeToken(prefix: String) { removeToken(prefixes: [prefix]) }

    private func removeToken(prefixes: [String]) {
        let parts = model.search.split(whereSeparator: { $0.isWhitespace }).filter { token in
            let t = SearchText.fold(String(token))
            return !prefixes.contains { t.hasPrefix(SearchText.fold($0)) }
        }
        model.search = parts.joined(separator: " ")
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
                VStack(alignment: .leading, spacing: 10) {
                    if inTrash {
                        bulkRow("Restaurer", "Les éléments reviennent dans leur coffre.", "arrow.uturn.backward") {
                            model.bulkRestore()
                        }
                        bulkRow("Supprimer définitivement", "Impossible à annuler.", "trash", danger: true) {
                            confirmPurge = true
                        }
                    } else {
                        bulkRow(allFav ? "Retirer des favoris" : "Ajouter aux favoris",
                                "Ils apparaîtront dans Favoris.", allFav ? "star.slash" : "star") {
                            model.bulkFavorite(!allFav)
                        }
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
                        .padding(.vertical, 4)
                        bulkRow(allArchived ? "Sortir des archives" : "Archiver",
                                "Les éléments archivés restent dans le coffre.", "archivebox") {
                            model.bulkArchive(!allArchived)
                        }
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
            .frame(maxWidth: .infinity, alignment: .leading)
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
            Image(systemName: symbol).font(.system(size: 15)).foregroundStyle(danger ? Color.red : Theme.asukeyBlue)
                .frame(width: 28, height: 28)
                .background(Circle().fill((danger ? Color.red : Theme.asukeyBlue).opacity(0.12)))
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
                    .buttonStyle(.borderedProminent)
                    .disabled(model.selectedItems.filter { model.vault?.canEdit($0.vaultId) ?? false }.isEmpty)
            }
        }
        .padding(12)
        .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color(nsColor: .controlBackgroundColor)))
        .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(Color.primary.opacity(0.08)))
    }
}

/// Liste vide : une phrase qui dit pourquoi, et l'action utile tout de suite (Material / gestionnaire moderne).
struct EmptyList: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        VStack(spacing: 12) {
            ZStack {
                RoundedRectangle(cornerRadius: 16, style: .continuous)
                    .fill(Theme.asukeyBlue.opacity(0.08))
                    .frame(width: 56, height: 56)
                Image(systemName: symbol).font(.system(size: 24, weight: .medium)).foregroundStyle(Theme.asukeyBlue.opacity(0.85))
            }
            Text(title).font(.headline)
            if let line { Text(line).font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.center) }
            HStack(spacing: 8) {
                if !model.search.isEmpty {
                    Button("Effacer la recherche") { model.search = "" }
                    if model.filter != .all { Button("Chercher partout") { model.filter = .all } }
                } else if case .category(let c) = model.filter {
                    Button("Nouveau : \(c.label.lowercased())") { model.newItem(c) }.buttonStyle(.borderedProminent)
                } else if model.filter == .all || model.filter == .favorites || isVaultOrTag {
                    Button("Nouvel identifiant") { model.newItem(.login) }.buttonStyle(.borderedProminent)
                    Menu("Autre élément") {
                        ForEach(Category.allCases.filter { $0 != .login }) { c in
                            Button { model.newItem(c) } label: { Label(c.label, systemImage: Theme.symbol(c)) }
                        }
                    }
                    .fixedSize()
                }
            }
            .padding(.top, 4)
        }
        .padding(28)
        .frame(maxWidth: 340)
    }

    private var isVaultOrTag: Bool {
        switch model.filter { case .vault, .tag: return true; default: return false }
    }

    private var symbol: String {
        if !model.search.isEmpty { return "magnifyingglass" }
        switch model.filter {
        case .trash: return "trash"
        case .archive: return "archivebox"
        case .favorites: return "star"
        default: return "tray"
        }
    }

    private var title: String {
        if !model.search.isEmpty { return "Aucun résultat pour « \(model.search.trimmingCharacters(in: .whitespaces)) »" }
        switch model.filter {
        case .trash: return "La corbeille est vide"
        case .archive: return "Aucun élément archivé"
        case .favorites: return "Aucun favori"
        case .all: return "Ton coffre est vide"
        default: return "Aucun élément ici"
        }
    }

    private var line: String? {
        if !model.search.isEmpty { return model.filter == .all ? "Essaie un autre mot : la recherche ignore les accents et les majuscules." : "La recherche ne porte que sur cette rubrique." }
        switch model.filter {
        case .trash: return "Les éléments supprimés restent ici jusqu'à ce que tu les supprimes définitivement."
        case .archive: return "Archiver un élément le retire des listes sans le supprimer."
        case .favorites: return "Ajoute un élément aux favoris avec ⌘D pour le retrouver ici."
        case .all: return "Crée ton premier élément, ou importe tes mots de passe depuis Réglages › Outils."
        default: return nil
        }
    }
}

/// Profil en bas de la barre latérale : photo, prénom, et le menu des actions du compte.
struct ProfileFooter: View {
    @EnvironmentObject var model: AppModel
    let name: String
    let photo: String?

    var body: some View {
        VStack(spacing: 0) {
            Divider()
            HStack(spacing: 10) {
                Button { Self.openSettings(tab: "compte") } label: {
                    HStack(spacing: 10) {
                        Avatar(name: name, photo: photo, size: 28)
                        VStack(alignment: .leading, spacing: 1) {
                            Text(name.isEmpty ? "Mon compte" : name).font(.body.weight(.semibold)).lineLimit(1)
                            Text("Compte et réglages").font(.caption2).foregroundStyle(.secondary).lineLimit(1)
                        }
                        Spacer(minLength: 0)
                    }
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .help("Ouvrir le compte")
                Menu {
                    Button("Compte…") { Self.openSettings(tab: "compte") }
                    Button("Réglages…") { Self.openSettings(tab: "securite") }
                    Button("Rechercher une mise à jour…") { Task { await model.checkForUpdates(manual: true) } }
                    Divider()
                    Button("Verrouiller") { model.lock() }
                } label: { Image(systemName: "ellipsis") }
                .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize()
                .help("Compte, réglages, mises à jour, verrouillage")
            }
            .padding(.horizontal, 14).padding(.vertical, 10)
        }
    }

    /// Fenêtre Réglages (macOS 13 : showPreferencesWindow, macOS 14 et plus : showSettingsWindow).
    /// `tab` : identifiant d'onglet (`compte`, `securite`, `general`, `apparence`, `coffres`, `outils`).
    static func openSettings(tab: String? = nil) {
        if let tab { UserDefaults.standard.set(tab, forKey: "settingsTab") }
        if #available(macOS 14, *) { NSApp.sendAction(Selector(("showSettingsWindow:")), to: nil, from: nil) }
        else { NSApp.sendAction(Selector(("showPreferencesWindow:")), to: nil, from: nil) }
    }
}

/// Menu contextuel d'un élément (liste et fiche).
struct ItemMenu: View {
    @EnvironmentObject var model: AppModel
    let item: Item

    var body: some View {
        if item.deletedAt != nil {
            Button("Restaurer") { model.restore(item) }
            Button("Supprimer définitivement", role: .destructive) { model.purge(item) }
        } else {
            if !item.field("username").isEmpty { Button("Copier le nom d'utilisateur") { model.copy(item.field("username"), secret: false, what: "Nom d'utilisateur copié") } }
            if !item.field("password").isEmpty { Button("Copier le mot de passe") { model.copy(item.field("password"), secret: true, what: "Mot de passe copié") } }
            if let code = try? Totp.code(item.field("totp")).code { Button("Copier le code 2FA") { model.copy(code, secret: true, what: "Code copié") } }
            if let u = CoffreMacApp.siteURL(item) {
                Button("Ouvrir le site") { NSWorkspace.shared.open(u) }
            }
            if !item.field("password").isEmpty && ChangePasswordPage.canOpen(item.field("url")) {
                Button("Changer le mot de passe sur le site") { model.openChangePassword(item) }
            }
            Divider()
            Button(item.fav ? "Retirer des favoris" : "Ajouter aux favoris") { model.toggleFavorite(item) }
            if model.vault?.canEdit(item.vaultId) ?? false {
                Button("Modifier") { model.edit(item) }
                Button(item.archived ? "Sortir des archives" : "Archiver") { model.archive(item, !item.archived) }
            }
            if !(item.json["versions"]?.array ?? []).isEmpty {
                Button("Historique des versions…") { model.versionsFor = item }
            }
            if model.vault?.canEdit(item.vaultId) ?? false {
                Divider()
                Button("Mettre à la corbeille", role: .destructive) { model.trash(item) }
            }
        }
    }
}

/// Fiche vide : marque asukey (logo + bleu) et invitation à choisir ou créer un élément.
struct EmptyDetail: View {
    @EnvironmentObject var model: AppModel
    @State private var appeared = false

    var body: some View {
        VStack(spacing: 18) {
            ZStack {
                Circle().fill(Theme.asukeyBlue.opacity(0.07)).frame(width: 210, height: 210)
                Circle().strokeBorder(Theme.asukeyBlue.opacity(0.18), lineWidth: 8).frame(width: 132, height: 132)
                Circle().trim(from: 0, to: 0.28)
                    .stroke(LinearGradient(colors: [Theme.asukeyBlue, Theme.hex("#2A8BFF")], startPoint: .leading, endPoint: .trailing),
                            style: StrokeStyle(lineWidth: 5, lineCap: .round))
                    .frame(width: 132, height: 132)
                    .rotationEffect(.degrees(appeared ? -90 : -140))
                LogoTile(size: 72)
                    .scaleEffect(appeared ? 1 : 0.92)
            }
            Text("Sélectionne un élément").font(.title3.weight(.semibold))
            Text("Choisis un élément dans la liste, ou crée ton premier identifiant.").font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.center)
            Button("Nouvel identifiant") { model.newItem(.login) }
                .buttonStyle(.borderedProminent)
                .controlSize(.large)
                .padding(.top, 2)
        }
        .padding(32)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .opacity(appeared ? 1 : 0)
        .offset(y: appeared ? 0 : 10)
        .onAppear {
            // Entrée douce une seule fois par apparition de la fiche vide.
            appeared = false
            withAnimation(.easeOut(duration: 0.38)) { appeared = true }
        }
        .onDisappear { appeared = false }
    }
}

/// État d'un coffre partagé dans la barre latérale.
struct SharedBadge: View {
    let status: String?

    var body: some View {
        switch status {
        case "ok": Image(systemName: "person.2").foregroundStyle(.secondary).help("Coffre partagé")
        case "readonly": Image(systemName: "person.2").foregroundStyle(.secondary).help("Coffre partagé, en lecture seule pour toi")
        case "revoked": Image(systemName: "person.2.slash").foregroundStyle(.secondary).help("Tu ne fais plus partie de ce coffre partagé")
        case "invalid": Image(systemName: "exclamationmark.triangle").foregroundStyle(.orange).help("Fichier partagé illisible : clic droit › Choisir le fichier partagé…")
        default: Image(systemName: "questionmark.folder").foregroundStyle(.orange).help("Fichier partagé introuvable sur ce Mac : clic droit › Choisir le fichier partagé…")
        }
    }
}

/// Couleur de la barre latérale choisie dans Réglages › Apparence (texte clair sur les teintes sombres).
struct SidebarTint: ViewModifier {
    let hex: String

    @ViewBuilder
    func body(content: Content) -> some View {
        if hex.isEmpty {
            content
        } else {
            content
                .scrollContentBackground(.hidden)
                .background(Theme.hex(hex))
                .environment(\.colorScheme, Theme.isDark(hex) ? .dark : .light)
        }
    }
}
