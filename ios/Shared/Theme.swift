import CoffreKit
import SwiftUI
import UIKit

/// Couleurs, icônes et formes communes, comme la version Windows : tuiles en carré arrondi (arrondi proportionnel
/// à la taille), couleur par catégorie, bleu asukey.
enum Theme {
    /// Bleu d'asukey (#0570EB, comme Windows 0.3.1 et la version Mac), plus clair en sombre et plus soutenu en contraste élevé.
    static let accent = Color(uiColor: UIColor { traits in
        let dark = traits.userInterfaceStyle == .dark
        let high = traits.accessibilityContrast == .high
        if dark && high { return UIColor(red: 0.55, green: 0.78, blue: 1, alpha: 1) }
        if dark { return UIColor(red: 0.35, green: 0.68, blue: 1, alpha: 1) }
        if high { return UIColor(red: 0, green: 0.27, blue: 0.68, alpha: 1) }
        return UIColor(red: 5 / 255, green: 112 / 255, blue: 235 / 255, alpha: 1)
    })
    /// Bleu plein des boutons (« Nouvel élément », réponse conseillée) : le même en clair et en sombre, texte blanc.
    static let accentFill = hex("#0570EB")
    /// Bleu et violet du logo.
    static let blue = hex("#2A8BFF")
    static let purple = hex("#6A45F5")
    static let brand = LinearGradient(colors: [blue, purple], startPoint: .topLeading, endPoint: .bottomTrailing)

    // Style pilule (1.0.0, mêmes règles que Windows et le Mac). Noir en clair, blanc en sombre : Suki et les pilules d'actions.
    static let pillFill = dynamic(light: 0x000000, dark: 0xFFFFFF)
    static let pillInk = dynamic(light: 0xFFFFFF, dark: 0x1A1B1F)
    static let pillDanger = dynamic(light: 0xFF9A90, dark: 0xB3261A)
    /// Violet exact du logo, en clair comme en sombre : ce qui t'identifie (le compte, la sécurité de connexion).
    static let idFill = purple
    static let idInk = Color.white
    static let idMuted = hex("#F0ECFF")
    /// Interrupteurs et curseurs : neutres. Pas blancs en sombre, le bouton blanc de l'interrupteur s'y perdrait.
    static let control = dynamic(light: 0x1A1B1F, dark: 0x8A8D96)

    // Surfaces (1.0.1) : une page gris clair, des cartes blanches posées dessus, un filet à peine visible.
    static let page = dynamic(light: 0xF3F4F7, dark: 0x101114)
    static let tile = dynamic(light: 0xFFFFFF, dark: 0x1D1E23)
    /// Tuile d'une icône posée sur une carte (`onCard`) ; sur la page, elle est de la couleur des cartes.
    static let inset = dynamic(light: 0xF1F2F5, dark: 0x2B2D34)
    /// Libellé d'un champ dans une carte : le violet du logo, assez foncé pour se lire en petit.
    static let label = dynamic(light: 0x5B3BE0, dark: 0xA794FF)
    /// Textes secondaires : plus foncés que le gris d'iOS, qui passe sous le contraste conseillé (4,5:1) sur fond blanc.
    static let quiet = dynamic(light: 0x5F626B, dark: 0xA6A9B2)
    static let hairline = Color.primary.opacity(0.09)
    static let alert = dynamic(light: 0xD1281C, dark: 0xFF6B5E)
    static let warn = dynamic(light: 0xA86400, dark: 0xF0A72E)
    static let good = dynamic(light: 0x1A8A2E, dark: 0x3CC56E)

    // Couleurs de la 1.0.1, les mêmes que sous Windows et sur Mac : une teinte par rubrique, éclaircie en sombre.
    static let hueHome: UInt32 = 0x0570EB, hueAll: UInt32 = 0x6A45F5, hueFavorites: UInt32 = 0xE08600, hueSentinel: UInt32 = 0x12924A
    static let hueArchive: UInt32 = 0xB4581B, hueTrash: UInt32 = 0xD92D3A, hueOther: UInt32 = 0x0A8AA6
    private static let hues: [UInt32] = [0x0570EB, 0x6A45F5, 0x12924A, 0xE08600, 0xD6336C, 0x0A8AA6, 0xB4581B]
    static func cycle(_ i: Int) -> UInt32 { hues[((i % hues.count) + hues.count) % hues.count] }

