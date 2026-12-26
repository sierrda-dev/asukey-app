import Foundation

/// Une couleur bien différente pour chaque coffre.
extension Vault {
    /// En dessous de cet écart, deux couleurs se confondent dans une petite pilule (deux bleus voisins, deux violets voisins).
    static let sameColor = 0.06

    /// La couleur de `palette` la plus éloignée de celles déjà prises. Palette épuisée : ses couleurs reviennent dans l'ordre.
    public static func distinctColor(from palette: [String], used: [String]) -> String {
        guard !palette.isEmpty else { return validColor(nil) }
        guard !used.isEmpty else { return palette[0] }
        let gaps = palette.map { color in used.map { distance(color, $0) }.min() ?? 0 }
        guard let best = gaps.max(), best >= sameColor, let i = gaps.firstIndex(of: best) else { return palette[used.count % palette.count] }
        return palette[i]
    }

    /// Donne une autre couleur aux coffres personnels qui en ont une déjà prise. Les coffres de `settled` gardent la leur, comme
    /// les coffres partagés, dont la couleur est celle de tous les membres.
    public func spreadColors(palette: [String], settled: Set<String>) throws {
        let refs = vaults
        var used = refs.filter { $0.shared || settled.contains($0.id) }.map(\.color)
        var changes: [String: String] = [:]
        for ref in refs where !ref.shared && !settled.contains(ref.id) {
            var color = ref.color
            if used.contains(where: { Vault.distance($0, color) < Vault.sameColor }) {
                color = Vault.distinctColor(from: palette, used: used)
                changes[ref.id] = color
            }
            used.append(color)
        }
        guard !changes.isEmpty else { return }
        edit { d in
            d["vaults"] = .array((d["vaults"]?.array ?? []).map { (vault: JSON) -> JSON in
                guard let id = vault["id"]?.string, let color = changes[id] else { return vault }
                var v = vault
                v["color"] = .string(color)
                return v
            })
        }
        try save()
    }

    /// Écart perçu entre deux couleurs (Oklab) : 0 pour la même, environ 1 entre le noir et le blanc.
    static func distance(_ a: String, _ b: String) -> Double {
        let x = oklab(a), y = oklab(b)
        return zip(x, y).map { ($0 - $1) * ($0 - $1) }.reduce(0, +).squareRoot()
    }

    private static func oklab(_ hex: String) -> [Double] {
        let v = UInt32(validColor(hex).dropFirst(), radix: 16) ?? 0
        func linear(_ shift: UInt32) -> Double {
            let c = Double((v >> shift) & 0xff) / 255
            return c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4)
        }
        let r = linear(16), g = linear(8), b = linear(0)
        let l = cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b)
        let m = cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b)
        let s = cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b)
        return [0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
                1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
                0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s]
    }
}
