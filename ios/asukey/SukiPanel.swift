import CoffreKit
import SwiftUI

/// Ce que montre la pilule de Suki une fois ouverte.
enum SukiPage: Equatable { case menu, ask, add, account, mission }

/// Suki éveillée : elle ne bouge pas, seuls ses yeux se promènent, lentement, avec un clignement de temps en temps.
struct SukiWatcher: View {
    var mood = Mood.calm
    @State private var gaze = CGSize.zero
    @State private var closed = false

    private static let path = [CGSize(width: -0.24, height: -0.2), CGSize(width: -0.18, height: 0.06), .zero, CGSize(width: 0.26, height: -0.14),
                               CGSize(width: 0.2, height: 0.08), CGSize(width: 0, height: -0.34), CGSize(width: 0, height: 0.08), .zero]

    var body: some View {
        SukiFace(mood: mood, width: Suki.cardFace, gaze: gaze, closed: closed)
            .task { await watch() }
    }

    /// S'arrête quand l'accueil n'est plus à l'écran, et ne commence pas si iOS demande de réduire les animations.
    private func watch() async {
        guard !Motion.reduced else { return }
        var step = 0
        while !Task.isCancelled {
            await Motion.wait(.random(in: 2...3.2))
            guard !Task.isCancelled else { return }
            withAnimation(.easeInOut(duration: 0.9)) { gaze = Self.path[step % Self.path.count] }
            if step % 3 == 1 {
                withAnimation(.easeIn(duration: 0.09)) { closed = true }
                await Motion.wait(0.12)
                withAnimation(.easeOut(duration: 0.14)) { closed = false }
            }
            step += 1
        }
    }
}

/// Sur l'accueil : une pilule noire d'où Suki surveille, les yeux au-dessus du bord. Un toucher l'ouvre (`SukiPanel`).
/// Suki s'y pose à la fin du premier démarrage (`AppModel.sukiLanding`).
struct SukiBar: View {
    @EnvironmentObject var model: AppModel
    @SukiMode private var suki

    static let height: CGFloat = 64
    /// Elle sourit en revenant des Réglages, puis se remet à surveiller.
    @State private var smiling = false

    /// Ce que dit la pilule : un changement commencé passe avant le conseil du coffre.
    @MainActor static func words(_ model: AppModel) -> (title: String, detail: String?) {
        if let item = resume(model) { return (L("Changement commencé"), item.title) }
        let n = model.alertIds.count
        if n > 0 { return (N(n, "\(n) mot de passe à changer", "\(n) mots de passe à changer"), model.offline || !Suki.present ? nil : L("On s'en occupe ?")) }
        let advice = model.vaultAdvice()
        return (advice.title, advice.mood == .happy ? L("Aucun mot de passe à changer") : nil)
    }

    @MainActor static func resume(_ model: AppModel) -> Item? {
        model.items.first { $0.isActive && $0.pendingPassword != nil && model.canEdit($0) }
    }

    var body: some View {
        let words = Self.words(model), here = suki != Suki.never
        // Réglages : la pilule se replie sur son visage et disparaît, puis se rouvre d'un petit rebond.
        let away = model.sukiAway && here
        Button { model.sukiPage = .menu } label: {
            SukiBarLabel(title: words.title, detail: words.detail, symbol: "chevron.down", face: here)
                .background(alignment: .leading) { Capsule().fill(Theme.pillFill).frame(maxWidth: away ? 106 : .infinity) }
                .contentShape(Capsule())
                .onGeometryChange(for: CGRect.self) { $0.frame(in: .global) } action: { model.sukiFrame = $0 }
                .overlay(alignment: .topLeading) {
                    if here {
                        SukiWatcher(mood: smiling ? .happy : .calm)
                            .opacity(model.waking == nil ? 1 : 0)   // elle arrive du premier démarrage, exactement à cette place
                            .onGeometryChange(for: CGRect.self) { $0.frame(in: .global) } action: { model.sukiLanding = $0 }
                            .onDisappear { model.sukiLanding = nil }
                            .offset(x: 8, y: -Suki.edge(Suki.cardFace))
                    }
                }
                .padding(.top, here ? Suki.overhang(Suki.cardFace) : 0)
                .compositingGroup()   // la pilule et son visage paraissent ensemble
                .scaleEffect(away && !Motion.reduced ? 0.75 : 1, anchor: .leading)
                .opacity(away ? 0 : 1)
                .animation(away ? Motion.pop : Motion.comeBack, value: away)
        }
        .buttonStyle(.plain)
        .allowsHitTesting(!away)
        .accessibilityHidden(away)
        .onChange(of: away) { _, gone in
            guard !gone, !Motion.reduced else { return }
            smiling = true
            Task { await Motion.wait(0.9); smiling = false }
        }
        .opacity(model.sukiPage == nil ? 1 : 0)
        .onAppear { model.sukiShown = true }
        .onDisappear { model.sukiShown = false }
        .accessibilityLabel(here ? "Suki. \(words.title)" : words.title)
        .accessibilityHint(L("Ouvre les actions et le champ pour demander quelque chose"))
    }
}