    /// Icône posée sur la page : la teinte, mêlée d'un tiers de blanc en sombre.
    static func glyph(_ hue: UInt32) -> Color { dynamic(light: hue, dark: mix(hue, 0xFFFFFF, 0.35)) }

    /// `part` de `other` dans `base`.
    static func mix(_ base: UInt32, _ other: UInt32, _ part: Double) -> UInt32 {
        var out: UInt32 = 0
        for shift in [UInt32(16), 8, 0] {
            let a = Double((base >> shift) & 0xff), b = Double((other >> shift) & 0xff)
            out |= UInt32((a + (b - a) * part).rounded()) << shift
        }
        return out
    }

    static let menuPlate = dynamic(light: 0xFFFFFF, dark: 0x2C2D31)
    static let menuLine = dynamic(light: 0xD9DDE6, dark: 0x45474E)
    /// Temps restant d'un code 2FA épinglé.
    static let spark = hex("#FFD21F")
    /// Champ épinglé : le bleu d'asukey, un rien plus sombre pour le texte blanc.
    static let pinFill = hex("#0567D8")

    // Les trois étapes de la sécurité de connexion.
    static let stepPassword = hex("#F08C1A")
    static let stepTwoFactor = hex("#F2C230")
    static let stepPasskey = hex("#3CB867")
    static let stepInk = hex("#1F1604")
    static let idleBar = dynamic(light: 0xB4B8C0, dark: 0x5E626B)
    /// Lueur rose puis violette, à droite d'une clé d'accès.
    static let passkeyGlow = LinearGradient(stops: [
        .init(color: tile, location: 0.3), .init(color: dynamic(light: 0xFFEDF3, dark: 0x3C2D36), location: 0.62),
        .init(color: dynamic(light: 0xE4DEFF, dark: 0x382B6D), location: 1),
    ], startPoint: .leading, endPoint: .trailing)
    static let passkeyInk = dynamic(light: 0x6A45F5, dark: 0xB3A2FF)

    /// Pastille posée sur le compte : hors ligne, ou enregistrement en attente.
    static let waiting = hex("#F08C1A")

    /// Couleur qui suit le thème clair ou sombre.
    static func dynamic(light: UInt32, dark: UInt32) -> Color {
        func ui(_ v: UInt32) -> UIColor {
            UIColor(red: CGFloat((v >> 16) & 0xff) / 255, green: CGFloat((v >> 8) & 0xff) / 255, blue: CGFloat(v & 0xff) / 255, alpha: 1)
        }
        return Color(uiColor: UIColor { t in t.userInterfaceStyle == .dark ? ui(dark) : ui(light) })
    }

    static func tileRadius(_ size: CGFloat) -> CGFloat { (size * 0.22).rounded() }

    static func symbol(_ c: Category) -> String {
        switch c {
        case .login: return "key"
        case .password: return "lock"
        case .card: return "creditcard"
        case .identity: return "person.text.rectangle"
        case .note: return "note.text"
        case .wifi: return "wifi"
        case .bank: return "building.columns"
        case .apikey: return "chevron.left.forwardslash.chevron.right"
        case .sshkey: return "terminal"
        case .environment: return "server.rack"
        case .document: return "doc"
        }
    }

    /// Libellé au pluriel, comme dans la barre latérale de Windows.
    static func plural(_ c: Category) -> String {
        switch c {
        case .login: return L("Identifiants")
        case .password: return L("Mots de passe")
        case .card: return L("Cartes bancaires")
        case .identity: return L("Identités")
        case .note: return L("Notes sécurisées")
        case .wifi: return L("Wi-Fi")
        case .bank: return L("Comptes bancaires")
        case .apikey: return L("Clés d'API")
        case .sshkey: return L("Clés SSH")
        case .environment: return L("Environnements")
        case .document: return L("Documents")
        }
    }

    /// Icône d'un coffre, en symbole SF : toutes celles du Mac sont dessinées.
    static func vaultSymbol(_ icon: String) -> String { Vault.vaultSymbol(icon) }

