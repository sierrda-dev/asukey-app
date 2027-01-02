import Foundation

/// Langue d'asukey sur Mac, iPhone et iPad. Le français est la langue source : la clé d'un texte est le texte français lui-même, comme sous
/// Windows (Strings.cs), et les mêmes clés servent des deux côtés. Les traductions sont dans L10n+En.swift et L10n+Es.swift ;
/// `python3 tools/l10n/check-mac.py` liste les textes sans traduction.
public enum Lang {
    public static let all: [(code: String, name: String)] = [("fr", "Français"), ("en", "English"), ("es", "Español")]

    /// Lue une fois au lancement : en changer demande de rouvrir asukey, comme toute app Mac ou iPhone.
    public nonisolated(unsafe) static var current: String = detect()

    /// Langue d'asukey pour une langue du système (« fr-CH », « es-MX »…) : l'anglais quand elle n'est pas traduite.
    public static func forSystem(_ language: String) -> String {
        let code = language.prefix { $0 != "-" && $0 != "_" }.lowercased()
        return code == "fr" || code == "es" ? code : "en"
    }

    private static let key = "language"
    #if os(macOS)
    private static var shared: UserDefaults? { AutoFillStore.group.flatMap { UserDefaults(suiteName: $0) } }
    #else
    private static var shared: UserDefaults? { UserDefaults(suiteName: "group.dev.sierrda.asukey") }

    /// Sur iPhone et iPad, la langue de l'app se choisit dans les Réglages d'iOS : laisse-la aussi à l'extension de remplissage.
    public static func share() {
        if chosen.isEmpty { shared?.removeObject(forKey: key) } else { shared?.set(current, forKey: key) }
    }
    #endif

    /// Langue choisie dans les Réglages, vide pour suivre le système. `AppleLanguages` traduit aussi les menus de macOS.
    public static func choose(_ code: String) {
        if code.isEmpty {
            UserDefaults.standard.removeObject(forKey: "AppleLanguages")
            shared?.removeObject(forKey: key)
        } else {
            UserDefaults.standard.set([code], forKey: "AppleLanguages")
            shared?.set(code, forKey: key)
        }
    }

    /// Celle qui a été choisie, vide si asukey suit le système.
    public static var chosen: String {
        guard let id = Bundle.main.bundleIdentifier,
              let list = UserDefaults.standard.persistentDomain(forName: id)?["AppleLanguages"] as? [String] else { return "" }
        return list.first.map(forSystem) ?? ""
    }

    /// Hors de l'app et de son extension (tests, captures), le français, ou la langue d'ASUKEY_LANG.
    private static func detect() -> String {
        if let asked = ProcessInfo.processInfo.environment["ASUKEY_LANG"], all.contains(where: { $0.code == asked }) { return asked }
        guard let id = Bundle.main.bundleIdentifier, id.hasPrefix("dev.sierrda.asukey") else { return "fr" }
        // L'extension de remplissage suit la langue choisie dans l'app, laissée dans leur groupe commun.
        if id.hasSuffix(".autofill"), let asked = shared?.string(forKey: key), all.contains(where: { $0.code == asked }) { return asked }
        return Locale.preferredLanguages.first.map(forSystem) ?? "fr"
    }

    /// Dates et nombres dans la langue de l'app.
    public static var locale: Locale { Locale(identifier: current == "en" ? "en_GB" : current == "es" ? "es_ES" : "fr_FR") }

    /// Revenir sur ce qui vient d'être fait : « Annuler » en français, comme pour fermer une fenêtre, mais un autre mot ailleurs.
    public static var undo: String { current == "en" ? "Undo" : current == "es" ? "Deshacer" : "Annuler" }

    static var table: [String: String]? { current == "en" ? en : current == "es" ? es : nil }
    static let en = read(englishTable)
    static let es = read(spanishTable)

    private static func read(_ text: String) -> [String: String] {
        (try? JSONDecoder().decode([String: String].self, from: Data(text.utf8))) ?? [:]
    }

    static func text(_ phrase: Phrase) -> String {
        let model = table?[phrase.key] ?? phrase.key
        return phrase.values.isEmpty ? model : fill(model, phrase.values)
    }

    /// Remplace {0}, {1}… en une seule passe : une valeur qui contient « {1} » reste telle quelle.
    private static func fill(_ model: String, _ values: [String]) -> String {
        var out = "", rest = model[...]
        while let open = rest.firstIndex(of: "{") {
            out += rest[..<open]
            let after = rest.index(after: open)
            if let close = rest[after...].firstIndex(of: "}"), let i = Int(rest[after..<close]), values.indices.contains(i) {
                out += values[i]
                rest = rest[rest.index(after: close)...]
            } else {
                out += "{"
                rest = rest[after...]
            }
        }
        return out + rest
    }
}

/// Texte français du code : « L("Supprimer \(name) ?") » a pour clé « Supprimer {0} ? » et pour valeur le nom.
public struct Phrase: ExpressibleByStringInterpolation, Sendable {
    let key: String
    let values: [String]

    public init(stringLiteral value: String) { key = value; values = [] }
    public init(stringInterpolation: StringInterpolation) { key = stringInterpolation.key; values = stringInterpolation.values }

    public struct StringInterpolation: StringInterpolationProtocol {
        var key = ""
        var values: [String] = []

        public init(literalCapacity: Int, interpolationCount: Int) { key.reserveCapacity(literalCapacity + interpolationCount * 3) }
        public mutating func appendLiteral(_ literal: String) { key += literal }
        public mutating func appendInterpolation(_ value: some CustomStringConvertible) {
            key += "{\(values.count)}"
            values.append(value.description)
        }
    }
}

/// Le texte dans la langue de l'app.
public func L(_ phrase: Phrase) -> String { Lang.text(phrase) }

/// Singulier ou pluriel selon le nombre : « 0 élément » en français, « 0 items » en anglais, « 0 elementos » en espagnol.
public func N(_ count: Int, _ one: Phrase, _ many: Phrase) -> String {
    Lang.text(count == 1 || (count == 0 && Lang.current == "fr") ? one : many)
}
