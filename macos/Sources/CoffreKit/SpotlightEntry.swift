import Foundation

/// Ce que macOS peut connaître d'une fiche (Spotlight, Raccourcis, Siri) quand le réglage est activé : son titre, son site et sa
/// catégorie. Jamais un identifiant, un mot de passe, un code, une note ni un numéro.
public struct SpotlightEntry: Codable, Equatable, Sendable, Identifiable {
    public let id: String
    public let title: String
    public let detail: String
    public let keywords: [String]

    public init(_ item: Item) {
        id = item.id
        title = item.title.isEmpty ? item.category.label : item.title
        detail = item.host.isEmpty ? item.category.label : item.host
        keywords = item.host.isEmpty ? [item.category.label] : [item.host, item.category.label]
    }

    /// Les fiches actives seulement : ni archives, ni corbeille.
    public static func list(_ items: [Item]) -> [SpotlightEntry] {
        items.filter { $0.isActive && !$0.id.isEmpty }.map(SpotlightEntry.init)
            .sorted { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending }
    }

    /// Fiches dont le titre ou le site contient chaque mot cherché, sans tenir compte des accents ; les titres qui commencent par
    /// le texte d'abord.
    public static func find(_ text: String, in list: [SpotlightEntry]) -> [SpotlightEntry] {
        func fold(_ s: String) -> String { s.folding(options: [.caseInsensitive, .diacriticInsensitive], locale: nil) }
        let wanted = fold(text.trimmingCharacters(in: .whitespacesAndNewlines))
        let words = wanted.split(whereSeparator: \.isWhitespace)
        guard !words.isEmpty else { return [] }
        let found = list.filter { e in
            let hay = fold(e.title + " " + e.detail)
            return words.allSatisfy { hay.contains($0) }
        }
        return found.filter { fold($0.title).hasPrefix(wanted) } + found.filter { !fold($0.title).hasPrefix(wanted) }
    }

    /// Différence avec ce que macOS connaît déjà : ce qui part et ce qui est ajouté ou modifié.
    public static func changes(from old: [SpotlightEntry], to new: [SpotlightEntry]) -> (removed: [String], updated: [SpotlightEntry]) {
        let known = Dictionary(old.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
        let kept = Set(new.map(\.id))
        return (old.map(\.id).filter { !kept.contains($0) }, new.filter { known[$0.id] != $0 })
    }
}