/// Une ligne ou deux et une flèche, à droite de Suki : la pilule fermée, et le haut de la pilule ouverte.
private struct SukiBarLabel: View {
    let title: String
    var detail: String?
    let symbol: String
    let face: Bool

    var body: some View {
        HStack(spacing: 8) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(.body.weight(.semibold)).lineLimit(detail == nil ? 2 : 1).minimumScaleFactor(0.7)
                if let detail { Text(detail).font(.footnote).opacity(0.75).lineLimit(1) }
            }
            .multilineTextAlignment(.leading)
            .frame(maxWidth: .infinity, alignment: .leading)
            Image(systemName: symbol).font(.subheadline.weight(.bold))
        }
        .dynamicTypeSize(...DynamicTypeSize.accessibility1)
        .foregroundStyle(Theme.pillInk)
        .padding(.leading, face ? 100 : 24).padding(.trailing, 22)
        .frame(maxWidth: .infinity).frame(height: SukiBar.height)
    }
}

/// La pilule ouverte, au-dessus de tout l'écran : elle part de sa place sur l'accueil et s'agrandit. Un toucher ailleurs la referme.
struct SukiPanel: View {
    @EnvironmentObject var model: AppModel
    @SukiMode private var suki
    @State private var open = false
    @State private var tall: CGFloat = 0
    @State private var flow: PasswordChangeFlow?
    /// Élément dont le mot de passe vient d'être changé.
    @State private var finished: String?
    @State private var password = ""
    @FocusState private var typing: Bool
    @Environment(\.dynamicTypeSize) private var typeSize

    var body: some View {
        if let page = model.sukiPage {
            GeometryReader { g in
                let area = g.frame(in: .global)
                // Sans Suki, pas de pilule sur l'accueil : celle d'une demande à Siri s'ouvre en haut de l'écran.
                let wide = min(area.width - 32, 480)
                let from = Suki.available ? model.sukiFrame : CGRect(x: area.midX - wide / 2, y: area.minY + 6, width: wide, height: SukiBar.height)
                let width = open ? min(from.width, 480) : from.width
                let room = max(120, area.height - SukiBar.height - 20)
                let height = SukiBar.height + (open ? min(tall, room) : 0)
                // Près de sa place si tout tient, sinon plus haut ; en haut de l'écran quand le clavier est là.
                let top = suki == Suki.never ? 6 : 6 + Suki.overhang(Suki.cardFace)
                let y = !open ? from.minY - area.minY : page == .ask ? top : min(max(top, from.minY - area.minY), max(top, area.height - height - 14))
                ZStack(alignment: .topLeading) {
                    Theme.page.opacity(open ? 0.72 : 0).ignoresSafeArea()
                        .contentShape(Rectangle()).onTapGesture { close() }
                        .accessibilityHidden(true)
                    pill(page)
                        .frame(width: width, height: height, alignment: .top)
                        .background(RoundedRectangle(cornerRadius: open ? 40 : SukiBar.height / 2, style: .continuous).fill(Theme.pillFill))
                        .clipShape(RoundedRectangle(cornerRadius: open ? 40 : SukiBar.height / 2, style: .continuous))
                        .shadow(color: .black.opacity(open ? 0.24 : 0), radius: 22, y: 10)
                        .overlay(alignment: .topLeading) {
                            if suki != Suki.never {
                                SukiWatcher(mood: finished != nil ? .happy : .calm).offset(x: 8, y: -Suki.edge(Suki.cardFace))
                            }
                        }
                        .offset(x: from.midX - area.minX - width / 2, y: y)
                        .animation(Motion.pop, value: tall)
                        .animation(Motion.pop, value: page)
                }
                .onChange(of: g.size.width) { _, _ in model.sukiPage = nil }   // rotation : la pilule n'est plus à sa place
            }
            .accessibilityElement(children: .contain)
            .accessibilityAddTraits(.isModal)
            .accessibilityAction(.escape) { close() }
            .onAppear { prepare(page); withAnimation(Motion.pop) { open = true } }
            .onDisappear { open = false; tall = 0; flow = nil; finished = nil }
            .onChange(of: page) { _, next in prepare(next) }
            // Coffre mis à jour depuis un autre appareil : l'élément en cours est peut-être déjà réglé.
            .onChange(of: model.revision) { _, _ in if flow != nil { settle() } }
        }
    }

