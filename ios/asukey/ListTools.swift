import CoffreKit
import SwiftUI
import UIKit
import Vision

/// « Seulement », dans la liste « Filtrer » : ce que les éléments ont, ou ce qu'ils demandent.
enum ListNeed: CaseIterable {
    case passkey, totp, change

    var label: String {
        switch self {
        case .passkey: return L("Avec une clé d'accès")
        case .totp: return L("Avec un code 2FA")
        case .change: return L("À changer")
        }
    }

    var symbol: String {
        switch self {
        case .passkey: return "person.badge.key"
        case .totp: return "clock"
        case .change: return "exclamationmark.triangle"
        }
    }
}

/// Ce que la Sentinelle signale sur un élément, en un mot, dans la liste.
struct ListIssue: Equatable {
    let word: String
    let color: Color
}

extension ItemSort {
    /// Contenu de la liste « Trier » : cinq critères, puis le sens.
    @MainActor static func menu(_ now: ItemSort, reverse: Bool, count n: Int, pick: @escaping @MainActor (ItemSort, Bool) -> Void) -> [MenuRow] {
        func by(_ s: ItemSort, _ label: String, _ symbol: String) -> MenuRow { .action(label, symbol: symbol, on: s == now, stay: true) { pick(s, reverse) } }
        let ways: (String, String)
        switch now {
        case .title: ways = (L("De A à Z"), L("De Z à A"))
        case .frequent: ways = (L("Le plus utilisé en premier"), L("Le moins utilisé en premier"))
        default: ways = (L("Le plus récent en premier"), L("Le plus ancien en premier"))
        }
        return [
            .header(n == 1 ? L("1 élément classé par") : L("\(n) éléments classés par")),
            by(.title, L("Titre"), "textformat"),
            by(.created, L("Date de création"), "calendar"),
            by(.updated, L("Date de modification"), "clock.arrow.circlepath"),
            by(.frequent, L("Fréquemment utilisé"), "chart.bar"),
            by(.recent, L("Récemment utilisé"), "clock"),
            .rule,
            .action(ways.0, symbol: "arrow.down", on: !reverse, stay: true) { pick(now, false) },
            .action(ways.1, symbol: "arrow.up", on: reverse, stay: true) { pick(now, true) },
        ]
    }
}

// MARK: - Après une copie

/// Champ copié : sa ligne montre une coche dans un anneau, qui se vide jusqu'à l'effacement du presse-papiers.
struct CopiedMark: Equatable {
    let id = UUID()
    let key: String
    /// 0 : jamais effacé, la coche reste un instant.
    let seconds: Int
    let at = Date()
}

/// Coche dans un anneau. Sans effacement, ou animations réduites, seulement la coche.
struct CopyMark: View {
    let mark: CopiedMark
    var tint = Theme.good
    private static let size: CGFloat = 26

    var body: some View {
        TimelineView(.periodic(from: mark.at, by: 1)) { ctx in
            let left = max(0, 1 - ctx.date.timeIntervalSince(mark.at) / Double(max(1, mark.seconds)))
            ZStack {
                if mark.seconds > 0 && !Motion.reduced {
                    Circle().stroke(tint.opacity(0.2), lineWidth: 2.5)
                    Circle().trim(from: 0, to: left).stroke(tint, style: StrokeStyle(lineWidth: 2.5, lineCap: .round)).rotationEffect(.degrees(-90))
                        .animation(.linear(duration: 1), value: left)
                }
                Image(systemName: "checkmark").font(.system(size: 11, weight: .bold)).foregroundStyle(tint)
            }
        }
        .frame(width: Self.size, height: Self.size)
        .id(mark.id)
        .accessibilityLabel(L("Copié"))
    }
}

/// À droite d'un champ : de quoi copier, ou la coche juste après.
struct CopyHint: View {
    @EnvironmentObject var model: AppModel
    let key: String
    var tint = Theme.accent
    var done = Theme.good

    var body: some View {
        Group {
            if let mark = model.copied, mark.key == key { CopyMark(mark: mark, tint: done).transition(.opacity) }
            else { Image(systemName: "square.on.square").foregroundStyle(tint).accessibilityHidden(true).transition(.opacity) }
        }
        .frame(width: 32, height: 30)
    }
}

/// Texte dont les chiffres roulent quand ils changent.
struct RollingDigits: ViewModifier {
    let value: String
    func body(content: Content) -> some View {
        content.contentTransition(Motion.reduced ? .identity : .numericText()).animation(Motion.move, value: value)
    }
}

// MARK: - Code QR de la 2FA

/// Code QR 2FA d'un site (1.0.1, mêmes règles que Windows et le Mac). Tout se passe sur l'appareil.
enum OtpScan {
    enum Result: Equatable, Sendable { case none, found(String), several, export }

    /// Adresses 2FA parmi les textes lus. Un même code vu deux fois compte pour un.
    static func pick(_ texts: [String]) -> Result {
        let codes = Set(texts.filter { $0.lowercased().hasPrefix("otpauth://") && (try? Totp.code($0)) != nil })
        if codes.count > 1 { return .several }
        if let one = codes.first { return .found(one) }
        return texts.contains { $0.lowercased().hasPrefix("otpauth-migration://") } ? .export : .none
    }

    static func read(_ data: Data) async -> Result {
        await Task.detached(priority: .userInitiated) {
            let request = VNDetectBarcodesRequest()
            request.symbologies = [.qr]
            try? VNImageRequestHandler(data: data).perform([request])
            return pick((request.results ?? []).compactMap(\.payloadStringValue))
        }.value
    }

    /// « Exemple, lea@exemple.fr » : à qui appartient le code lu, pour vérifier d'un coup d'œil.
    static func owner(_ uri: String) -> String {
        guard let c = try? Totp.parse(uri) else { return "" }
        return [c.issuer, c.account].filter { !$0.isEmpty }.joined(separator: ", ")
    }
}
