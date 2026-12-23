import AppKit
import CoffreKit
import SwiftUI

/// Liste des éléments : catégorie et tri en tête, puis les éléments groupés par mois (ou par initiale quand on trie par
/// nom). Sélection système : bleu plein quand la liste a le focus, gris quand il part ailleurs.
struct ItemList: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("density") private var density = "comfortable"
    @AppStorage("listSort") private var sort = "updated"

    private struct ItemGroup: Identifiable { let id: String; var items: [Item] }

    var body: some View {
        let list = sorted(model.filtered)
        let colors = vaultColors
        VStack(spacing: 0) {
            ListHeader(sort: $sort)
            if model.searchQuery.hasFilters { SearchFilterBar() }
            List(selection: $model.selections) {
                ForEach(grouped(list)) { g in
                    Section {
                        ForEach(g.items) { item in
                            ItemRow(item: item, compact: density == "compact", vaultColor: colors[item.vaultId], mark: mark(item))
                                .tag(item.id)
                                .contextMenu { ItemMenu(item: item) }
                                .listRowSeparator(.hidden)
                        }
                    } header: {
                        Text(g.id.uppercased()).font(.system(size: 11.5, weight: .semibold)).foregroundStyle(.secondary)
                    }
                }
            }
            .listStyle(.inset)
            .environment(\.defaultMinListHeaderHeight, 22)
            .scrollContentBackground(.hidden)
            .overlay { if list.isEmpty { EmptyList() } }
        }
        .background(Theme.list)
        .onExitCommand { if model.bulkActive { model.clearSelection() } }
    }

    /// Couleur de chaque coffre, seulement quand la liste en mélange plusieurs.
    private var vaultColors: [String: Color] {
        if case .vault = model.filter { return [:] }
        let refs = model.vault?.vaults ?? []
        guard refs.count > 1 else { return [:] }
        return Dictionary(refs.map { ($0.id, Theme.hex($0.color)) }, uniquingKeysWith: { a, _ in a })
    }

    private func mark(_ item: Item) -> ItemRow.Mark? {
        guard item.isActive else { return nil }
        if model.alertIds.contains(item.id) { return .alert }
        return model.expiringIds.contains(item.id) ? .expiring : nil
    }

    private func sorted(_ l: [Item]) -> [Item] {
        switch sort {
        case "title": return l
        case "created": return l.sorted { $0.created > $1.created }
        default: return l.sorted { $0.updated > $1.updated }
        }
    }

    /// Groupes : mois de modification (ou de création), ou initiale du nom.
    private func grouped(_ l: [Item]) -> [ItemGroup] {
        var out: [ItemGroup] = []
        let f = DateFormatter()
        f.locale = Locale(identifier: "fr_FR")
        f.dateFormat = "LLLL yyyy"
        for item in l {
            let key: String
            if sort == "title" {
                let first = item.title.folding(options: [.diacriticInsensitive, .caseInsensitive], locale: .current).first
                key = first.map { $0.isLetter ? String($0).uppercased() : "#" } ?? "#"
            } else {
                let ms = sort == "created" ? item.created : item.updated
                let month = f.string(from: Date(timeIntervalSince1970: Double(ms) / 1000))
                key = ms > 0 ? month.prefix(1).uppercased() + month.dropFirst() : "Sans date"
            }
            if out.last?.id == key { out[out.count - 1].items.append(item) } else { out.append(ItemGroup(id: key, items: [item])) }
        }
        return out
    }
}

/// Ligne de la liste : tuile, grand titre, identifiant nettement plus petit et gris ; à droite, l'étoile et le point d'alerte.
struct ItemRow: View {
    enum Mark { case alert, expiring }
    let item: Item
    let compact: Bool
    var vaultColor: Color?
    var mark: Mark?

