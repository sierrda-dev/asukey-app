import Accessibility
import CoffreKit
import SwiftUI
import UIKit

/// Expressions de Suki.
enum Mood: Equatable, Sendable { case calm, curious, worried, focused, away, wink, happy, asleep, surprised }

/// Suki (1.0.1) : deux gros yeux ronds qui dépassent, une bouche avec une dent. Dessin sur une grille de 120.
/// Sur une surface noire, la surface est son corps : seuls les yeux dépassent du bord (`sukiPeeks`). `whole` : elle est là en
/// entier, avec son corps et ses pieds. En sombre, tout s'inverse et ses yeux sont cerclés de noir.
struct SukiFace: View {
    let mood: Mood
    let width: CGFloat
    var whole = false
    /// Où elle regarde, en plus de son expression, en part du rayon de l'œil.
    var gaze = CGSize.zero
    var closed = false
    /// Elle cligne une fois quand son expression change.
    @State private var blinking = false

    var body: some View {
        let k = width / 120
        ZStack(alignment: .topLeading) {
            if whole { SukiBody(raised: mood == .happy).frame(width: width, height: 104 * k) }
            ForEach([CGFloat(-1), 1], id: \.self) { side in
                Circle().fill(Theme.pillFill).frame(width: 40 * k, height: 40 * k)
                    .position(x: (60 + 19 * side) * k, y: 30 * k)
            }
            ForEach([CGFloat(-1), 1], id: \.self) { side in
                SukiEye(mood: mood, side: side, k: k, gaze: gaze)
                    .scaleEffect(x: 1, y: closed || blinking ? 0.1 : 1)
                    .position(x: (60 + 19 * side) * k, y: 29 * k)
            }
            SukiMouth(mood: mood)
        }
        .frame(width: width, height: (whole ? 104 : 88) * k)
        .onChange(of: mood) { _, _ in
            guard !Motion.reduced else { return }
            blinking = true
            DispatchQueue.main.async { withAnimation(.easeOut(duration: 0.18)) { blinking = false } }
        }
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}

private extension Path {
    /// Un tracé de la grille de 120, à la taille du dessin.
    static func suki(_ width: CGFloat, _ draw: (inout Path) -> Void) -> Path {
        Path(draw).applying(CGAffineTransform(scaleX: width / 120, y: width / 120))
    }
}

/// Le corps, les pieds, et les bras quand elle fait la fête.
private struct SukiBody: View {
    let raised: Bool

    var body: some View {
        GeometryReader { g in
            let w = g.size.width
            Path.suki(w) {
                $0.addRoundedRect(in: CGRect(x: 8, y: 34, width: 104, height: 58), cornerSize: CGSize(width: 29, height: 29))
                $0.addEllipse(in: CGRect(x: 30, y: 87, width: 24, height: 12))
                $0.addEllipse(in: CGRect(x: 66, y: 87, width: 24, height: 12))
            }
            .fill(Theme.pillFill)
            if raised {
                Path.suki(w) {
                    $0.move(to: CGPoint(x: 12, y: 58))
                    $0.addQuadCurve(to: CGPoint(x: 4, y: 36), control: CGPoint(x: 2, y: 50))
                    $0.move(to: CGPoint(x: 108, y: 58))
                    $0.addQuadCurve(to: CGPoint(x: 116, y: 36), control: CGPoint(x: 118, y: 50))
                }
                .stroke(Theme.pillFill, style: StrokeStyle(lineWidth: 8 * w / 120, lineCap: .round))
                .transition(.opacity)
            }
        }
    }
}

/// Un œil : rond, avec sa pupille et sa paupière selon l'expression, ou un simple trait quand il est fermé.
private struct SukiEye: View {
    let mood: Mood
    let side: CGFloat
    let k: CGFloat
    let gaze: CGSize
    @Environment(\.colorScheme) private var scheme

    private enum Look { case round, laughing, sleeping }

    private var look: Look {
        switch mood {
        case .happy: return .laughing
        case .wink: return side > 0 ? .laughing : .round
        case .asleep: return .sleeping
        default: return .round
        }
    }

