import CoffreKit
import SwiftUI
import UIKit

/// Expressions de Suki. Mêmes traits que Windows et le Mac (dessin 96 × 56).
enum Mood: Equatable, Sendable {
    case calm, curious, worried, focused, away, wink, happy, asleep
    case peeking, drowsy, surprised

    typealias Stroke = (path: Path, width: CGFloat)

    var strokes: [Stroke] {
        func eye(_ x: CGFloat, _ y: CGFloat, _ half: CGFloat, _ width: CGFloat) -> Stroke {
            (Path { $0.move(to: CGPoint(x: x, y: y - half)); $0.addLine(to: CGPoint(x: x, y: y + half)) }, width)
        }
        func eyes(_ dx: CGFloat, _ dy: CGFloat, _ half: CGFloat, _ width: CGFloat) -> [Stroke] {
            [eye(36 + dx, 25 + dy, half, width), eye(60 + dx, 25 + dy, half, width)]
        }
        func curve(_ x: CGFloat, _ y: CGFloat, _ half: CGFloat, _ ends: CGFloat, _ bend: CGFloat, _ width: CGFloat) -> Stroke {
            (Path {
                $0.move(to: CGPoint(x: x - half, y: y + ends))
                $0.addQuadCurve(to: CGPoint(x: x + half, y: y + ends), control: CGPoint(x: x, y: y + bend))
            }, width)
        }
        let smile = curve(48, 38, 5.5, -1, 5.5, 3)
        func laugh(_ x: CGFloat) -> Stroke { curve(x, 25, 5.5, 2.5, -6, 4) }
        switch self {
        case .calm: return eyes(0, 0, 4.5, 8) + [curve(48, 38, 4, 0, 3.5, 2.8)]
        case .curious: return eyes(-8, 1, 4.5, 8) + [curve(40, 39, 4, 0, 3.5, 2.8)]
        case .worried: return eyes(0, -1, 6, 9) + [curve(48, 39, 3.5, 1.5, -2, 2.8)]
        case .focused: return eyes(5, 1, 1.8, 8) + [curve(53, 39, 3, 0, 0, 2.8)]
        case .away: return eyes(12, -5, 4.5, 8) + [eye(60, 35, 0.05, 5.5)]
        case .wink: return [eye(36, 25, 4.5, 8), laugh(60), smile]
        case .happy: return [laugh(36), laugh(60), smile]
        case .asleep: return [curve(36, 28, 5, -1, 4, 3.6), curve(60, 28, 5, -1, 4, 3.6)]
        case .peeking: return [curve(36, 26, 5, -1, 4, 3.6), eye(60, 26, 4.5, 8)]
        case .drowsy: return eyes(0, 1, 1.5, 8)
        case .surprised: return eyes(0, 0, 6, 9) + [eye(48, 38, 0.05, 5.5)]
        }
    }
}

/// Visage de Suki. Elle cligne une fois quand son expression change.
struct SukiFace: View {
    let mood: Mood
    let width: CGFloat
    @State private var closed = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        Canvas { context, size in
            context.scaleBy(x: size.width / 96, y: size.width / 96)
            for s in mood.strokes {
                context.stroke(s.path, with: .color(Theme.pillInk), style: StrokeStyle(lineWidth: s.width, lineCap: .round))
            }
        }
        .frame(width: width, height: width * 56 / 96)
        .scaleEffect(x: 1, y: closed ? 0.1 : 1)
        .onChange(of: mood) { _, _ in
            guard !reduceMotion else { return }
            closed = true
            DispatchQueue.main.async { withAnimation(.easeOut(duration: 0.18)) { closed = false } }
        }
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}

/// Réglages › Apparence › Suki : toujours, seulement au toucher, ou jamais.
enum Suki {
    static let key = "suki"
    static let always = "always", onClick = "click", never = "never"
}

struct SukiAdvice: Equatable {
    let mood: Mood
    let title: String
    let detail: String
    var action: String?
    var go: (@MainActor () -> Void)?
    var key: String?

    static func == (lhs: SukiAdvice, rhs: SukiAdvice) -> Bool {
        lhs.title == rhs.title && lhs.detail == rhs.detail && lhs.action == rhs.action && lhs.key == rhs.key
    }
}

