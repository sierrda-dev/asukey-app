import Foundation

/// Catégories d'éléments (mêmes identifiants que la version Windows).
public enum Category: String, CaseIterable, Identifiable {
    case login, password, card, identity, note, wifi, bank, apikey, sshkey, environment, document
    public var id: String { rawValue }

    public var label: String {
        switch self {
        case .login: return "Identifiant"
        case .password: return "Mot de passe"
        case .card: return "Carte bancaire"
        case .identity: return "Identité"
        case .note: return "Note sécurisée"
        case .wifi: return "Wi-Fi"
        case .bank: return "Compte bancaire"
        case .apikey: return "Clé d'API"
        case .sshkey: return "Clé SSH"
        case .environment: return "Environnement"
        case .document: return "Document"
        }
    }

    /// Champs principaux de la catégorie : (clé, libellé, secret), dans l'ordre de l'éditeur Windows (FieldDefs.cs).
    public var fields: [(key: String, label: String, secret: Bool)] {
        switch self {
        case .login: return [("signin", "se connecte avec", false), ("username", "nom d'utilisateur", false), ("email", "adresse e-mail", false), ("password", "mot de passe", true), ("url", "site web", false), ("totp", "code 2FA (TOTP)", true)]
        case .password: return [("password", "mot de passe", true), ("url", "site web", false)]
        case .card: return [("holder", "titulaire", false), ("number", "numéro", true), ("expiry", "expiration (MM/AA)", false), ("cvc", "cryptogramme", true), ("pin", "code PIN", true)]
        case .identity: return [("firstName", "prénom", false), ("lastName", "nom", false), ("birthDate", "date de naissance", false), ("email", "adresse e-mail", false), ("phone", "téléphone", false), ("address", "adresse", false), ("idNumber", "n° de pièce d'identité", true), ("idExpires", "expiration de la pièce (AAAA-MM-JJ)", false)]
        case .note: return []
        case .wifi: return [("ssid", "nom du réseau", false), ("password", "mot de passe", true), ("security", "sécurité (WPA2, WPA3…)", false)]
        case .bank: return [("bank", "banque", false), ("holder", "titulaire", false), ("iban", "IBAN", true), ("bic", "BIC", false), ("pin", "code", true)]
        case .apikey: return [("service", "service", false), ("credential", "clé", true), ("secret", "secret", true), ("url", "adresse", false), ("expires", "expiration (AAAA-MM-JJ)", false)]
        case .sshkey: return [("publicKey", "clé publique", false), ("fingerprint", "empreinte", false), ("keyType", "type", false), ("privateKey", "clé privée", true)]
        case .environment: return [("project", "projet ou service", false), ("stage", "environnement (dev, préprod, prod…)", false)]
        case .document: return [("expires", "expiration (AAAA-MM-JJ)", false)]
        }
    }
}

/// Élément du coffre : vue typée sur l'objet JSON d'origine. Les modifications ne touchent que les clés connues ;
/// tout le reste (passkeys, pièces jointes, historique, champs futurs) est conservé tel quel.
public struct Item: Identifiable, Equatable, Sendable {
    public var json: JSON

    public init(json: JSON) { self.json = json }

    public static func new(category: Category, vaultId: String, by: String) -> Item {
        let now = Double(Bytes.nowMs())
        return Item(json: .object([
            "id": .string(Bytes.newId()), "vaultId": .string(vaultId), "category": .string(category.rawValue), "title": .string(""),
            "fav": .bool(false), "tags": .array([]), "fields": .object([:]), "custom": .array([]), "notes": .string(""),
            "history": .array([]), "created": .number(now), "updated": .number(now), "by": .string(by),
        ]))
    }

    /// Copie d'un élément, comme sous Windows : sans historique, versions, pièces jointes, clés d'accès ni changement en cours.
    public func duplicate(title: String) -> Item {
        var copy = self
        copy.json["id"] = .string(Bytes.newId())
        copy.title = title
        copy.json["history"] = .array([])
        for key in ["pending", "versions", "conflicts", "attachments", "passkeys"] { copy.json[key] = nil }
        copy.json["created"] = .number(Double(Bytes.nowMs()))
        return copy
    }

    public var id: String { json["id"]?.string ?? "" }
    public var vaultId: String {
        get { json["vaultId"]?.string ?? "" }
        set { json["vaultId"] = .string(newValue) }
    }
    public var categoryRaw: String { json["category"]?.string ?? "login" }
    public var category: Category { Category(rawValue: categoryRaw) ?? .login }
    public var title: String {
        get { json["title"]?.string ?? "" }
        set { json["title"] = .string(newValue) }
    }
    public var fav: Bool {
        get { json["fav"]?.bool ?? false }
        set { json["fav"] = .bool(newValue) }
    }
    public var notes: String {
        get { json["notes"]?.string ?? "" }
        set { json["notes"] = .string(newValue) }
    }
    public var tags: [String] {
        get { (json["tags"]?.array ?? []).compactMap { $0.string } }
        set { json["tags"] = .array(newValue.map { .string($0) }) }
    }
    public var created: Int64 { json["created"]?.int64 ?? 0 }
    public var updated: Int64 {
        get { json["updated"]?.int64 ?? 0 }
        set { json["updated"] = .number(Double(newValue)) }
    }
    public var deletedAt: Int64? { json["deletedAt"]?.int64 }
    public var archived: Bool { json["archived"]?.bool ?? false }
    public var isActive: Bool { deletedAt == nil && !archived }

    public func field(_ key: String) -> String { json["fields"]?[key]?.string ?? "" }

    public mutating func setField(_ key: String, _ value: String) {
        var fields = json["fields"]?.object ?? [:]
        if value.isEmpty { fields.removeValue(forKey: key) } else { fields[key] = .string(value) }
        json["fields"] = .object(fields)
    }

    /// Champs personnalisés : (id, libellé, valeur, type).
    public var custom: [CustomField] {
        get { (json["custom"]?.array ?? []).map { CustomField(json: $0) } }
        set { json["custom"] = .array(newValue.map { $0.json }) }
    }

    /// Sous-titre affiché dans la liste.
    public var subtitle: String {
        if !field("username").isEmpty { return field("username") }
        if !field("email").isEmpty { return field("email") }
        if category == .card, field("number").count >= 4 { return "•••• " + field("number").suffix(4) }
        if category == .identity { return "\(field("firstName")) \(field("lastName"))".trimmingCharacters(in: .whitespaces) }
        if !field("signin").isEmpty { return "Se connecte avec \(field("signin"))" }
        return category == .login || category == .password ? "Sans identifiant" : category.label
    }

    public var host: String { Sentinel.host(of: field("url")) }
}

public struct CustomField: Identifiable, Equatable, Sendable {
    public var json: JSON
    public init(json: JSON) { self.json = json }
    public init(label: String, value: String, type: String) {
        json = .object(["id": .string(Bytes.newId()), "label": .string(label), "value": .string(value), "type": .string(type)])
    }
    public var id: String { json["id"]?.string ?? "" }
    public var label: String {
        get { json["label"]?.string ?? "" }
        set { json["label"] = .string(newValue) }
    }
    public var value: String {
        get { json["value"]?.string ?? "" }
        set { json["value"] = .string(newValue) }
    }
    public var type: String { json["type"]?.string ?? "text" }
    public var isSecret: Bool { type == "secret" || type == "totp" }
}
