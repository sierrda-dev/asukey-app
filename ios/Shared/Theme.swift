import CoffreKit
import SwiftUI
import UIKit

/// Couleurs, icônes et formes communes, comme la version Windows : tuiles en carré arrondi (arrondi proportionnel
/// à la taille), couleur par catégorie, bleu asukey.
enum Theme {
    static let accent = Color(red: 0.10, green: 0.43, blue: 0.96)        // #1a6ef5
    static let blue = Color(red: 59 / 255, green: 111 / 255, blue: 242 / 255)
    static let purple = Color(red: 139 / 255, green: 92 / 255, blue: 246 / 255)
    static let brand = LinearGradient(colors: [blue, purple], startPoint: .topLeading, endPoint: .bottomTrailing)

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
}

/// Tuile d'un élément : initiale du titre sur la couleur de sa catégorie, ou icône de la catégorie.
struct ItemIcon: View {
    let item: Item
    var size: CGFloat = 40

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
                    Image(systemName: "star.fill").font(.system(size: size * 0.3)).foregroundStyle(.yellow)
                        .shadow(color: .black.opacity(0.3), radius: 1).offset(x: 3, y: 3)
                }
            }
            .accessibilityHidden(true)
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

/// Logo d'asukey dessiné (même composition que l'icône : disque blanc, anneau, arc en dégradé, serrure).
struct LogoMark: View {
    var size: CGFloat = 96

    var body: some View {
        ZStack {
            Circle().fill(.white).shadow(color: Color(red: 0.24, green: 0.31, blue: 0.63).opacity(0.25), radius: size * 0.05, y: size * 0.02)
            Circle().stroke(Color(red: 207 / 255, green: 222 / 255, blue: 250 / 255), lineWidth: size * 0.022).padding(size * 0.095)
            Circle().trim(from: 0, to: 1 / 3)
                .stroke(AngularGradient(colors: [Theme.blue, Theme.purple], center: .center, startAngle: .degrees(0), endAngle: .degrees(120)),
                        style: StrokeStyle(lineWidth: size * 0.028, lineCap: .round))
                .rotationEffect(.degrees(-90)).padding(size * 0.095)
            Circle().fill(Color(red: 232 / 255, green: 239 / 255, blue: 253 / 255)).padding(size * 0.195)
            Circle().fill(Theme.brand).padding(size * 0.265)
            Keyhole().fill(Color(red: 250 / 255, green: 251 / 255, blue: 1)).frame(width: size * 0.47, height: size * 0.47)
        }
        .frame(width: size, height: size)
        .accessibilityLabel("asukey")
    }
}

/// Trou de serrure du logo, dans un carré (proportions de tools/icons/dessin.py).
struct Keyhole: Shape {
    func path(in rect: CGRect) -> Path {
        let d = rect.width, cx = rect.midX, cy = rect.midY
        let r = d * 0.135
        var p = Path()
        p.addEllipse(in: CGRect(x: cx - r, y: cy - r - d * 0.06, width: 2 * r, height: 2 * r))
        let w = d * 0.09
        p.addRoundedRect(in: CGRect(x: cx - w / 2, y: cy - d * 0.06, width: w, height: d * 0.30), cornerSize: CGSize(width: w / 2, height: w / 2))
        return p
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
    s.reduce(Text("")) { acc, ch in
        let t = Text(String(ch))
        if ch.isASCII && ch.isNumber { return acc + t.foregroundColor(Theme.accent) }
        if !ch.isLetter && !ch.isNumber { return acc + t.foregroundColor(.red) }
        return acc + t
    }
}
