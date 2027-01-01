import AppKit
import CoffreKit
import SwiftUI

/// Couleurs, icônes et formes communes (mêmes principes que la version Windows : tuiles en carré arrondi,
/// arrondi proportionnel à la taille).
enum Theme {
    static func tileRadius(_ size: CGFloat) -> CGFloat { (size * 0.28).rounded() }

    /// Couleur de la robustesse (0 très faible … 4 excellent).
    static func strength(_ score: Int) -> Color { score <= 1 ? alert : score == 2 ? warn : good }

    /// Bleu d'asukey (#0570EB, comme Windows 0.3.1), quand aucune couleur d'accent n'est choisie dans Apparence.
    static let asukeyBlue = Color(red: 0x05 / 255, green: 0x70 / 255, blue: 0xEB / 255)

    /// Couleurs des étapes de la sécurité de connexion (« Parcours », Windows 0.4.1) : mot de passe orange,
    /// 2FA jaune, clé d'accès vert, en pastilles pleines avec une coche foncée, les mêmes en clair et en sombre.
    static let stepPassword = hex("#F08C1A")
    static let stepTwoFactor = hex("#F2C230")
    static let stepPasskey = hex("#3CB867")
    static let stepInk = hex("#1F1604")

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

    // Surfaces du contenu : la page et la liste partagent un même fond, les tuiles sont neutres, un filet à peine visible.
    // Le verre reste réservé à la barre d'outils et à la barre latérale, dessinées par macOS.
    static let page = dynamic(light: 0xFFFFFF, dark: 0x1B1C21)
    static let list = page
    /// Fond neutre d'une tuile (coche, pièce jointe).
    static let tile = dynamic(light: 0xF1F2F5, dark: 0x2B2D34)
    static let card = dynamic(light: 0xFFFFFF, dark: 0x25262C)
    static let hairline = Color.primary.opacity(0.09)
    static let cardRadius: CGFloat = 12

    // Couleurs de la 1.0.1, les mêmes que sous Windows (Theme.cs) : une teinte par rubrique, éclaircie en sombre.
    static let hueHome: UInt32 = 0x0570EB, hueAll: UInt32 = 0x6A45F5, hueFavorites: UInt32 = 0xE08600, hueSentinel: UInt32 = 0x12924A
    static let hueArchive: UInt32 = 0xB4581B, hueTrash: UInt32 = 0xD92D3A, hueOther: UInt32 = 0x0A8AA6
    private static let hues: [UInt32] = [0x0570EB, 0x6A45F5, 0x12924A, 0xE08600, 0xD6336C, 0x0A8AA6, 0xB4581B]
    static func cycle(_ i: Int) -> UInt32 { hues[((i % hues.count) + hues.count) % hues.count] }

    /// Icône posée sur la page : la teinte, mêlée d'un tiers de blanc en sombre.
    static func glyph(_ hue: UInt32) -> Color { dynamic(light: hue, dark: mix(hue, 0xFFFFFF, 0.35)) }

    /// `part` de `other` dans `base`.
    static func mix(_ base: UInt32, _ other: UInt32, _ part: Double) -> UInt32 {
        [16, 8, 0].reduce(UInt32(0)) { out, shift in
            let a = Double((base >> UInt32(shift)) & 0xff), b = Double((other >> UInt32(shift)) & 0xff)
            return out | UInt32((a + (b - a) * part).rounded()) << UInt32(shift)
        }
    }

    static let menuPlate = dynamic(light: 0xFFFFFF, dark: 0x2C2D31)
    static let menuLine = dynamic(light: 0xD9DDE6, dark: 0x45474E)
    /// Éclat jaune : favoris de l'accueil et temps restant d'un code 2FA épinglé.
    static let spark = hex("#FFD21F")
    static let sparkInk = hex("#1A1B1F")
    /// Champ épinglé : la couleur d'accent, un rien plus sombre pour le texte blanc.
    static var pinFill: Color { shaded(0.08) }
    static var pinHover: Color { shaded(0.24) }
    private static func shaded(_ part: CGFloat) -> Color {
        let base = NSColor(accent).usingColorSpace(.sRGB) ?? .controlAccentColor
        return Color(nsColor: base.blended(withFraction: part, of: .black) ?? base)
    }