    private func pill(_ page: SukiPage) -> some View {
        VStack(spacing: 0) {
            Button(action: close) {
                let words = heading(page)
                SukiBarLabel(title: words.title, detail: words.detail, symbol: "chevron.up", face: suki != Suki.never)
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel("\(heading(page).title). Refermer")
            ScrollView {
                VStack(spacing: 10) {
                    if page == .menu || page == .ask { field(page) }
                    switch page {
                    case .menu: menu
                    case .ask: SukiAnswer(query: $model.sukiQuery, password: $password, mission: { begin($0) }, close: { close() })
                    case .add: add
                    case .account: PillGrid(actions: PillAction.account(model).map { $0.after(close) }, columns: 2)
                    case .mission: mission
                    }
                }
                .padding(.horizontal, 14).padding(.bottom, 14)
                .onGeometryChange(for: CGFloat.self) { $0.size.height } action: { tall = $0 }
            }
            .scrollBounceBehavior(.basedOnSize)
            .scrollIndicators(.hidden)
            .opacity(open ? 1 : 0)
        }
        .foregroundStyle(Theme.pillInk)
    }

    /// En haut de la pilule ouverte, à la même place que fermée.
    private func heading(_ page: SukiPage) -> (title: String, detail: String?) {
        let here = suki != Suki.never
        switch page {
        case .menu: return SukiBar.words(model)
        case .ask: return (here ? L("Je t'écoute") : L("Demander"), nil)
        case .add: return (L("Nouvel élément"), nil)
        case .account: return (L("Ton compte"), nil)
        case .mission: return (finished != nil ? L("Et un de moins") : here ? L("On s'en occupe") : L("Mots de passe à changer"), nil)
        }
    }

    // MARK: Pages

    private func field(_ page: SukiPage) -> some View {
        HStack(spacing: 0) {
            if page == .ask && Suki.available {
                Button { typing = false; model.sukiPage = .menu } label: { Image(systemName: "chevron.left").font(.body.weight(.semibold)).frame(width: 44, height: 48).contentShape(Rectangle()) }
                    .buttonStyle(.plain).accessibilityLabel(L("Retour"))
            }
            TextField("", text: $model.sukiQuery, prompt: Text(suki == Suki.never ? L("Demande quelque chose…") : L("Demande à Suki…")).foregroundStyle(Theme.pillInk.opacity(0.72)))
                .focused($typing)
                .submitLabel(.done)
                .autocorrectionDisabled()
                .tint(Theme.pillInk)
                .padding(.leading, page == .ask && Suki.available ? 4 : 18).padding(.trailing, 18)
                .frame(minHeight: 48)
        }
        .background(Capsule().fill(Theme.pillInk.opacity(0.13)))
        .onChange(of: typing) { _, on in if on { model.sukiPage = .ask } }
    }

    @ViewBuilder
    private var menu: some View {
        let resume = SukiBar.resume(model)
        let advice = model.vaultAdvice()
        Group {
            if let resume { Button(L("Reprendre")) { begin(resume.id) } }
            else if !model.alertIds.isEmpty && canRepair { Button(L("Réparer")) { begin(nil) } }
            else if let action = advice.action { Button(action) { close(); advice.go?() } }
        }
        .buttonStyle(CardButton(main: true))
        PillGrid(actions: [
            PillAction(label: L("Ajouter"), symbol: "plus", spoken: L("Nouvel élément"), disabled: !model.canCreate) { model.sukiPage = .add },
            PillAction(label: L("Générateur"), symbol: "wand.and.sparkles") { close(); model.showGenerator = true },
            PillAction(label: L("Synchroniser"), symbol: "arrow.triangle.2.circlepath") { close(); Task { await model.sync(quiet: false, fetch: true) } },
            PillAction(label: L("Compte"), symbol: "person.crop.circle") { close(); model.showProfile = true },
            PillAction(label: L("Réglages"), symbol: "gearshape") { close(); model.showSettings = true },
            PillAction(label: L("Verrouiller"), symbol: "lock") { model.lock(byHand: true) },
        ])
    }

    @ViewBuilder
    private var add: some View {
        HStack(spacing: 0) {
            Button { model.sukiPage = .menu } label: { Image(systemName: "chevron.left").font(.body.weight(.semibold)).frame(width: 44, height: 44).contentShape(Rectangle()) }
                .buttonStyle(.plain).accessibilityLabel(L("Retour"))
            Text(L("Que veux-tu ranger ?")).font(.body.weight(.semibold))
            Spacer(minLength: 0)
        }
        PillGrid(actions: Category.allCases.map { c in
            PillAction(label: c.short, symbol: Theme.symbol(c), spoken: c.label) { close(); model.newItem(c) }
        })
    }

    // MARK: Mission : les mêmes étapes que le changement pas à pas (`PasswordChangeView`)

    @ViewBuilder
    private var mission: some View {
        if let finished {
            let more = flow?.step != nil
            SukiCard(title: suki == Suki.never ? L("Mot de passe changé") : L("C'est fait, bravo !"), detail: L("\(finished) a un nouveau mot de passe. \(model.vaultAdvice().title)."),
                     action: more ? L("Suivant") : L("Terminé"), run: { if more { self.finished = nil } else { close() } },
                     other: more ? L("Plus tard") : nil, back: { close() })
        } else if let flow, let step = flow.step, let item = model.item(step.id) {
            let site = ChangePasswordPage.canOpen(item.field("url")), stage = flow.stage(item, hasSite: site)
            let words = PasswordChangeFlow.words(stage, hasSite: site)
            VStack(alignment: .leading, spacing: 2) {
                Text(item.title).font(.subheadline.weight(.semibold))
                Text(PasswordChangeFlow.why(item, kind: step.kind, items: model.items)).font(.footnote)
            }
            .fixedSize(horizontal: false, vertical: true)
            .padding(.horizontal, 8).frame(maxWidth: .infinity, alignment: .leading)
            SukiCard(title: words.title, step: stage.rawValue, detail: words.detail, tile: flow.proposed, secret: true,
                     action: words.action, run: {
                         switch stage {
                         case .copy: keep(item)
                         case .site: openSite(item)
                         case .confirm: confirm(item)
                         }
                     },
                     other: stage == .copy ? L("Autre") : L("Copier l'ancien"), back: {
                         if stage == .copy { another() } else { model.copy(item.field("password"), secret: true, what: L("Ancien mot de passe copié")) }
                     })
            VStack(spacing: 0) {
                if stage != .copy {
                    let layout = typeSize.isAccessibilitySize ? AnyLayout(VStackLayout(spacing: 0)) : AnyLayout(HStackLayout(spacing: 0))
                    layout {
                        if stage == .site { Button(L("C'est déjà fait")) { self.flow?.siteOpened = true } }
                        if stage == .confirm && site { Button(L("Rouvrir le site")) { openSite(item) } }
                        if item.pendingPassword != nil { Button(L("Je ne l'ai pas changé")) { abandon(item) } }
                    }
                }
                Button(L("Plus tard")) { later() }
            }
            .buttonStyle(OnPillButton(quiet: true))
        } else {
            let blocked = model.offline ? L("Hors ligne : tu pourras changer ces mots de passe quand le fichier du coffre sera de nouveau là.")
                : L("Le reste est dans des coffres en lecture seule : leur propriétaire peut changer ces mots de passe.")
            SukiCard(title: model.vaultAdvice().title, detail: model.alertIds.isEmpty ? nil : blocked,
                     action: L("Terminé"), run: { close() })
        }
    }

    private var canRepair: Bool { PasswordChangeFlow(report: model.sentinel) { model.canEdit($0) }.step != nil }

    private func begin(_ itemId: String?) {
        typing = false
        finished = nil
        flow = PasswordChangeFlow(report: model.sentinel, startingWith: itemId.flatMap { model.item($0) }) { model.canEdit($0) }
        settle()
        model.sukiPage = .mission
    }

    private func settle() {
        flow?.settle(report: model.sentinel, items: model.items) { Generator.generate(model.generator) }
    }

    private func another() { flow?.propose(Generator.generate(model.generator)) }

    private func later() {
        flow?.next()
        settle()
        if flow?.step == nil { close() }
    }

    /// Le nouveau est gardé à côté de l'ancien avant d'être copié : jamais un mot de passe copié et perdu.
    @discardableResult
    private func keep(_ item: Item) -> Bool {
        guard let new = flow?.proposed, model.setPendingPassword(item, new) else { return false }
        model.copy(new, secret: true, what: L("Nouveau mot de passe copié"))
        settle()
        return true
    }

    private func openSite(_ item: Item) {
        if (item.pendingPassword != flow?.proposed || model.pendingSave) && !keep(item) { return }
        flow?.siteOpened = true
        model.openChangePassword(item)
    }

    private func confirm(_ item: Item) {
        guard model.confirmPendingPassword(item) else { return }
        flow?.confirmed()
        finished = item.title
        settle()
    }

    private func abandon(_ item: Item) {
        guard model.setPendingPassword(item, nil) else { return }
        flow?.abandoned()
        settle()
    }

    // MARK: Ouvrir, fermer

    private func prepare(_ page: SukiPage) {
        if page == .ask && password.isEmpty { password = Generator.generate(model.generator) }
        if page == .menu { model.sukiQuery = ""; finished = nil }
        if page == .mission && flow == nil { begin(nil) }
    }

    private func close() {
        typing = false
        guard !Motion.reduced else { model.sukiPage = nil; return }
        withAnimation(Motion.pop, completionCriteria: .logicallyComplete) { open = false } completion: { if !open { model.sukiPage = nil } }
    }
}

/// Une question ou une réponse de Suki : une phrase, au besoin une valeur, et un ou deux boutons.
struct SukiCard: View {
    @EnvironmentObject var model: AppModel
    let title: String
    var step = 0
    var detail: String?
    var tile: String?
    /// Valeur masquée quand l'écran est partagé.
    var secret = false
    var action: String?
    var run: () -> Void = {}
    var other: String?
    var back: () -> Void = {}
    @Environment(\.dynamicTypeSize) private var typeSize

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            VStack(alignment: .leading, spacing: 4) {
                HStack(alignment: .firstTextBaseline) {
                    Text(title).font(.body.weight(.semibold)).accessibilityAddTraits(.isHeader)
                    Spacer(minLength: 8)
                    if step > 0 { Text(L("\(step) sur 3")).font(.subheadline.weight(.medium)).accessibilityLabel(L("Étape \(step) sur 3")) }
                }
                if let detail { Text(detail).font(.subheadline) }
            }
            .fixedSize(horizontal: false, vertical: true)
            .padding(.horizontal, 8).padding(.top, 6)
            if let tile {
                Text(secret && model.hidesSecrets ? "••••••••••" : tile)
                    .font(.system(.title3, design: secret ? .monospaced : .default, weight: .medium))
                    .multilineTextAlignment(.center).minimumScaleFactor(0.7)
                    .fixedSize(horizontal: false, vertical: true)
                    .padding(.horizontal, 14).padding(.vertical, 8)
                    .frame(maxWidth: .infinity, minHeight: 58)
                    .background(RoundedRectangle(cornerRadius: 26, style: .continuous).fill(Theme.pillInk.opacity(0.13)))
            }
            if action != nil || other != nil {
                let layout = typeSize.isAccessibilitySize ? AnyLayout(VStackLayout(spacing: 8)) : AnyLayout(HStackLayout(spacing: 8))
                layout {
                    if let other { Button(other, action: back).buttonStyle(CardButton()) }
                    if let action { Button(action, action: run).buttonStyle(CardButton(main: true)) }
                }
            }
        }
    }
}