    /// Couleurs proposées pour un coffre, les mêmes que sur Mac et Windows : un coffre reçoit ainsi la même couleur partout.
    static let vaultPresets: [(hex: String, name: String)] = Vault.vaultPalette

    static func hex(_ s: String) -> Color {
        let h = s.trimmingCharacters(in: CharacterSet(charactersIn: "#"))
        guard h.count == 6, let v = UInt32(h, radix: 16) else { return accent }
        return Color(red: Double((v >> 16) & 0xff) / 255, green: Double((v >> 8) & 0xff) / 255, blue: Double(v & 0xff) / 255)
    }

    /// Texte et icône posés sur la couleur d'un coffre : blancs, ou foncés si la couleur est claire (orange, jaune).
    static func ink(on color: String) -> Color {
        guard let v = UInt32(color.trimmingCharacters(in: CharacterSet(charactersIn: "#")), radix: 16) else { return .white }
        func linear(_ byte: UInt32) -> Double { pow(Double(byte & 0xff) / 255, 2.2) }
        let light = 0.2126 * linear(v >> 16) + 0.7152 * linear(v >> 8) + 0.0722 * linear(v)
        return light > 0.36 ? hex("#2A1A00") : .white
    }

    static func date(_ ms: Int64) -> String {
        Date(timeIntervalSince1970: Double(ms) / 1000).formatted(date: .long, time: .shortened)
    }

    /// Code 2FA groupé par trois chiffres (« 123 456 »).
    static func spaced(_ code: String) -> String {
        code.count == 6 ? String(code.prefix(3)) + " " + String(code.suffix(3)) : code
    }

    static func capitalized(_ s: String) -> String { s.prefix(1).uppercased() + s.dropFirst() }

    /// Teinte stable tirée d'un nom, la même que sous Windows (Theme.FromText) : un site garde sa couleur partout.
    private static func base(_ text: String) -> UInt32 {
        var h: Int32 = 0
        for u in text.lowercased().utf16 { h = h &* 31 &+ Int32(u) }
        let deg = Double(abs(Int(h) % 360))
        let c = (1 - abs(2 * 0.48 - 1)) * 0.55
        let x = c * (1 - abs((deg / 60).truncatingRemainder(dividingBy: 2) - 1))
        let m = 0.48 - c / 2
        let rgb: [Double]
        switch deg {
        case ..<60: rgb = [c, x, 0]
        case ..<120: rgb = [x, c, 0]
        case ..<180: rgb = [0, c, x]
        case ..<240: rgb = [0, x, c]
        case ..<300: rgb = [x, 0, c]
        default: rgb = [c, 0, x]
        }
        var out: UInt32 = 0
        for v in rgb { out = (out << 8) | UInt32(((v + m) * 255).rounded()) }
        return out
    }

    /// Tuile d'un élément sans logo : fond léger et encre plus foncée (plus claire en sombre), tirés de son nom.
    static func tint(from text: String) -> (fill: Color, ink: Color) {
        let b = base(text)
        return (dynamic(light: mix(b, 0xFFFFFF, 0.84), dark: mix(b, 0x1B1C21, 0.68)), dynamic(light: mix(b, 0x000000, 0.28), dark: mix(b, 0xFFFFFF, 0.5)))
    }

    /// Initiales de deux mots (« NM » pour Nébula Mail), sinon les deux premières lettres (« Je » pour Jellyfin).
    static func initials(_ title: String) -> String {
        let words = title.replacingOccurrences(of: "www.", with: "").split { !$0.isLetter && !$0.isNumber }
        guard let first = words.first, let a = first.first else { return "?" }
        if words.count > 1, let b = words[1].first { return String(a).uppercased() + String(b).uppercased() }
        return String(a).uppercased() + first.dropFirst().prefix(1).lowercased()
    }
}

extension EnvironmentValues {
    /// Dans une carte blanche : les tuiles des icônes y sont grises.
    @Entry var onCard = false
}

/// Tuile d'un élément : logo du site quand il est connu (téléchargé depuis le site lui-même), sinon deux lettres ou
/// l'icône de la catégorie, sur une tuile teintée d'après le nom.
struct ItemIcon: View {
    let item: Item
    var size: CGFloat = 40
    @State private var logo: UIImage?
    @AppStorage(SiteLogos.settingKey) private var logosOn = true

