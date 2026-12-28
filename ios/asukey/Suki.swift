import Accessibility
import CoffreKit
import SwiftUI
import UIKit

/// Expressions de Suki. Mêmes traits que Windows et le Mac (dessin 96 × 56).
enum Mood: Equatable, Sendable {
    case calm, curious, worried, focused, away, wink, happy, asleep
    case peeking, drowsy, surprised, lookingUp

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
        case .lookingUp: return eyes(0, -5, 4.5, 8)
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
            guard !Motion.reduced else { return }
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

    /// Sur une fiche, en bas à droite, au-dessus de la barre d'onglets.
    static let dock = CGSize(width: 60, height: 38)
    static let dockFace: CGFloat = 54
    /// Sa taille sur l'écran verrouillé et au réveil de l'accueil.
    static let large = CGSize(width: 132, height: 80)
    static let largeFace: CGFloat = 120
    /// Dans la pilule de l'accueil, où elle se pose après le réveil.
    static let cardFace: CGFloat = 76
    static let dockTrailing: CGFloat = 16

    /// Réglage en vigueur.
    static var mode: String { UserDefaults.standard.string(forKey: key) ?? always }
    /// Faux quand Suki est masquée : les textes ne parlent plus à la première personne.
    static var present: Bool { mode != never }

    /// Sur iPhone, la barre d'onglets est en bas ; sur iPad, en haut ; sur iPhone Duo, elle peut être sur le côté.
    static func dockBottom(_ h: UserInterfaceSizeClass?, _ v: UserInterfaceSizeClass?, _ bar: HorizontalEdge?) -> CGFloat {
        bar == nil && (h == .compact || v == .compact) ? 64 : 18
    }
}

/// Ce que Suki a à dire. `key` : l'élément que « Plus tard » met de côté.
struct SukiAdvice: Equatable {
    let mood: Mood
    let title: String
    var detail: String?
    var action: String?
    var go: (@MainActor () -> Void)?
    var key: String?

    static func == (lhs: SukiAdvice, rhs: SukiAdvice) -> Bool {
        lhs.title == rhs.title && lhs.detail == rhs.detail && lhs.action == rhs.action && lhs.key == rhs.key
    }
}

/// Suki en bas à droite d'une fiche ; ailleurs, elle est dans la pilule de l'accueil ou en tête de la Sentinelle. Un toucher, et elle donne le conseil du moment ; elle porte aussi les messages courts, qui restent
/// sans visage quand elle n'est pas là. Un seul visage à la fois.
struct SukiDock: View {
    @EnvironmentObject var model: AppModel
    @AppStorage(Suki.key) private var mode = Suki.always
    @Environment(\.horizontalSizeClass) private var hSize
    @Environment(\.verticalSizeClass) private var vSize
    @Environment(\.barEdge) private var bar
    /// Elle sourit en revenant des Réglages, puis reprend son expression.
    @State private var smiling = false

