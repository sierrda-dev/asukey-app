import CoffreKit
import SwiftUI

/// Ce que montre la pilule de Suki une fois ouverte.
enum SukiPage: Equatable { case menu, ask, add, mission }

/// Suki éveillée : elle ne bouge pas, seuls ses yeux se promènent, lentement, avec un clignement de temps en temps.
struct SukiWatcher: View {
    var width: CGFloat = Suki.cardFace
    @State private var gaze = CGSize.zero
    @State private var closed = false

    private static let path = [CGSize(width: -4, height: -3), CGSize(width: -3, height: 1), .zero, CGSize(width: 4, height: -2),
                               CGSize(width: 3, height: 1), CGSize(width: 0, height: -4), CGSize(width: 0, height: 1), .zero]

    var body: some View {
        let k = width / 96
        ZStack {
            HStack(spacing: 16 * k) {
                Capsule().frame(width: 8 * k, height: 17 * k)
                Capsule().frame(width: 8 * k, height: 17 * k)
            }
            .scaleEffect(x: 1, y: closed ? 0.12 : 1)
            .offset(x: gaze.width * k, y: (gaze.height - 3) * k)
            Path {
                $0.move(to: CGPoint(x: 44 * k, y: 38 * k))
                $0.addQuadCurve(to: CGPoint(x: 52 * k, y: 38 * k), control: CGPoint(x: 48 * k, y: 41.5 * k))
            }
            .stroke(style: StrokeStyle(lineWidth: 2.8 * k, lineCap: .round))
        }
        .foregroundStyle(Theme.pillInk)
        .frame(width: width, height: width * 56 / 96)
        .allowsHitTesting(false)
        .accessibilityHidden(true)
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

/// Sur l'accueil : une pilule fine sur toute la largeur, d'où Suki surveille. Un toucher l'ouvre (`SukiPanel`).
/// Suki s'y pose après le réveil (`AppModel.sukiLanding`).
struct SukiBar: View {
    @EnvironmentObject var model: AppModel
    @AppStorage(Suki.key) private var suki = Suki.always

    static let height: CGFloat = 56

    var body: some View {
        let advice = model.vaultAdvice()
        Button { model.sukiPage = .menu } label: {
            Group {
                if suki == Suki.never {
                    Text(advice.title).font(.subheadline.weight(.semibold)).lineLimit(1).minimumScaleFactor(0.8).padding(.horizontal, 20)
                } else {
                    SukiWatcher()
                        .opacity(model.waking == nil ? 1 : 0)   // elle arrive de l'écran verrouillé, exactement à cette place
                        .onGeometryChange(for: CGRect.self) { $0.frame(in: .global) } action: { model.sukiLanding = $0 }
                        .onDisappear { model.sukiLanding = nil }
                }
            }
            .foregroundStyle(Theme.pillInk)
            .frame(maxWidth: .infinity).frame(height: Self.height)
            .background(Capsule().fill(Theme.pillFill))
            .contentShape(Capsule())
        }
        .buttonStyle(.plain)
        .opacity(model.sukiPage == nil ? 1 : 0)
        .onGeometryChange(for: CGRect.self) { $0.frame(in: .global) } action: { model.sukiFrame = $0 }
        .accessibilityLabel(suki == Suki.never ? advice.title : "Suki. \(advice.title)")
        .accessibilityHint("Ouvre les actions et le champ pour demander quelque chose")
    }
}

/// La pilule ouverte, au-dessus de tout l'écran : elle part de sa place sur l'accueil et s'agrandit. Un toucher ailleurs la referme.
struct SukiPanel: View {
    @EnvironmentObject var model: AppModel
    @AppStorage(Suki.key) private var suki = Suki.always
    @State private var open = false
    @State private var tall: CGFloat = 0
    @State private var flow: PasswordChangeFlow?
    /// La personne a dit « On y va » pour l'élément en cours.
    @State private var started = false
    /// Élément dont le mot de passe vient d'être changé.
    @State private var finished: String?
    @State private var password = ""
    @FocusState private var typing: Bool

    var body: some View {
        if let page = model.sukiPage {
            GeometryReader { g in
                let area = g.frame(in: .global), from = model.sukiFrame
                let width = open ? min(from.width, 480) : from.width
                let room = max(120, area.height - SukiBar.height - 20)
                let height = SukiBar.height + (open ? min(tall, room) : 0)
                // Près de sa place si tout tient, sinon plus haut ; en haut de l'écran quand le clavier est là.
                let y = !open ? from.minY - area.minY : page == .ask ? 6 : min(max(6, from.minY - area.minY), max(6, area.height - height - 14))
                ZStack(alignment: .topLeading) {
                    Theme.page.opacity(open ? 0.72 : 0).ignoresSafeArea()
                        .contentShape(Rectangle()).onTapGesture { close() }
                        .accessibilityHidden(true)
                    pill(page)
                        .frame(width: width, height: height, alignment: .top)
                        .background(RoundedRectangle(cornerRadius: open ? 40 : SukiBar.height / 2, style: .continuous).fill(Theme.pillFill))
                        .clipShape(RoundedRectangle(cornerRadius: open ? 40 : SukiBar.height / 2, style: .continuous))
                        .shadow(color: .black.opacity(open ? 0.24 : 0), radius: 22, y: 10)
                        .offset(x: from.midX - area.minX - width / 2, y: y)
                        .animation(Motion.pop, value: tall)
                        .animation(Motion.pop, value: page)
                }
                .onChange(of: g.size.width) { _, _ in model.sukiPage = nil }   // rotation : la pilule n'est plus à sa place
            }
            .dynamicTypeSize(...DynamicTypeSize.xxLarge)
            .accessibilityElement(children: .contain)
            .accessibilityAddTraits(.isModal)
            .accessibilityAction(.escape) { close() }
            .onAppear { prepare(page); withAnimation(Motion.pop) { open = true } }
            .onDisappear { open = false; tall = 0; flow = nil; started = false; finished = nil }
            .onChange(of: page) { _, next in prepare(next) }
            // Coffre mis à jour depuis un autre appareil : l'élément en cours est peut-être déjà réglé.
            .onChange(of: model.revision) { _, _ in if flow != nil { settle() } }
        }
    }

    private func pill(_ page: SukiPage) -> some View {
        VStack(spacing: 0) {
            Button(action: close) {
                Group {
                    if suki == Suki.never { Image(systemName: "chevron.up").font(.body.weight(.semibold)) }
                    else if finished != nil { SukiFace(mood: .happy, width: Suki.cardFace) }
                    else { SukiWatcher() }
                }
                .frame(maxWidth: .infinity).frame(height: SukiBar.height).contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityLabel("Refermer la pilule de Suki")
            ScrollView {
                VStack(spacing: 10) {
                    if page == .menu || page == .ask { field(page) }
                    switch page {
                    case .menu: menu
                    case .ask: SukiAnswer(query: $model.sukiQuery, password: $password, mission: { begin($0) }, close: { close() })
                    case .add: add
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

    // MARK: Pages

    private func field(_ page: SukiPage) -> some View {
        HStack(spacing: 0) {
            if page == .ask {
                Button { typing = false; model.sukiPage = .menu } label: { Image(systemName: "chevron.left").font(.body.weight(.semibold)).frame(width: 44, height: 48).contentShape(Rectangle()) }
                    .buttonStyle(.plain).accessibilityLabel("Retour")
            }
            TextField("", text: $model.sukiQuery, prompt: Text(suki == Suki.never ? "Demande quelque chose…" : "Demande à Suki…").foregroundStyle(Theme.pillInk.opacity(0.72)))
                .focused($typing)
                .submitLabel(.done)
                .autocorrectionDisabled()
                .tint(Theme.pillInk)
                .padding(.leading, page == .ask ? 4 : 18).padding(.trailing, 18)
                .frame(minHeight: 48)
        }
        .background(Capsule().fill(Theme.pillInk.opacity(0.13)))
        .onChange(of: typing) { _, on in if on { model.sukiPage = .ask } }
    }

    @ViewBuilder
    private var menu: some View {
        let resume = model.items.first { $0.isActive && $0.pendingPassword != nil && model.canEdit($0) }
        let advice = model.vaultAdvice()
        HStack(spacing: 8) {
            Text(resume.map { "Changement commencé : \($0.title)" } ?? advice.title)
                .font(.subheadline.weight(.semibold)).lineLimit(2).minimumScaleFactor(0.85)
                .padding(.leading, 8).frame(maxWidth: .infinity, alignment: .leading)
            if let resume { Button("Reprendre") { begin(resume.id) }.buttonStyle(OnPillButton()) }
            else if !model.alertIds.isEmpty && canRepair { Button("Réparer") { begin(nil) }.buttonStyle(OnPillButton()) }
            else if let action = advice.action { Button(action) { close(); advice.go?() }.buttonStyle(OnPillButton()) }
        }
        .frame(minHeight: 44)
        PillGrid(actions: [
            PillAction(label: "Ajouter", symbol: "plus", spoken: "Nouvel élément", disabled: !model.canCreate) { model.sukiPage = .add },
            PillAction(label: "Générateur", symbol: "wand.and.sparkles") { close(); model.showGenerator = true },
            PillAction(label: "Synchroniser", symbol: "arrow.triangle.2.circlepath") { close(); Task { await model.sync(quiet: false, fetch: true) } },
            PillAction(label: "Compte", symbol: "person.crop.circle") { close(); model.showProfile = true },
            PillAction(label: "Réglages", symbol: "gearshape") { close(); model.showSettings = true },
            PillAction(label: "Verrouiller", symbol: "lock") { model.lock(byHand: true) },
        ])
    }

    @ViewBuilder
    private var add: some View {
        HStack(spacing: 0) {
            Button { model.sukiPage = .menu } label: { Image(systemName: "chevron.left").font(.body.weight(.semibold)).frame(width: 44, height: 44).contentShape(Rectangle()) }
                .buttonStyle(.plain).accessibilityLabel("Retour")
            Text("Nouvel élément").font(.body.weight(.semibold)).accessibilityAddTraits(.isHeader)
            Spacer(minLength: 0)
        }
        PillGrid(actions: Category.allCases.map { c in
            PillAction(label: c.short, symbol: Theme.symbol(c), spoken: c.label) { close(); model.newItem(c) }
        })
    }

    // MARK: Mission : un seul compte à la fois, et la personne confirme toujours

    @ViewBuilder
    private var mission: some View {
        if let finished {
            let more = flow?.step != nil
            SukiCard(title: "C'est fait, bravo !", detail: "\(finished) a un nouveau mot de passe. \(model.vaultAdvice().title).",
                     action: more ? "Suivant" : "Terminer", run: { if more { self.finished = nil } else { close() } },
                     other: more ? "Plus tard" : nil, back: { close() })
        } else if let flow, let step = flow.step, let item = model.item(step.id) {
            let site = ChangePasswordPage.canOpen(item.field("url")), stage = flow.stage(item, hasSite: site)
            if stage == .confirm {
                SukiCard(title: site ? "C'est changé sur le site ?" : "Change-le là où il sert", step: 3,
                         detail: site ? "Confirme seulement quand le site a accepté le nouveau. L'ancien reste dans l'historique de la fiche."
                            : "Dans l'application ou sur l'appareil concerné, puis confirme : cette fiche n'a pas d'adresse de site.",
                         action: "Oui, c'est changé", run: { confirm(item) },
                         other: "Pas encore", back: { if site { self.flow?.siteOpened = false } else { close() } })
                HStack(spacing: 0) {
                    Button("Copier l'ancien") { model.copy(item.field("password"), secret: true, what: "Ancien mot de passe copié") }
                    Spacer(minLength: 0)
                    Button("Copier le nouveau") { model.copy(flow.proposed, secret: true, what: "Nouveau mot de passe copié") }
                }
                .buttonStyle(OnPillButton(quiet: true))
            } else if !started && stage == .copy {
                SukiCard(title: "\(item.title), 2 minutes ?", step: 1, detail: PasswordChangeFlow.why(item, kind: step.kind, items: model.items),
                         action: "On y va", run: { started = true }, other: "Plus tard", back: { later() })
            } else {
                SukiCard(title: "Voici le nouveau", step: 2,
                         detail: site ? "Je le garde de côté, je le copie et j'ouvre le site. Tu n'auras qu'à le coller." : "Je le garde de côté et je le copie. Tu n'auras qu'à le coller.",
                         tile: flow.proposed, secret: true, action: site ? "Copier et ouvrir" : "Copier", run: { copyAndOpen(item, site) },
                         other: stage == .copy ? "Autre" : "Abandonner", back: { stage == .copy ? another() : abandon(item) })
            }
        } else {
            SukiCard(title: model.vaultAdvice().title, detail: model.alertIds.isEmpty ? nil : "Le reste est dans des coffres en lecture seule : leur propriétaire peut changer ces mots de passe.",
                     action: "Terminer", run: { close() })
        }
    }

    private var canRepair: Bool { PasswordChangeFlow(report: model.sentinel) { model.canEdit($0) }.step != nil }

    private func begin(_ itemId: String?) {
        typing = false
        finished = nil
        started = false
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
    private func copyAndOpen(_ item: Item, _ site: Bool) {
        guard let new = flow?.proposed, item.pendingPassword == new || model.setPendingPassword(item, new) else { return }
        model.copy(new, secret: true, what: "Nouveau mot de passe copié")
        flow?.siteOpened = true
        if site { model.openChangePassword(item) }
    }

    private func confirm(_ item: Item) {
        guard model.confirmPendingPassword(item) else { return }
        flow?.confirmed()
        started = false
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

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            VStack(alignment: .leading, spacing: 4) {
                HStack(alignment: .firstTextBaseline) {
                    Text(title).font(.body.weight(.semibold)).accessibilityAddTraits(.isHeader)
                    Spacer(minLength: 8)
                    if step > 0 { Text("\(step) sur 3").font(.subheadline.weight(.medium)).accessibilityLabel("Étape \(step) sur 3") }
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
                HStack(spacing: 8) {
                    if let other { Button(other, action: back).buttonStyle(CardButton()) }
                    if let action { Button(action, action: run).buttonStyle(CardButton(main: true)) }
                }
            }
        }
    }
}

private struct CardButton: ButtonStyle {
    var main = false

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.body.weight(.semibold)).lineLimit(1).minimumScaleFactor(0.75)
            .foregroundStyle(main ? Theme.pillFill : Theme.pillInk)
            .padding(.horizontal, 10).frame(maxWidth: .infinity, minHeight: 48)
            .background(Capsule().fill(main ? Theme.pillInk : Theme.pillInk.opacity(0.13)))
            .opacity(configuration.isPressed ? 0.7 : 1)
            .contentShape(Capsule())
    }
}

/// Actions en grandes cases, trois par ligne.
private struct PillGrid: View {
    let actions: [PillAction]

    var body: some View {
        LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 8), count: 3), spacing: 8) {
            ForEach(actions.indices, id: \.self) { i in
                let a = actions[i]
                Button(action: a.run) {
                    VStack(spacing: 6) {
                        Image(systemName: a.symbol).font(.system(size: 21, weight: .medium)).frame(height: 26)
                        Text(a.label).font(.footnote.weight(.medium)).lineLimit(1).minimumScaleFactor(0.75)
                    }
                    .padding(.horizontal, 4)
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
    @Binding var query: String
    @Binding var password: String
    let mission: (String?) -> Void
    let close: () -> Void

    var body: some View {
        let text = query.trimmingCharacters(in: .whitespaces)
        let asked = text.count > 2 ? SukiAsk.understand(text, items: model.items) : .nothing
        Group {
            switch asked {
            case .code(let id): if let it = model.item(id) { code(it) }
            case .password(let id):
                if let it = model.item(id) {
                    SukiCard(title: it.title, detail: it.subtitle.isEmpty ? nil : it.subtitle, tile: "••••••••••••",
                             action: "Copier", run: { model.copy(it.field("password"), secret: true, what: "Mot de passe copié") },
                             other: "Ouvrir la fiche", back: { show(it) })
                }
            case .item(let id): if let it = model.item(id) { SukiCard(title: it.title, detail: it.category.label, action: "Ouvrir la fiche", run: { show(it) }) }
            case .noCode(let id):
                if let it = model.item(id) {
                    SukiCard(title: "\(it.title) n'a pas de code", detail: "Active la double authentification sur le site, puis ajoute la clé 2FA à la fiche.",
                             action: "Ouvrir la fiche", run: { show(it) })
                }
            case .several(let ids): choices(ids)
            case .create(let c):
                SukiCard(title: "J'ajoute une fiche « \(c.label) » ?",
                         detail: model.canCreate ? "Je prépare la fiche, tu n'as plus qu'à la remplir." : "Hors ligne, le coffre est en lecture seule.",
                         action: model.canCreate ? "Préparer la fiche" : nil, run: { close(); model.newItem(c) })
            case .expiring: expiring
            case .generate:
                SukiCard(title: "Un mot de passe solide", tile: password, secret: true,
                         action: "Copier", run: { model.copy(password, secret: true, what: "Mot de passe copié") },
                         other: "Autre", back: { password = Generator.generate(model.generator) })
            case .change(let id): change(id)
            case .lock: SukiCard(title: "Je verrouille asukey ?", action: "Verrouiller", run: { model.lock(byHand: true) })
            case .nothing: examples(lost: text.count > 4)
            }
        }
        .onChange(of: heading(asked)) { _, title in if let title { Suki.say(title) } }
    }

    /// Lu par VoiceOver quand la réponse change.
    private func heading(_ asked: SukiAsk) -> String? {
        switch asked {
        case .code(let id), .password(let id), .item(let id), .noCode(let id): return model.item(id)?.title
        case .several(let ids): return "\(ids.count) éléments correspondent"
        case .create(let c): return "Ajouter : \(c.label)"
        case .expiring: return "Ce qui expire bientôt"
        case .generate: return "Un mot de passe solide"
        case .change: return "Changer un mot de passe"
        case .lock: return "Verrouiller asukey"
        case .nothing: return nil
        }
    }

    private func code(_ it: Item) -> some View {
        TimelineView(.periodic(from: .now, by: 1)) { context in
            let now = try? Totp.code(it.field("totp"), at: context.date)
            SukiCard(title: "Ton code pour \(it.title)", detail: now.map { "Encore valable \($0.secondsLeft) seconde\($0.secondsLeft > 1 ? "s" : "")." } ?? "Sa clé 2FA est illisible.",
                     tile: now.map { Theme.spaced($0.code) }, secret: true,
                     action: now == nil ? nil : "Copier", run: { if let fresh = try? Totp.code(it.field("totp")) { model.copy(fresh.code, secret: true, what: "Code copié") } },
                     other: "Ouvrir la fiche", back: { show(it) })
        }
    }

    @ViewBuilder
    private var expiring: some View {
        let list = model.sentinel.expiring
        if list.isEmpty { SukiCard(title: "Rien n'expire bientôt", detail: "J'ai regardé les cartes, les pièces d'identité, les documents et les clés d'API.") }
        else {
            SukiCard(title: list.count == 1 ? "Un élément expire bientôt" : "\(list.count) éléments expirent bientôt")
            rows(list) { SentinelKind.expiring.reason($0, model.sentinel) } run: { show($0) }
        }
    }

    @ViewBuilder
    private func choices(_ ids: [String]) -> some View {
        SukiCard(title: "Lequel ?")
        // « code » reste dans la phrase : le choix répond à la même demande.
        let wantsCode = SearchText.fold(query).contains("code")
        rows(ids.compactMap { model.item($0) }) { $0.subtitle } run: { query = (wantsCode ? "Code " : "") + $0.title }
    }

    @ViewBuilder
    private func change(_ id: String?) -> some View {
        if let id, let it = model.item(id) {
            SukiCard(title: "On change \(it.title) ?", detail: model.canEdit(it) ? "Je te guide, en trois étapes." : "Ce coffre est en lecture seule.",
                     action: model.canEdit(it) ? "On y va" : nil, run: { mission(id) })
        } else {
            let none = model.alertIds.isEmpty
            SukiCard(title: model.vaultAdvice().title, detail: none ? "Pour en changer un quand même, écris « changer » et son nom." : "Je te guide, un compte à la fois.",
                     action: none ? nil : "On y va", run: { mission(nil) })
        }
    }

    @ViewBuilder
    private func examples(lost: Bool) -> some View {
        let withCode = model.items.first { $0.isActive && $0.fav && !$0.field("totp").isEmpty } ?? model.items.first { $0.isActive && !$0.field("totp").isEmpty }
        let list = [withCode.map { "Code \($0.title)" }, "Ajoute une carte", "Qu'est-ce qui expire bientôt ?", "Un mot de passe solide"].compactMap { $0 }
        if lost {
            SukiCard(title: "Je n'ai rien trouvé", detail: "Essaie plutôt :")
        }
        VStack(spacing: 0) {
            ForEach(list, id: \.self) { e in row(e, nil) { query = e } }
        }
    }

    private func rows(_ list: [Item], detail: @escaping (Item) -> String, run: @escaping (Item) -> Void) -> some View {
        VStack(spacing: 0) {
            ForEach(list.prefix(5)) { it in row(it.title, detail(it)) { run(it) } }
        }
    }

    private func row(_ title: String, _ detail: String?, run: @escaping () -> Void) -> some View {
        Button(action: run) {
            HStack(spacing: 10) {
                VStack(alignment: .leading, spacing: 1) {
                    Text(title).lineLimit(1)
                    if let detail, !detail.isEmpty { Text(detail).font(.footnote).lineLimit(1) }
                }
                Spacer(minLength: 8)
                Image(systemName: "chevron.right").font(.footnote.weight(.semibold))
            }
            .padding(.leading, 8).padding(.trailing, 14).frame(minHeight: 46).contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }

    private func show(_ it: Item) {
        close()
        model.tab = .items
        model.itemsPath = [.item(it.id)]
    }
}
