import Foundation

/// Référence d'une pièce jointe (métadonnées dans l'élément ; octets chiffrés à part dans `….vault.pj/`).
public struct AttachmentRef: Identifiable, Equatable {
    public var json: JSON

    public init(json: JSON) { self.json = json }

    public init(id: String, name: String, size: Int, mime: String, key: String, created: Int64) {
        json = .object([
            "id": .string(id),
            "name": .string(name),
            "size": .number(Double(size)),
            "mime": .string(mime),
            "key": .string(key),
            "created": .number(Double(created)),
        ])
    }

    public var id: String { json["id"]?.string ?? "" }
    public var name: String { json["name"]?.string ?? "" }
    public var size: Int { Int(json["size"]?.int64 ?? 0) }
    public var mime: String { json["mime"]?.string ?? "application/octet-stream" }
    public var key: String { json["key"]?.string ?? "" }
    public var created: Int64 { json["created"]?.int64 ?? 0 }
}

public extension Item {
    /// Pièces jointes de l'élément (métadonnées ; le contenu reste dans le dossier `.pj`).
    var attachments: [AttachmentRef] {
        get { (json["attachments"]?.array ?? []).map { AttachmentRef(json: $0) } }
        set {
            if newValue.isEmpty { json["attachments"] = nil }
            else { json["attachments"] = .array(newValue.map(\.json)) }
        }
    }
}
