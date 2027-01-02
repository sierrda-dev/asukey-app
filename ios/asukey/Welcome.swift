import CoffreKit
import PhotosUI
import SwiftUI
import UIKit
import UniformTypeIdentifiers

/// Accueil du premier démarrage : ce qu'asukey demande, ce qui a été répondu. Mêmes questions que sur Mac, avec
/// Face ID et l'app Fichiers.
@MainActor
final class Guide: ObservableObject {
    enum Step { case hello, name, password, again, kit, faceID, importing, logos, done, place, open }
    /// Ce que Suki relève dans la réponse, à la place de sa question.
    enum Remark: Equatable { case empty, short, weak, idea, different, answered, wrong(String), failed(String, String) }

    @Published private(set) var step = Step.hello
    @Published var remark: Remark?
    /// Endormie au milieu de l'écran, elle se réveille, puis monte pour laisser la place à sa question.
    @Published var awake = false
    @Published var wide = false
    @Published var firstName = ""
    @Published var photo: String?
    @Published var password = ""
    @Published var again = ""
    @Published var secretKey = ""
    @Published var phrase = ""
    @Published var file: String?
    @Published var needsSecretKey = false
    @Published var busy = false
    /// Réponses gardées pour le bilan.
    @Published private(set) var results: [Step: String] = [:]
    var hasFaceID = Keychain.biometryAvailable
    /// Points à vérifier après l'import.
    @Published var warnings: [String] = []

    #if CAPTURES
    static weak var current: Guide?
    #endif

    private var order: [Step] { [.hello, .name, .password, .again, .kit] + (hasFaceID ? [.faceID] : []) + [.importing, .logos, .done] }
    /// Questions numérotées : saisir le mot de passe une deuxième fois n'en est pas une autre.
    private var questions: [Step] { order.filter { $0 != .hello && $0 != .again && $0 != .done } }
    var total: Int { questions.count }
    var number: Int? { questions.firstIndex(of: step == .again ? .password : step).map { $0 + 1 } }
    var canSkip: Bool { (step == .importing || step == .logos) && remark != .answered }
    var canGoBack: Bool { ![.hello, .kit, .done].contains(step) && !busy }
    var name: String { firstName.trimmingCharacters(in: .whitespacesAndNewlines) }

    func go(_ to: Step) { remark = nil; phrase = ""; step = to }

    func next() {
        guard let i = order.firstIndex(of: step), i + 1 < order.count else { return }
        go(order[i + 1])
    }

    func back() {
        if remark == .answered { remark = nil; return }
        switch step {
        case .place: go(.hello)
        case .open: password = ""; secretKey = ""; go(.place)
        default:
            guard let i = order.firstIndex(of: step), i > 0 else { return }
            if step == .again { again = "" }
            go(order[i - 1])
        }
    }

    func note(_ result: String) { results[step] = result; remark = .answered }

    // MARK: Réponses

    func checkName() { if name.isEmpty { remark = .empty } else { next() } }

    func checkPassword() {
        if password.count < 10 { remark = .short }
        else if Strength.evaluate(password).score <= 1 { remark = .weak }
        else { again = ""; next() }
    }

    func suggest() {
        var o = GeneratorOptions()
        o.mode = "memorable"; o.words = 5; o.separator = " "; o.capitalize = false; o.addNumber = false
        phrase = Generator.generate(o)
        password = ""
        remark = .idea
    }

    func create(_ model: AppModel) async {
        busy = true
        defer { busy = false }
        do {
            try await model.create(password: password, firstName: name, photo: photo)
            password = ""; again = ""
            next()
        } catch { remark = .failed(L("Ton coffre n'a pas pu être créé."), error.readable) }
    }

    func open(_ model: AppModel) async {
        guard !password.isEmpty, !busy else { return }
        busy = true
        defer { busy = false }
        do {
            try await model.adopt(password: password, secretKey: secretKey.isEmpty ? nil : secretKey)
            password = ""; secretKey = ""
            model.finishGuide()
        } catch {
            password = ""
            remark = .wrong(error.readable)
        }
    }

    // MARK: Ce que dit Suki

    private func say(_ mood: Mood, _ title: String, _ detail: String) -> (mood: Mood, title: String, detail: String) { (mood, title, detail) }

