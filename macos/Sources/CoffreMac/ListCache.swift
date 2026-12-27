import CoffreKit
import Foundation

/// Listes déjà calculées pour le coffre ouvert. Vidé à chaque changement des éléments et au verrouillage.
struct ListCache {
    struct Key: Equatable {
        var filter: Filter
        var query: String
    }

    struct Shown: Equatable {
        var list: Key
        var category: Category?
        var sort: String
    }

    /// Texte de recherche normalisé de chaque élément, préparé à la première recherche.
    private var haystacks: [String: String] = [:]
    private var usable: Bool?
    /// Dernières listes demandées, sans tri.
    private var lists: [(key: Key, items: [Item])] = []
    var displayed: (key: Shown, items: [Item])?
    var filtered: (key: Shown, items: [Item])?
    var counts: [Filter: Int] = [:]

    func list(_ key: Key) -> [Item]? { lists.first { $0.key == key }?.items }

    mutating func keep(_ key: Key, _ items: [Item]) {
        lists.removeAll { $0.key == key }
        lists.insert((key, items), at: 0)
        if lists.count > 3 { lists.removeLast() }
    }

    var quick: (query: String, items: [Item])?

    mutating func search(_ list: [Item], _ text: String, all: [Item], remember: Bool = true) -> [Item] {
        let words = SearchText.words(text)
        guard !words.isEmpty else { return list }
        if usable == nil { usable = Set(all.map(\.id)).count == all.count }
        guard remember, usable == true else { return list.filter { SearchText.matches(SearchText.haystack($0), words: words) } }
        var out: [Item] = []
        for item in list {
            let id = item.id
            let hay: String
            if let known = haystacks[id] { hay = known }
            else { hay = SearchText.haystack(item); haystacks[id] = hay }
            if SearchText.matches(hay, words: words) { out.append(item) }
        }
        return out
    }

    /// L'analyse a changé : seule la rubrique « Expire bientôt » en dépend.
    mutating func dropExpiring() {
        lists.removeAll { $0.key.filter == .expiring }
        if displayed?.key.list.filter == .expiring { displayed = nil }
        if filtered?.key.list.filter == .expiring { filtered = nil }
        counts[.expiring] = nil
    }

    static func byTitle(_ list: [Item]) -> [Item] {
        list.sorted { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending }
    }

    /// Plus récent d'abord ; à date égale, par titre, comme lorsque la liste était d'abord triée par titre.
    static func newest(_ list: [Item], _ date: (Item) -> Int64) -> [Item] {
        list.map { (date: date($0), item: $0) }
            .sorted { a, b in
                if a.date != b.date { return a.date > b.date }
                return a.item.title.localizedCaseInsensitiveCompare(b.item.title) == .orderedAscending
            }
            .map(\.item)
    }
}
