import Foundation

/// Page d'accueil (1.0.1, mêmes règles que Windows, HomeLayout.cs) : l'ordre des rubriques, celles qui sont masquées ou repliées,
/// les champs épinglés, et les éléments ouverts sur ce Mac. Rien que des identifiants tirés au hasard : ni titre, ni valeur.
public struct HomeLayout: Codable, Equatable, Sendable {
    public enum Section: String, Codable, CaseIterable, Sendable { case pinned, favorites, recent, frequent, created }

    static let maxRecent = 200, maxUsage = 300, keptUsage = 200

    public var order = Section.allCases
    public var hidden: [Section] = [.created]
    public var folded: [Section] = []
    /// Champs épinglés, « élément|champ », dans l'ordre choisi.
    public var pins: [String] = []
    /// Favoris rangés à la main sur l'accueil ; les autres suivent, par ordre alphabétique.
    public var favoriteOrder: [String] = []
    public var recentItems: [String] = []
    public var usage: [String: Int] = [:]
    /// « Active le remplissage dans Safari » : fermé.
    public var tipClosed = false

    public init() {}

    private enum CodingKeys: String, CodingKey { case order, hidden, folded, pins, favoriteOrder, recentItems, usage, tipClosed }

    /// Réglage abîmé ou d'une version future : seules les rubriques connues restent, une rubrique ajoutée plus tard va à la fin.
    public init(from decoder: any Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        func texts(_ key: CodingKeys) -> [String] { Self.unique((try? c.decode([String].self, forKey: key)) ?? []) }
        func sections(_ key: CodingKeys) -> [Section] { texts(key).compactMap(Section.init(rawValue:)) }
        let known = sections(.order)
        order = known + Section.allCases.filter { !known.contains($0) }
        hidden = c.contains(.hidden) ? sections(.hidden) : [.created]
        folded = sections(.folded)
        pins = texts(.pins).filter { $0.contains("|") }
        favoriteOrder = texts(.favoriteOrder)
        recentItems = Array(texts(.recentItems).prefix(Self.maxRecent))
        usage = (try? c.decode([String: Int].self, forKey: .usage)) ?? [:]
        tipClosed = (try? c.decode(Bool.self, forKey: .tipClosed)) ?? false
    }

    private static func unique(_ list: [String]) -> [String] {
        var seen = Set<String>()
        return list.filter { seen.insert($0).inserted }
    }

    public var visible: [Section] { order.filter { !hidden.contains($0) } }

    /// Affiche ou masque une rubrique, la replie ou la déplie.
    public static func flip<T: Equatable>(_ list: inout [T], _ value: T) {
        if let at = list.firstIndex(of: value) { list.remove(at: at) } else { list.append(value) }
    }

    /// Déplace d'un cran ; faux si l'élément est déjà au bout.
    @discardableResult
    public static func move<T: Equatable>(_ list: inout [T], _ value: T, by step: Int) -> Bool {
        guard let from = list.firstIndex(of: value), list.indices.contains(from + step) else { return false }
        list.remove(at: from)
        list.insert(value, at: from + step)
        return true
    }

    /// Range les clés affichées dans leur nouvel ordre, sans déplacer celles qui ne sont pas à l'écran.
    public static func arrange(_ list: inout [String], _ shown: [String]) {
        let there = Set(list)
        let moved = unique(shown.filter { there.contains($0) }), moving = Set(moved)
        var next = 0
        for i in list.indices where next < moved.count && moving.contains(list[i]) { list[i] = moved[next]; next += 1 }
    }

    public mutating func arrangeFavorites(_ all: [Item], _ shown: [String]) {
        favoriteOrder = items(.favorites, all, most: .max).map(\.id)
        Self.arrange(&favoriteOrder, shown)
    }

    // MARK: Éléments ouverts

    public mutating func viewed(_ id: String) {
        recentItems.removeAll { $0 == id }
        recentItems.insert(id, at: 0)
        if recentItems.count > Self.maxRecent { recentItems.removeLast(recentItems.count - Self.maxRecent) }
        usage[id, default: 0] += 1
        guard usage.count > Self.maxUsage else { return }
        usage = Dictionary(uniqueKeysWithValues: usage.sorted { ($0.value, $1.key) > ($1.value, $0.key) }.prefix(Self.keptUsage).map { ($0.key, $0.value) })
    }

    public mutating func forgetViewed() { recentItems = []; usage = [:] }

