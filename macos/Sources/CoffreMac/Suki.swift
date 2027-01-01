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
    /// Faux depuis la 1.0.1 (comme sous Windows, AppSettings.SukiAvailable) : ni visage, ni nom, ni réglage. Son code reste là
    /// pour une prochaine version ; `true` la remet partout, les textes du premier démarrage restent neutres.
    static let available = false
    static let key = "suki"
    static let always = "always", onClick = "click", never = "never"
    /// Sa taille sur l'écran verrouillé et au réveil de l'accueil, la même que sous Windows.
    static let large = CGSize(width: 174, height: 106)
    static let largeFace: CGFloat = 159
    /// Réglage en vigueur.
    static var mode: String { available ? UserDefaults.standard.string(forKey: key) ?? always : never }
    /// Faux quand Suki est masquée : les textes ne parlent plus à la première personne.
    static var present: Bool { mode != never }
}

/// Le réglage de Suki dans une vue ; toujours « jamais » tant qu'elle n'est pas disponible.
@propertyWrapper
struct SukiMode: DynamicProperty {
    @AppStorage(Suki.key) private var stored = Suki.always
    var wrappedValue: String { Suki.available ? stored : Suki.never }
    var projectedValue: Binding<String> { $stored }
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
    @SukiMode private var mode
    @FocusState private var focused: Bool
    /// Elle sourit en revenant des Réglages, puis reprend son expression.
    @State private var smiling = false

