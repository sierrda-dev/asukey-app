import AppKit
import CoffreKit
import SwiftUI

/// Liste des éléments : la rubrique et un filtre en tête, puis les éléments groupés par mois (ou par initiale quand on trie par
/// nom). Sélection système : bleu plein quand la liste a le focus, gris quand il part ailleurs.
struct ItemList: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("density") private var density = "comfortable"
    @AppStorage("listSort") private var sort = "updated"

    private struct ItemGroup: Identifiable { let id: String; var items: [Item] }

    var body: some View {
        let list = sorted(model.filtered)
        VStack(spacing: 0) {
            ListHeader(sort: $sort)
            if model.searchQuery.hasFilters { SearchFilterBar() }
            List(selection: $model.selections) {
                ForEach(grouped(list)) { g in
                    Section {
                        ForEach(g.items) { item in
                            ItemRow(item: item, compact: density == "compact")
                                .tag(item.id)
                                .contextMenu { ItemMenu(item: item) }
                                .listRowSeparator(.hidden)
                        }
                    } header: {
                        Text(g.id).font(.system(size: 12, weight: .medium)).foregroundStyle(.secondary)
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

/// Ligne de la liste : tuile, grand titre, identifiant nettement plus petit et gris. Rien d'autre.
struct ItemRow: View {
    let item: Item
    let compact: Bool

    var body: some View {
        HStack(spacing: compact ? 9 : 12) {
            ItemIcon(item: item, size: compact ? 22 : 38)
            if compact {
                Text(item.title).font(.system(size: 14, weight: .medium)).lineLimit(1).layoutPriority(1)
                Text(item.subtitle).font(.system(size: 11.5)).foregroundStyle(.secondary).lineLimit(1)
            } else {
                VStack(alignment: .leading, spacing: 1) {
                    Text(item.title).font(.system(size: 16, weight: .medium)).lineLimit(1)
                    Text(item.subtitle).font(.system(size: 12)).foregroundStyle(.secondary).lineLimit(1)
                }
            }
            Spacer(minLength: 0)
        }
        .padding(.vertical, compact ? 1 : 8)
    }
}

/// En-tête de la liste : le nom de la rubrique, et un seul menu pour la catégorie, le tag et le tri.
struct ListHeader: View {
    @EnvironmentObject var model: AppModel
    @Binding var sort: String
    /// Même hauteur que la barre d'actions de la fiche, à côté.
    static let height: CGFloat = 54

    var body: some View {
        let all = model.list(for: model.filter, query: model.search)
        let present = Category.allCases.filter { c in all.contains { $0.category == c } }
        HStack(spacing: 8) {
            Text(model.filterTitle).font(.system(size: 16, weight: .semibold)).lineLimit(1)
                .accessibilityAddTraits(.isHeader)
                .help("\(model.filtered.count) élément\(model.filtered.count > 1 ? "s" : "")")
            Spacer(minLength: 0)
            Menu {
                Picker("Catégorie", selection: $model.listCategory) {
                    Text("Toutes les catégories").tag(Category?.none)
                    ForEach(present) { c in Label(c.label, systemImage: Theme.symbol(c)).tag(Category?.some(c)) }
                }
                .pickerStyle(.inline)
                if !model.tags.isEmpty {
                    Menu("Tags") {
                        ForEach(model.tags, id: \.self) { t in Button(t) { model.filter = .tag(t); model.clearSelection() } }
                    }
                }
                Picker("Trier par", selection: $sort) {
                    Text("Date de modification").tag("updated")
                    Text("Date de création").tag("created")
                    Text("Nom").tag("title")
                }
                .pickerStyle(.inline)
            } label: {
                HStack(spacing: 5) {
                    Text(model.listCategory?.label ?? "Filtrer").font(.system(size: 13)).lineLimit(1)
                    Image(systemName: "chevron.down").font(.system(size: 8, weight: .bold))
                }
                .foregroundStyle(.secondary)
                .frame(height: 26)
                .contentShape(Rectangle())
            }
            .menuStyle(.button).buttonStyle(.plain).menuIndicator(.hidden)
            .fixedSize()
            .help("Filtrer et trier")
            .accessibilityLabel("Filtrer et trier")
        }
        .padding(.leading, 16).padding(.trailing, 18)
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
