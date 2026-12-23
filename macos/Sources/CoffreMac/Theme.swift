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

    /// Couleur qui suit le thème clair ou sombre.
    static func dynamic(light: UInt32, dark: UInt32) -> Color {
        func ns(_ v: UInt32) -> NSColor {
            NSColor(srgbRed: CGFloat((v >> 16) & 0xff) / 255, green: CGFloat((v >> 8) & 0xff) / 255, blue: CGFloat(v & 0xff) / 255, alpha: 1)
        }
        return Color(nsColor: NSColor(name: nil) { a in a.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua ? ns(dark) : ns(light) })
    }

    /// Couleur choisie dans Apparence, sinon le bleu d'asukey : pour les éléments dessinés à la main, partout dans l'app.
    static var accent: Color {
        let hex = UserDefaults.standard.string(forKey: "accentColor") ?? ""
        return hex.isEmpty ? asukeyBlue : Self.hex(hex)
    }

    /// Texte et icônes à la couleur d'accent posés sur le contenu : éclaircis en sombre, où le bleu plein manque de contraste.
    static var link: Color {
        let base = NSColor(accent).usingColorSpace(.sRGB) ?? .controlAccentColor
        return Color(nsColor: NSColor(name: nil) { a in
            a.bestMatch(from: [.darkAqua, .aqua]) == .darkAqua ? (base.blended(withFraction: 0.35, of: .white) ?? base) : base
        })
    }

    // Surfaces du contenu : une page presque blanche, des cartes un ton au-dessus, un filet à peine visible.
    // Le verre reste réservé à la barre d'outils et à la barre latérale, dessinées par macOS.
    static let page = dynamic(light: 0xFAFAFB, dark: 0x1D1D1F)
    static let list = dynamic(light: 0xFFFFFF, dark: 0x202022)
    static let card = dynamic(light: 0xFFFFFF, dark: 0x29292C)
    static let hairline = Color.primary.opacity(0.09)
    static let cardRadius: CGFloat = 12

    /// Pastille d'alerte et points de la liste : rouge soutenu, lisible en blanc dessus dans les deux thèmes.
    static let alert = dynamic(light: 0xD1281C, dark: 0xE5483C)
    static let warn = dynamic(light: 0xC27803, dark: 0xF0A72E)
    static let good = dynamic(light: 0x1A8A2E, dark: 0x3CC56E)

    /// Couleur de la tuile de chaque catégorie (Theme.CategoryColor sous Windows).
    static func color(_ c: Category) -> Color {
        switch c {
        case .login: return hex("#0A66F0")
        case .password: return hex("#5B5BD6")
        case .card: return hex("#0F8A6A")
        case .identity: return hex("#C2410C")
        case .note: return hex("#B7791F")
        case .wifi: return hex("#0E7490")
        case .bank: return hex("#7C3AED")
        case .apikey: return hex("#475569")
        case .sshkey: return hex("#334155")
        case .environment: return hex("#0F766E")
        case .document: return hex("#2563EB")
        }
    }

    /// Teinte stable tirée d'un nom, la même que sous Windows (Theme.FromText) : un site garde sa couleur partout.
    static func hue(_ text: String) -> (r: Double, g: Double, b: Double) {
        var h: Int32 = 0
        for u in text.lowercased().utf16 { h = h &* 31 &+ Int32(u) }
        let deg = Double(abs(h % 360))
        let c = (1 - abs(2 * 0.48 - 1)) * 0.55
        let x = c * (1 - abs((deg / 60).truncatingRemainder(dividingBy: 2) - 1))
        let m = 0.48 - c / 2
        let t: (Double, Double, Double)
        switch deg {
        case ..<60: t = (c, x, 0)
        case ..<120: t = (x, c, 0)
        case ..<180: t = (0, c, x)
        case ..<240: t = (0, x, c)
        case ..<300: t = (x, 0, c)
        default: t = (c, 0, x)
        }
        return (t.0 + m, t.1 + m, t.2 + m)
    }

    static func color(from text: String) -> Color {
        let h = hue(text)
        return Color(red: h.r, green: h.g, blue: h.b)
    }

    /// Fond et encre d'un monogramme : pastel et encre foncée en clair, l'inverse en sombre.
    static func monogram(_ text: String) -> (fill: Color, ink: Color) {
        let h = hue(text)
        func mix(_ to: Double, _ k: Double) -> UInt32 {
            func ch(_ v: Double) -> UInt32 { UInt32(((v + (to - v) * k) * 255).rounded()) }
            return ch(h.r) << 16 | ch(h.g) << 8 | ch(h.b)
        }
        return (dynamic(light: mix(1, 0.74), dark: mix(0, 0.52)), dynamic(light: mix(0, 0.5), dark: mix(1, 0.66)))
    }

    /// Icône d'un coffre : clés de VaultLook.Icons (Windows 0.2.0) traduites en symboles SF.
    static func vaultSymbol(_ ref: Vault.VaultRef) -> String {
        switch ref.icon {
        case "briefcase": return "briefcase.fill"
        case "home": return "house.fill"
        case "people": return "person.2.fill"
        case "heart": return "heart.fill"
        case "card": return "creditcard.fill"
        case "code": return "chevron.left.forwardslash.chevron.right"
        case "game": return "gamecontroller.fill"
        case "plane": return "airplane"
        case "school": return "graduationcap.fill"
        case "star": return "star.fill"
        case "shield": return "shield.fill"
        case "lock": return "lock.fill"
        default: return ref.shared ? "person.2.fill" : "lock.fill"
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

/// Tuile d'un élément, comme sous Windows : deux lettres sur un pastel propre au nom pour un identifiant, icône blanche
/// sur la couleur de la catégorie pour le reste. Un point de la couleur du coffre peut mordre sur le coin.
struct ItemIcon: View {
    let item: Item
    var size: CGFloat = 32
    /// Couleur du coffre, montrée quand la liste mélange plusieurs coffres.
    var vaultColor: Color?
    /// Faux pendant une saisie : seul un logo déjà connu est montré, rien n'est demandé pour une adresse à moitié tapée.
    var download = true
    @State private var loaded: (host: String, image: NSImage)?
    @AppStorage(SiteLogos.settingKey) private var logosOn = true

    /// Site dont le logo remplace les initiales (identifiants et mots de passe, comme sous Windows).
    private var host: String { logosOn && (item.category == .login || item.category == .password) ? item.host : "" }

    private var logo: NSImage? {
        guard !host.isEmpty else { return nil }
        return SiteLogos.shared.cached(host) ?? (loaded?.host == host ? loaded?.image : nil)
    }

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: Theme.tileRadius(size), style: .continuous)
        let dot = (size * 0.3).rounded()
        ZStack {
            if let logo {
                Image(nsImage: logo).resizable().interpolation(.high).clipShape(shape)
                    .overlay { shape.strokeBorder(Color.primary.opacity(0.12), lineWidth: 0.5) }
                    .transition(.opacity)
            } else if let letters = Self.letters(item) {
                let tone = Theme.monogram(item.title)
                shape.fill(tone.fill)
                Text(letters).font(.system(size: size * 0.4, weight: .semibold, design: .rounded)).foregroundStyle(tone.ink)
            } else {
                shape.fill(Theme.color(item.category).gradient)
                Image(systemName: Theme.symbol(item.category)).font(.system(size: size * 0.42, weight: .semibold)).foregroundStyle(.white)
            }
        }
        .frame(width: size, height: size)
        // Le coin est évidé autour du point : il reste net sur la page comme sur la sélection bleue.
        .mask {
            shape.overlay(alignment: .bottomTrailing) {
                if vaultColor != nil {
                    Circle().frame(width: dot + 4, height: dot + 4).offset(x: 4, y: 4).blendMode(.destinationOut)
                }
            }
            .compositingGroup()
        }
        .overlay(alignment: .bottomTrailing) {
            if let vaultColor { Circle().fill(vaultColor).frame(width: dot, height: dot).offset(x: 2, y: 2) }
        }
        .accessibilityHidden(true)
        .task(id: host) {
            let host = host
            guard download, !host.isEmpty, SiteLogos.shared.cached(host) == nil,
                  let image = await SiteLogos.shared.logo(for: host), !Task.isCancelled else { return }
            withAnimation(.easeOut(duration: 0.2)) { loaded = (host, image) }
        }
    }

    private static func letters(_ item: Item) -> String? {
        guard item.category == .login || item.category == .password else { return nil }
        let t = item.title.replacingOccurrences(of: "www.", with: "").filter { $0.isLetter || $0.isNumber }
        guard let first = t.first else { return nil }
        return String(first).uppercased() + t.dropFirst().prefix(1)
    }
}

