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

    // Surfaces : la page et les listes partagent un même fond, les tuiles sont neutres, un filet à peine visible.
    static let page = dynamic(light: 0xFFFFFF, dark: 0x1B1C21)
    static let tile = dynamic(light: 0xF1F2F5, dark: 0x2B2D34)
    /// Textes secondaires : plus foncés que le gris d'iOS, qui passe sous le contraste conseillé (4,5:1) sur fond blanc.
    static let quiet = dynamic(light: 0x5F626B, dark: 0xA6A9B2)
    static let hairline = Color.primary.opacity(0.09)
    static let alert = dynamic(light: 0xD1281C, dark: 0xFF6B5E)
    static let warn = dynamic(light: 0xA86400, dark: 0xF0A72E)
    static let good = dynamic(light: 0x1A8A2E, dark: 0x3CC56E)

    /// Étapes de la sécurité de connexion : pastilles pleines avec une coche foncée, les mêmes en clair et en sombre.
    static let stepPassword = hex("#F08C1A")
    static let stepTwoFactor = hex("#F2C230")
    static let stepPasskey = hex("#2FAE62")
    static let stepInk = hex("#1C1500")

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
        case .login: return "Identifiants"
        case .password: return "Mots de passe"
        case .card: return "Cartes bancaires"
        case .identity: return "Identités"
        case .note: return "Notes sécurisées"
        case .wifi: return "Wi-Fi"
        case .bank: return "Comptes bancaires"
        case .apikey: return "Clés d'API"
        case .sshkey: return "Clés SSH"
        case .environment: return "Environnements"
        case .document: return "Documents"
        }
    }

    /// Icône d'un coffre : clés de VaultLook.Icons (Windows 0.2.0) traduites en symboles SF.
    static func vaultSymbol(_ icon: String) -> String {
        switch icon {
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
        default: return "lock.fill"
        }
    }

    /// Icônes proposées pour un coffre, mêmes clés que `Vault.vaultIcons` ; vide : la première lettre de son nom.
    static let vaultIcons: [(key: String, name: String)] = [
        ("", "Première lettre"), ("lock", "Cadenas"), ("home", "Maison"), ("briefcase", "Travail"), ("people", "Personnes"), ("heart", "Cœur"),
        ("card", "Carte bancaire"), ("code", "Code"), ("game", "Jeux"), ("plane", "Voyage"), ("school", "Études"), ("star", "Étoile"), ("shield", "Bouclier"),
    ]

    /// Couleurs proposées pour un coffre, les mêmes que sur Mac : un coffre reçoit ainsi la même couleur partout.
    static let vaultPresets: [(hex: String, name: String)] = [
        ("#1a6ef5", "Bleu"), ("#7c3aed", "Violet"), ("#db2777", "Rose"), ("#dc2626", "Rouge"), ("#ea580c", "Orange"),
        ("#ca8a04", "Ambre"), ("#16a34a", "Vert"), ("#0d9488", "Turquoise"), ("#475569", "Graphite"),
    ]

    static func hex(_ s: String) -> Color {
        let h = s.trimmingCharacters(in: CharacterSet(charactersIn: "#"))
        guard h.count == 6, let v = UInt32(h, radix: 16) else { return accent }
        return Color(red: Double((v >> 16) & 0xff) / 255, green: Double((v >> 8) & 0xff) / 255, blue: Double(v & 0xff) / 255)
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
    static func ink(from text: String) -> Color {
        var h: Int32 = 0
        for u in text.lowercased().utf16 { h = h &* 31 &+ Int32(u) }
        let hue = Double(abs(Int(h) % 360)) / 360
        return Color(uiColor: UIColor { t in
            t.userInterfaceStyle == .dark ? UIColor(hue: hue, saturation: 0.35, brightness: 0.92, alpha: 1)
                : UIColor(hue: hue, saturation: 0.75, brightness: 0.45, alpha: 1)
        })
    }

    /// Deux premières lettres du titre (« Je » pour Jellyfin), comme 1Password.
    static func initials(_ title: String) -> String {
        let letters = title.filter { $0.isLetter || $0.isNumber }
        guard let first = letters.first else { return "?" }
        let second = letters.dropFirst().first.map { String($0).lowercased() } ?? ""
        return String(first).uppercased() + second
    }
}

/// Tuile d'un élément : logo du site quand il est connu (téléchargé depuis le site lui-même), sinon deux lettres ou
/// l'icône de la catégorie sur une tuile neutre. La couleur vient des logos.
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
                RoundedRectangle(cornerRadius: Theme.tileRadius(size), style: .continuous)
                    .fill(Theme.tile)
                    .frame(width: size, height: size)
                    .overlay {
                        Text(Theme.initials(item.title))
                            .font(.system(size: size * 0.36, weight: .semibold))
                            .foregroundStyle(Theme.ink(from: item.title))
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

/// Icône d'une rubrique ou d'un réglage : symbole sur un rond gris, sans couleur.
struct SoftIcon: View {
    let symbol: String
    var size: CGFloat = 36

    var body: some View {
        Circle().fill(Color.primary.opacity(0.07))
            .frame(width: size, height: size)
            .overlay(Image(systemName: symbol).font(.system(size: size * 0.42, weight: .medium)).foregroundStyle(Color.primary))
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
                .foregroundStyle(.white)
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
        .accessibilityLabel("Robustesse : \(s.label)")
    }
}

/// Tuile d'une catégorie : neutre, comme les tuiles d'éléments.
struct CategoryIcon: View {
    let category: Category
    var size: CGFloat = 30
    var body: some View {
        RoundedRectangle(cornerRadius: Theme.tileRadius(size), style: .continuous)
            .fill(Theme.tile)
            .frame(width: size, height: size)
            .overlay(Image(systemName: Theme.symbol(category)).font(.system(size: size * 0.42, weight: .medium)).foregroundStyle(Color.primary))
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

    var body: some View {
        Group {
            if let img = Avatar.image(photo) {
                Image(uiImage: img).resizable().scaledToFill()
            } else {
                ZStack {
                    Theme.hex("#3B4BC8")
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

/// Carte de contenu (générateur) : surface à peine teintée, sans filet.
extension View {
    func card(cornerRadius: CGFloat = 26) -> some View {
        background(Color.primary.opacity(0.05), in: .rect(cornerRadius: cornerRadius))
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