    var body: some View {
        // Réglages devant : elle glisse sous le bord de la fenêtre, et remonte quand on revient au coffre.
        let away = model.settingsInFront
        let gliding = model.waking == .gliding
        let open = model.ready || gliding
        let shown = mode != Suki.never
        // Un seul visage à la fois : la Sentinelle et le changement pas à pas ont déjà le grand.
        let hero = model.filter == .sentinel || model.passwordChange != nil
        let home = open && shown && !hero && !model.bulkActive
        let advice = home && !away ? model.sukiOpen ?? (mode == Suki.always ? model.sukiUrgent : nil) : nil
        let corner: UnitPoint = .bottomTrailing
        let toast = model.toastInSettings ? nil : model.toast
        let face = open && shown && !hero && !away
        ZStack(alignment: .bottomTrailing) {
            if let text = toast {
                PillBubble(mood: model.toastSecret ? .away : .calm, face: face, title: text,
                           action: model.toastUndo?.label, run: undo)
                    .frame(maxWidth: face ? 620 : 560, alignment: open && shown ? .trailing : .center)
                    .allowsHitTesting(model.toastUndo != nil) // un simple message ne gêne pas les clics
                    .id(text)
                    .transition(Motion.popping(from: shown ? corner : .bottom))
            } else if let why = model.unsaved {
                PillBubble(mood: .worried, face: face, title: L("Pas encore enregistré"),
                           detail: L("\(why) asukey réessaie tout seul, ne le ferme pas."))
                    .frame(maxWidth: 620, alignment: shown ? .trailing : .center)
                    .allowsHitTesting(false)
                    .transition(Motion.popping(from: shown ? corner : .bottom))
            } else if let a = advice {
                PillBubble(mood: a.mood, face: true, title: a.title, detail: a.detail,
                           action: a.action, run: { withAnimation(Motion.pop) { model.sukiOpen = nil }; a.go?() },
                           later: a.key != nil && a.action != nil ? L("Plus tard") : L("Fermer"), postpone: { later(a) },
                           takesFocus: model.sukiOpen != nil)
                    .frame(maxWidth: 620, alignment: .trailing)
                    .onExitCommand { later(a) }
                    .background {
                        // Échap referme le conseil, demandé ou non, sauf quand une pilule ouverte le prend déjà.
                        if model.openPill == nil {
                            Button(L("Fermer")) { later(a) }.keyboardShortcut(.cancelAction).opacity(0).frame(width: 0, height: 0).accessibilityHidden(true)
                        }
                    }
                    .id(a.title)
                    .transition(Motion.popping(from: corner))
            } else if home {
                Button { withAnimation(Motion.pop) { model.openPill = nil; model.sukiOpen = model.sukiAdvice } } label: {
                    SukiFace(mood: smiling ? .happy : model.sukiRest, width: 80)
                        .frame(width: 88, height: Theme.dockHeight)
                        .background(Capsule().fill(Theme.pillFill))
                        .contentShape(Capsule())
                }
                .buttonStyle(.plain)
                .focused($focused)
                .help(L("Demander un conseil à Suki"))
                .accessibilityLabel(L("Suki, demander un conseil"))
                // Elle arrive de l'écran verrouillé : celle-ci paraît d'un coup, exactement à sa place.
                .opacity(gliding || away && Motion.reduced ? 0 : 1)
                .offset(y: away ? Theme.dockHeight + Theme.dockBottom + 8 : 0)
                .animation(away ? Motion.pop : Motion.comeBack, value: away)
                .allowsHitTesting(!away)
                .accessibilityHidden(away)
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
        .onChange(of: away) { gone in
            guard !gone, !Motion.reduced else { return }
            smiling = true
            Task { await Motion.wait(0.9); smiling = false }
        }
        .onChange(of: model.unsaved) { if let why = $0 { Self.announce(L("Pas encore enregistré. \(why)")) } }
    }

    private func undo() {
        let action = model.toastUndo
        withAnimation(Motion.pop) { model.dismissToast() }
        action?.perform()
    }

    /// Elle se replie et ne reparle plus d'elle-même de cet élément jusqu'au verrouillage.
    private func later(_ a: SukiAdvice) {
        let asked = model.sukiOpen != nil
        withAnimation(Motion.pop) {
            if let key = a.key { model.sukiLater.insert(key) }
            model.sukiOpen = nil
        }
        if asked { DispatchQueue.main.async { focused = true } }
    }

    static func announce(_ text: String) {
        guard let window = NSApp.mainWindow else { return }
        NSAccessibility.post(element: window, notification: .announcementRequested,
                             userInfo: [.announcement: text, .priority: NSAccessibilityPriorityLevel.medium.rawValue])
    }
}

// MARK: - Conseils (mêmes phrases que Windows)

extension AppModel {
    /// Élément ouvert et visible dont Suki peut parler.
    private var sukiItem: Item? { listOnly ? nil : openItem.flatMap { $0.deletedAt == nil ? $0 : nil } }

    /// Au repos : curieuse quand elle a quelque chose à dire sur l'élément ouvert.
    var sukiRest: Mood {
        guard let it = sukiItem, !it.archived else { return .calm }
        return advice(for: it).key != nil ? .curious : .calm
    }

    /// Mot de passe trouvé dans une fuite et que l'on peut changer : le seul cas où elle parle sans qu'on lui demande.
    var sukiUrgent: SukiAdvice? {
        guard let it = sukiItem, it.isActive, it.pendingPassword == nil, !sukiLater.contains(it.id), vault?.canEdit(it.vaultId) == true,
              report.breached.contains(where: { $0.id == it.id }) else { return nil }
        return advice(for: it)
    }

    /// Suki propose déjà « Le changer » pour cet élément : la fiche ne répète pas le bouton.
    func sukiSpeaks(for item: Item) -> Bool {
        Suki.mode == Suki.always && !bulkActive && unsaved == nil && openId == item.id && sukiUrgent != nil
    }

    /// Vrai tant que le conseil affiché peut être refermé par Échap.
    var sukiTalking: Bool {
        guard ready, !settingsInFront, unsaved == nil, Suki.present, filter != .sentinel, passwordChange == nil, !bulkActive else { return false }
        return sukiOpen != nil || (Suki.mode == Suki.always && sukiUrgent != nil)
    }

    /// Conseil du moment, demandé au clic.
    var sukiAdvice: SukiAdvice {
        if let it = sukiItem { return advice(for: it) }
        return screenAdvice() ?? vaultAdvice()
    }

    /// Un conseil ouvert suit le coffre.
    func refreshSuki() {
        guard let open = sukiOpen else { return }
        let now = sukiAdvice
        if now.title != open.title || now.detail != open.detail || now.action != open.action || now.key != open.key || now.mood != open.mood { sukiOpen = now }
    }

    private func advice(for it: Item) -> SukiAdvice {
        let canEdit = vault?.canEdit(it.vaultId) ?? false
        let id = it.id
        func has(_ list: [Item]) -> Bool { list.contains { $0.id == id } }
        func change(_ mood: Mood, _ title: String, _ detail: String) -> SukiAdvice {
            canEdit ? SukiAdvice(mood: mood, title: title, detail: detail, action: L("Le changer"), go: { [weak self] in self?.startPasswordChange(id) }, key: id)
                : SukiAdvice(mood: mood, title: title, detail: L("Ce coffre est en lecture seule : son propriétaire peut le changer."), key: id)
        }
        func edit(_ title: String, _ detail: String, _ action: String) -> SukiAdvice {
            SukiAdvice(mood: .curious, title: title, detail: detail, action: canEdit ? action : nil, go: { [weak self] in
                if let now = self?.items.first(where: { $0.id == id }) { self?.edit(now) }
            }, key: id)
        }
        if it.archived {
            return SukiAdvice(mood: .calm, title: L("Cet élément est dans les archives"), detail: L("La Sentinelle ne le surveille plus."),
                              action: canEdit ? L("Le sortir") : nil, go: { [weak self] in
                                  if let now = self?.items.first(where: { $0.id == id }) { self?.archive(now, false) }
                              }, key: id)
        }
        if it.pendingPassword != nil {
            return SukiAdvice(mood: .focused, title: L("Changement commencé, à confirmer"), detail: L("Ta fiche garde l'ancien mot de passe en attendant."),
                              action: canEdit ? L("Reprendre") : nil, go: { [weak self] in self?.startPasswordChange(id) }, key: id)
        }
        if reportStarting { return waiting }
        if has(report.breached) { return change(.worried, L("Ce mot de passe a fuité"), L("On le change ensemble ? Une minute suffit.")) }
        if has(report.reused) {
            let same = Sentinel.samePassword(items, as: it)
            return change(.curious, same.count == 1 ? L("Même mot de passe que \(same[0].title)") : L("Mot de passe utilisé sur plusieurs sites"),
                          L("Si l'un des sites fuit, les autres tombent avec."))
        }
        if has(report.weak) { return change(.curious, L("Ce mot de passe est facile à deviner"), L("asukey peut t'en proposer un solide.")) }
        if has(report.expiring) {
            return edit(Sentinel.expiryText(of: it) ?? L("Cet élément expire bientôt"), L("Mets la fiche à jour quand tu auras le nouveau."), L("Mettre à jour"))
        }
        if has(report.passkeyAvailable) {
            let site = CoffreMacApp.siteURL(it)
            return SukiAdvice(mood: .curious, title: L("Ce site accepte les clés d'accès"), detail: L("Rien à retenir, et rien à voler. Crée-la dans les réglages du site."),
                              action: site == nil ? nil : L("Ouvrir le site"), go: { if let site { NSWorkspace.shared.open(site) } }, key: id)
        }
        if has(report.twoFactor) {
            return edit(L("Ajoute une deuxième étape ici"), L("Même volé, ton mot de passe ne suffira plus."), L("Ajouter la 2FA"))
        }
        if has(report.insecure) {
            return edit(L("L'adresse de ce site n'est pas sécurisée"), L("En http://, ce que tu saisis circule en clair."), L("Modifier l'adresse"))
        }
        if has(report.old) { return change(.calm, L("Ce mot de passe a plus d'un an"), L("À renouveler pour tes comptes importants.")) }
        return vaultAdvice(here: L("Rien à signaler ici"))
    }

    private var waiting: SukiAdvice {
        SukiAdvice(mood: .focused, title: L("Je regarde ton coffre"), detail: L("Un instant, l'analyse se termine."))
    }

    /// Ce que Suki dit de la rubrique affichée, quand elle a son propre sujet.
    private func screenAdvice() -> SukiAdvice? {
        if !listOnly, let it = openItem, it.deletedAt != nil {
            let id = it.id, canEdit = vault?.canEdit(it.vaultId) ?? false
            return SukiAdvice(mood: .calm, title: L("Cet élément est dans la corbeille"), detail: L("Tu peux le restaurer pendant 30 jours."),
                              action: canEdit ? L("Restaurer") : nil, go: { [weak self] in
                                  if let now = self?.items.first(where: { $0.id == id }) { self?.restore(now) }
                              }, key: id)
        }
        switch filter {
        case .trash:
            let n = count(.trash)
            return n == 0 ? SukiAdvice(mood: .calm, title: L("La corbeille est vide"), detail: L("Les éléments supprimés y attendent 30 jours."))
                : SukiAdvice(mood: .calm, title: N(n, "\(n) élément dans la corbeille", "\(n) éléments dans la corbeille"), detail: L("Ouvre-en un pour le restaurer. Ils y restent 30 jours."))
        case .archive:
            let n = count(.archive)
            return n == 0 ? SukiAdvice(mood: .calm, title: L("Les archives sont vides"), detail: L("Archive ce que tu n'utilises plus : la Sentinelle le laisse de côté."))
                : SukiAdvice(mood: .calm, title: N(n, "\(n) élément dans les archives", "\(n) éléments dans les archives"), detail: L("La Sentinelle ne les surveille plus. Ouvre-en un pour le sortir."))
        case .expiring:
            if reportStarting { return waiting }
            let list = report.expiring
            guard let first = list.first else { return SukiAdvice(mood: .happy, title: L("Rien n'expire bientôt"), detail: L("Cartes, pièces d'identité, documents et clés d'API sont à jour.")) }
            let id = first.id
            return SukiAdvice(mood: .curious, title: list.count == 1 ? L("Un élément expire bientôt") : L("\(list.count) éléments expirent bientôt"),
                              detail: Sentinel.expiryText(of: first).map { L("\(first.title) : \($0.prefix(1).lowercased() + $0.dropFirst()).") },
                              action: L("Voir"), go: { [weak self] in self?.selection = id })
        case .favorites where count(.favorites) == 0 && count(.all) > 0:
            return SukiAdvice(mood: .calm, title: L("Pas encore de favoris"), detail: L("L'étoile d'une fiche la range ici."))
        case .vault(let id) where vault?.canEdit(id) == false:
            return SukiAdvice(mood: .calm, title: L("Ce coffre est en lecture seule"), detail: L("Son propriétaire peut modifier ses éléments."))
        case .category(let c) where count(filter) == 0 && count(.all) > 0:
            return SukiAdvice(mood: .curious, title: L("Rien ici pour l'instant"), detail: L("Ajoute une fiche « \(c.label) »."),
                              action: L("Ajouter"), go: { [weak self] in self?.newItem(c) })
        default: return nil
        }
    }

    /// L'état du coffre entier ; `here` : la fiche ouverte est en ordre, on le dit d'abord.
    private func vaultAdvice(here: String? = nil) -> SukiAdvice {
        if here == nil && count(.all) == 0 {
            return SukiAdvice(mood: .curious, title: L("Ton coffre est vide"), detail: L("Ajoute un premier identifiant, ou importe tes mots de passe depuis les Réglages."),
                              action: L("Ajouter"), go: { [weak self] in self?.newItem(.login) })
        }
        if reportStarting { return waiting }
        let n = alertIds.count
        if n > 0 {
            let toChange = N(n, "\(n) mot de passe à changer", "\(n) mots de passe à changer")
            let go: @MainActor () -> Void = { [weak self] in self?.go(.sentinel) }
            if let here { return SukiAdvice(mood: .calm, title: here, detail: L("Dans la Sentinelle : \(toChange)."), action: L("Voir"), go: go) }
            return SukiAdvice(mood: .curious, title: N(n, "\(n) mot de passe est à changer", "\(n) mots de passe sont à changer"),
                              detail: L("La Sentinelle te dit par lequel commencer."), action: L("Voir"), go: go)
        }
        if vault?.hasRecovery == false {
            return SukiAdvice(mood: .curious, title: L("Crée ton kit d'urgence"), detail: L("Pour retrouver ton coffre si tu oublies le mot de passe maître."),
                              action: L("Créer"), go: { [weak self] in self?.makeEmergencyKit() })
        }
        return SukiAdvice(mood: .happy, title: here ?? L("Tout est en ordre"), detail: L("Aucun mot de passe à changer. Je te préviens si ça change."))
    }
}