struct CardButton: ButtonStyle {
    var main = false

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.body.weight(.semibold)).multilineTextAlignment(.center).fixedSize(horizontal: false, vertical: true)
            .foregroundStyle(main ? Theme.pillFill : Theme.pillInk)
            .padding(.horizontal, 10).padding(.vertical, 8).frame(maxWidth: .infinity, minHeight: 48)
            .background(RoundedRectangle(cornerRadius: 24, style: .continuous).fill(main ? Theme.pillInk : Theme.pillInk.opacity(0.13)))
            .opacity(configuration.isPressed ? 0.7 : 1)
            .contentShape(RoundedRectangle(cornerRadius: 24, style: .continuous))
    }
}

/// Actions en grandes cases, trois par ligne par défaut.
private struct PillGrid: View {
    let actions: [PillAction]
    var columns = 3
    @Environment(\.dynamicTypeSize) private var typeSize

    var body: some View {
        let columns = typeSize >= .accessibility3 ? 1 : typeSize.isAccessibilitySize ? 2 : self.columns
        LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 8), count: columns), spacing: 8) {
            ForEach(actions.indices, id: \.self) { i in
                let a = actions[i]
                Button(action: a.run) {
                    VStack(spacing: 6) {
                        Image(systemName: a.symbol).font(.system(size: 21, weight: .medium)).frame(height: 26)
                        Text(a.label).font(.footnote.weight(.medium)).multilineTextAlignment(.center)
                            .minimumScaleFactor(0.75).fixedSize(horizontal: false, vertical: true)
                    }
                    .padding(.horizontal, 4).padding(.vertical, 8)
                    .frame(maxWidth: .infinity, minHeight: 80)
                    .background(RoundedRectangle(cornerRadius: 26, style: .continuous).fill(Theme.pillInk.opacity(0.13)))
                    .opacity(a.disabled ? 0.5 : 1)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .disabled(a.disabled)
                .accessibilityLabel(a.spoken ?? a.label)
            }
        }
    }
}

