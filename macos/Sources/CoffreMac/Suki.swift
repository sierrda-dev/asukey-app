import AppKit
import CoffreKit
import SwiftUI

/// Expressions de Suki.
enum Mood: Sendable {
    case calm, curious, worried, focused, away, wink, happy, asleep
    /// Réveil : un œil ouvert (mauvais mot de passe), les yeux à moitié, puis grands ouverts.
    case peeking, drowsy, surprised, lookingUp

    typealias Stroke = (path: Path, width: CGFloat)

    /// Traits du visage dans un dessin de 96 × 56 (mêmes mesures que Windows, Views/Suki.cs) : tracé et épaisseur.
    var strokes: [Stroke] {
        func eye(_ x: CGFloat, _ y: CGFloat, _ half: CGFloat, _ width: CGFloat) -> Stroke {
            (Path { $0.move(to: CGPoint(x: x, y: y - half)); $0.addLine(to: CGPoint(x: x, y: y + half)) }, width)
        }
        func eyes(_ dx: CGFloat, _ dy: CGFloat, _ half: CGFloat, _ width: CGFloat) -> [Stroke] {
            [eye(36 + dx, 25 + dy, half, width), eye(60 + dx, 25 + dy, half, width)]
        }
        /// Arc de largeur 2 × `half` : ses bouts à `ends`, son point de contrôle à `bend`.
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
        case .lookingUp: return eyes(0, -5, 4.5, 8)
        case .surprised: return eyes(0, 0, 6, 9) + [eye(48, 38, 0.05, 5.5)]
        }
    }
}

/// Visage de Suki : deux yeux et une bouche. Elle cligne une fois quand son expression change, jamais en boucle.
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
        .onChange(of: mood) { _ in
            guard !Motion.reduced else { return }
            closed = true
            DispatchQueue.main.async { withAnimation(.easeOut(duration: 0.18)) { closed = false } }
        }
        .allowsHitTesting(false)
        .accessibilityHidden(true) // décor : le texte à côté dit tout
    }
}

/// Réglage de Suki (Réglages › Apparence) : toujours, seulement au clic, ou jamais.
enum Suki {
    static let key = "suki"
    static let always = "always", onClick = "click", never = "never"
    /// Sa taille sur l'écran verrouillé et au réveil de l'accueil, la même que sous Windows.
    static let large = CGSize(width: 174, height: 106)
    static let largeFace: CGFloat = 159
}

/// Ce que Suki a à dire. `key` : l'élément que « Plus tard » met de côté.
struct SukiAdvice {
    let mood: Mood
    let title: String
    var detail: String?
    var action: String?
    var go: (@MainActor () -> Void)?
    var key: String?
}

/// Suki, la mascotte d'asukey : une pilule avec un visage, en bas à droite. Un clic, et elle donne le conseil du moment. Elle ne
/// parle d'elle-même que pour un mot de passe trouvé dans une fuite. Elle porte aussi les messages courts (« Mot de passe
/// copié »), qui restent sans visage quand elle est désactivée. Tout est calculé sur ce Mac.
struct SukiDock: View {
    @EnvironmentObject var model: AppModel
    @AppStorage(Suki.key) private var mode = Suki.always

