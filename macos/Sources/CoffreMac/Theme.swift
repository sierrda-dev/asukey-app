import AppKit
import CoffreKit
import SwiftUI

/// Couleurs, icônes et formes communes (mêmes principes que la version Windows : tuiles en carré arrondi,
/// arrondi proportionnel à la taille).
enum Theme {
    static func tileRadius(_ size: CGFloat) -> CGFloat { (size * 0.22).rounded() }

    /// Couleur de la robustesse (0 très faible … 4 excellent).
    static func strength(_ score: Int) -> Color { score <= 1 ? .red : score == 2 ? .orange : .green }

    /// Bleu d'asukey (#0570EB, comme Windows 0.3.1), quand aucune couleur d'accent n'est choisie dans Apparence.
    static let asukeyBlue = Color(red: 0x05 / 255, green: 0x70 / 255, blue: 0xEB / 255)

    /// Couleurs des étapes de la sécurité de connexion (« Parcours », Windows 0.4.1) : mot de passe orange,
    /// 2FA jaune, clé d'accès vert, en clair et en sombre.
    static let stepPassword = dynamic(light: 0xC25E00, dark: 0xF08A1C)
    static let stepTwoFactor = dynamic(light: 0xA87C00, dark: 0xF2C230)
    static let stepPasskey = dynamic(light: 0x0F7B0F, dark: 0x3CC56E)
    /// Libellés des champs de la fiche (Theme.FieldLabel sous Windows).
    static let fieldLabel = dynamic(light: 0x5B5FC7, dark: 0xA5A8F0)

    /// Couleur qui suit le thème clair ou sombre.
    static func dynamic(light: UInt32, dark: UInt32) -> Color {
        func ns(_ v: UInt32) -> NSColor {
            NSColor(srgbRed: CGFloat((v >> 16) & 0xff) / 255, green: CGFloat((v >> 8) & 0xff) / 255, blue: CGFloat(v & 0xff) / 255, alpha: 1)
        }
        return Color(nsColor: NSColor(name: nil) { a in a.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua ? ns(dark) : ns(light) })
    }

    static func color(_ c: Category) -> Color {
        switch c {
        case .login: return Color(red: 0.16, green: 0.43, blue: 0.96)
        case .password: return Color(red: 0.36, green: 0.36, blue: 0.85)
        case .card: return Color(red: 0.94, green: 0.55, blue: 0.11)
        case .identity: return Color(red: 0.10, green: 0.62, blue: 0.45)
        case .note: return Color(red: 0.93, green: 0.73, blue: 0.10)
        case .wifi: return Color(red: 0.05, green: 0.65, blue: 0.91)
        case .bank: return Color(red: 0.06, green: 0.46, blue: 0.43)
        case .apikey: return Color(red: 0.55, green: 0.36, blue: 0.96)
        case .sshkey: return Color(red: 0.20, green: 0.25, blue: 0.33)
        case .environment: return Color(red: 0.06, green: 0.46, blue: 0.43)
        case .document: return Color(red: 0.86, green: 0.15, blue: 0.47)
        }
    }

    static func symbol(_ c: Category) -> String {
        switch c {
        case .login: return "key.fill"
        case .password: return "lock.fill"
        case .card: return "creditcard.fill"
        case .identity: return "person.text.rectangle.fill"
        case .note: return "note.text"
        case .wifi: return "wifi"
        case .bank: return "building.columns.fill"
        case .apikey: return "curlybraces"
        case .sshkey: return "terminal.fill"
        case .environment: return "server.rack"
        case .document: return "doc.fill"
        }
    }

    /// Teintes proposées (mêmes que la version Windows) : barre latérale et couleur d'accent.
    struct Preset: Hashable {
        let hex: String
        let name: String
        init(_ hex: String, _ name: String) { self.hex = hex; self.name = name }
    }
    static let sidebarPresets: [Preset] = [
        Preset("", "Par défaut"), Preset("#E8EEF6", "Brume"), Preset("#ECE8F7", "Lavande"), Preset("#E3F2EC", "Menthe"), Preset("#F3EDE3", "Sable"),
        Preset("#F8E8EE", "Pétale"), Preset("#2B3240", "Ardoise"), Preset("#111827", "Nuit"), Preset("#3B2346", "Prune"), Preset("#1F3A32", "Forêt"),
    ]
    static let accentPresets: [Preset] = [
        Preset("", "Bleu asukey"), Preset("#7C3AED", "Violet"), Preset("#DB2777", "Rose"), Preset("#DC2626", "Rouge"), Preset("#EA580C", "Orange"),
        Preset("#CA8A04", "Ambre"), Preset("#16A34A", "Vert"), Preset("#0D9488", "Turquoise"), Preset("#475569", "Graphite"),
    ]
    /// Couleurs des coffres.
    static let vaultPresets: [Preset] = [
        Preset("#1a6ef5", "Bleu"), Preset("#7c3aed", "Violet"), Preset("#db2777", "Rose"), Preset("#dc2626", "Rouge"), Preset("#ea580c", "Orange"),
        Preset("#ca8a04", "Ambre"), Preset("#16a34a", "Vert"), Preset("#0d9488", "Turquoise"), Preset("#475569", "Graphite"),
    ]