    /// Éléments d'une rubrique, dans son ordre, sans les archives ni la corbeille.
    public func items(_ section: Section, _ all: [Item], most: Int) -> [Item] {
        let active = all.filter(\.isActive)
        func known(_ ids: [String]) -> [Item] {
            let byId = Dictionary(active.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
            return ids.compactMap { byId[$0] }
        }
        let out: [Item]
        switch section {
        case .pinned: out = []
        case .favorites:
            let at = Dictionary(favoriteOrder.enumerated().map { ($0.element, $0.offset) }, uniquingKeysWith: { a, _ in a })
            out = active.filter(\.fav).sorted { a, b in
                let x = at[a.id] ?? .max, y = at[b.id] ?? .max
                return x != y ? x < y : ItemSort.byTitle(a, b)
            }
        case .recent: out = known(recentItems)
        // Ouverts au moins deux fois.
        case .frequent: out = known(usage.filter { $0.value >= 2 }.sorted { ($0.value, $1.key) > ($1.value, $0.key) }.map(\.key))
        case .created: out = active.sorted { $0.created != $1.created ? $0.created > $1.created : ItemSort.byTitle($0, $1) }
        }
        return Array(out.prefix(most))
    }

    // MARK: Champs épinglés

    public struct Pin: Identifiable, Equatable, Sendable {
        public let item: Item
        /// Clé du champ, ou identifiant d'un champ personnalisé.
        public let field: String
        public let label: String
        public let value: String
        public let secret: Bool
        public let totp: Bool
        public var id: String { HomeLayout.pin(item.id, field) }
    }

    public static func pin(_ item: String, _ field: String) -> String { item + "|" + field }

    public func isPinned(_ pin: String) -> Bool { pins.contains(pin) }

    /// Champs épinglés encore valables : élément actif et champ rempli.
    public func pinned(_ all: [Item]) -> [Pin] {
        guard !pins.isEmpty else { return [] }
        let byId = Dictionary(all.filter(\.isActive).map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
        return pins.compactMap { pin in
            guard let cut = pin.firstIndex(of: "|"), let it = byId[String(pin[..<cut])] else { return nil }
            let key = String(pin[pin.index(after: cut)...])
            if !it.field(key).isEmpty {
                let f = it.category.fields.first { $0.key == key }
                return Pin(item: it, field: key, label: f?.label ?? key, value: it.field(key), secret: f?.secret ?? true, totp: key == "totp")
            }
            guard let c = it.custom.first(where: { $0.id == key }), !c.value.isEmpty else { return nil }
            return Pin(item: it, field: key, label: c.label.isEmpty ? "champ" : c.label, value: c.value, secret: c.isSecret, totp: c.type == "totp")
        }
    }
}

/// Ordre de la liste (1.0.1, comme ItemSort.cs) : cinq critères, chacun dans les deux sens.
public enum ItemSort: String, CaseIterable, Sendable {
    case title, created, updated, frequent, recent

    static func byTitle(_ a: Item, _ b: Item) -> Bool { a.title.localizedCaseInsensitiveCompare(b.title) == .orderedAscending }

    /// L'ordre habituel va de A à Z, du plus récent au plus ancien ou du plus utilisé au moins utilisé ; `reverse` l'inverse. Les
    /// éléments jamais ouverts sur ce Mac restent à la fin, par titre, dans les deux sens : ils n'ont pas d'ordre à inverser.
    public func apply(_ items: [Item], reverse: Bool, seen: HomeLayout) -> [Item] {
        func ranked(_ rank: (Item) -> Int64) -> [Item] {
            items.map { (rank: rank($0), item: $0) }
                .sorted { a, b in a.rank != b.rank ? (reverse ? a.rank < b.rank : a.rank > b.rank) : Self.byTitle(a.item, b.item) }
                .map(\.item)
        }
        switch self {
        case .title: return items.sorted { reverse ? Self.byTitle($1, $0) : Self.byTitle($0, $1) }
        case .created: return ranked { $0.created }
        case .updated: return ranked { $0.updated }
        case .frequent, .recent:
            let at = self == .frequent ? seen.usage : Dictionary(seen.recentItems.enumerated().map { ($0.element, -$0.offset) }, uniquingKeysWith: { a, _ in a })
            let known: [(rank: Int, item: Item)] = items.compactMap { it in at[it.id].map { (rank: $0, item: it) } }
            let opened = known
                .sorted { a, b in a.rank != b.rank ? (reverse ? a.rank < b.rank : a.rank > b.rank) : Self.byTitle(a.item, b.item) }
            return opened.map(\.item) + items.filter { at[$0.id] == nil }.sorted(by: Self.byTitle)
        }
    }

    /// Déjà ouverts sur ce Mac : sépare la liste en deux groupes pour les tris par usage.
    public func opened(_ seen: HomeLayout) -> Set<String> {
        switch self {
        case .frequent: return Set(seen.usage.keys)
        case .recent: return Set(seen.recentItems)
        default: return []
        }
    }
}