    var body: some View {
        let away = model.sukiAway
        let shown = mode != Suki.never
        let covered = model.sukiItem == nil
        let home = shown && !covered && !model.selecting && model.openPill == nil
        let advice = home && !away ? model.sukiOpen ?? (mode == Suki.always ? model.sukiUrgent : nil) : nil
        let corner: UnitPoint = .bottomTrailing
        ZStack(alignment: .bottomTrailing) {
            if let text = model.toast {
                let undo = model.toastUndo != nil
                PillBubble(mood: model.toastSecret ? .away : .calm, face: shown && !covered && !away, title: text,
                           action: undo ? "Annuler" : nil, run: { model.undoToast() })
                    .allowsHitTesting(undo)
                    .id(text)
                    .transition(Motion.popping(from: corner))
            } else if let a = advice {
                PillBubble(mood: a.mood, title: a.title, detail: a.detail,
                           action: a.action, run: { withAnimation(Motion.pop) { model.sukiOpen = nil }; a.go?() },
                           later: a.key != nil && a.action != nil ? "Plus tard" : "Fermer", postpone: { later(a) })
                    .frame(maxWidth: 360, alignment: .trailing)
                    .id(a.title)
                    .transition(Motion.popping(from: corner))
            } else if home {
                Button { withAnimation(Motion.pop) { model.sukiOpen = model.sukiAdvice } } label: {
                    SukiFace(mood: smiling ? .happy : model.sukiRest, width: Suki.dockFace)
                        .frame(width: Suki.dock.width, height: Suki.dock.height)
                        .background(Capsule().fill(Theme.pillFill))
                        .contentShape(Rectangle().inset(by: -6))
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Suki, demander un conseil")
                // Réglages : elle descend sous l'écran, et remonte quand ils sont refermés.
                .opacity(away && Motion.reduced ? 0 : 1)
                .offset(y: away ? 180 : 0)
                .animation(away ? Motion.pop : Motion.comeBack, value: away)
                .allowsHitTesting(!away)
                .accessibilityHidden(away)
                .transition(Motion.popping(from: corner))
            }
        }
        .padding(.leading, 16).padding(.trailing, Suki.dockTrailing)
        .padding(.bottom, Suki.dockBottom(hSize, vSize, bar) + (model.selecting ? 24 : 0))
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .bottomTrailing)
        .animation(Motion.pop, value: model.toast)
        .animation(Motion.pop, value: advice?.title)
        .animation(Motion.pop, value: home)
        .onChange(of: away) { _, gone in
            guard !gone, !Motion.reduced else { return }
            smiling = true
            Task { await Motion.wait(0.9); smiling = false }
        }
        // VoiceOver lit la phrase sans déplacer le focus.
        .onChange(of: advice?.title) { _, title in if title != nil, let a = advice { Suki.say([a.title, a.detail].compactMap { $0 }.joined(separator: ". ")) } }
    }

    /// Elle se replie et ne reparle plus d'elle-même de cet élément jusqu'au verrouillage.
    private func later(_ a: SukiAdvice) {
        withAnimation(Motion.pop) {
            if let key = a.key { model.sukiLater.insert(key) }
            model.sukiOpen = nil
        }
    }
}

extension Suki {
    @MainActor static func say(_ text: String) { AccessibilityNotification.Announcement(text).post() }
}

// MARK: - Conseils (mêmes phrases que Windows)

extension AppModel {
    var sukiItem: Item? {
        guard case .item(let id)? = paths[tab]?.last, !sukiInList else { return nil }
        return item(id).flatMap { $0.deletedAt == nil ? $0 : nil }
    }

    /// Même expression que le conseil qu'elle donnerait.
    var sukiRest: Mood {
        guard let it = sukiItem else { return .calm }
        return !it.archived && advice(for: it).key != nil ? .curious : .calm
    }

    /// Mot de passe trouvé dans une fuite et que l'on peut changer : le seul cas où elle parle sans qu'on lui demande.
    var sukiUrgent: SukiAdvice? {
        guard let it = sukiItem, it.isActive, it.pendingPassword == nil, !sukiLater.contains(it.id), canEdit(it),
              sentinel.breached.contains(where: { $0.id == it.id }) else { return nil }
        return advice(for: it)
    }

    /// Suki propose déjà « Le changer » pour cet élément : la fiche ne répète pas le bouton.
    func sukiSpeaks(for item: Item) -> Bool {
        Suki.mode == Suki.always && sukiItem?.id == item.id && sukiUrgent != nil
    }

    var sukiAdvice: SukiAdvice {
        if let it = sukiItem { return advice(for: it) }
        return vaultAdvice()
    }

