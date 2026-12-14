import AppKit
import CoffreKit
import SwiftUI

/// Couleurs, icônes et formes communes (mêmes principes que la version Windows : tuiles en carré arrondi,
/// arrondi proportionnel à la taille).
enum Theme {
    static func tileRadius(_ size: CGFloat) -> CGFloat { (size * 0.22).rounded() }

    /// Couleur de la robustesse (0 très faible … 4 excellent).
    static func strength(_ score: Int) -> Color { score <= 1 ? .red : score == 2 ? .orange : .green }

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
        guard h.count == 6, let v = UInt32(h, radix: 16) else { return .accentColor }
        return Color(red: Double((v >> 16) & 0xff) / 255, green: Double((v >> 8) & 0xff) / 255, blue: Double(v & 0xff) / 255)
    }
}

/// Tuile d'un élément : initiale du titre sur la couleur de sa catégorie, ou icône de la catégorie.
struct ItemIcon: View {
    let item: Item
    var size: CGFloat = 32

    var body: some View {
        RoundedRectangle(cornerRadius: Theme.tileRadius(size), style: .continuous)
            .fill(Theme.color(item.category).gradient)
            .frame(width: size, height: size)
            .overlay {
                if item.category == .login, let first = item.title.first, first.isLetter {
                    Text(String(first).uppercased()).font(.system(size: size * 0.45, weight: .semibold, design: .rounded)).foregroundStyle(.white)
                } else {
                    Image(systemName: Theme.symbol(item.category)).font(.system(size: size * 0.42, weight: .semibold)).foregroundStyle(.white)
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
}

/// Photo du profil en carré arrondi (même forme que les tuiles), ou initiales.
struct Avatar: View {
    let name: String
    let photo: String?
    var size: CGFloat = 32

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
        .clipShape(RoundedRectangle(cornerRadius: Theme.tileRadius(size), style: .continuous))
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

/// Logo de Coffre (cadenas blanc sur tuile bleue), pour l'écran de verrouillage sans photo.
struct LogoTile: View {
    var size: CGFloat = 88
    var body: some View {
        RoundedRectangle(cornerRadius: Theme.tileRadius(size), style: .continuous)
            .fill(LinearGradient(colors: [Color(red: 0.23, green: 0.53, blue: 0.97), Color(red: 0.10, green: 0.34, blue: 0.88)], startPoint: .top, endPoint: .bottom))
            .frame(width: size, height: size)
            .overlay(Image(systemName: "lock.fill").font(.system(size: size * 0.42, weight: .semibold)).foregroundStyle(.white))
    }
}
