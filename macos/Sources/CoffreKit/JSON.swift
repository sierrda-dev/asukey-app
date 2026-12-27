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
        var out = Writer()
        write(&out, sorted: false)
        return String(decoding: out.bytes, as: UTF8.self)
    }

    /// JSON canonique : clés triées (ordre ordinal UTF-16, comme C#), nombres entiers sans décimale.
    /// Sert de données authentifiées (AAD) à l'en-tête du fichier : doit être identique à Canon.cs.
    public func canonical() -> String {
        var out = Writer()
        write(&out, sorted: true)
        return String(decoding: out.bytes, as: UTF8.self)
    }

    /// Tampon d'octets UTF-8 : recopier un texte d'un bloc coûte bien moins que caractère par caractère.
    struct Writer {
        var bytes: [UInt8] = []

        @inline(__always) mutating func byte(_ b: UInt8) { bytes.append(b) }
        mutating func text(_ s: String) { bytes.append(contentsOf: s.utf8) }
        mutating func literal(_ s: StaticString) { s.withUTF8Buffer { bytes.append(contentsOf: $0) } }
    }

    private func write(_ out: inout Writer, sorted: Bool) {
        switch self {
        case .null: out.literal("null")
        case .bool(let b): if b { out.literal("true") } else { out.literal("false") }
        case .number(let n): out.text(JSON.number(n))
        case .string(let str): JSON.quote(str, into: &out)
        case .array(let a):
            out.byte(0x5B)
            for (i, v) in a.enumerated() {
                if i > 0 { out.byte(0x2C) }
                v.write(&out, sorted: sorted)
            }
            out.byte(0x5D)
        case .object(let o):
            out.byte(0x7B)
            if sorted {
                let keys = o.keys.sorted { JSON.ordinalLess($0, $1) }
                for (i, k) in keys.enumerated() {
                    if i > 0 { out.byte(0x2C) }
                    JSON.quote(k, into: &out)
                    out.byte(0x3A)
                    o[k]!.write(&out, sorted: true)
                }
            } else {
                var first = true
                for (k, v) in o {
                    if !first { out.byte(0x2C) }
                    first = false
                    JSON.quote(k, into: &out)
                    out.byte(0x3A)
                    v.write(&out, sorted: false)
                }
            }
            out.byte(0x7D)
        }
    }

    /// Comparaison ordinale sur les unités UTF-16 (StringComparer.Ordinal de .NET).
    static func ordinalLess(_ a: String, _ b: String) -> Bool {
        var ia = a.utf16.makeIterator(), ib = b.utf16.makeIterator()
        while let x = ia.next() {
            guard let y = ib.next() else { return false }
            if x != y { return x < y }
        }
        return ib.next() != nil
    }

    static func number(_ d: Double) -> String {
        if d.isNaN || d.isInfinite { return "null" }
        if d == d.rounded(.down) && abs(d) < 1e15 { return String(Int64(d)) }
        return "\(d)"
    }

    private static let hexDigits = Array("0123456789abcdef".utf8)

    static func quote(_ str: String, into s: inout String) {
        var out = Writer()
        quote(str, into: &out)
        s += String(decoding: out.bytes, as: UTF8.self)
    }

    /// Les caractères à échapper sont tous ASCII : les autres octets UTF-8 sont recopiés tels quels, par tranches.
    static func quote(_ str: String, into out: inout Writer) {
        out.byte(0x22)
        var str = str
        str.withUTF8 { buf in
            var start = 0
            for i in buf.indices {
                let b = buf[i]
                guard b < 0x20 || b == 0x22 || b == 0x5C else { continue }
                if i > start { out.bytes.append(contentsOf: UnsafeBufferPointer(rebasing: buf[start..<i])) }
                start = i + 1
                switch b {
                case 0x22: out.literal("\\\"")
                case 0x5C: out.literal("\\\\")
                case 0x08: out.literal("\\b")
                case 0x0C: out.literal("\\f")
                case 0x0A: out.literal("\\n")
                case 0x0D: out.literal("\\r")
                case 0x09: out.literal("\\t")
                default:
                    out.literal("\\u00")
                    out.byte(hexDigits[Int(b >> 4)])
                    out.byte(hexDigits[Int(b & 0x0F)])
                }
            }
            if start < buf.count { out.bytes.append(contentsOf: UnsafeBufferPointer(rebasing: buf[start..<buf.count])) }
        }
        out.byte(0x22)
    }
}
