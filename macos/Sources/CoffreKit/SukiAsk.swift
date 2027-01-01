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

    private static let codeWords: Set<String> = ["code", "codes", "2fa", "otp", "totp"]
    private static let changeWords: Set<String> = ["change", "changer", "remplace", "remplacer", "repare", "reparer", "renouvelle", "renouveler", "faible", "faibles", "fuite", "fuites"]

    private static let newWords: Set<String> = ["nouveau", "nouvel", "nouvelle", "cree", "creer", "ajoute", "ajouter", "enregistre", "enregistrer"]
    private static let strongWords: Set<String> = ["solide", "robuste", "aleatoire"]

    /// Mots en plus quand asukey est en anglais ou en espagnol (sans accents, comme `tokens`). Mêmes listes que SukiAsk.cs.
    private struct Words: Sendable {
        var code: Set<String> = [], new: Set<String> = [], strong: Set<String> = [], change: Set<String> = [], password: Set<String> = [], filler: Set<String> = []
        var lock: [String] = [], expiring: [String] = []
        var category: [(Set<String>, Category)] = []
    }

    private static let english = Words(
        new: ["new", "create", "add", "save"], strong: ["strong", "random"],
        change: ["replace", "repair", "fix", "renew", "update", "weak", "leak", "leaked"], password: ["passwords"],
        filler: ["the", "my", "an", "for", "of", "on", "with", "and", "to", "in", "is", "it", "this", "that", "what", "whats", "which", "please", "show", "give",
                 "find", "open", "copy", "need", "want", "get", "passwords", "account", "login", "generate"],
        category: [(["identity", "passport", "licence", "license"], .identity), (["card"], .card), (["bank"], .bank)])

    private static let spanish = Words(
        code: ["codigo", "codigos"],
        new: ["nuevo", "nueva", "crea", "crear", "anade", "anadir", "agrega", "agregar", "guarda", "guardar"],
        strong: ["segura", "seguro", "fuerte", "aleatoria", "aleatorio"],
        change: ["cambia", "cambiar", "sustituye", "sustituir", "reemplaza", "reemplazar", "corrige", "corregir", "renueva", "renovar", "debil", "debiles", "filtrada", "filtradas"],
        password: ["contrasena", "contrasenas", "clave"],
        filler: ["el", "los", "las", "una", "uno", "unos", "unas", "del", "mi", "mis", "tu", "tus", "para", "por", "en", "con", "al", "que", "cual", "cuales", "es", "esta",
                 "este", "esto", "dame", "muestra", "mostrar", "busca", "buscar", "abre", "abrir", "copia", "copiar", "quiero", "necesito", "favor", "pronto",
                 "contrasena", "contrasenas", "clave", "codigo", "codigos", "cuenta", "usuario", "credencial", "genera", "generar"],
        lock: ["bloque"], expiring: ["caduc", "venc"],
        category: [(["identidad", "pasaporte", "dni", "carnet"], .identity), (["tarjeta"], .card), (["nota"], .note), (["banco", "bancaria"], .bank), (["documento"], .document)])

    private static func words(_ language: String) -> Words { language == "en" ? english : language == "es" ? spanish : Words() }

    public static func understand(_ query: String, items: [Item], language: String = Lang.current) -> SukiAsk {
        let more = Self.words(language)
        let words = tokens(query), set = Set(words)
        func has(_ list: String...) -> Bool { !set.isDisjoint(with: list) }
        func starts(_ stems: String...) -> Bool { words.contains { w in stems.contains { w.hasPrefix($0) } } }

        let password = has("mdp", "password") || (has("mot", "mots") && has("passe", "passes")) || !set.isDisjoint(with: more.password)
        let new = !set.isDisjoint(with: newWords) || !set.isDisjoint(with: more.new)
        let names = words.filter { $0.count > 1 && !filler.contains($0) && !more.filler.contains($0) && !more.new.contains($0) && !more.strong.contains($0) && !more.change.contains($0) }
        let found = names.isEmpty ? [] : matches(names, items)

        if starts("verrouill") || (language == "en" ? set.contains("lock") : words.contains { w in more.lock.contains { w.hasPrefix($0) } }) { return .lock }
        if starts("expir", "perim", "echeance") || words.contains(where: { w in more.expiring.contains { w.hasPrefix($0) } }) { return .expiring }
        if new && !password { return .create(category(words, set, more) ?? .login) }
        if !set.isDisjoint(with: changeWords) || !set.isDisjoint(with: more.change) {
            let logins = found.filter { !$0.field("password").isEmpty }
            if names.isEmpty { return .change(nil) }
            return logins.count == 1 ? .change(logins[0].id) : logins.isEmpty ? .nothing : .several(logins.map(\.id))
        }
        if starts("gener") && new && password { return .generate }
        // « nouveau mot de passe pour X » : une fiche à créer pour X.
        if new && password && !names.isEmpty { return .create(category(words, set, more) == .wifi ? .wifi : .login) }
        if found.isEmpty && (starts("gener") || !set.isDisjoint(with: strongWords) || !set.isDisjoint(with: more.strong) || (password && new && names.isEmpty)) { return .generate }

        let code = !set.isDisjoint(with: codeWords) || !set.isDisjoint(with: more.code)
        if code && names.isEmpty {
            let all = items.filter { $0.isActive && !totp(of: $0).isEmpty }
            return all.isEmpty ? .nothing : all.count == 1 ? .code(all[0].id) : .several(all.map(\.id))
        }
        guard let first = found.first else { return .nothing }
        // Un code demandé : une seule de ces fiches en donne un, c'est elle (pas la note « Codes de secours »).
        if code, found.count > 1 {
            let coded = found.filter { !totp(of: $0).isEmpty }
            if coded.count == 1 { return .code(coded[0].id) }
        }
        if found.count > 1 { return .several(found.map(\.id)) }
        return answer(first, code: code)
    }

    /// Élément choisi parmi plusieurs : la demande de départ (code, changement…) est gardée.
    public static func choose(_ item: Item, for query: String, language: String = Lang.current) -> SukiAsk {
        let set = Set(tokens(query)), more = words(language)
        if !set.isDisjoint(with: changeWords.union(more.change)) && !item.field("password").isEmpty { return .change(item.id) }
        return answer(item, code: !set.isDisjoint(with: codeWords.union(more.code)))
    }

    /// Clé 2FA de l'élément : son champ, sinon un champ personnalisé de ce type.
    public static func totp(of item: Item) -> String {
        let own = item.field("totp")
        if !own.isEmpty { return own }
        return item.custom.first { $0.type == "totp" && !$0.value.isEmpty }?.value ?? ""
    }

    private static func answer(_ item: Item, code: Bool) -> SukiAsk {
        if code && !totp(of: item).isEmpty { return .code(item.id) }
        if code && item.category == .login { return .noCode(item.id) }
        return item.field("password").isEmpty ? .item(item.id) : .password(item.id)
    }

    /// Mots qui ne désignent pas un élément.
    private static let filler: Set<String> = [
        "le", "la", "les", "un", "une", "des", "du", "de", "mon", "ma", "mes", "ton", "ta", "tes", "pour", "sur", "chez", "avec", "et", "au", "aux", "en",
        "dans", "est", "ce", "cette", "ces", "que", "qu", "quoi", "qui", "quel", "quelle", "quels", "quelles", "je", "tu", "me", "moi", "il", "te", "plait",
        "stp", "suki", "donne", "montre", "affiche", "trouve", "cherche", "ouvre", "ouvrir", "veux", "voudrais", "besoin", "ai", "faut", "copie", "copier",
        "mot", "mots", "passe", "passes", "mdp", "password", "code", "codes", "2fa", "otp", "totp", "compte", "identifiant", "connexion", "connecter",
        "change", "changer", "remplace", "remplacer", "repare", "reparer", "renouvelle", "renouveler", "faible", "faibles", "fuite", "fuites",
        "nouveau", "nouvel", "nouvelle", "cree", "creer", "ajoute", "ajouter", "enregistre", "enregistrer", "genere", "generer", "solide", "robuste", "aleatoire",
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

    private static func category(_ words: [String], _ set: Set<String>, _ more: Words) -> Category? {
        if let known = more.category.first(where: { !set.isDisjoint(with: $0.0) }) { return known.1 }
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
