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
            if let id = model.selection, let item = model.items.first(where: { $0.id == id }) {
                ItemDetailView(item: item)
            } else {
                EmptyDetail()
            }
        }
        // Recherche dans la barre d'outils (Sequoia / NavigationSplitView à 3 colonnes) : plus visible que
        // dans la seule barre latérale, et ⌘F ouvre le champ.
        .searchable(text: $model.search, placement: .toolbar, prompt: "Rechercher dans asukey")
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
                }.help("Compte et coffre (⌘,)")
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
        .onChange(of: model.search) { q in if !q.isEmpty && (model.filter == .trash || model.filter == .sentinel) { model.filter = .all } }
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
        List(selection: Binding(get: { model.filter }, set: { if let f = $0 { model.filter = f; model.selection = nil } })) {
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
        List(selection: $model.selection) {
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
        .navigationTitle(title)
        .navigationSubtitle(subtitle(list.count))
    }

    private func subtitle(_ n: Int) -> String {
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

    var body: some View {
        VStack(spacing: 18) {
            ZStack {
                Circle().fill(Theme.asukeyBlue.opacity(0.07)).frame(width: 210, height: 210)
                Circle().strokeBorder(Theme.asukeyBlue.opacity(0.18), lineWidth: 8).frame(width: 132, height: 132)
                Circle().trim(from: 0, to: 0.28)
                    .stroke(LinearGradient(colors: [Theme.asukeyBlue, Theme.hex("#2A8BFF")], startPoint: .leading, endPoint: .trailing),
                            style: StrokeStyle(lineWidth: 5, lineCap: .round))
                    .frame(width: 132, height: 132)
                    .rotationEffect(.degrees(-90))
                LogoTile(size: 72)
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
