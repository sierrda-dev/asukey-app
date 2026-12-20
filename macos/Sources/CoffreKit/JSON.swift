import Foundation

/// Valeur JSON. Le coffre est manipulé tel quel, sous cette forme : tout champ que la version Mac ne connaît pas
/// (ajouté par une version Windows plus récente, partage, passkeys…) est conservé intact à l'enregistrement.
public indirect enum JSON: Equatable, Sendable {
    case null
    case bool(Bool)
    case number(Double)
    case string(String)
    case array([JSON])
    case object([String: JSON])

    // MARK: Lecture

    public static func parse(_ data: Data) throws -> JSON {
        let any: Any
        do { any = try JSONSerialization.jsonObject(with: data, options: [.fragmentsAllowed]) }
        catch { throw VaultError("FORMAT") }
        return from(any)
    }

    public static func parse(_ text: String) throws -> JSON { try parse(Data(text.utf8)) }

    static func from(_ any: Any) -> JSON {
        switch any {
        case let d as [String: Any]:
            var o: [String: JSON] = [:]
            for (k, v) in d { o[k] = from(v) }
            return .object(o)
        case let a as [Any]:
            return .array(a.map { from($0) })
        case let s as String:
            return .string(s)
        case let n as NSNumber:
            // Distinguer true/false des nombres 1/0 (NSNumber les représente tous deux).
            if CFGetTypeID(n) == CFBooleanGetTypeID() { return .bool(n.boolValue) }
            return .number(n.doubleValue)
        default:
            return .null
        }
    }

    // MARK: Accès

    public subscript(key: String) -> JSON? {
        get { if case .object(let o) = self { return o[key] }; return nil }
        set {
            guard case .object(var o) = self else { return }
            o[key] = newValue
            self = .object(o)
        }
    }

    public var string: String? { if case .string(let s) = self { return s }; return nil }
    public var bool: Bool? { if case .bool(let b) = self { return b }; return nil }
    public var double: Double? { if case .number(let n) = self { return n }; return nil }
    // Conversion sûre (0.1.5) : un nombre hors limites (1e300, infini) donne nil au lieu d'arrêter l'application.
    public var int64: Int64? { if case .number(let n) = self { return Int64(exactly: n.rounded(.towardZero)) }; return nil }
    public var int: Int? { if case .number(let n) = self { return Int(exactly: n.rounded(.towardZero)) }; return nil }
    public var array: [JSON]? { if case .array(let a) = self { return a }; return nil }
    public var object: [String: JSON]? { if case .object(let o) = self { return o }; return nil }

    // MARK: Écriture

    /// JSON compact (ordre des clés libre : la version Windows ne dépend pas de l'ordre).
    public func serialized() -> String {
        var s = ""
        write(&s, sorted: false)
        return s
    }

    /// JSON canonique : clés triées (ordre ordinal UTF-16, comme C#), nombres entiers sans décimale.
    /// Sert de données authentifiées (AAD) à l'en-tête du fichier : doit être identique à Canon.cs.
    public func canonical() -> String {
        var s = ""
        write(&s, sorted: true)
        return s
    }

    private func write(_ s: inout String, sorted: Bool) {
        switch self {
        case .null: s += "null"
        case .bool(let b): s += b ? "true" : "false"
        case .number(let n): s += JSON.number(n)
        case .string(let str): JSON.quote(str, into: &s)
        case .array(let a):
            s += "["
            for (i, v) in a.enumerated() {
                if i > 0 { s += "," }
                v.write(&s, sorted: sorted)
            }
            s += "]"
        case .object(let o):
            s += "{"
            let keys = sorted ? o.keys.sorted { JSON.ordinalLess($0, $1) } : Array(o.keys)
            for (i, k) in keys.enumerated() {
                if i > 0 { s += "," }
                JSON.quote(k, into: &s)
                s += ":"
                o[k]!.write(&s, sorted: sorted)
            }
            s += "}"
        }
    }

    /// Comparaison ordinale sur les unités UTF-16 (StringComparer.Ordinal de .NET).
    static func ordinalLess(_ a: String, _ b: String) -> Bool {
        let ua = Array(a.utf16), ub = Array(b.utf16)
        for i in 0..<min(ua.count, ub.count) where ua[i] != ub[i] { return ua[i] < ub[i] }
        return ua.count < ub.count
    }

    static func number(_ d: Double) -> String {
        if d.isNaN || d.isInfinite { return "null" }
        if d == d.rounded(.down) && abs(d) < 1e15 { return String(Int64(d)) }
        return "\(d)"
    }

    static func quote(_ str: String, into s: inout String) {
        s += "\""
        for u in str.unicodeScalars {
            switch u {
            case "\"": s += "\\\""
            case "\\": s += "\\\\"
            case "\u{08}": s += "\\b"
            case "\u{0C}": s += "\\f"
            case "\n": s += "\\n"
            case "\r": s += "\\r"
            case "\t": s += "\\t"
            default:
                if u.value < 0x20 { s += String(format: "\\u%04x", u.value) }
                else { s.unicodeScalars.append(u) }
            }
        }
        s += "\""
    }
}
