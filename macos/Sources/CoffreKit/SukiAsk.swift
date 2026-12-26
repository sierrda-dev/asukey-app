import Foundation

/// « Demande à Suki » : ce que veut dire une phrase courte, par mots-clés et sur l'appareil. Suki propose, la personne confirme :
/// comprendre une phrase ne copie, n'ouvre et ne change rien.
public enum SukiAsk: Equatable {
    /// Code 2FA, mot de passe, ou fiche sans mot de passe d'un élément (identifiant).
    case code(String), password(String), item(String)
    /// Un code est demandé pour un élément qui n'en a pas.
    case noCode(String)
    /// Plusieurs éléments correspondent : à la personne de choisir.
    case several([String])
    case create(Category)
    case expiring, generate, lock
    /// Changer un mot de passe : celui de cet élément, ou ceux de la Sentinelle.
    case change(String?)
    case nothing

    public static func understand(_ query: String, items: [Item]) -> SukiAsk {
        let words = tokens(query), set = Set(words)
        func has(_ list: String...) -> Bool { !set.isDisjoint(with: list) }
        func starts(_ stems: String...) -> Bool { words.contains { w in stems.contains { w.hasPrefix($0) } } }

        let password = has("mdp", "password") || (has("mot", "mots") && has("passe", "passes"))
        let new = has("nouveau", "nouvel", "nouvelle", "cree", "creer", "ajoute", "ajouter", "enregistre", "enregistrer")
        let names = words.filter { $0.count > 1 && !filler.contains($0) }
        let found = names.isEmpty ? [] : matches(names, items)

        if starts("verrouill") { return .lock }
        if starts("expir", "perim", "echeance") { return .expiring }
        if new && !password { return .create(category(words, set) ?? .login) }
        if has("change", "changer", "remplace", "remplacer", "repare", "reparer", "renouvelle", "renouveler", "faible", "faibles", "fuite", "fuites") {
            let logins = found.filter { !$0.field("password").isEmpty }
            if names.isEmpty { return .change(nil) }
            return logins.count == 1 ? .change(logins[0].id) : logins.isEmpty ? .nothing : .several(logins.map(\.id))
        }
        if found.isEmpty && (starts("gener") || has("solide", "robuste", "aleatoire") || (password && new && names.isEmpty)) { return .generate }

        let code = has("code", "codes", "2fa", "otp", "totp")
        if code && names.isEmpty {
            let all = items.filter { $0.isActive && !$0.field("totp").isEmpty }
            return all.isEmpty ? .nothing : all.count == 1 ? .code(all[0].id) : .several(all.map(\.id))
        }
        guard let first = found.first else { return .nothing }
        if found.count > 1 { return .several(found.map(\.id)) }
        if code && !first.field("totp").isEmpty { return .code(first.id) }
        if code && first.category == .login { return .noCode(first.id) }
        return first.field("password").isEmpty ? .item(first.id) : .password(first.id)
    }

    /// Mots qui ne désignent pas un élément.
    private static let filler: Set<String> = [
        "le", "la", "les", "un", "une", "des", "du", "de", "mon", "ma", "mes", "ton", "ta", "tes", "pour", "sur", "chez", "avec", "et", "au", "aux", "en",
        "dans", "est", "ce", "cette", "ces", "que", "qu", "quoi", "qui", "quel", "quelle", "quels", "quelles", "je", "tu", "me", "moi", "il", "te", "plait",
        "stp", "suki", "donne", "montre", "affiche", "trouve", "cherche", "ouvre", "ouvrir", "veux", "voudrais", "besoin", "ai", "faut", "copie", "copier",
        "mot", "mots", "passe", "passes", "mdp", "password", "code", "codes", "2fa", "otp", "totp", "compte", "identifiant", "connexion", "connecter",
        "change", "changer", "remplace", "remplacer", "repare", "reparer", "renouvelle", "renouveler", "faible", "faibles", "fuite", "fuites",
        "nouveau", "nouvel", "nouvelle", "cree", "creer", "ajoute", "ajouter", "genere", "generer", "solide", "robuste", "aleatoire",
    ]

    private static func tokens(_ s: String) -> [String] {
        SearchText.fold(s).split { !$0.isLetter && !$0.isNumber }.map(String.init)
    }

    /// Éléments dont le titre ou le site porte tous ces mots ; à défaut, ceux que la recherche trouverait.
    private static func matches(_ names: [String], _ items: [Item]) -> [Item] {
        let active = items.filter(\.isActive)
        let exact = active.filter { Set(tokens($0.title)).isSuperset(of: names) && tokens($0.title).count == names.count }
        if !exact.isEmpty { return exact }
        let close = active.filter { it in
            let known = tokens(it.title) + tokens(it.host).dropLast()
            return names.allSatisfy { name in known.contains { $0.hasPrefix(name) } }
        }
        return close.isEmpty ? active.filter { SearchText.matches($0, names.joined(separator: " ")) } : close
    }

    private static func category(_ words: [String], _ set: Set<String>) -> Category? {
        func has(_ list: String...) -> Bool { !set.isDisjoint(with: list) }
        if has("identite", "passeport", "permis") { return .identity }
        if has("carte", "cb") { return .card }
        if has("note") { return .note }
        if has("wifi") || (has("wi") && has("fi")) { return .wifi }
        if has("banque", "bancaire", "iban", "rib") { return .bank }
        if has("ssh") { return .sshkey }
        if has("api") { return .apikey }
        if has("document") { return .document }
        return nil
    }
}