/// Suki en bas à droite, au-dessus de la barre d'onglets. La pilule reste noire ou blanche ; la bulle de conseil
/// est en Liquid Glass, comme les autres commandes de l'app.
struct SukiDock: View {
    @EnvironmentObject var model: AppModel
    @AppStorage(Suki.key) private var mode = Suki.always
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.horizontalSizeClass) private var hSize
    @Environment(\.verticalSizeClass) private var vSize

    /// Sur iPhone, la barre d'onglets reste en bas : Suki se pose juste au-dessus. Sur iPad, elle devient une barre en haut.
    private var bottomPad: CGFloat { hSize == .compact || vSize == .compact ? 76 : 18 }

    var body: some View {
        let shown = mode != Suki.never && model.phase == .unlocked && model.waking == nil
        let advice = shown ? model.sukiOpen ?? (mode == Suki.always ? model.sukiUrgent : nil) : nil
        VStack(alignment: .trailing, spacing: 10) {
            if let text = model.toast, shown || model.phase == .unlocked {
                bubble(mood: model.toastSecret ? .away : .calm, face: shown, title: text, detail: nil, action: nil, run: nil, later: nil)
            } else if let advice {
                bubble(mood: advice.mood, face: true, title: advice.title, detail: advice.detail,
                       action: advice.action, run: {
                           withAnimation(reduceMotion ? nil : .spring(duration: 0.32)) { model.sukiOpen = nil }
                           advice.go?()
                       },
                       later: advice.key != nil && advice.action != nil ? "Plus tard" : "Fermer",
                       postpone: { later(advice) })
            }
            if shown && advice == nil && model.toast == nil {
                Button {
                    withAnimation(reduceMotion ? nil : .spring(duration: 0.32)) { model.sukiOpen = model.sukiAdvice }
                } label: {
                    SukiFace(mood: model.sukiRest, width: 64)
                        .frame(width: 76, height: 48)
                        .background(Capsule().fill(Theme.pillFill))
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Suki, demander un conseil")
            }
        }
        .padding(.trailing, 16)
        .padding(.bottom, bottomPad)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .bottomTrailing)
        .animation(reduceMotion ? nil : .spring(duration: 0.32), value: model.toast)
        .animation(reduceMotion ? nil : .spring(duration: 0.32), value: advice?.title)
        .allowsHitTesting(shown || model.toast != nil)
    }

    private func bubble(mood: Mood, face: Bool, title: String, detail: String?, action: String?, run: (() -> Void)?, later: String?, postpone: (() -> Void)? = nil) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(alignment: .center, spacing: 10) {
                if face {
                    SukiFace(mood: mood, width: 52)
                        .frame(width: 60, height: 36)
                        .background(Capsule().fill(Theme.pillFill))
                }
                VStack(alignment: .leading, spacing: 2) {
                    Text(title).font(.subheadline.weight(.semibold))
                    if let detail { Text(detail).font(.caption).foregroundStyle(.secondary) }
                }
            }
            if action != nil || later != nil {
                HStack {
                    if let later, let postpone {
                        Button(later, action: postpone).font(.subheadline)
                    }
                    Spacer()
                    if let action, let run {
                        Button(action, action: run).font(.subheadline.weight(.semibold))
                    }
                }
            }
        }
        .padding(14)
        .frame(maxWidth: 340, alignment: .leading)
        .glassEffect(.regular, in: .rect(cornerRadius: 22))
        .accessibilityElement(children: .contain)
    }

    private func later(_ advice: SukiAdvice) {
        withAnimation(reduceMotion ? nil : .spring(duration: 0.32)) {
            if let key = advice.key { model.sukiLater.insert(key) }
            model.sukiOpen = nil
        }
    }
}

extension AppModel {
    private var sukiItem: Item? {
        guard let id = sukiItemId else { return nil }
        return item(id).flatMap { $0.deletedAt == nil ? $0 : nil }
    }

    var sukiRest: Mood {
        guard let it = sukiItem else { return .calm }
        let report = sentinel
        let flagged = report.breached.contains { $0.id == it.id } || report.weak.contains { $0.id == it.id }
            || report.reused.contains { $0.id == it.id } || report.expiring.contains { $0.id == it.id } || it.pendingPassword != nil
        return flagged ? .curious : .calm
    }

    var sukiUrgent: SukiAdvice? {
        guard let it = sukiItem, it.pendingPassword == nil, !sukiLater.contains(it.id), canEdit(it),
              sentinel.breached.contains(where: { $0.id == it.id }) else { return nil }
        return advice(for: it)
    }

    var sukiAdvice: SukiAdvice {
        if let it = sukiItem { return advice(for: it) }
        return vaultAdvice()
    }