    /// Une erreur pendant l'accueil : Suki la dit elle-même.
    func fail(_ why: String) {
        switch step {
        case .open: remark = .wrong(why)
        case .importing: remark = .failed(L("Ce fichier est illisible."), why)
        case .place: remark = .failed(L("Ce coffre n'a pas pu être lu."), why)
        case .kit: remark = .failed(L("Ton kit n'a pas pu être créé."), why)
        default: remark = .failed(L("Ça n'a pas marché."), why)
        }
    }

    var says: (mood: Mood, title: String, detail: String) {
        if case .failed(let title, let why) = remark, !busy { return say(.worried, title, why) }
        switch step {
        case .hello:
            return say(awake ? .calm : .asleep, L("Bienvenue dans asukey."), L("Tu as déjà un coffre asukey ?"))
        case .name:
            return remark == .empty ? say(.curious, L("Il manque ton prénom."), L("Un surnom convient aussi. Il reste dans ton coffre."))
                : say(.curious, L("Comment tu t'appelles ?"), L("Ton prénom et ta photo restent dans ton coffre, sur cet appareil."))
        case .password:
            switch remark {
            case .short: return say(.worried, L("Un peu court."), L("Il faut au moins 10 caractères. Quelques mots sans rapport entre eux suffisent."))
            case .weak: return say(.worried, L("Trop facile à deviner."), L("Allonge-le : quelques mots sans rapport entre eux suffisent."))
            case .idea: return say(.wink, L("Cinq mots au hasard."), L("Facile à retenir pour toi, très long à deviner pour les autres."))
            default: return say(password.isEmpty ? .calm : .away, (name.count > 14 ? L("Bonjour !") : L("Bonjour \(name).")) + L(" Quel sera ton mot de passe maître ?"),
                             L("Le seul à retenir. Quelques mots sans rapport entre eux font très bien l'affaire."))
            }
        case .again:
            if busy { return say(.focused, L("Ton coffre se prépare."), L("Il est chiffré sur cet appareil. Ça prend quelques secondes.")) }
            return remark == .different ? say(.worried, L("Ce n'est pas le même."), L("Retape-le doucement, ou reviens en arrière pour en changer."))
                : say(.away, L("Retape-le pour confirmer."), L("Il n'est enregistré nulle part : autant éviter une faute de frappe."))
        case .kit:
            return remark == .answered ? say(.happy, L("Ton kit d'urgence est prêt."), L("Imprime-le et range-le chez toi, puis supprime le fichier."))
                : say(.calm, L("Ton coffre est créé. Et si tu oublies ton mot de passe maître ?"), L("Seul un kit d'urgence peut alors rouvrir ton coffre."))
        case .faceID:
            return remark == .answered ? say(.happy, L("\(Keychain.biometryName) est activé."), Keychain.biometrySymbol == "touchid" ? L("Pose ton doigt, et ton coffre s'ouvre.") : L("Un regard, et ton coffre s'ouvre."))
                : say(.curious, L("Tu veux ouvrir asukey sans tout retaper ?"), L("Avec \(Keychain.biometryName)."))
        case .importing:
            let check = warnings.isEmpty ? "" : L("À vérifier : ") + warnings.prefix(3).joined(separator: " ; ") + (warnings.count > 3 ? L(" (et \(warnings.count - 3) autres)") : "") + "\n"
            return remark == .answered ? say(warnings.isEmpty ? .happy : .curious, "\(results[.importing] ?? "").", check + L("Supprime le fichier exporté : tes mots de passe y sont en clair."))
                : say(.curious, L("Où sont tes mots de passe aujourd'hui ?"), L("asukey les récupère à partir d'un fichier exporté."))
        case .logos: return say(.curious, L("Afficher les logos des sites ?"), L("Pour les télécharger, asukey envoie seulement le nom du site."))
        case .done:
            return say(.happy, L("C'est prêt") + (name.isEmpty || name.count > 20 ? "." : ", \(name)."), L("Tout se retrouve plus tard dans les Réglages."))
        case .place: return busy ? say(.focused, L("Ton coffre arrive."), L("Ton service le télécharge sur cet appareil."))
            : say(.curious, L("Où est ton coffre ?"), L("Dans Fichiers, choisis ton fichier .vault. Installe d'abord l'app de ton service : OneDrive, pCloud, Dropbox…"))
        case .open:
            if case .wrong(let why) = remark { return say(.worried, L("Ce coffre n'a pas pu être ouvert."), why) }
            return busy ? say(.focused, L("Ton coffre s'ouvre."), L("Un instant."))
                : say(.away, L("Il est là. Ouvre-le."), L("Avec le même mot de passe maître que sur ton autre appareil."))
        }
    }

