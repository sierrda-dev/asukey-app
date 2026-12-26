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
    static let blue = Color(red: 59 / 255, green: 111 / 255, blue: 242 / 255)
    static let purple = Color(red: 139 / 255, green: 92 / 255, blue: 246 / 255)
    /// Suki : pilule noire en clair, blanche en sombre. Le visage suit l'inverse.
    static let pillFill = dynamic(light: 0x000000, dark: 0xFFFFFF)
    static let pillInk = dynamic(light: 0xFFFFFF, dark: 0x1A1B1F)
    static let brand = LinearGradient(colors: [blue, purple], startPoint: .topLeading, endPoint: .bottomTrailing)

    /// Étapes du Parcours de connexion (Windows 0.4.1, Theme.StepPassword/StepTwoFactor/StepPasskey) : mot de passe
    /// orange, 2FA jaune, clé d'accès vert, en clair et en sombre.
    static let stepPassword = dynamic(light: 0xC25E00, dark: 0xF08A1C)
    static let stepTwoFactor = dynamic(light: 0xA87C00, dark: 0xF2C230)
    static let stepPasskey = dynamic(light: 0x0F7B0F, dark: 0x3CC56E)

    /// Couleur qui suit le thème clair ou sombre.
    static func dynamic(light: UInt32, dark: UInt32) -> Color {
        func ui(_ v: UInt32) -> UIColor {
            UIColor(red: CGFloat((v >> 16) & 0xff) / 255, green: CGFloat((v >> 8) & 0xff) / 255, blue: CGFloat(v & 0xff) / 255, alpha: 1)
        }
        return Color(uiColor: UIColor { t in t.userInterfaceStyle == .dark ? ui(dark) : ui(light) })
    }

    static func tileRadius(_ size: CGFloat) -> CGFloat { (size * 0.22).rounded() }

    /// Couleur de la robustesse (0 très faible … 4 excellent).
    static func strength(_ score: Int) -> Color { score <= 1 ? .red : score == 2 ? .orange : .green }

    static func color(_ c: Category) -> Color {
        switch c {
        case .login: return dynamic(light: 0x1F63F0, dark: 0x5B93FF)
        case .password: return dynamic(light: 0x4A4AC4, dark: 0x8E8EF0)
        case .card: return dynamic(light: 0xC46E08, dark: 0xF0A43A)
        case .identity: return dynamic(light: 0x0E8A62, dark: 0x3DCAA0)
        case .note: return dynamic(light: 0xA67C00, dark: 0xE0B83A)
        case .wifi: return dynamic(light: 0x067EAE, dark: 0x3DB8E8)
        case .bank: return dynamic(light: 0x0C6B66, dark: 0x3CB8B0)
        case .apikey: return dynamic(light: 0x6D4AD4, dark: 0xA78BFA)
        case .sshkey: return dynamic(light: 0x334155, dark: 0x94A3B8)
        case .environment: return dynamic(light: 0x0C6B66, dark: 0x3CB8B0)
        case .document: return dynamic(light: 0xC2186A, dark: 0xF472B6)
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

    static func hex(_ s: String) -> Color {
        let h = s.trimmingCharacters(in: CharacterSet(charactersIn: "#"))
        guard h.count == 6, let v = UInt32(h, radix: 16) else { return accent }
        return Color(red: Double((v >> 16) & 0xff) / 255, green: Double((v >> 8) & 0xff) / 255, blue: Double(v & 0xff) / 255)
    }

    /// Libellés des champs de la fiche (Theme.FieldLabel sous Windows, fieldLabel sur Mac).
    static let label = dynamic(light: 0x5B5FC7, dark: 0xA5A8F0)

    /// « mardi 24 novembre 2026 à 10:12 ».
    static func longDate(_ ms: Int64) -> String {
        Date(timeIntervalSince1970: Double(ms) / 1000)
            .formatted(.dateTime.weekday(.wide).day().month(.wide).year().hour().minute())
    }

    static func date(_ ms: Int64) -> String {
        Date(timeIntervalSince1970: Double(ms) / 1000).formatted(date: .long, time: .shortened)
    }

    /// Code 2FA groupé par trois chiffres (« 123 456 »).
    static func spaced(_ code: String) -> String {
        code.count == 6 ? String(code.prefix(3)) + " " + String(code.suffix(3)) : code
    }

    static func capitalized(_ s: String) -> String { s.prefix(1).uppercased() + s.dropFirst() }

    /// Paliers de robustesse de la Sentinelle Windows (Security.cs, BucketOf) : bits d'entropie.
    static let bucketLabels = ["Fantastique", "Très bon", "Bon", "Faible", "Très faible"]
    static let bucketColors: [Color] = [
        Color(red: 0.30, green: 0.62, blue: 0.18), Color(red: 0.42, green: 0.78, blue: 0.24), Color(red: 0.64, green: 0.86, blue: 0.33),
        Color(red: 0.95, green: 0.80, blue: 0.25), Color(red: 0.95, green: 0.55, blue: 0.20),
    ]
    /// Teinte lisible d'un palier (texte et jauge), en clair et en sombre : vert, vert, vert clair, ambre, orange.
    static func bucketTint(_ b: Int) -> Color {
        switch b {
        case 0, 1: return dynamic(light: 0x0F7B0F, dark: 0x3CC56E)
        case 2: return dynamic(light: 0x3F7D12, dark: 0x9BD65A)
        case 3: return dynamic(light: 0xA87C00, dark: 0xF2C230)
        default: return dynamic(light: 0xC25E00, dark: 0xF08A1C)
        }
    }

    static func bucket(_ bits: Int) -> Int { bits >= 100 ? 0 : bits >= 80 ? 1 : bits >= 60 ? 2 : bits >= 40 ? 3 : 4 }

    /// Appréciation du score (cadran de la Sentinelle), comme Windows.
    static func verdict(_ score: Int) -> String {
        score >= 90 ? "Fantastique" : score >= 75 ? "Très bon" : score >= 55 ? "Bon" : score >= 35 ? "Moyen" : "Faible"
    }

    /// Couleur pastel stable pour un titre (tuile à deux lettres).
    static func pastel(_ title: String) -> Color {
        let palette: [Color] = [.yellow, .green, .mint, .teal, .cyan, .blue, .indigo, .purple, .pink, .orange]
        let sum = title.lowercased().unicodeScalars.reduce(0) { ($0 &* 31 &+ Int($1.value)) & 0xFFFF }
        return palette[sum % palette.count]
    }

    /// Deux premières lettres du titre (« Je » pour Jellyfin), comme 1Password.
    static func initials(_ title: String) -> String {
        let letters = title.filter { $0.isLetter || $0.isNumber }
        guard let first = letters.first else { return "?" }
        let second = letters.dropFirst().first.map { String($0).lowercased() } ?? ""
        return String(first).uppercased() + second
    }
}

/// Tuile d'un élément, comme 1Password et la version Windows : logo du site quand il est connu (téléchargé depuis
/// le site lui-même), sinon deux lettres sur un fond pastel pour un identifiant, ou l'icône de la catégorie.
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
            } else if item.category == .login || item.category == .password {
                let tint = Theme.pastel(item.title)
                RoundedRectangle(cornerRadius: Theme.tileRadius(size), style: .continuous)
                    .fill(tint.opacity(0.28))
                    .frame(width: size, height: size)
                    .overlay {
                        Text(Theme.initials(item.title))
                            .font(.system(size: size * 0.36, weight: .semibold, design: .rounded))
                            .foregroundStyle(tint.mix(with: .black, by: 0.55))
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

/// Icône des réglages et des rubriques de l'accueil : symbole coloré sur fond pastel, comme 1Password.
struct PastelIcon: View {
    let symbol: String
    let color: Color
    var size: CGFloat = 34
    var circle = false

    var body: some View {
        Group {
            if circle { Circle().fill(color.opacity(0.22)) }
            else { RoundedRectangle(cornerRadius: Theme.tileRadius(size), style: .continuous).fill(color.opacity(0.22)) }
        }
        .frame(width: size, height: size)
        .overlay(Image(systemName: symbol).font(.system(size: size * 0.46, weight: .semibold)).foregroundStyle(color.mix(with: .black, by: 0.2)))
        .accessibilityHidden(true)
    }
}

/// En-tête d'une carte repliable (accueil, éléments) : icône, titre en gras, chevron bleu.
struct CollapsibleHeader: View {
    let title: String
    var symbol: String?
    var color: Color = Theme.accent
    @Binding var expanded: Bool

    var body: some View {
        Button { withAnimation(.snappy) { expanded.toggle() } } label: {
            HStack(spacing: 12) {
                if let symbol { PastelIcon(symbol: symbol, color: color, size: 36, circle: true) }
                Text(title).font(.headline).foregroundStyle(.primary)
                Spacer()
                Image(systemName: "chevron.down")
                    .font(.body.weight(.semibold))
                    .foregroundStyle(Theme.accent)
                    .rotationEffect(.degrees(expanded ? 0 : -90))
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel(title)
        .accessibilityValue(expanded ? "Développé" : "Replié")
    }
}

/// Robustesse d'un mot de passe (comme Windows 0.3.1 et le Mac) : jauge de 4 traits et pastille teintée avec le
/// palier de la Sentinelle (« Fantastique »…), en bits d'entropie.
struct StrengthBadge: View {
    let password: String
    var body: some View {
        let bits = Strength.evaluate(password).bits
        let b = Theme.bucket(bits)
        let tint = Theme.bucketTint(b)
        HStack(spacing: 7) {
            HStack(spacing: 3) {
                ForEach(0..<4, id: \.self) { i in
                    Capsule().fill(i < max(1, 4 - b) ? tint : Color.secondary.opacity(0.22)).frame(width: 10, height: 4)
                }
            }
            Text(Theme.bucketLabels[b]).font(.caption.weight(.semibold)).foregroundStyle(tint)
                .padding(.horizontal, 7).padding(.vertical, 2)
                .background(Capsule().fill(tint.opacity(0.14)))
        }
        .fixedSize()
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Robustesse : \(Theme.bucketLabels[b]), \(bits) bits")
    }
}

/// Tuile d'une catégorie (liste des catégories).
struct CategoryIcon: View {
    let category: Category
    var size: CGFloat = 30
    var body: some View {
        RoundedRectangle(cornerRadius: Theme.tileRadius(size), style: .continuous)
            .fill(Theme.color(category).gradient)
            .frame(width: size, height: size)
            .overlay(Image(systemName: Theme.symbol(category)).font(.system(size: size * 0.45, weight: .semibold)).foregroundStyle(.white))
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

/// Photo du profil en carré arrondi (même forme que les tuiles), ou initiales.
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
                    Theme.brand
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
    static func image(_ dataURL: String?) -> UIImage? {
        guard let s = dataURL, let comma = s.firstIndex(of: ","), let d = Data(base64Encoded: String(s[s.index(after: comma)...])) else { return nil }
        return UIImage(data: d)
    }
}

/// Fond doux en dégradé (bleu et violet d'asukey) sous les surfaces en verre : c'est lui que le verre réfracte.
struct AmbientBackground: View {
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        GeometryReader { g in
            let w = g.size.width, h = g.size.height
            ZStack {
                (scheme == .dark ? Color(red: 0.05, green: 0.06, blue: 0.11) : Color(red: 244 / 255, green: 247 / 255, blue: 253 / 255))
                Circle().fill(Theme.blue.opacity(scheme == .dark ? 0.45 : 0.30))
                    .frame(width: w * 1.1).blur(radius: 90).offset(x: w * 0.45, y: -h * 0.32)
                Circle().fill(Theme.purple.opacity(scheme == .dark ? 0.40 : 0.24))
                    .frame(width: w * 1.0).blur(radius: 100).offset(x: -w * 0.45, y: h * 0.30)
                Circle().fill(Color.cyan.opacity(scheme == .dark ? 0.16 : 0.14))
                    .frame(width: w * 0.7).blur(radius: 80).offset(x: w * 0.3, y: h * 0.38)
            }
            .frame(width: w, height: h)
        }
        .ignoresSafeArea()
        .accessibilityHidden(true)
    }
}

extension View {
    /// Carte en verre (Liquid Glass), coins arrondis comme les cartes de la version Windows.
    func glassCard(cornerRadius: CGFloat = 26) -> some View {
        glassEffect(.regular, in: .rect(cornerRadius: cornerRadius))
    }

    /// Carte de contenu (fiche, générateur, Sentinelle) : surface pleine du système, comme les listes groupées. Le
    /// verre est réservé aux commandes et à la navigation, comme le recommande Apple pour Liquid Glass.
    func card(cornerRadius: CGFloat = 22) -> some View {
        background(Color(.secondarySystemGroupedBackground), in: .rect(cornerRadius: cornerRadius))
    }
}

/// Indicateur de robustesse : barre colorée et libellé (« Fort · 92 bits »).
struct StrengthBar: View {
    let password: String
    var body: some View {
        let s = Strength.evaluate(password)
        VStack(alignment: .leading, spacing: 4) {
            GeometryReader { g in
                ZStack(alignment: .leading) {
                    Capsule().fill(Color.secondary.opacity(0.18))
                    Capsule().fill(Theme.strength(s.score)).frame(width: g.size.width * CGFloat(s.score + 1) / 5)
                }
            }
            .frame(height: 4)
            Text("\(s.label) · \(s.bits) bits").font(.caption).foregroundStyle(Theme.strength(s.score))
        }
    }
}

/// Mot de passe en couleurs, comme le générateur Windows : chiffres en bleu, symboles en rouge.
func coloredPassword(_ s: String) -> Text {
    s.reduce(Text(verbatim: "")) { acc, ch in
        let t = Text(verbatim: String(ch))
        if ch.isASCII && ch.isNumber { return Text("\(acc)\(t.foregroundStyle(Theme.accent))") }
        if !ch.isLetter && !ch.isNumber { return Text("\(acc)\(t.foregroundStyle(.red))") }
        return Text("\(acc)\(t)")
    }
}