    private func advice(for it: Item) -> SukiAdvice {
        let report = sentinel
        let id = it.id
        func has(_ list: [Item]) -> Bool { list.contains { $0.id == id } }
        func change(_ mood: Mood, _ title: String, _ detail: String) -> SukiAdvice {
            canEdit(it)
                ? SukiAdvice(mood: mood, title: title, detail: detail, action: "Le changer", go: { [weak self] in
                    self?.passwordChange = PasswordChangeRequest(itemId: id)
                }, key: id)
                : SukiAdvice(mood: mood, title: title, detail: "Ce coffre est en lecture seule : son propriétaire peut le changer.", key: id)
        }
        if it.pendingPassword != nil {
            return SukiAdvice(mood: .focused, title: "Changement commencé, à confirmer", detail: "Ta fiche garde l'ancien mot de passe en attendant.",
                              action: canEdit(it) ? "Reprendre" : nil, go: { [weak self] in self?.passwordChange = PasswordChangeRequest(itemId: id) }, key: id)
        }
        if has(report.breached) { return change(.worried, "Ce mot de passe a fuité", "On le change ensemble ? Une minute suffit.") }
        if has(report.reused) {
            let same = Sentinel.samePassword(items, as: it)
            return change(.curious, same.count == 1 ? "Même mot de passe que \(same[0].title)" : "Mot de passe utilisé sur plusieurs sites",
                          "Si l'un des sites fuit, les autres tombent avec.")
        }
        if has(report.weak) { return change(.curious, "Ce mot de passe est facile à deviner", "asukey peut t'en proposer un solide.") }
        if has(report.expiring) {
            return SukiAdvice(mood: .curious, title: "Cet élément expire bientôt, ou a déjà expiré", detail: "Mets la fiche à jour quand tu auras le nouveau.", key: id)
        }
        if has(report.passkeyAvailable) {
            return SukiAdvice(mood: .curious, title: "Ce site accepte les clés d'accès", detail: "Rien à retenir, et rien à voler. Crée-la dans les réglages du site.", key: id)
        }
        if has(report.twoFactor) {
            return SukiAdvice(mood: .curious, title: "Ajoute une deuxième étape ici", detail: "Même volé, ton mot de passe ne suffira plus.", key: id)
        }
        if has(report.insecure) {
            return SukiAdvice(mood: .curious, title: "L'adresse de ce site n'est pas sécurisée", detail: "En http://, ce que tu saisis circule en clair.", key: id)
        }
        if has(report.old) { return change(.calm, "Ce mot de passe a plus d'un an", "À renouveler pour tes comptes importants.") }
        return vaultAdvice(here: "Rien à signaler ici")
    }

    private func vaultAdvice(here: String? = nil) -> SukiAdvice {
        let report = sentinel
        let n = report.breached.count + report.weak.count + report.reused.count
        if n > 0 {
            let toChange = "\(n) mot\(n > 1 ? "s" : "") de passe à changer"
            if let here { return SukiAdvice(mood: .calm, title: here, detail: "Dans la Sentinelle : \(toChange).", action: "Voir", go: { [weak self] in self?.openSentinel = true }) }
            return SukiAdvice(mood: .curious, title: toChange, detail: "La Sentinelle te dit par lequel commencer.", action: "Voir", go: { [weak self] in self?.openSentinel = true })
        }
        if vault?.hasRecovery == false {
            return SukiAdvice(mood: .curious, title: "Crée ton kit d'urgence", detail: "Pour retrouver ton coffre si tu oublies le mot de passe maître.",
                              action: "Ouvrir", go: { [weak self] in self?.showSettings = true })
        }
        return SukiAdvice(mood: .happy, title: here ?? "Tout est en ordre", detail: "Aucun mot de passe à changer. Je te préviens si ça change.")
    }

    func beginWake() {
        guard UserDefaults.standard.string(forKey: Suki.key) != Suki.never, !UIAccessibility.isReduceMotionEnabled else { return }
        wakeTask?.cancel()
        waking = .rising
        wakeTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: 1_150_000_000)
            guard !Task.isCancelled else { return }
            await MainActor.run {
                withAnimation(.timingCurve(0.45, 0, 0.15, 1, duration: 0.6)) { self?.waking = .gliding }
            }
            try? await Task.sleep(nanoseconds: 680_000_000)
            guard !Task.isCancelled else { return }
            await MainActor.run { self?.waking = nil }
        }
    }

    func cancelWake() {
        wakeTask?.cancel()
        wakeTask = nil
        waking = nil
    }
}