    /// Bilan : ce qui est fait, et ce qui attend dans les Réglages.
    var summary: [(label: String, result: String?)] {
        var out: [(label: String, result: String?)] = [(L("Kit d'urgence"), results[.kit])]
        if hasFaceID { out.append((Keychain.biometryName, results[.faceID])) }
        out.append((L("Import"), results[.importing]))
        out.append((L("Logos des sites"), results[.logos]))
        return out
    }
}

/// Premier démarrage : les questions une à une, sous le logo ; les réponses sont dessous. Avec Suki, c'est elle qui les pose, puis
/// elle rejoint la pilule de l'accueil. La réponse conseillée est en bleu.
struct WelcomeView: View {
    @EnvironmentObject var model: AppModel
    @AppStorage(SiteLogos.settingKey) private var siteLogos = true
    @StateObject private var guide = Guide()
    @FocusState private var focus: Field?
    @State private var picking = Picking.vault
    @State private var showPicker = false
    @State private var picked: PhotosPickerItem?
    @State private var kit: SharedFile?
    @State private var owner: OwnerRequest?
    @State private var recovering = false

    private enum Field { case name, password, again, open }
    /// Un seul sélecteur de fichiers par vue.
    private enum Picking { case vault, export(Importers.Format) }

    private var gliding: Bool { model.waking == .gliding }

    var body: some View {
        FoldAware { GeometryReader { g in
            let short = g.size.height < 520   // clavier ouvert, iPhone Duo fermé
            let width: CGFloat = Suki.present ? (short ? 84 : Suki.large) : short ? 56 : 92, top = short ? 4 : max(16, (g.size.height - 620) * 0.4)
            ZStack(alignment: .top) {
                if guide.wide {
                    VStack(spacing: 0) {
                        Color.clear.frame(height: top + (Suki.present ? width * 104 / 120 : width))
                        ScrollView {
                            VStack(spacing: short ? 14 : 26) {
                                speech(short)
                                answers
                            }
                            .frame(maxWidth: 440)
                            .padding(.horizontal, 20).padding(.top, short ? 8 : 22).padding(.bottom, short ? 10 : 24)
                            .frame(maxWidth: .infinity)
                        }
                        .scrollBounceBehavior(.basedOnSize)
                        .scrollDismissesKeyboard(.interactively)
                        .id(guide.remark == .answered ? "\(guide.step)-ok" : "\(guide.step)")
                        .transition(Motion.reduced ? AnyTransition.opacity : AnyTransition.opacity.combined(with: .offset(y: 10)))
                        if guide.number != nil || guide.canGoBack { footer }
                    }
                    .opacity(gliding ? 0 : 1)
                }
                if Suki.present { walker(g.frame(in: .global), top: top, width: width) }
                else { LogoMark(size: width).padding(.top, top).accessibilityHidden(true) }
            }
            .frame(width: g.size.width, height: g.size.height, alignment: .top)
            .animation(Motion.reduced ? nil : .easeOut(duration: 0.28), value: guide.step)
            .animation(Motion.reduced ? nil : .easeOut(duration: 0.28), value: guide.remark)
            .animation(Motion.reduced ? nil : .easeOut(duration: 0.28), value: short)
        } }
        .sheet(isPresented: $recovering) { RecoverySheet(welcome: true).environmentObject(model) }
        .disabled(guide.busy)
        .background(Theme.page.opacity(gliding ? 0 : 1).ignoresSafeArea())
        .allowsHitTesting(!gliding)
        .fileImporter(isPresented: $showPicker, allowedContentTypes: types) { result in
            switch result {
            case .success(let url): took(url)
            case .failure(let e): guide.fail(e.readable)
            }
        }
        .ownerCheck($owner)
        .sheet(item: $kit) { f in
            ActivitySheet(file: f) { sent in if sent { guide.note(L("Prêt")) } }
                .presentationDetents([.medium, .large])
                .onDisappear { AppModel.eraseTemporary(f.url) }
        }
        .task {
            #if CAPTURES
            Guide.current = guide
            #endif
            guard !guide.wide else { return }
            if Motion.reduced || !Suki.present { guide.awake = true; guide.wide = true; return }   // rien à réveiller
            await Motion.wait(0.9)
            guide.awake = true
            await Motion.wait(0.6)
            withAnimation(.spring(response: 0.5, dampingFraction: 0.8)) { guide.wide = true }
        }
        .onChange(of: guide.step) { _, step in
            let to: Field? = step == .name ? .name : step == .password ? .password : step == .again ? .again : step == .open ? .open : nil
            focus = nil
            // Le champ vient d'apparaître, et celui d'avant emporte le focus en disparaissant : on le redonne ensuite.
            Task {
                for pause in [0.05, 0.35] {
                    await Motion.wait(pause)
                    if guide.step == step, focus == nil { focus = to }
                }
            }
        }
        .onChange(of: guide.says.title) { _, _ in Suki.say("\(guide.says.title) \(guide.says.detail)") }
        // Une saisie efface la remarque de Suki ; la phrase proposée reste affichée.
        .onChange(of: guide.firstName) { _, _ in guide.remark = nil }
        .onChange(of: guide.password) { _, value in if !value.isEmpty { guide.remark = nil } }
        .onChange(of: guide.again) { _, value in if !value.isEmpty { guide.remark = nil } }
        .onChange(of: picked) { _, item in
            guard let item else { return }
            Task {
                if let data = try? await item.loadTransferable(type: Data.self), let photo = AppModel.photoDataURL(data) {
                    guide.photo = photo
                    guide.remark = nil
                } else {
                    picked = nil
                    guide.remark = .failed(L("Cette photo n'a pas pu être lue."), L("Choisis-en une autre, ou continue sans photo."))
                }
            }
        }
        .onChange(of: model.error, initial: true) { _, why in
            guard let why else { return }
            model.error = nil
            guide.fail(why)
        }
    }