    var body: some View {
        let gliding = model.waking == .gliding
        let open = model.ready || gliding
        let shown = mode != Suki.never
        // Un seul visage à la fois : la Sentinelle et le changement pas à pas ont déjà le grand.
        let hero = model.filter == .sentinel || model.passwordChange != nil
        let home = open && shown && !hero && !model.bulkActive
        let advice = home ? model.sukiOpen ?? (mode == Suki.always ? model.sukiUrgent : nil) : nil
        let corner: UnitPoint = .bottomTrailing
        let toast = model.toastInSettings ? nil : model.toast
        let face = open && shown && !hero
        ZStack(alignment: .bottomTrailing) {
            if let text = toast {
                PillBubble(mood: model.toastSecret ? .away : .calm, face: face, title: text,
                           action: model.toastUndo?.label, run: undo)
                    .frame(maxWidth: face ? 620 : 560, alignment: open && shown ? .trailing : .center)
                    .allowsHitTesting(model.toastUndo != nil) // un simple message ne gêne pas les clics
                    .id(text)
                    .transition(Motion.popping(from: shown ? corner : .bottom))
            } else if let why = model.unsaved {
                PillBubble(mood: .worried, face: open && shown && !hero, title: "Pas encore enregistré",
                           detail: "\(why) asukey réessaie tout seul, ne le ferme pas.")
                    .frame(maxWidth: 620, alignment: shown ? .trailing : .center)
                    .allowsHitTesting(false)
                    .transition(Motion.popping(from: shown ? corner : .bottom))
            } else if let a = advice {
                PillBubble(mood: a.mood, face: true, title: a.title, detail: a.detail,
                           action: a.action, run: { withAnimation(Motion.pop) { model.sukiOpen = nil }; a.go?() },
                           later: a.key != nil && a.action != nil ? "Plus tard" : "Fermer", postpone: { later(a) })
                    .frame(maxWidth: 620, alignment: .trailing)
                    .onExitCommand { later(a) }
                    .background {
                        // Conseil demandé : Échap le referme, sauf quand une pilule ouverte le prend déjà.
                        if model.sukiOpen != nil && model.openPill == nil {
                            Button("Fermer") { later(a) }.keyboardShortcut(.cancelAction).opacity(0).frame(width: 0, height: 0).accessibilityHidden(true)
                        }
                    }
                    .id(a.title)
                    .transition(Motion.popping(from: corner))
            } else if home {
                Button { withAnimation(Motion.pop) { model.openPill = nil; model.sukiOpen = model.sukiAdvice } } label: {
                    SukiFace(mood: model.sukiRest, width: 80)
                        .frame(width: 88, height: Theme.dockHeight)
                        .background(Capsule().fill(Theme.pillFill))
                        .contentShape(Capsule())
                }
                .buttonStyle(.plain)
                .help("Demander un conseil à Suki")
                .accessibilityLabel("Suki, demander un conseil")
                // Elle arrive de l'écran verrouillé : celle-ci paraît d'un coup, exactement à sa place.
                .opacity(gliding ? 0 : 1)
                .transition(Motion.popping(from: corner))
            }
        }
        .padding(.leading, 24).padding(.trailing, Theme.dockTrailing)
        // Avant l'ouverture du coffre, au-dessus du pied de page de l'écran verrouillé ou de l'accueil.
        .padding(.bottom, !open ? 64 : Theme.dockBottom + (model.bulkActive ? Theme.dockHeight + 14 : 0))
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: open && shown ? .bottomTrailing : .bottom)
        .animation(Motion.pop, value: toast)
        .animation(Motion.pop, value: model.unsaved)
        .animation(Motion.pop, value: advice?.title)
        .animation(Motion.pop, value: home)
        // VoiceOver lit la phrase sans déplacer le focus.
        .onChange(of: model.toast) { if let t = $0 { Self.announce(t) } }
        .onChange(of: advice?.title) { if $0 != nil, let a = advice { Self.announce([a.title, a.detail].compactMap { $0 }.joined(separator: ". ")) } }
        .onChange(of: model.unsaved) { if let why = $0 { Self.announce("Pas encore enregistré. \(why)") } }
    }

    private func undo() {
        let action = model.toastUndo
        withAnimation(Motion.pop) { model.dismissToast() }
        action?.perform()
    }

    /// Elle se replie et ne reparle plus d'elle-même de cet élément jusqu'au verrouillage.
    private func later(_ a: SukiAdvice) {
        withAnimation(Motion.pop) {
            if let key = a.key { model.sukiLater.insert(key) }
            model.sukiOpen = nil
        }
    }

    static func announce(_ text: String) {
        guard let window = NSApp.mainWindow else { return }
        NSAccessibility.post(element: window, notification: .announcementRequested,
                             userInfo: [.announcement: text, .priority: NSAccessibilityPriorityLevel.medium.rawValue])
    }
}

// MARK: - Conseils (mêmes phrases que Windows)

extension AppModel {
    /// Élément ouvert dont Suki peut parler.
    private var sukiItem: Item? { openItem.flatMap { $0.deletedAt == nil ? $0 : nil } }