// MARK: - Demande à Suki

/// La réponse à la phrase en cours. Rien ne se copie et rien ne s'ouvre sans un bouton.
private struct SukiAnswer: View {
    @EnvironmentObject var model: AppModel
    @SukiMode private var suki
    @Binding var query: String
    @Binding var password: String
    let mission: (String?) -> Void
    let close: () -> Void
    /// Élément choisi parmi plusieurs, tant que la phrase ne change pas.
    @State private var chosen: (query: String, id: String)?
    @State private var all = false

    private var voice: Bool { suki != Suki.never }
    private var lostTitle: String { voice ? L("Je n'ai rien trouvé") : L("Aucun résultat") }

    var body: some View {
        let text = query.trimmingCharacters(in: .whitespaces)
        let asked = answer(text)
        let lost = text.count > 4
        VStack(spacing: 10) {
            switch asked {
            case .code(let id): if let it = model.item(id) { code(it) }
            case .password(let id):
                if let it = model.item(id) {
                    SukiCard(title: it.title, detail: it.subtitle.isEmpty ? nil : it.subtitle, tile: "••••••••••••",
                             action: L("Copier"), run: { model.copy(it.field("password"), secret: true, what: L("Mot de passe copié")) },
                             other: L("Ouvrir la fiche"), back: { show(it) })
                }
            case .item(let id): if let it = model.item(id) { SukiCard(title: it.title, detail: it.category.label, action: L("Ouvrir la fiche"), run: { show(it) }) }
            case .noCode(let id):
                if let it = model.item(id) {
                    SukiCard(title: L("\(it.title) n'a pas de code"), detail: L("Active la double authentification sur le site, puis ajoute la clé 2FA à la fiche."),
                             action: L("Ouvrir la fiche"), run: { show(it) })
                }
            case .several(let ids): choices(ids, text)
            case .create(let c):
                SukiCard(title: voice ? L("J'ajoute une fiche « \(c.label) » ?") : L("Ajouter une fiche « \(c.label) » ?"),
                         detail: !model.canCreate ? L("Hors ligne, le coffre est en lecture seule.")
                            : voice ? L("Je prépare la fiche, tu n'as plus qu'à la remplir.") : L("La fiche s'ouvre, prête à remplir."),
                         action: model.canCreate ? L("Préparer la fiche") : nil, run: { close(); model.newItem(c) })
            case .expiring: expiring
            case .generate:
                SukiCard(title: L("Un mot de passe solide"), tile: password, secret: true,
                         action: L("Copier"), run: { model.copy(password, secret: true, what: L("Mot de passe copié")) },
                         other: L("Autre"), back: { password = Generator.generate(model.generator) })
            case .change(let id): change(id)
            case .lock: SukiCard(title: voice ? L("Je verrouille asukey ?") : L("Verrouiller asukey ?"), action: L("Verrouiller"), run: { model.lock(byHand: true) })
            case .nothing: examples(lost: lost)
            }
            if chosen?.query == text { Button(L("Revenir à la liste")) { chosen = nil }.buttonStyle(OnPillButton(quiet: true)) }
        }
        .onChange(of: heading(asked, lost: lost)) { _, title in if let title { Suki.say(title) } }
        .onChange(of: text) { _, _ in all = false }
    }