    /// Décalage de la pupille, en part du rayon.
    private var aim: CGSize {
        switch mood {
        case .curious: return CGSize(width: 0.28, height: -0.36)
        case .away: return CGSize(width: 0.42, height: -0.12)
        case .worried: return CGSize(width: 0, height: 0.2)
        case .focused: return CGSize(width: 0, height: 0.22)
        case .surprised: return .zero
        default: return CGSize(width: -0.12 * side + gaze.width, height: 0.1 + gaze.height)
        }
    }

    var body: some View {
        let box = 40 * k
        Group {
            if look == .round { round } else {
                Path { p in
                    let r = 15.5 * k, mid = box / 2, up = look == .laughing
                    let y = up ? mid + r * 0.35 : mid
                    p.move(to: CGPoint(x: mid - r * 0.75, y: y))
                    p.addQuadCurve(to: CGPoint(x: mid + r * 0.75, y: y), control: CGPoint(x: mid, y: y + r * (up ? -1.15 : 0.8)))
                }
                .stroke(Theme.pillInk, style: StrokeStyle(lineWidth: 4.2 * k, lineCap: .round))
            }
        }
        .frame(width: box, height: box)
    }

    private var round: some View {
        let r = (mood == .surprised ? 17 : 15.5) * k
        let pupil = r * (mood == .surprised ? 0.3 : mood == .worried ? 0.42 : 0.54)
        let ring = scheme == .dark ? 3 * k : 0
        return ZStack {
            Circle().fill(.white).frame(width: 2 * r, height: 2 * r)
                .overlay { if ring > 0 { Circle().stroke(.black, lineWidth: ring) } }
            Circle().fill(.black).frame(width: 2 * pupil, height: 2 * pupil)
                .overlay { Circle().fill(.white).frame(width: 0.6 * pupil, height: 0.6 * pupil).offset(x: pupil * 0.35, y: -pupil * 0.38) }
                .offset(x: aim.width * r, y: aim.height * r)
            if mood == .worried || mood == .focused {
                lid(r).fill(Theme.pillFill)
                    .overlay { if ring > 0 { lid(r).stroke(.black, lineWidth: ring) } }
                    .clipShape(Circle().inset(by: 20 * k - r - 1.6 * k))
            }
        }
    }

    /// Paupière : à plat quand elle se concentre, tombante vers l'extérieur quand elle s'inquiète.
    private func lid(_ r: CGFloat) -> Path {
        let mid = 20 * k, low = mid - r * 0.05, high = mid - r * 0.85
        let left = mood == .focused ? mid - r * 0.25 : side < 0 ? low : high
        let right = mood == .focused ? left : side < 0 ? high : low
        return Path {
            $0.move(to: CGPoint(x: -k, y: left))
            $0.addLine(to: CGPoint(x: 41 * k, y: right))
            $0.addLine(to: CGPoint(x: 41 * k, y: -2 * k))
            $0.addLine(to: CGPoint(x: -k, y: -2 * k))
            $0.closeSubpath()
        }
    }
}

private struct SukiMouth: View {
    let mood: Mood