    var body: some View {
        Group {
            if let logo {
                Image(uiImage: logo).resizable().interpolation(.high).scaledToFit()
                    .frame(width: size, height: size)
                    .clipShape(RoundedRectangle(cornerRadius: Theme.tileRadius(size), style: .continuous))
                    .overlay(RoundedRectangle(cornerRadius: Theme.tileRadius(size), style: .continuous).strokeBorder(Theme.hairline, lineWidth: 0.5))
            } else if item.category == .login || item.category == .password {
                let tint = Theme.tint(from: item.title)
                RoundedRectangle(cornerRadius: Theme.tileRadius(size), style: .continuous)
                    .fill(tint.fill)
                    .frame(width: size, height: size)
                    .overlay {
                        Text(Theme.initials(item.title))
                            .font(.system(size: size * 0.38, weight: .semibold))
                            .foregroundStyle(tint.ink)
                    }
            } else {
                CategoryIcon(category: item.category, size: size)
            }
        }
        .task(id: "\(item.host)|\(logosOn)") {
            guard logosOn, !item.host.isEmpty else { logo = nil; return }
            if let img = SiteLogos.cached(item.host) { logo = img; return }
            let img = await SiteLogos.shared.logo(for: item.host)
            withAnimation(.easeOut(duration: 0.2)) { logo = img }
        }
        .accessibilityHidden(true)
    }
}

/// Icône d'une rubrique ou d'un réglage : symbole sur un rond, gris ou dans sa teinte.
struct SoftIcon: View {
    let symbol: String
    var size: CGFloat = 36
    var hue: UInt32?

    var body: some View {
        let tint = hue.map(Theme.glyph)
        Circle().fill(tint?.opacity(0.13) ?? Color.primary.opacity(0.07))
            .frame(width: size, height: size)
            .overlay(Image(systemName: symbol).font(.system(size: size * 0.42, weight: .medium)).foregroundStyle(tint ?? Color.primary))
            .accessibilityHidden(true)
    }
}

/// Repère d'un coffre : une pilule de sa couleur, avec son icône ou, sans icône choisie, la première lettre de son nom. Comme sur Mac.
struct VaultPill: View {
    let name: String
    let color: String
    let icon: String
    var height: CGFloat = 25

    init(ref: Vault.VaultRef, height: CGFloat = 25) {
        self.init(name: ref.name, color: ref.color, icon: ref.icon, height: height)
    }

    init(name: String, color: String, icon: String, height: CGFloat = 25) {
        self.name = name; self.color = color; self.icon = icon; self.height = height
    }

    var body: some View {
        Capsule().fill(Theme.hex(color))
            .frame(width: (height * 1.45).rounded(), height: height)
            .overlay {
                Group {
                    if Vault.vaultIcons.contains(icon) {
                        Image(systemName: Theme.vaultSymbol(icon)).font(.system(size: height * 0.52, weight: .semibold))
                    } else {
                        Text(name.first(where: \.isLetter).map { String($0).uppercased() } ?? "•").font(.system(size: height * 0.62, weight: .bold, design: .rounded))
                    }
                }
                .foregroundStyle(Theme.ink(on: color))
            }
            .accessibilityHidden(true)
    }

    /// La même pilule en image, pour un menu : iOS y dessine les icônes en une seule couleur.
    @MainActor static func image(_ ref: Vault.VaultRef) -> Image {
        let renderer = ImageRenderer(content: VaultPill(ref: ref, height: 20))
        renderer.scale = 3
        return Image(uiImage: (renderer.uiImage ?? UIImage()).withRenderingMode(.alwaysOriginal))
    }
}

/// Robustesse d'un mot de passe : pastille teintée et jauge de 4 traits, comme sous Windows.
struct StrengthBadge: View {
    let password: String
    var body: some View {
        let s = Strength.evaluate(password)
        let tint = s.score <= 1 ? Theme.alert : s.score == 2 ? Theme.warn : Theme.good
        HStack(spacing: 7) {
            Text(s.label).font(.footnote.weight(.semibold)).foregroundStyle(tint)
            HStack(spacing: 2.5) {
                ForEach(0..<4, id: \.self) { i in
                    Capsule().fill(i < max(1, s.score) ? tint : tint.opacity(0.22)).frame(width: 9, height: 4)
                }
            }
        }
        .padding(.horizontal, 10).padding(.vertical, 5)
        .background(Capsule().fill(tint.opacity(0.12)))
        .fixedSize()
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(L("Robustesse : \(s.label)"))
    }
}