    /// Barre d'une étape de connexion absente.
    static let idleBar = dynamic(light: 0xB4B8C0, dark: 0x5E626B)
    /// Lueur rose puis violette, à droite d'une clé d'accès.
    static let passkeyGlow = LinearGradient(stops: [
        .init(color: dynamic(light: 0xFFFFFF, dark: 0x1B1C21), location: 0.3), .init(color: dynamic(light: 0xFFEDF3, dark: 0x3C2D36), location: 0.62),
        .init(color: dynamic(light: 0xE4DEFF, dark: 0x382B6D), location: 1),
    ], startPoint: .leading, endPoint: .trailing)
    static let passkeyInk = dynamic(light: 0x6A45F5, dark: 0xB3A2FF)

    /// Teinte d'un élément sans logo : fond léger et encre plus foncée (plus claire en sombre), tirés de son nom.
    static func tint(from text: String) -> (fill: Color, ink: Color) {
        let h = hue(text)
        let base = [h.r, h.g, h.b].reduce(UInt32(0)) { ($0 << 8) | UInt32(($1 * 255).rounded()) }
        return (dynamic(light: mix(base, 0xFFFFFF, 0.84), dark: mix(base, 0x1B1C21, 0.68)), dynamic(light: mix(base, 0x000000, 0.28), dark: mix(base, 0xFFFFFF, 0.5)))
    }

    /// Pastille d'alerte et points de la liste : rouge soutenu, lisible en blanc dessus dans les deux thèmes.
    static let alert = dynamic(light: 0xD1281C, dark: 0xE5483C)
    static let warn = dynamic(light: 0xC27803, dark: 0xF0A72E)
    static let good = dynamic(light: 0x1A8A2E, dark: 0x3CC56E)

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

    /// Icône d'un coffre, ou celle de son type quand aucune n'est choisie.
    static func vaultSymbol(_ ref: Vault.VaultRef) -> String {
        Vault.vaultIcons.contains(ref.icon) ? Vault.vaultSymbol(ref.icon) : ref.shared ? "person.2.fill" : "lock.fill"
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
        Preset("", L("Par défaut")), Preset("#E8EEF6", L("Brume")), Preset("#ECE8F7", L("Lavande")), Preset("#E3F2EC", L("Menthe")), Preset("#F3EDE3", L("Sable")),
        Preset("#F8E8EE", L("Pétale")), Preset("#2B3240", L("Ardoise")), Preset("#111827", L("Nuit")), Preset("#3B2346", L("Prune")), Preset("#1F3A32", L("Forêt")),
    ]
    static let accentPresets: [Preset] = [
        Preset("", L("Bleu asukey")), Preset("#7C3AED", L("Violet")), Preset("#DB2777", L("Rose")), Preset("#DC2626", L("Rouge")), Preset("#EA580C", L("Orange")),
        Preset("#CA8A04", L("Ambre")), Preset("#16A34A", L("Vert")), Preset("#0D9488", L("Turquoise")), Preset("#475569", L("Graphite")),
    ]
    /// Couleurs des coffres : la palette commune à Windows et à l'iPhone.
    static let vaultPresets: [Preset] = Vault.vaultPalette.map { Preset($0.hex, $0.name) }

    /// Même palette, avec la couleur actuelle d'un coffre quand elle n'en fait pas partie.
    static func vaultChoices(_ current: String) -> [Preset] {
        current.isEmpty || vaultPresets.contains { $0.hex.caseInsensitiveCompare(current) == .orderedSame }
            ? vaultPresets : vaultPresets + [Preset(current, L("Couleur actuelle"))]
    }

    static func date(_ ms: Int64) -> String { date(Date(timeIntervalSince1970: Double(ms) / 1000)) }

    static func date(_ d: Date) -> String {
        let f = DateFormatter()
        f.locale = Lang.locale; f.dateStyle = .medium; f.timeStyle = .short
        return f.string(from: d)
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

/// Tuile d'un élément : le logo du site s'il existe, sinon ses initiales (identifiant) ou l'icône de la catégorie, sur une
/// teinte légère.
struct ItemIcon: View {
    let item: Item
    var size: CGFloat = 32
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
        ZStack {
            if let logo {
                Image(nsImage: logo).resizable().interpolation(.high).clipShape(shape)
                    .overlay { shape.strokeBorder(Color.primary.opacity(0.12), lineWidth: 0.5) }
                    .transition(.opacity)
            } else if let letters = Self.letters(item) {
                let tint = Theme.tint(from: item.title)
                shape.fill(tint.fill)
                Text(letters).font(.system(size: size * 0.38, weight: .semibold)).foregroundStyle(tint.ink)
            } else {
                let tint = Theme.tint(from: item.category.label)
                shape.fill(tint.fill)
                Image(systemName: Theme.symbol(item.category)).font(.system(size: size * 0.38, weight: .medium)).foregroundStyle(tint.ink)
            }
        }
        .frame(width: size, height: size)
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
        guard !t.isEmpty else { return nil }
        let words = item.title.replacingOccurrences(of: "www.", with: "").split { !$0.isLetter && !$0.isNumber }
        if words.count > 1, let a = words[0].first, let b = words[1].first { return "\(a)\(b)".uppercased() }
        return t.prefix(1).uppercased() + t.dropFirst().prefix(1).lowercased()
    }
}

/// Repère d'un coffre : une petite pilule de sa couleur, avec son icône ou, sans icône choisie, la première lettre de son nom.
struct VaultPill: View {
    let name: String
    let color: String
    let icon: String
    var height: CGFloat = 18