    var body: some View {
        GeometryReader { g in
            let w = g.size.width, k = w / 120
            let pen = StrokeStyle(lineWidth: 3.6 * k, lineCap: .round, lineJoin: .round)
            switch mood {
            case .happy:
                let lips = Path.suki(w) {
                    $0.move(to: CGPoint(x: 42, y: 61))
                    $0.addLine(to: CGPoint(x: 78, y: 61))
                    $0.addQuadCurve(to: CGPoint(x: 60, y: 77), control: CGPoint(x: 76, y: 77))
                    $0.addQuadCurve(to: CGPoint(x: 42, y: 61), control: CGPoint(x: 44, y: 77))
                }
                lips.fill(Theme.pillInk)
                Path.suki(w) { $0.addEllipse(in: CGRect(x: 49.2, y: 69.5, width: 21.6, height: 13)) }
                    .fill(Theme.hex("#FF7A9A")).clipShape(lips)
            case .worried:
                Path.suki(w) { p in
                    p.move(to: CGPoint(x: 42, y: 65))
                    for i in 0..<4 {
                        let x = 42 + CGFloat(i) * 9
                        p.addQuadCurve(to: CGPoint(x: x + 9, y: 65), control: CGPoint(x: x + 4.5, y: i % 2 == 0 ? 60 : 70))
                    }
                }
                .stroke(Theme.pillInk, style: pen)
            case .surprised: Path.suki(w) { $0.addEllipse(in: CGRect(x: 55, y: 58.5, width: 10, height: 13)) }.fill(Theme.pillInk)
            case .asleep: Path.suki(w) { $0.addEllipse(in: CGRect(x: 56.6, y: 61.6, width: 6.8, height: 6.8)) }.fill(Theme.pillInk)
            case .focused:
                Path.suki(w) { $0.move(to: CGPoint(x: 49, y: 65)); $0.addLine(to: CGPoint(x: 71, y: 65)) }.stroke(Theme.pillInk, style: pen)
            case .calm, .curious, .away, .wink:
                Path.suki(w) {
                    $0.move(to: CGPoint(x: 42, y: 61))
                    $0.addQuadCurve(to: CGPoint(x: 78, y: 61), control: CGPoint(x: 60, y: 76))
                }
                .stroke(Theme.pillInk, style: pen)
                UnevenRoundedRectangle(bottomLeadingRadius: 2.5 * k, bottomTrailingRadius: 2.5 * k).fill(Theme.pillInk)
                    .frame(width: 8 * k, height: 8 * k).offset(x: 62.9 * k, y: 67.7 * k)
            }
        }
    }
}

/// Réglages › Apparence › Suki : là, ou jamais.
enum Suki {
    /// Faux depuis la 1.0.1 (comme sur Mac et Windows) : ni visage, ni nom, ni réglage. Son code reste là pour une prochaine
    /// version ; `true` la remet partout, les textes du premier démarrage restent neutres. Siri : son nom est à remettre dans
    /// Config/asukey-Info.plist (INAlternativeAppNames).
    static let available = false
    static let key = "suki"
    /// Avant la 1.0.1, il y avait aussi « click » (sur demande) : elle est là, comme avec « always ».
    static let always = "always", never = "never"

    /// Sur une fiche, en bas à droite, au-dessus de la barre d'onglets.
    static let dock: CGFloat = 66
    /// À l'accueil du premier démarrage.
    static let large: CGFloat = 150
    /// Dans une pilule noire, où ses yeux dépassent du bord.
    static let cardFace: CGFloat = 90
    static let dockTrailing: CGFloat = 16

    /// Distance entre le haut du dessin et le bord de la pilule d'où elle regarde ; ce qui en dépasse vraiment.
    static func edge(_ width: CGFloat) -> CGFloat { width * 24.7 / 120 }
    static func overhang(_ width: CGFloat) -> CGFloat { width * 14.7 / 120 }

    /// Réglage en vigueur.
    static var mode: String { available ? UserDefaults.standard.string(forKey: key) ?? always : never }
    /// Faux quand Suki est masquée : les textes ne parlent plus à la première personne.
    static var present: Bool { mode != never }

    /// Sur iPhone, la barre d'onglets est en bas ; sur iPad, en haut ; sur iPhone Duo, elle peut être sur le côté.
    static func dockBottom(_ h: UserInterfaceSizeClass?, _ v: UserInterfaceSizeClass?, _ bar: HorizontalEdge?) -> CGFloat {
        bar == nil && (h == .compact || v == .compact) ? 64 : 18
    }
}

/// Réglage en vigueur, suivi par les vues.
@propertyWrapper
struct SukiMode: DynamicProperty {
    @AppStorage(Suki.key) private var stored = Suki.always
    var wrappedValue: String {
        get { Suki.available ? stored : Suki.never }
        nonmutating set { stored = newValue }
    }
}

/// Suki dans une pilule noire : la pilule est son corps, ses yeux dépassent du bord du haut. Pendant les Réglages, elle s'en va
/// sans que la page bouge.
private struct SukiPeeks: ViewModifier {
    @EnvironmentObject var model: AppModel
    let mood: Mood
    let shown: Bool