    static func date(_ ms: Int64) -> String {
        let f = DateFormatter()
        f.locale = Locale(identifier: "fr_FR"); f.dateStyle = .medium; f.timeStyle = .short
        return f.string(from: Date(timeIntervalSince1970: Double(ms) / 1000))
    }

    /// Luminance relative d'une couleur « #RRGGBB » : sombre en dessous de 0,4.
    static func isDark(_ s: String) -> Bool {
        let h = s.trimmingCharacters(in: CharacterSet(charactersIn: "#"))
        guard h.count == 6, let v = UInt32(h, radix: 16) else { return false }
        func lin(_ c: UInt32) -> Double { let x = Double(c) / 255; return x <= 0.03928 ? x / 12.92 : pow((x + 0.055) / 1.055, 2.4) }
        return 0.2126 * lin((v >> 16) & 0xff) + 0.7152 * lin((v >> 8) & 0xff) + 0.0722 * lin(v & 0xff) < 0.4
    }

    /// Thème de l'application : « system », « light » ou « dark ».
    static func applyAppearance(_ theme: String) {
        NSApp.appearance = theme == "dark" ? NSAppearance(named: .darkAqua) : theme == "light" ? NSAppearance(named: .aqua) : nil
    }

    static func hexString(_ c: Color) -> String {
        guard let n = NSColor(c).usingColorSpace(.sRGB) else { return "" }
        return String(format: "#%02X%02X%02X", Int((n.redComponent * 255).rounded()), Int((n.greenComponent * 255).rounded()), Int((n.blueComponent * 255).rounded()))
    }

    static func hex(_ s: String) -> Color {
        let h = s.trimmingCharacters(in: CharacterSet(charactersIn: "#"))
        guard h.count == 6, let v = UInt32(h, radix: 16) else { return asukeyBlue }
        return Color(red: Double((v >> 16) & 0xff) / 255, green: Double((v >> 8) & 0xff) / 255, blue: Double(v & 0xff) / 255)
    }
}

/// Tuile d'un élément. Identifiant dont le titre commence par une lettre : deux premières lettres foncées sur un
/// fond pâle de la couleur de la catégorie (« Ma », « Ww »), comme les tuiles sans logo des gestionnaires Mac.
/// Autres catégories : icône blanche sur la couleur pleine de la catégorie.
struct ItemIcon: View {
    let item: Item
    var size: CGFloat = 32
    /// Sur une ligne sélectionnée (fond bleu), la tuile passe en blanc pour rester lisible.
    var onSelection = false

    var body: some View {
        let tint = Theme.color(item.category)
        let letters = Self.letters(item)
        RoundedRectangle(cornerRadius: Theme.tileRadius(size), style: .continuous)
            .fill(onSelection ? AnyShapeStyle(Color.white.opacity(0.92)) : letters == nil ? AnyShapeStyle(tint.gradient) : AnyShapeStyle(tint.opacity(0.16)))
            .frame(width: size, height: size)
            .overlay {
                if let letters {
                    Text(letters).font(.system(size: size * 0.38, weight: .bold, design: .rounded)).foregroundStyle(onSelection ? tint : tint)
                } else {
                    Image(systemName: Theme.symbol(item.category)).font(.system(size: size * 0.42, weight: .semibold)).foregroundStyle(onSelection ? tint : .white)
                }
            }
            .overlay(alignment: .bottomTrailing) {
                if item.fav && size >= 28 {
                    Image(systemName: "star.fill").font(.system(size: size * 0.28)).foregroundStyle(.yellow)
                        .shadow(color: .black.opacity(0.25), radius: 1).offset(x: 3, y: 3)
                }
            }
            .accessibilityHidden(true)
    }

    private static func letters(_ item: Item) -> String? {
        guard item.category == .login else { return nil }
        let t = item.title.replacingOccurrences(of: "www.", with: "").filter { $0.isLetter || $0.isNumber }
        guard let first = t.first, first.isLetter else { return nil }
        return String(first).uppercased() + (t.dropFirst().first.map { String($0).lowercased() } ?? "")
    }
}

/// Photo du profil en carré arrondi (même forme que les tuiles), ou initiales.
struct Avatar: View {
    let name: String
    let photo: String?
    var size: CGFloat = 32
    /// Rond (profil en bas de la barre latérale) plutôt que carré arrondi.
    var round = false