/// Tuile d'un coffre : carré arrondi de sa couleur et son icône.
struct VaultTile: View {
    let ref: Vault.VaultRef
    var size: CGFloat = 18

    var body: some View {
        RoundedRectangle(cornerRadius: (size * 0.26).rounded(), style: .continuous)
            .fill(Theme.hex(ref.color).gradient)
            .frame(width: size, height: size)
            .overlay(Image(systemName: Theme.vaultSymbol(ref)).font(.system(size: size * 0.5, weight: .semibold)).foregroundStyle(.white))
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
                    Theme.color(from: name)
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

/// Logo d'asukey (0.3.2, « serrure monumentale ») : tête ronde en dégradé bleu-violet sur un corps évasé violet,
/// dans une tuile blanche. Dessiné ici (mêmes proportions que docs/logo/asukey-logo.svg, grille de 64).
struct LogoTile: View {
    var size: CGFloat = 88

    var body: some View {
        let k = size / 64
        RoundedRectangle(cornerRadius: 14 * k, style: .continuous)
            .fill(Color.white)
            .overlay(RoundedRectangle(cornerRadius: 14 * k, style: .continuous).strokeBorder(Color.black.opacity(0.08), lineWidth: max(0.5, k * 0.5)))
            .overlay { KeyholeMark(size: size) }
            .frame(width: size, height: size)
            .accessibilityHidden(true)
    }
}

/// La serrure du logo seule, sans tuile (fiche vide).
struct KeyholeMark: View {
    var size: CGFloat

    var body: some View {
        let k = size / 64
        ZStack(alignment: .topLeading) {
            KeyholeBody()
                .fill(LinearGradient(colors: [Theme.hex("#8A6BFF"), Theme.hex("#5B3BEF")], startPoint: .top, endPoint: .bottom))
            Circle()
                .fill(LinearGradient(colors: [Theme.hex("#2A8BFF"), Theme.hex("#6A45F5")], startPoint: .topLeading, endPoint: .bottomTrailing))
                .frame(width: 30 * k, height: 30 * k)
                .offset(x: 17 * k, y: 9 * k)
        }
        .frame(width: size, height: size, alignment: .topLeading)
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

/// Robustesse d'un mot de passe, comme sous Windows : une pastille teintée, le niveau et une jauge de 4 traits.
struct StrengthBadge: View {
    let password: String

    var body: some View {
        let s = Strength.evaluate(password)
        let tint = s.score <= 1 ? Theme.alert : s.score == 2 ? Theme.warn : Theme.good
        HStack(spacing: 8) {
            Text(s.label).font(.callout.weight(.medium)).foregroundStyle(tint)
            HStack(spacing: 2.5) {
                ForEach(0..<4, id: \.self) { i in
                    Capsule().fill(i < max(1, s.score) ? tint : tint.opacity(0.22)).frame(width: 11, height: 4)
                }
            }
        }
        .padding(.horizontal, 10).padding(.vertical, 4)
        .background(Capsule().fill(tint.opacity(0.11)))
        .fixedSize()
        .help("\(s.label) · \(s.bits) bits d'entropie")
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Robustesse : \(s.label)")
    }
}

/// Petite étiquette (tag, gravité, rôle).
struct Chip: View {
    let text: String
    var tint: Color = .secondary

    var body: some View {
        Text(text).font(.callout.weight(.medium)).foregroundStyle(tint)
            .lineLimit(1)
            .padding(.horizontal, 9).padding(.vertical, 2.5)
            .background(Capsule().fill(tint.opacity(0.13)))
    }
}

/// Carte du contenu : un ton au-dessus de la page, filet fin. Les lignes se séparent avec `CardDivider`.
struct Card<Content: View>: View {
    @ViewBuilder let content: Content

    var body: some View {
        let shape = RoundedRectangle(cornerRadius: Theme.cardRadius, style: .continuous)
        VStack(alignment: .leading, spacing: 0) { content }
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(Theme.card)
            .clipShape(shape)
            .overlay(shape.strokeBorder(Theme.hairline))
    }
}

struct CardDivider: View {
    var inset: CGFloat = 16
    var body: some View { Rectangle().fill(Theme.hairline).frame(height: 1).padding(.leading, inset) }
}

/// Bouton-icône discret : l'icône s'entoure d'un fond au survol, avec une vraie zone de clic.
struct IconButton: View {
    let symbol: String
    let help: String
    var tint: Color = .secondary
    let action: () -> Void
    @State private var hover = false
    @Environment(\.isEnabled) private var enabled

    init(_ symbol: String, _ help: String, tint: Color = .secondary, action: @escaping () -> Void) {
        self.symbol = symbol; self.help = help; self.tint = tint; self.action = action
    }

    var body: some View {
        Button(action: action) {
            Image(systemName: symbol).font(.system(size: 13, weight: .medium)).foregroundStyle(tint)
                .frame(width: 28, height: 26)
                .background(RoundedRectangle(cornerRadius: 7, style: .continuous).fill(Color.primary.opacity(hover && enabled ? 0.08 : 0)))
                .opacity(enabled ? 1 : 0.4)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
        .help(help)
        .accessibilityLabel(help)
    }
}

/// Couleur d'accent d'asukey pour une fenêtre entière (chaque scène a la sienne : fenêtre, Réglages, accès rapide).
struct AccentTint: ViewModifier {
    @AppStorage("accentColor") private var accent = ""
    func body(content: Content) -> some View { content.tint(accent.isEmpty ? Theme.asukeyBlue : Theme.hex(accent)) }
}

extension View {
    /// Pas d'anneau de focus du système (macOS 14 et plus) : pour un champ qui dessine déjà le sien.
    @ViewBuilder
    func withoutFocusRing() -> some View {
        if #available(macOS 14, *) { focusEffectDisabled() } else { self }
    }
}

/// Bouton plein à la couleur d'accent, avec son texte, pour la barre du haut.
struct FilledToolbarButton: ButtonStyle {
    @Environment(\.isEnabled) private var enabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .labelStyle(.titleAndIcon)
            .font(.system(size: 13.5, weight: .medium))
            .foregroundStyle(.white)
            .fixedSize()
            .padding(.horizontal, 13)
            .frame(height: 30)
            .background(RoundedRectangle(cornerRadius: 7, style: .continuous).fill(Theme.accent))
            .brightness(configuration.isPressed ? -0.08 : 0)
            .opacity(enabled ? 1 : 0.4)
            .contentShape(Rectangle())
    }
}