    func body(content: Content) -> some View {
        content
            .overlay(alignment: .topLeading) {
                if shown {
                    SukiFace(mood: mood, width: Suki.cardFace)
                        .opacity(model.sukiAway ? 0 : 1)
                        .animation(model.sukiAway ? Motion.pop : Motion.comeBack, value: model.sukiAway)
                        .offset(x: 8, y: -Suki.edge(Suki.cardFace))
                }
            }
            .padding(.top, shown ? Suki.overhang(Suki.cardFace) : 0)
    }
}

extension View {
    /// À poser après le fond noir ; le texte commence à 100 points du bord gauche.
    func sukiPeeks(_ mood: Mood, shown: Bool = true) -> some View { modifier(SukiPeeks(mood: mood, shown: shown)) }
}

/// Ce que Suki a à dire. `key` : l'élément dont elle parle, s'il y a quelque chose à y faire.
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

/// Suki en bas à droite d'une fiche ; ailleurs, elle est dans la pilule de l'accueil, en tête de la Sentinelle, ou dans le bloc
/// qui dit ce qui ne va pas sur la fiche. Un toucher, et elle donne le conseil du moment ; elle porte aussi les messages courts,
/// qui restent sans visage quand elle n'est pas là. Un seul visage à la fois.
struct SukiDock: View {
    @EnvironmentObject var model: AppModel
    @SukiMode private var mode
    @Environment(\.horizontalSizeClass) private var hSize
    @Environment(\.verticalSizeClass) private var vSize
    @Environment(\.barEdge) private var bar
    /// Elle sourit en revenant des Réglages, puis reprend son expression.
    @State private var smiling = false

    var body: some View {
        let away = model.sukiAway
        let shown = mode != Suki.never
        let covered = model.sukiItem.map { model.sukiInBlock($0) } ?? true
        let home = shown && !covered && !model.selecting && model.openPill == nil && !away // Réglages : elle se replie sur place, sans passer sur la barre d'onglets
        let advice = home ? model.sukiOpen : nil
        let alone = home && advice == nil && model.toast == nil
        let corner: UnitPoint = .bottomTrailing
        ZStack(alignment: .bottomTrailing) {
            if let text = model.toast {
                let undo = model.toastUndo != nil
                PillBubble(mood: model.toastSecret ? .away : .calm, face: shown && !covered && !away, title: text,
                           action: undo ? Lang.undo : nil, run: { model.undoToast() })
                    .allowsHitTesting(undo)
                    .id(text)
                    .transition(Motion.popping(from: corner))
            } else if let a = advice {
                PillBubble(mood: a.mood, title: a.title, detail: a.detail,
                           action: a.action, run: { withAnimation(Motion.pop) { model.sukiOpen = nil }; a.go?() },
                           later: L("Fermer"), postpone: { withAnimation(Motion.pop) { model.sukiOpen = nil } })
                    .frame(maxWidth: 360, alignment: .trailing)
                    .id(a.title)
                    .transition(Motion.popping(from: corner))
            }
            // Toujours en place, repliée : la retirer pendant qu'une feuille se ferme pouvait la laisser à l'écran.
            Button { withAnimation(Motion.pop) { model.sukiOpen = model.sukiAdvice } } label: {
                SukiFace(mood: smiling ? .happy : model.sukiRest, width: Suki.dock, whole: true)
                    .contentShape(Rectangle().inset(by: -4))
            }
            .buttonStyle(.plain)
            .scaleEffect(alone || Motion.reduced ? 1 : 0.2, anchor: corner)
            .opacity(alone ? 1 : 0)
            .allowsHitTesting(alone)
            .accessibilityHidden(!alone)
            .accessibilityLabel(L("Suki, demander un conseil"))
        }
        .padding(.leading, 16).padding(.trailing, Suki.dockTrailing)
        .padding(.bottom, Suki.dockBottom(hSize, vSize, bar) + (model.selecting ? 24 : 0))
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .bottomTrailing)
        .animation(away ? Motion.pop : Motion.comeBack, value: away)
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

    /// Ce qui ne va pas sur une fiche, le plus grave d'abord. La 2FA et la clé d'accès possibles sont dans la sécurité de connexion.
    func troubles(_ item: Item) -> [SentinelKind] {
        guard item.deletedAt == nil else { return [] }
        let r = sentinel
        return SentinelKind.allCases.filter { k in ![.twofa, .passkey, .ignored].contains(k) && k.items(r).contains { $0.id == item.id } }
    }

    /// La fiche a un bloc noir qui dit quoi faire : Suki y est déjà.
    func sukiInBlock(_ item: Item) -> Bool {
        item.deletedAt == nil && (item.pendingPassword != nil && canEdit(item) || !troubles(item).isEmpty)
    }