    /// Au repos : curieuse quand elle a quelque chose à dire sur l'élément ouvert.
    var sukiRest: Mood {
        guard let it = sukiItem else { return .calm }
        return alertIds.contains(it.id) || expiringIds.contains(it.id) || it.pendingPassword != nil ? .curious : .calm
    }

    /// Mot de passe trouvé dans une fuite et que l'on peut changer : le seul cas où elle parle sans qu'on lui demande.
    var sukiUrgent: SukiAdvice? {
        guard let it = sukiItem, it.pendingPassword == nil, !sukiLater.contains(it.id), vault?.canEdit(it.vaultId) == true,
              report.breached.contains(where: { $0.id == it.id }) else { return nil }
        return advice(for: it)
    }

    /// Suki propose déjà « Le changer » pour cet élément : la fiche ne répète pas le bouton.
    func sukiSpeaks(for item: Item) -> Bool {
        (UserDefaults.standard.string(forKey: Suki.key) ?? Suki.always) == Suki.always && !bulkActive && unsaved == nil
            && openId == item.id && sukiUrgent != nil
    }

    /// Conseil du moment, demandé au clic.
    var sukiAdvice: SukiAdvice {
        if let it = sukiItem { return advice(for: it) }
        return vaultAdvice()
    }

    private func advice(for it: Item) -> SukiAdvice {
        let canEdit = vault?.canEdit(it.vaultId) ?? false
        let id = it.id
        func has(_ list: [Item]) -> Bool { list.contains { $0.id == id } }
        func change(_ mood: Mood, _ title: String, _ detail: String) -> SukiAdvice {
            canEdit ? SukiAdvice(mood: mood, title: title, detail: detail, action: "Le changer", go: { [weak self] in self?.startPasswordChange(id) }, key: id)
                : SukiAdvice(mood: mood, title: title, detail: "Ce coffre est en lecture seule : son propriétaire peut le changer.", key: id)
        }
        if it.pendingPassword != nil {
            return SukiAdvice(mood: .focused, title: "Changement commencé, à confirmer", detail: "Ta fiche garde l'ancien mot de passe en attendant.",
                              action: canEdit ? "Reprendre" : nil, go: { [weak self] in self?.startPasswordChange(id) }, key: id)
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
            return SukiAdvice(mood: .curious, title: "Ajoute une deuxième étape ici", detail: "Même volé, ton mot de passe ne suffira plus. Le « + » de la fiche t'aide.", key: id)
        }
        if has(report.insecure) {
            return SukiAdvice(mood: .curious, title: "L'adresse de ce site n'est pas sécurisée", detail: "En http://, ce que tu saisis circule en clair.", key: id)
        }
        if has(report.old) { return change(.calm, "Ce mot de passe a plus d'un an", "À renouveler pour tes comptes importants.") }
        return vaultAdvice(here: "Rien à signaler ici")
    }

    /// L'état du coffre entier ; `here` : la fiche ouverte est en ordre, on le dit d'abord.
    private func vaultAdvice(here: String? = nil) -> SukiAdvice {
        let n = alertIds.count
        if n > 0 {
            let toChange = "\(n) mot\(n > 1 ? "s" : "") de passe à changer"
            let go: @MainActor () -> Void = { [weak self] in self?.go(.sentinel) }
            if let here { return SukiAdvice(mood: .calm, title: here, detail: "Dans la Sentinelle : \(toChange).", action: "Voir", go: go) }
            return SukiAdvice(mood: .curious, title: "\(n) mot\(n > 1 ? "s" : "") de passe \(n > 1 ? "sont" : "est") à changer", action: "Voir", go: go)
        }
        if vault?.hasRecovery == false {
            return SukiAdvice(mood: .curious, title: "Crée ton kit d'urgence", detail: "Pour retrouver ton coffre si tu oublies le mot de passe maître.",
                              action: "Créer", go: { [weak self] in self?.makeEmergencyKit() })
        }
        return SukiAdvice(mood: .happy, title: here ?? "Tout est en ordre", detail: "Aucun mot de passe à changer. Je te préviens si ça change.")
    }
}