    private func answer(_ text: String) -> SukiAsk {
        if let chosen, chosen.query == text, let it = model.item(chosen.id), it.isActive { return SukiAsk.choose(it, for: text) }
        return text.count > 2 ? SukiAsk.understand(text, items: model.items) : .nothing
    }

    /// Lu par VoiceOver quand la réponse change.
    private func heading(_ asked: SukiAsk, lost: Bool) -> String? {
        switch asked {
        case .code(let id): return model.item(id).map { L("Ton code pour \($0.title)") }
        case .password(let id), .item(let id): return model.item(id)?.title
        case .noCode(let id): return model.item(id).map { L("\($0.title) n'a pas de code") }
        case .several(let ids): return L("\(ids.count) éléments correspondent")
        case .create(let c): return L("Ajouter : \(c.label)")
        case .expiring: return L("Ce qui expire bientôt")
        case .generate: return L("Un mot de passe solide")
        case .change: return L("Changer un mot de passe")
        case .lock: return L("Verrouiller asukey")
        case .nothing: return lost ? lostTitle : nil
        }
    }

    private func code(_ it: Item) -> some View {
        let key = SukiAsk.totp(of: it)
        return TimelineView(.periodic(from: .now, by: 1)) { context in
            let now = try? Totp.code(key, at: context.date)
            SukiCard(title: L("Ton code pour \(it.title)"), detail: now.map { N($0.secondsLeft, "Encore valable \($0.secondsLeft) seconde.", "Encore valable \($0.secondsLeft) secondes.") } ?? L("Sa clé 2FA est illisible."),
                     tile: now.map { Theme.spaced($0.code) }, secret: true,
                     action: now == nil ? nil : L("Copier"), run: { if let fresh = try? Totp.code(key) { model.copy(fresh.code, secret: true, what: L("Code copié")) } },
                     other: L("Ouvrir la fiche"), back: { show(it) })
        }
    }