    // MARK: Suki

    private func speech(_ short: Bool) -> some View {
        let says = guide.says
        return VStack(spacing: 8) {
            Text(says.title).font(short ? .title3.weight(.bold) : .title.weight(.bold))
            Text(says.detail).font(short ? .subheadline : .body).foregroundStyle(Theme.quiet)
        }
        .multilineTextAlignment(.center)
        .fixedSize(horizontal: false, vertical: true)
        .frame(maxWidth: 360)
        .id(says.title)
        .transition(.opacity)
        .accessibilityElement(children: .combine)
        .accessibilityAddTraits(.isHeader)
    }

    /// Au milieu de l'écran au réveil, en haut pour poser ses questions, puis dans la pilule de l'accueil, où son corps se fond.
    private func walker(_ screen: CGRect, top: CGFloat, width: CGFloat) -> some View {
        let landing = gliding ? model.sukiLanding : nil
        let to = landing?.width ?? width
        let center = landing.map { CGPoint(x: $0.midX - screen.minX, y: $0.minY - screen.minY + to * 52 / 120) }
            ?? CGPoint(x: screen.width / 2, y: guide.wide ? top + to * 52 / 120 : screen.height * 0.42)
        return SukiFace(mood: gliding ? .calm : guide.says.mood, width: Suki.large, whole: true)
            .scaleEffect(to / Suki.large)
            .opacity(gliding && landing == nil ? 0 : 1)   // pas de pilule où se poser
            .position(center)
    }

    // MARK: Réponses