    var sukiAdvice: SukiAdvice {
        if let it = sukiItem { return advice(for: it) }
        return vaultAdvice()
    }

    /// Pourquoi un élément ne peut pas être modifié.
    var readOnlyText: String {
        offline ? L("Hors ligne : tu pourras le changer quand le fichier du coffre sera de nouveau là.")
            : L("Ce coffre est en lecture seule : son propriétaire peut le changer.")
    }

    /// Ce qui ne va pas est déjà dit sur la fiche (`troubles`) : il reste ce qu'elle peut proposer.
    private func advice(for it: Item) -> SukiAdvice {
        let report = sentinel
        let id = it.id
        func has(_ list: [Item]) -> Bool { list.contains { $0.id == id } }
        if it.archived {
            return SukiAdvice(mood: .calm, title: L("Cet élément est dans les archives"), detail: L("La Sentinelle ne le surveille plus."),
                              action: canEdit(it) ? L("Le sortir") : nil, go: { [weak self] in
                                  if let now = self?.item(id) { self?.archive(now, false) }
                              }, key: id)
        }
        if has(report.passkeyAvailable) {
            let raw = it.field("url")
            let url = ChangePasswordPage.canOpen(raw) ? URL(string: raw.contains("://") ? raw : "https://" + raw) : nil
            return SukiAdvice(mood: .curious, title: L("Ce site accepte les clés d'accès"), detail: L("Rien à retenir, et rien à voler. Crée-la dans les réglages du site."),
                              action: url == nil ? nil : L("Ouvrir le site"), go: {
                                  if let url { UIApplication.shared.open(url, options: [:], completionHandler: nil) }
                              }, key: id)
        }
        if has(report.twoFactor) {
            return SukiAdvice(mood: .curious, title: L("Ajoute une deuxième étape ici"), detail: L("Même volé, ton mot de passe ne suffira plus."),
                              action: canEdit(it) ? L("Ajouter la 2FA") : nil, go: { [weak self] in
                                  if let now = self?.item(id) { self?.edit(now) }
                              }, key: id)
        }
        return vaultAdvice(here: L("Rien à signaler ici"))
    }

    func vaultAdvice(here: String? = nil) -> SukiAdvice {
        if here == nil && !items.contains(where: \.isActive) {
            return SukiAdvice(mood: .curious, title: L("Ton coffre est vide"), detail: L("Ajoute un premier identifiant : asukey le gardera à l'abri."),
                              action: canCreate ? L("Ajouter") : nil, go: { [weak self] in self?.newItem(.login) })
        }
        let n = alertIds.count
        if n > 0 {
            let toChange = N(n, "\(n) mot de passe à changer", "\(n) mots de passe à changer")
            if let here { return SukiAdvice(mood: .calm, title: here, detail: L("Dans la Sentinelle : \(toChange)."), action: L("Voir"), go: { [weak self] in self?.tab = .sentinel }) }
            return SukiAdvice(mood: .curious, title: N(n, "\(n) mot de passe est à changer", "\(n) mots de passe sont à changer"),
                              detail: L("La Sentinelle te dit par lequel commencer."), action: L("Voir"), go: { [weak self] in self?.tab = .sentinel })
        }
        if vault?.hasRecovery == false && !offline {
            return SukiAdvice(mood: .curious, title: L("Crée ton kit d'urgence"), detail: L("Pour retrouver ton coffre si tu oublies le mot de passe maître."),
                              action: L("Voir"), go: { [weak self] in self?.tab = .sentinel })
        }
        return SukiAdvice(mood: .happy, title: here ?? L("Tout est en ordre"),
                          detail: Suki.present ? L("Aucun mot de passe à changer. Je te préviens si ça change.") : L("Aucun mot de passe à changer."))
    }

    // MARK: Fin du premier démarrage

    private var sukiMoves: Bool { Suki.present && !Motion.reduced }

    /// Suki rejoint sa place dans la pilule de l'accueil pendant que le coffre s'affiche.
    func finishGuide() {
        guard guiding, waking == nil else { return }
        wakeTask?.cancel()
        wakeTask = Task {
            if sukiMoves {
                waking = .rising   // le coffre se met en place dessous
                await Motion.wait(0.2)
                guard !Task.isCancelled else { return }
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