    @ViewBuilder
    private var expiring: some View {
        let list = model.sentinel.expiring
        if list.isEmpty {
            SukiCard(title: L("Rien n'expire bientôt"), detail: voice ? L("J'ai regardé les cartes, les pièces d'identité, les documents et les clés d'API.")
                        : L("Les cartes, les pièces d'identité, les documents et les clés d'API ont été vérifiés."))
        } else {
            SukiCard(title: list.count == 1 ? L("Un élément expire bientôt") : L("\(list.count) éléments expirent bientôt"))
            rows(list) { SentinelKind.expiring.reason($0, model.sentinel) } run: { show($0) }
        }
    }

    @ViewBuilder
    private func choices(_ ids: [String], _ text: String) -> some View {
        SukiCard(title: L("Lequel ?"))
        // Le choix garde la demande de départ, même entre deux fiches du même nom.
        rows(ids.compactMap { model.item($0) }) { $0.subtitle } run: { chosen = (text, $0.id) }
    }

    @ViewBuilder
    private func change(_ id: String?) -> some View {
        if let id, let it = model.item(id) {
            let ok = model.canEdit(it)
            SukiCard(title: voice ? L("On change \(it.title) ?") : L("Changer \(it.title) ?"),
                     detail: !ok ? model.readOnlyText : voice ? L("Je te guide, en trois étapes.") : L("Le changement se fait en trois étapes."),
                     action: ok ? (voice ? L("On y va") : L("Commencer")) : nil, run: { mission(id) })
        } else {
            let none = model.alertIds.isEmpty
            let blocked = model.offline
            SukiCard(title: model.vaultAdvice().title,
                     detail: none ? L("Pour en changer un quand même, écris « changer » et son nom.")
                        : blocked ? model.readOnlyText : voice ? L("Je te guide, un compte à la fois.") : L("Un compte à la fois, en trois étapes."),
                     action: none || blocked ? nil : (voice ? L("On y va") : L("Commencer")), run: { mission(nil) })
        }
    }