    @ViewBuilder
    private var answers: some View {
        if guide.remark == .answered { choices { main(L("Continuer")) { guide.next() } } }
        else {
            switch guide.step {
            case .hello:
                choices {
                    main(L("Non, je commence")) { guide.go(.name) }
                    Button(L("Oui, sur un autre appareil")) { guide.go(.place) }
                }
            case .name: nameAnswer
            case .password: passwordAnswer
            case .again:
                choices {
                    field(L("Le même mot de passe"), .again) { SecureField(L("Le même mot de passe"), text: $guide.again).onSubmit(create) }
                    main(L("Créer mon coffre"), create)
                }
            case .kit:
                choices {
                    main(L("Créer mon kit d'urgence…")) {
                        let create: @MainActor () -> Void = { if let url = model.makeEmergencyKit() { kit = SharedFile(url: url) } }
                        if OwnerCheck.kitNeedsCheck(firstLaunch: model.guiding, hasRecovery: model.vault?.hasRecovery == true) {
                            owner = OwnerRequest(reason: L("Créer un kit d'urgence"), run: create)
                        } else { create() }
                    }
                    Button(L("Plus tard")) { guide.next() }
                }
            case .faceID:
                choices {
                    main(L("Oui, avec \(Keychain.biometryName)")) { model.setBiometry(true); guide.note(L("Activé")) }
                    Button(L("Non merci")) { model.setBiometry(false); guide.next() }
                }
            case .importing: importAnswer
            case .logos:
                choices {
                    main(L("Oui, affiche-les")) { siteLogos = true; guide.note(L("Affichés")); guide.next() }
                    Button(L("Non, sans logos")) { siteLogos = false; guide.next() }
                }
            case .done: summary
            case .place: choices { main(L("Choisir mon fichier…")) { pick(.vault) } }
            case .open: openAnswer
            }
        }
    }

    private var nameAnswer: some View {
        choices {
            HStack(spacing: 14) {
                Avatar(name: guide.name, photo: guide.photo, size: 60).accessibilityHidden(true)
                if guide.photo == nil {
                    PhotosPicker(L("Ajouter une photo"), selection: $picked, matching: .images).foregroundStyle(Theme.accent)
                } else {
                    link(L("Retirer la photo")) { guide.photo = nil; picked = nil }
                }
            }
            .padding(.bottom, 4)
            field(L("Ton prénom"), .name) {
                TextField(L("Ton prénom"), text: $guide.firstName).textContentType(.givenName).textInputAutocapitalization(.words)
                    .submitLabel(.next).onSubmit { guide.checkName() }
            }
            main(L("C'est moi")) { guide.checkName() }
        }
    }

    private var passwordAnswer: some View {
        choices {
            field(L("Mot de passe maître"), .password) {
                SecureField(L("Mot de passe maître"), text: $guide.password).textContentType(.newPassword)
                    .submitLabel(.next).onSubmit { guide.checkPassword() }
            }
            if !guide.password.isEmpty { StrengthBadge(password: guide.password) }
            if !guide.phrase.isEmpty {
                VStack(spacing: 4) {
                    Text(guide.phrase).font(.headline).textSelection(.enabled)
                    Text(L("Note-la sur papier, puis tape-la ici.")).font(.footnote).foregroundStyle(Theme.quiet)
                }
                .multilineTextAlignment(.center)
                .frame(maxWidth: .infinity)
                .padding(.horizontal, 20).padding(.vertical, 14)
                .card()
            }
            main(L("Continuer")) { guide.checkPassword() }
            Button(L("Une idée ?")) { guide.suggest(); focus = .password }
        }
    }

    private var importAnswer: some View {
        let sources: [(String, Importers.Format)] = [
            ("Safari", .csv), ("Chrome", .csv), ("Firefox", .csv), ("Edge", .csv), ("1Password", .onePux), ("Bitwarden", .bitwarden),
            ("Proton Pass", .proton), ("KeePass", .csv), ("LastPass", .csv), (L("Autre fichier"), .csv),
        ]
        return choices {
            LazyVGrid(columns: [GridItem(.flexible(), spacing: 10), GridItem(.flexible())], spacing: 10) {
                ForEach(sources, id: \.0) { s in Button(s.0) { pick(.export(s.1)) } }
            }
            link(L("Nulle part, je pars de zéro")) { guide.next() }
        }
    }

    private var openAnswer: some View {
        choices {
            if let file = guide.file { Text(file).font(.footnote).foregroundStyle(Theme.quiet).lineLimit(1).truncationMode(.middle) }
            field(L("Mot de passe maître"), .open) {
                SecureField(L("Mot de passe maître"), text: $guide.password).textContentType(.password).submitLabel(.go).onSubmit(open)
            }
            if guide.needsSecretKey {
                TextField(L("Clé secrète, depuis ton kit d'urgence"), text: $guide.secretKey)
                    .font(.system(.body, design: .monospaced)).textInputAutocapitalization(.characters).autocorrectionDisabled()
                    .modifier(PillField())
            }
            main(L("Ouvrir mon coffre"), open)
            link(L("Mot de passe oublié ?")) { recovering = true }
        }
    }

