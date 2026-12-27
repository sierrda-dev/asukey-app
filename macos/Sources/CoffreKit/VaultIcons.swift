import Foundation

/// Icône proposée pour un coffre. `key` est écrite dans le coffre ; `symbol` est le symbole SF qui la dessine (macOS 13 et iOS 16 au plus tard).
public struct VaultIcon: Identifiable, Sendable {
    public let key: String
    public let name: String
    public let symbol: String
    public var id: String { key }

    init(_ key: String, _ name: String, _ symbol: String) { self.key = key; self.name = name; self.symbol = symbol }
}

extension Vault {
    /// Toutes les icônes, par thème. Windows et Android n'en connaissent que douze (VaultLook.Icons) ; les autres y sont
    /// remplacées par la première lettre du nom. Ne jamais changer une clé : elle est dans les coffres.
    public static let vaultIconGroups: [(title: String, icons: [VaultIcon])] = [
        ("Essentiels", [
            VaultIcon("lock", "Cadenas", "lock.fill"), VaultIcon("key", "Clé", "key.fill"), VaultIcon("shield", "Bouclier", "shield.fill"),
            VaultIcon("star", "Étoile", "star.fill"), VaultIcon("heart", "Cœur", "heart.fill"), VaultIcon("flag", "Drapeau", "flag.fill"),
            VaultIcon("bookmark", "Signet", "bookmark.fill"), VaultIcon("tag", "Étiquette", "tag.fill"), VaultIcon("bell", "Cloche", "bell.fill"),
            VaultIcon("bolt", "Éclair", "bolt.fill"), VaultIcon("flame", "Flamme", "flame.fill"), VaultIcon("crown", "Couronne", "crown.fill"),
        ]),
        ("Maison et proches", [
            VaultIcon("home", "Maison", "house.fill"), VaultIcon("person", "Personne", "person.fill"), VaultIcon("people", "Personnes", "person.2.fill"),
            VaultIcon("group", "Groupe", "person.3.fill"), VaultIcon("pet", "Animal", "pawprint.fill"), VaultIcon("bed", "Chambre", "bed.double.fill"),
            VaultIcon("food", "Repas", "fork.knife"), VaultIcon("cup", "Café", "cup.and.saucer.fill"), VaultIcon("leaf", "Nature", "leaf.fill"),
            VaultIcon("light", "Ampoule", "lightbulb.fill"), VaultIcon("tools", "Bricolage", "wrench.and.screwdriver.fill"), VaultIcon("gift", "Cadeau", "gift.fill"),
        ]),
        ("Travail et argent", [
            VaultIcon("briefcase", "Travail", "briefcase.fill"), VaultIcon("building", "Entreprise", "building.2.fill"), VaultIcon("card", "Carte bancaire", "creditcard.fill"),
            VaultIcon("bank", "Banque", "building.columns.fill"), VaultIcon("cash", "Argent", "banknote.fill"), VaultIcon("chart", "Graphique", "chart.bar.fill"),
            VaultIcon("cart", "Courses", "cart.fill"), VaultIcon("bag", "Achats", "bag.fill"), VaultIcon("folder", "Dossier", "folder.fill"),
            VaultIcon("document", "Document", "doc.text.fill"), VaultIcon("mail", "Courrier", "envelope.fill"), VaultIcon("phone", "Téléphone", "phone.fill"),
        ]),
        ("Études et informatique", [
            VaultIcon("school", "Études", "graduationcap.fill"), VaultIcon("book", "Livre", "book.fill"), VaultIcon("pencil", "Crayon", "pencil"),
            VaultIcon("globe", "Web", "globe"), VaultIcon("code", "Code", "chevron.left.forwardslash.chevron.right"), VaultIcon("terminal", "Terminal", "terminal.fill"),
            VaultIcon("computer", "Ordinateur", "desktopcomputer"), VaultIcon("laptop", "Portable", "laptopcomputer"), VaultIcon("server", "Serveur", "server.rack"),
            VaultIcon("cloud", "Nuage", "cloud.fill"), VaultIcon("wifi", "Wi-Fi", "wifi"), VaultIcon("chip", "Processeur", "cpu.fill"),
        ]),
        ("Loisirs, voyage et santé", [
            VaultIcon("game", "Jeux", "gamecontroller.fill"), VaultIcon("music", "Musique", "music.note"), VaultIcon("tv", "Télévision", "tv.fill"),
            VaultIcon("film", "Cinéma", "film.fill"), VaultIcon("camera", "Photo", "camera.fill"), VaultIcon("paint", "Dessin", "paintbrush.fill"),
            VaultIcon("ticket", "Billet", "ticket.fill"), VaultIcon("plane", "Voyage", "airplane"), VaultIcon("map", "Carte", "map.fill"),
            VaultIcon("car", "Voiture", "car.fill"), VaultIcon("bike", "Vélo", "bicycle"), VaultIcon("health", "Santé", "cross.case.fill"),
        ]),
    ]

    /// Clés de toutes les icônes.
    public static let vaultIcons: [String] = vaultIconGroups.flatMap { $0.icons.map(\.key) }

    /// Symbole SF d'une icône ; un cadenas si la clé est inconnue de cette version.
    public static func vaultSymbol(_ key: String) -> String { symbols[key] ?? "lock.fill" }

    private static let symbols: [String: String] = Dictionary(uniqueKeysWithValues: vaultIconGroups.flatMap { $0.icons.map { ($0.key, $0.symbol) } })
}