    @ViewBuilder
    private func examples(lost: Bool) -> some View {
        let coded = model.items.filter { $0.isActive && !SukiAsk.totp(of: $0).isEmpty }
        let withCode = coded.first(where: \.fav) ?? coded.first
        let list = [withCode.map { L("Code \($0.title)") }, L("Ajoute une carte"), L("Qu'est-ce qui expire bientôt ?"), L("Un mot de passe solide")].compactMap { $0 }
        if lost {
            SukiCard(title: lostTitle, detail: L("Essaie plutôt :"))
        }
        VStack(spacing: 0) {
            ForEach(list, id: \.self) { e in row(e, nil) { query = e } }
        }
    }

    private func rows(_ list: [Item], detail: @escaping (Item) -> String, run: @escaping (Item) -> Void) -> some View {
        VStack(spacing: 0) {
            ForEach(all ? list : Array(list.prefix(5))) { it in row(it.title, detail(it)) { run(it) } }
            if !all && list.count > 5 {
                Button(L("Voir les \(list.count)")) { all = true }.buttonStyle(OnPillButton(quiet: true))
            }
        }
    }

    private func row(_ title: String, _ detail: String?, run: @escaping () -> Void) -> some View {
        Button(action: run) {
            HStack(spacing: 10) {
                VStack(alignment: .leading, spacing: 1) {
                    Text(title)
                    if let detail, !detail.isEmpty { Text(detail).font(.footnote) }
                }
                .fixedSize(horizontal: false, vertical: true)
                Spacer(minLength: 8)
                Image(systemName: "chevron.right").font(.footnote.weight(.semibold))
            }
            .padding(.leading, 8).padding(.trailing, 14).padding(.vertical, 6).frame(minHeight: 46).contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }

    private func show(_ it: Item) {
        close()
        model.tab = .items
        model.paths[.items] = [.item(it.id)]
    }
}