    init(ref: Vault.VaultRef, height: CGFloat = 18) {
        self.init(name: ref.name, color: ref.color, icon: ref.icon, height: height)
    }

    init(name: String, color: String, icon: String, height: CGFloat = 18) {
        self.name = name; self.color = color; self.icon = icon; self.height = height
    }

    var body: some View {
        Capsule().fill(Theme.hex(color))
            .frame(width: (height * 1.45).rounded(), height: height)
            .overlay {
                Group {
                    if Vault.vaultIcons.contains(icon) {
                        Image(systemName: Vault.vaultSymbol(icon)).font(.system(size: height * 0.52, weight: .semibold))
                    } else {
                        Text(name.first(where: \.isLetter).map { String($0).uppercased() } ?? "•").font(.system(size: height * 0.62, weight: .bold, design: .rounded))
                    }
                }
                .foregroundStyle(.white)
            }
            .accessibilityHidden(true)
    }
}

/// Photo du profil ronde, partout dans l'app, ou initiales.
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
        .clipShape(Circle())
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
        let tint = Theme.strength(s.score)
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
        .help(L("\(s.label) · \(s.bits) bits d'entropie"))
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(L("Robustesse : \(s.label)"))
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
                .background(Capsule().fill(Color.primary.opacity(hover && enabled ? 0.08 : 0)))
                .opacity(enabled ? 1 : 0.4)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
        .help(help)
        .accessibilityLabel(help)
    }
}

/// Couleur d'accent d'asukey pour une fenêtre entière (chaque scène a la sienne : fenêtre, Réglages, pilule de Suki).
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

extension Color {
    /// Encre des tuiles : ne suit pas le blanc de la ligne sélectionnée, la tuile garde son fond.
    static let primaryInk = Theme.dynamic(light: 0x15171C, dark: 0xF3F4F6)
}

/// Action écrite à la couleur d'accent, sans cadre : un fond léger apparaît au survol.
struct QuietButton: View {
    let title: String
    let action: () -> Void
    @State private var hover = false
    @Environment(\.isEnabled) private var enabled

    init(_ title: String, action: @escaping () -> Void) { self.title = title; self.action = action }

    var body: some View {
        Button(action: action) {
            Text(title).font(.system(size: 14, weight: .medium)).foregroundStyle(Theme.link)
                .padding(.horizontal, 10).frame(height: 28)
                .background(Capsule().fill(Color.primary.opacity(hover && enabled ? 0.06 : 0)))
                .opacity(enabled ? 1 : 0.4)
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
    }
}

/// Bouton texte d'une barre (« Options », « Filtrer ») : un fond au survol, et tant que sa pilule est ouverte.
struct BarButton: ButtonStyle {
    var on = false
    var tint: Color = .primary

    func makeBody(configuration: Configuration) -> some View { Face(configuration: configuration, on: on, tint: tint) }

    private struct Face: View {
        let configuration: Configuration
        let on: Bool
        let tint: Color
        @State private var hover = false

        var body: some View {
            configuration.label.font(.system(size: 14, weight: .medium)).foregroundStyle(tint).lineLimit(1)
                .padding(.horizontal, 10).frame(height: 28)
                .background(Capsule().fill(Color.primary.opacity(on || configuration.isPressed ? 0.1 : hover ? 0.06 : 0)))
                .contentShape(Capsule())
                .onHover { hover = $0 }
        }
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
            .padding(.leading, 11).padding(.trailing, 15)
            .frame(height: 32)
            .background(Capsule().fill(Theme.accent))
            .brightness(configuration.isPressed ? -0.08 : 0)
            .opacity(enabled ? 1 : 0.4)
            .contentShape(Rectangle())
    }
}