    private var summary: some View {
        let rows = guide.summary
        return choices {
            VStack(spacing: 0) {
                ForEach(rows.indices, id: \.self) { i in
                    if i > 0 { Rectangle().fill(Theme.hairline).frame(height: 1) }
                    HStack {
                        Text(rows[i].label)
                        Spacer()
                        Text(rows[i].result ?? L("Dans les Réglages")).font(.subheadline.weight(rows[i].result == nil ? .regular : .semibold))
                            .foregroundStyle(rows[i].result == nil ? Theme.quiet : Theme.good)
                    }
                    .frame(minHeight: 46)
                    .accessibilityElement(children: .combine)
                }
            }
            .padding(.horizontal, 22).padding(.vertical, 5)
            .card()
            .padding(.bottom, 10)
            main(L("Ouvrir asukey")) { model.finishGuide() }
        }
    }

    // MARK: Bas de l'écran

    private var footer: some View {
        HStack {
            HStack { if guide.canGoBack { link(L("Retour")) { guide.back() } } }.frame(maxWidth: .infinity, alignment: .leading)
            if let n = guide.number {
                HStack(spacing: 4) {
                    ForEach(1...guide.total, id: \.self) { i in
                        Capsule().fill(Color.primary.opacity(i <= n ? 0.85 : 0.18)).frame(width: i == n ? 24 : 8, height: 5)
                    }
                }
                .accessibilityElement()
                .accessibilityLabel(L("Question \(n) sur \(guide.total)"))
            }
            HStack { if guide.canSkip { link(L("Passer")) { guide.go(.done) } } }.frame(maxWidth: .infinity, alignment: .trailing)
        }
        .frame(minHeight: 48)
        .frame(maxWidth: 520).padding(.horizontal, 24)
    }

    // MARK: Pièces

    private func choices<Content: View>(@ViewBuilder _ content: () -> Content) -> some View {
        VStack(spacing: 12) { content() }.buttonStyle(AnswerButton())
    }

    /// Réponse conseillée : bleue.
    private func main(_ title: String, _ action: @escaping () -> Void) -> some View {
        Button(title, action: action).buttonStyle(AnswerButton(main: true))
    }

    /// Action discrète : texte bleu, sans fond.
    private func link(_ title: String, _ action: @escaping () -> Void) -> some View {
        Button(action: action) { Text(title).foregroundStyle(Theme.accent).frame(minHeight: 44).contentShape(Rectangle()) }.buttonStyle(.plain)
    }

    private func field<Content: View>(_ label: String, _ mine: Field, @ViewBuilder _ content: () -> Content) -> some View {
        content().focused($focus, equals: mine).autocorrectionDisabled().modifier(PillField(on: focus == mine)).accessibilityLabel(label)
    }

    // MARK: Actions

    private func create() {
        guard guide.again == guide.password else { guide.again = ""; guide.remark = .different; focus = .again; return }
        focus = nil
        Task { await guide.create(model) }
    }

    private func open() {
        Task { await guide.open(model); if guide.remark != nil { focus = .open } }
    }

    private func pick(_ what: Picking) { picking = what; showPicker = true }

    private var types: [UTType] {
        if case .vault = picking { return [UTType(filenameExtension: "vault") ?? .data, .data] }
        return [.commaSeparatedText, .json, .zip, UTType(filenameExtension: "1pux") ?? .data, .data]
    }

    private func took(_ url: URL) {
        switch picking {
        case .vault:
            guide.busy = true
            Task {
                let ready = await model.prepare(url)
                guide.busy = false
                guard ready else { return }
                guide.file = url.lastPathComponent
                guide.needsSecretKey = model.needsSecretKey()
                guide.password = ""; guide.secretKey = ""
                guide.go(.open)
            }
        case .export(let format):
            guard let v = model.vault, let done = model.readImport(url, format, into: v.defaultVaultId) else { return }
            guide.note(N(done.count, "\(done.count) élément importé", "\(done.count) éléments importés"))
            guide.warnings = done.warnings
        }
    }
}