    var body: some View {
        Group {
            if let img = Avatar.image(photo) {
                Image(nsImage: img).resizable().scaledToFill()
            } else {
                ZStack {
                    Color.accentColor
                    Text(initials).font(.system(size: size * 0.4, weight: .semibold, design: .rounded)).foregroundStyle(.white)
                }
            }
        }
        .frame(width: size, height: size)
        .clipShape(RoundedRectangle(cornerRadius: round ? size / 2 : Theme.tileRadius(size), style: .continuous))
    }

    private var initials: String {
        let parts = name.split(separator: " ")
        if parts.isEmpty { return "?" }
        return (parts.count == 1 ? String(parts[0].prefix(1)) : String(parts[0].prefix(1)) + String(parts[parts.count - 1].prefix(1))).uppercased()
    }

    /// Image depuis une adresse « data:image/…;base64,… » (format des photos du profil).
    static func image(_ dataURL: String?) -> NSImage? {
        guard let s = dataURL, let comma = s.firstIndex(of: ","), let d = Data(base64Encoded: String(s[s.index(after: comma)...])) else { return nil }
        return NSImage(data: d)
    }
}

/// Logo d'asukey (0.3.2, « serrure monumentale ») : tête ronde en dégradé bleu-violet sur un corps évasé violet,
/// dans une tuile blanche. Dessiné ici (mêmes proportions que docs/logo/asukey-logo.svg, grille de 64).
struct LogoTile: View {
    var size: CGFloat = 88

    var body: some View {
        let k = size / 64
        RoundedRectangle(cornerRadius: 14 * k, style: .continuous)
            .fill(Color.white)
            .overlay(RoundedRectangle(cornerRadius: 14 * k, style: .continuous).strokeBorder(Color.black.opacity(0.08), lineWidth: max(0.5, k * 0.5)))
            .overlay {
                ZStack(alignment: .topLeading) {
                    KeyholeBody()
                        .fill(LinearGradient(colors: [Theme.hex("#8A6BFF"), Theme.hex("#5B3BEF")], startPoint: .top, endPoint: .bottom))
                    Circle()
                        .fill(LinearGradient(colors: [Theme.hex("#2A8BFF"), Theme.hex("#6A45F5")], startPoint: .topLeading, endPoint: .bottomTrailing))
                        .frame(width: 30 * k, height: 30 * k)
                        .offset(x: 17 * k, y: 9 * k)
                }
                .frame(width: size, height: size, alignment: .topLeading)
            }
            .frame(width: size, height: size)
            .accessibilityHidden(true)
    }
}

/// Corps de la serrure : trapèze aux coins bas arrondis (de y 33 à 55,5 sur 64).
private struct KeyholeBody: Shape {
    func path(in r: CGRect) -> Path {
        let k = r.width / 64
        func p(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: r.minX + x * k, y: r.minY + y * k) }
        var path = Path()
        path.move(to: p(25, 33))
        path.addLine(to: p(39, 33))
        path.addLine(to: p(43.6, 52.6))
        path.addQuadCurve(to: p(41.2, 55.5), control: p(44.2, 55.5))
        path.addLine(to: p(22.8, 55.5))
        path.addQuadCurve(to: p(20.4, 52.6), control: p(19.8, 55.5))
        path.closeSubpath()
        return path
    }
}

/// Robustesse à droite du mot de passe : le niveau, puis une pastille de la couleur du niveau.
struct StrengthMark: View {
    let password: String

    var body: some View {
        let s = Strength.evaluate(password)
        let tint = Theme.strength(s.score)
        HStack(spacing: 6) {
            Text(s.label).font(.callout).foregroundStyle(.secondary)
            Circle().strokeBorder(tint, lineWidth: 2).frame(width: 14, height: 14)
                .overlay(Circle().fill(tint).frame(width: 7, height: 7))
        }
        .help("\(s.label) · \(s.bits) bits d'entropie")
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Robustesse : \(s.label)")
    }
}

/// Robustesse d'un mot de passe (comme Windows 0.3.1) : pastille teintée avec le niveau et jauge de 4 traits.
struct StrengthBadge: View {
    let password: String

    var body: some View {
        let s = Strength.evaluate(password)
        let tint = Theme.strength(s.score)
        HStack(spacing: 8) {
            HStack(spacing: 3) {
                ForEach(0..<4, id: \.self) { i in
                    Capsule().fill(i < max(1, s.score) ? tint : Color.secondary.opacity(0.22)).frame(width: 14, height: 4)
                }
            }
            Text(s.label).font(.caption.weight(.semibold)).foregroundStyle(tint)
                .padding(.horizontal, 7).padding(.vertical, 2)
                .background(Capsule().fill(tint.opacity(0.14)))
        }
        .help("\(s.label) · \(s.bits) bits d'entropie")
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Robustesse : \(s.label)")
    }
}
