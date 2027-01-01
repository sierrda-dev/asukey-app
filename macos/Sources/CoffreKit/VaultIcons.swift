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
    /// Toutes les icônes, par thème. Windows a les mêmes (VaultLook.IconGroups) ; Android n'en connaît que douze et affiche
    /// un cadenas à la place des autres. Ne jamais changer une clé : elle est dans les coffres.
    public static let vaultIconGroups: [(title: String, icons: [VaultIcon])] = [
        (L("Essentiels"), [
            VaultIcon("lock", L("Cadenas"), "lock.fill"), VaultIcon("key", L("Clé"), "key.fill"), VaultIcon("shield", L("Bouclier"), "shield.fill"),
            VaultIcon("star", L("Étoile"), "star.fill"), VaultIcon("heart", L("Cœur"), "heart.fill"), VaultIcon("flag", L("Drapeau"), "flag.fill"),
            VaultIcon("bookmark", L("Signet"), "bookmark.fill"), VaultIcon("tag", L("Étiquette"), "tag.fill"), VaultIcon("bell", L("Cloche"), "bell.fill"),
            VaultIcon("bolt", L("Éclair"), "bolt.fill"), VaultIcon("flame", L("Flamme"), "flame.fill"), VaultIcon("crown", L("Couronne"), "crown.fill"),
        ]),
        (L("Maison et proches"), [
            VaultIcon("home", L("Maison"), "house.fill"), VaultIcon("person", L("Personne"), "person.fill"), VaultIcon("people", L("Personnes"), "person.2.fill"),
            VaultIcon("group", L("Groupe"), "person.3.fill"), VaultIcon("pet", L("Animal"), "pawprint.fill"), VaultIcon("bed", L("Chambre"), "bed.double.fill"),
            VaultIcon("food", L("Repas"), "fork.knife"), VaultIcon("cup", L("Café"), "cup.and.saucer.fill"), VaultIcon("leaf", L("Nature"), "leaf.fill"),
            VaultIcon("light", L("Ampoule"), "lightbulb.fill"), VaultIcon("tools", L("Bricolage"), "wrench.and.screwdriver.fill"), VaultIcon("gift", L("Cadeau"), "gift.fill"),
        ]),
        (L("Travail et argent"), [
            VaultIcon("briefcase", L("Travail"), "briefcase.fill"), VaultIcon("building", L("Entreprise"), "building.2.fill"), VaultIcon("card", L("Carte bancaire"), "creditcard.fill"),
            VaultIcon("bank", L("Banque"), "building.columns.fill"), VaultIcon("cash", L("Argent"), "banknote.fill"), VaultIcon("chart", L("Graphique"), "chart.bar.fill"),
            VaultIcon("cart", L("Courses"), "cart.fill"), VaultIcon("bag", L("Achats"), "bag.fill"), VaultIcon("folder", L("Dossier"), "folder.fill"),
            VaultIcon("document", L("Document"), "doc.text.fill"), VaultIcon("mail", L("Courrier"), "envelope.fill"), VaultIcon("phone", L("Téléphone"), "phone.fill"),
        ]),
        (L("Études et informatique"), [
            VaultIcon("school", L("Études"), "graduationcap.fill"), VaultIcon("book", L("Livre"), "book.fill"), VaultIcon("pencil", L("Crayon"), "pencil"),
            VaultIcon("globe", L("Web"), "globe"), VaultIcon("code", L("Code"), "chevron.left.forwardslash.chevron.right"), VaultIcon("terminal", L("Terminal"), "terminal.fill"),
            VaultIcon("computer", L("Ordinateur"), "desktopcomputer"), VaultIcon("laptop", L("Portable"), "laptopcomputer"), VaultIcon("server", L("Serveur"), "server.rack"),
            VaultIcon("cloud", L("Nuage"), "cloud.fill"), VaultIcon("wifi", L("Wi-Fi"), "wifi"), VaultIcon("chip", L("Processeur"), "cpu.fill"),
        ]),
        (L("Loisirs, voyage et santé"), [
            VaultIcon("game", L("Jeux"), "gamecontroller.fill"), VaultIcon("music", L("Musique"), "music.note"), VaultIcon("tv", L("Télévision"), "tv.fill"),
            VaultIcon("film", L("Cinéma"), "film.fill"), VaultIcon("camera", L("Photo"), "camera.fill"), VaultIcon("paint", L("Dessin"), "paintbrush.fill"),
            VaultIcon("ticket", L("Billet"), "ticket.fill"), VaultIcon("plane", L("Voyage"), "airplane"), VaultIcon("map", "Carte", "map.fill"),
            VaultIcon("car", L("Voiture"), "car.fill"), VaultIcon("bike", L("Vélo"), "bicycle"), VaultIcon("health", L("Santé"), "cross.case.fill"),
        ]),
    ]

    /// Clés de toutes les icônes.
    public static let vaultIcons: [String] = vaultIconGroups.flatMap { $0.icons.map(\.key) }

    /// Symbole SF d'une icône ; un cadenas si la clé est inconnue de cette version.
    public static func vaultSymbol(_ key: String) -> String { symbols[key] ?? "lock.fill" }

    private static let symbols: [String: String] = Dictionary(uniqueKeysWithValues: vaultIconGroups.flatMap { $0.icons.map { ($0.key, $0.symbol) } })
}