    /// Pourquoi un élément ne peut pas être modifié.
    var readOnlyText: String {
        offline ? "Hors ligne : tu pourras le changer quand le fichier du coffre sera de nouveau là."
            : "Ce coffre est en lecture seule : son propriétaire peut le changer."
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
                : SukiAdvice(mood: mood, title: title, detail: readOnlyText, key: id)
        }
        func edit(_ title: String, _ detail: String, _ action: String) -> SukiAdvice {
            SukiAdvice(mood: .curious, title: title, detail: detail, action: canEdit(it) ? action : nil, go: { [weak self] in
                if let now = self?.item(id) { self?.edit(now) }
            }, key: id)
        }
        if it.archived {
            return SukiAdvice(mood: .calm, title: "Cet élément est dans les archives", detail: "La Sentinelle ne le surveille plus.",
                              action: canEdit(it) ? "Le sortir" : nil, go: { [weak self] in
                                  if let now = self?.item(id) { self?.archive(now, false) }
                              }, key: id)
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
            return edit(Sentinel.expiryText(of: it) ?? "Cet élément expire bientôt", "Mets la fiche à jour quand tu auras le nouveau.", "Mettre à jour")
        }
        if has(report.passkeyAvailable) {
            let raw = it.field("url")
            let url = ChangePasswordPage.canOpen(raw) ? URL(string: raw.contains("://") ? raw : "https://" + raw) : nil
            return SukiAdvice(mood: .curious, title: "Ce site accepte les clés d'accès", detail: "Rien à retenir, et rien à voler. Crée-la dans les réglages du site.",
                              action: url == nil ? nil : "Ouvrir le site", go: {
                                  if let url { UIApplication.shared.open(url, options: [:], completionHandler: nil) }
                              }, key: id)
        }
        if has(report.twoFactor) { return edit("Ajoute une deuxième étape ici", "Même volé, ton mot de passe ne suffira plus.", "Ajouter la 2FA") }
        if has(report.insecure) { return edit("L'adresse de ce site n'est pas sécurisée", "En http://, ce que tu saisis circule en clair.", "Modifier l'adresse") }
        if has(report.old) { return change(.calm, "Ce mot de passe a plus d'un an", "À renouveler pour tes comptes importants.") }
        return vaultAdvice(here: "Rien à signaler ici")
    }

    func vaultAdvice(here: String? = nil) -> SukiAdvice {
        if here == nil && !items.contains(where: \.isActive) {
            return SukiAdvice(mood: .curious, title: "Ton coffre est vide", detail: "Ajoute un premier identifiant : asukey le gardera à l'abri.",
                              action: canCreate ? "Ajouter" : nil, go: { [weak self] in self?.newItem(.login) })
        }
        let n = alertIds.count
        if n > 0 {
            let toChange = "\(n) mot\(n > 1 ? "s" : "") de passe à changer"
            if let here { return SukiAdvice(mood: .calm, title: here, detail: "Dans la Sentinelle : \(toChange).", action: "Voir", go: { [weak self] in self?.tab = .sentinel }) }
            return SukiAdvice(mood: .curious, title: "\(n) mot\(n > 1 ? "s" : "") de passe \(n > 1 ? "sont" : "est") à changer",
                              detail: "La Sentinelle te dit par lequel commencer.", action: "Voir", go: { [weak self] in self?.tab = .sentinel })
        }
        if vault?.hasRecovery == false && !offline {
            return SukiAdvice(mood: .curious, title: "Crée ton kit d'urgence", detail: "Pour retrouver ton coffre si tu oublies le mot de passe maître.",
                              action: "Voir", go: { [weak self] in self?.tab = .sentinel })
        }
        return SukiAdvice(mood: .happy, title: here ?? "Tout est en ordre",
                          detail: Suki.present ? "Aucun mot de passe à changer. Je te préviens si ça change." : "Aucun mot de passe à changer.")
    }

    // MARK: Réveil et arrivée à sa place

    private var sukiMoves: Bool { UserDefaults.standard.string(forKey: Suki.key) != Suki.never && !Motion.reduced }

    /// Coffre ouvert : elle se réveille, puis rejoint sa place pendant que le coffre s'affiche.
    func beginWake() {
        guard sukiMoves else { return }
        waking = .rising
        glide(after: 1.15)
    }

    /// Fin de l'accueil : Suki rejoint sa place.
    func finishGuide() {
        guard guiding, waking == nil else { return }
        if sukiMoves { waking = .rising }   // le coffre se met en place dessous
        glide(after: 0.2)
    }

    private func glide(after delay: Double) {
        wakeTask?.cancel()
        wakeTask = Task {
            if delay > 0 { await Motion.wait(delay) }
            guard !Task.isCancelled else { return }
            if sukiMoves {
                withAnimation(.timingCurve(0.45, 0, 0.15, 1, duration: 0.6 * Motion.pace)) { waking = .gliding }
                await Motion.wait(0.68)
                guard !Task.isCancelled else { return }
            }
            waking = nil
            guiding = false
        }
    }

    func cancelWake() {
        wakeTask?.cancel()
        wakeTask = nil
        waking = nil
        guiding = false
    }
}