/// Tuile d'une catégorie, dans sa teinte.
struct CategoryIcon: View {
    let category: Category
    var size: CGFloat = 30
    var body: some View {
        let tint = Theme.tint(from: category.label)
        RoundedRectangle(cornerRadius: Theme.tileRadius(size), style: .continuous)
            .fill(tint.fill)
            .frame(width: size, height: size)
            .overlay(Image(systemName: Theme.symbol(category)).font(.system(size: size * 0.42, weight: .medium)).foregroundStyle(tint.ink))
    }
}

/// Logo d'asukey (0.3.2, « serrure monumentale ») : tête ronde en dégradé bleu-violet sur un corps évasé violet,
/// dans une tuile blanche. Mêmes proportions que docs/logo/asukey-logo.svg (grille de 64) et que la version Mac.
struct LogoMark: View {
    var size: CGFloat = 96
    /// Sans tuile blanche : la serrure seule (sur un fond déjà clair).
    var bare = false

    var body: some View {
        let k = size / 64
        ZStack(alignment: .topLeading) {
            if !bare {
                RoundedRectangle(cornerRadius: 14 * k, style: .continuous)
                    .fill(Color.white)
                    .shadow(color: Color(red: 0.24, green: 0.31, blue: 0.63).opacity(0.18), radius: 6 * k, y: 2 * k)
                    .overlay(RoundedRectangle(cornerRadius: 14 * k, style: .continuous).strokeBorder(Color.black.opacity(0.06), lineWidth: max(0.5, k * 0.5)))
            }
            Keyhole()
                .fill(LinearGradient(colors: [Theme.hex("#8A6BFF"), Theme.hex("#5B3BEF")], startPoint: .top, endPoint: .bottom))
            Circle()
                .fill(LinearGradient(colors: [Theme.hex("#2A8BFF"), Theme.hex("#6A45F5")], startPoint: .topLeading, endPoint: .bottomTrailing))
                .frame(width: 30 * k, height: 30 * k)
                .offset(x: 17 * k, y: 9 * k)
        }
        .frame(width: size, height: size, alignment: .topLeading)
        .accessibilityLabel("asukey")
    }
}

/// Corps de la serrure du logo : trapèze aux coins bas arrondis (de y 33 à 55,5 sur 64).
struct Keyhole: Shape {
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

/// Photo du profil, ronde, ou initiales.
struct Avatar: View {
    let name: String
    let photo: String?
    var size: CGFloat = 44
    var tint = Theme.hex("#3B4BC8")

    var body: some View {
        Group {
            if let img = Avatar.image(photo) {
                Image(uiImage: img).resizable().scaledToFill()
            } else {
                ZStack {
                    tint
                    Text(initials).font(.system(size: size * 0.4, weight: .semibold)).foregroundStyle(.white)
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
    static func image(_ dataURL: String?) -> UIImage? {
        guard let s = dataURL, let comma = s.firstIndex(of: ","), let d = Data(base64Encoded: String(s[s.index(after: comma)...])) else { return nil }
        return UIImage(data: d)
    }
}

/// Carte de contenu : blanche sur la page grise, sans filet.
extension View {
    func card(cornerRadius: CGFloat = 24) -> some View {
        environment(\.onCard, true)
            .background(Theme.tile, in: .rect(cornerRadius: cornerRadius, style: .continuous))
    }
}

/// Mot de passe en couleurs, comme le générateur Windows : chiffres en bleu, symboles en rouge.
func coloredPassword(_ s: String) -> Text {
    s.reduce(Text(verbatim: "")) { acc, ch in
        let t = Text(verbatim: String(ch))
        if ch.isASCII && ch.isNumber { return Text("\(acc)\(t.foregroundStyle(Theme.accent))") }
        if !ch.isLetter && !ch.isNumber { return Text("\(acc)\(t.foregroundStyle(Theme.alert))") }
        return Text("\(acc)\(t)")
    }
}