    var body: some View {
        HStack(spacing: compact ? 9 : 12) {
            ItemIcon(item: item, size: compact ? 22 : 36, vaultColor: vaultColor)
            if compact {
                Text(item.title).font(.system(size: 14, weight: .medium)).lineLimit(1).layoutPriority(1)
                Text(item.subtitle).font(.system(size: 11.5)).foregroundStyle(.secondary).lineLimit(1)
            } else {
                VStack(alignment: .leading, spacing: 1) {
                    Text(item.title).font(.system(size: 16, weight: .medium)).lineLimit(1)
                    Text(item.subtitle).font(.system(size: 12)).foregroundStyle(.secondary).lineLimit(1)
                }
            }
            Spacer(minLength: 4)
            if item.fav {
                Image(systemName: "star.fill").font(.system(size: 10)).foregroundStyle(.yellow)
                    .accessibilityLabel("Favori")
            }
            if let mark {
                Circle().fill(mark == .alert ? Theme.alert : Theme.warn).frame(width: 7, height: 7)
                    .help(mark == .alert ? "Mot de passe à changer : voir la Sentinelle" : "Expire bientôt")
                    .accessibilityLabel(mark == .alert ? "Mot de passe à changer" : "Expire bientôt")
            }
        }
        .padding(.vertical, compact ? 1 : 8)
    }
}

/// En-tête de la liste : choix de la catégorie et tri.
struct ListHeader: View {
    @EnvironmentObject var model: AppModel
    @Binding var sort: String
    /// Même hauteur que la barre d'actions de la fiche, à côté.
    static let height: CGFloat = 50

    var body: some View {
        let present = Category.allCases.filter { c in model.list(for: model.filter, query: model.search).contains { $0.category == c } }
        HStack(spacing: 6) {
            Menu {
                Picker("Catégorie", selection: $model.listCategory) {
                    Label("Toutes les catégories", systemImage: "square.grid.2x2.fill").tag(Category?.none)
                    Divider()
                    ForEach(present) { c in Label(c.label, systemImage: Theme.symbol(c)).tag(Category?.some(c)) }
                }
                .pickerStyle(.inline).labelsHidden()
            } label: {
                HStack(spacing: 7) {
                    Image(systemName: model.listCategory.map { Theme.symbol($0) } ?? "square.grid.2x2.fill").foregroundStyle(Theme.link)
                    Text(model.listCategory?.label ?? "Toutes les catégories").font(.system(size: 14.5, weight: .medium))
                    Image(systemName: "chevron.down").font(.system(size: 9, weight: .bold)).foregroundStyle(.secondary)
                }
                .contentShape(Rectangle())
            }
            .menuStyle(.button).buttonStyle(.plain).menuIndicator(.hidden)
            .fixedSize()
            .help("Filtrer par catégorie")
            Text("\(model.filtered.count)").monospacedDigit().foregroundStyle(.secondary)
                .accessibilityLabel("\(model.filtered.count) éléments")
            Spacer()
            Menu {
                Picker("Trier par", selection: $sort) {
                    Text("Date de modification").tag("updated")
                    Text("Date de création").tag("created")
                    Text("Nom").tag("title")
                }
                .pickerStyle(.inline)
            } label: {
                Image(systemName: "arrow.up.arrow.down").font(.system(size: 12, weight: .medium)).foregroundStyle(.secondary)
                    .frame(width: 26, height: 24).contentShape(Rectangle())
            }
            .menuStyle(.button).buttonStyle(.plain).menuIndicator(.hidden)
            .fixedSize()
            .help("Trier")
            .accessibilityLabel("Trier")
        }
        .padding(.leading, 20).padding(.trailing, 12)
        .frame(height: Self.height)
        .onChange(of: model.filter) { _ in
            // La catégorie choisie ne survit pas à un changement de rubrique si elle n'y a plus d'éléments.
            if let c = model.listCategory, !model.list(for: model.filter).contains(where: { $0.category == c }) { model.listCategory = nil }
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
            }
            .padding(.horizontal, 18).padding(.bottom, 8)
        }
    }

    private func chip(_ title: String, systemImage: String, clear: @escaping () -> Void) -> some View {
        Button(action: clear) {
            Label(title, systemImage: systemImage)
                .font(.caption.weight(.semibold))
                .padding(.horizontal, 8).padding(.vertical, 4)
                .background(Capsule().fill(Theme.accent.opacity(0.12)))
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

/// Liste vide : une phrase qui dit pourquoi, et l'action utile tout de suite.
struct EmptyList: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        VStack(spacing: 12) {
            Image(systemName: symbol).font(.system(size: 32, weight: .light)).foregroundStyle(.tertiary)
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
        case .expiring: return "clock"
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
        case .expiring: return "Rien n'expire bientôt"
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
        case .all: return "Crée ton premier élément, ou importe tes mots de passe depuis Réglages › Importer et exporter."
        default: return nil
        }
    }
}
