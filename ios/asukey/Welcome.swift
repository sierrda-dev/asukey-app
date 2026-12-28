import CoffreKit
import PhotosUI
import SwiftUI
import UIKit
import UniformTypeIdentifiers

/// Accueil du premier démarrage : ce que Suki demande, ce qui a été répondu. Mêmes questions que sur Mac, avec
/// Face ID et l'app Fichiers.
@MainActor
final class Guide: ObservableObject {
    enum Step { case hello, name, password, again, kit, faceID, importing, logos, done, place, open }
    /// Ce que Suki relève dans la réponse, à la place de sa question.
    enum Remark: Equatable { case empty, short, weak, idea, different, answered, wrong(String), failed(String, String) }

    @Published private(set) var step = Step.hello
    @Published var remark: Remark?
    /// Endormie à l'ouverture, elle se réveille, puis sa pilule s'élargit pour parler.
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
        } catch { remark = .failed("Je n'arrive pas à créer ton coffre.", error.readable) }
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
        case .importing: remark = .failed("Je n'arrive pas à lire ce fichier.", why)
        case .place: remark = .failed("Je n'arrive pas à lire ce coffre.", why)
        case .kit: remark = .failed("Je n'arrive pas à créer ton kit.", why)
        default: remark = .failed("Ça n'a pas marché.", why)
        }
    }

    var says: (mood: Mood, title: String, detail: String) {
        if case .failed(let title, let why) = remark, !busy { return say(.worried, title, why) }
        switch step {
        case .hello:
            return say(awake ? .calm : .asleep, "Bonjour, moi c'est Suki.", "Je veille sur tes mots de passe. Tu as déjà un coffre asukey ?")
        case .name:
            return remark == .empty ? say(.curious, "Je n'ai pas entendu ton prénom.", "Un surnom me va aussi. Il reste dans ton coffre.")
                : say(.curious, "Comment tu t'appelles ?", "Ton prénom et ta photo restent dans ton coffre, sur cet appareil.")
        case .password:
            switch remark {
            case .short: return say(.worried, "Un peu court.", "Il me faut au moins 10 caractères. Quelques mots sans rapport entre eux suffisent.")
            case .weak: return say(.worried, "Trop facile à deviner.", "Allonge-le : quelques mots sans rapport entre eux suffisent.")
            case .idea: return say(.wink, "Cinq mots au hasard.", "Facile à retenir pour toi, très long à deviner pour les autres.")
            default: return say(password.isEmpty ? .calm : .away, (name.count > 14 ? "Enchantée !" : "Enchantée, \(name).") + " Quel sera ton mot de passe maître ?",
                             "Le seul à retenir. Tape-le, je regarde ailleurs.")
            }
        case .again:
            if busy { return say(.focused, "Je crée ton coffre.", "Je le chiffre avec ton mot de passe maître.") }
            return remark == .different ? say(.worried, "Ce n'est pas le même.", "Retape-le doucement, ou reviens en arrière pour en changer.")
                : say(.away, "Tu peux me le redire ?", "Je ne le garde nulle part : autant être sûrs.")
        case .kit:
            return remark == .answered ? say(.happy, "Ton kit d'urgence est prêt.", "Imprime-le et range-le chez toi, puis supprime le fichier.")
                : say(.calm, "Ton coffre est créé. Et si tu oublies ton mot de passe maître ?", "Seul un kit d'urgence peut alors rouvrir ton coffre.")
        case .faceID:
            return remark == .answered ? say(.happy, "\(Keychain.biometryName) est activé.", Keychain.biometrySymbol == "touchid" ? "Pose ton doigt, et j'ouvre." : "Un regard, et j'ouvre.")
                : say(.curious, "Tu veux ouvrir asukey sans tout retaper ?", "Avec \(Keychain.biometryName).")
        case .importing:
            let check = warnings.isEmpty ? "" : "À vérifier : " + warnings.prefix(3).joined(separator: " ; ") + (warnings.count > 3 ? " (et \(warnings.count - 3) autres)" : "") + "\n"
            return remark == .answered ? say(warnings.isEmpty ? .happy : .curious, "\(results[.importing] ?? "").", check + "Supprime le fichier exporté : tes mots de passe y sont en clair.")
                : say(.curious, "Où sont tes mots de passe aujourd'hui ?", "Je les récupère à partir d'un fichier exporté.")
        case .logos: return say(.curious, "J'affiche les logos des sites ?", "Pour les télécharger, j'envoie seulement le nom du site.")
        case .done:
            return say(.happy, "C'est prêt" + (name.isEmpty || name.count > 20 ? "." : ", \(name)."), Suki.present ? "Je serai dans la pilule de l'accueil. Touche-moi pour me demander quelque chose."
                : "Je reste cachée. Tu peux me rappeler dans Réglages › Apparence.")
        case .place: return busy ? say(.focused, "Je vais le chercher.", "Ton service le télécharge sur cet appareil.")
            : say(.curious, "Où est ton coffre ?", "Dans Fichiers, choisis ton fichier .vault. Installe d'abord l'app de ton service : OneDrive, pCloud, Dropbox…")
        case .open:
            if case .wrong(let why) = remark { return say(.worried, "Je n'arrive pas à l'ouvrir.", why) }
            return busy ? say(.focused, "Je l'ouvre.", "Un instant.")
                : say(.away, "Il est là. Ouvre-le.", "Avec le même mot de passe maître que sur ton autre appareil.")
        }
    }

    /// Bilan : ce qui est fait, et ce qui attend dans les Réglages.
    var summary: [(label: String, result: String?)] {
        var out: [(label: String, result: String?)] = [("Kit d'urgence", results[.kit])]
        if hasFaceID { out.append((Keychain.biometryName, results[.faceID])) }
        out.append(("Import", results[.importing]))
        out.append(("Logos des sites", results[.logos]))
        return out
    }
}

/// Premier démarrage : Suki pose ses questions une à une, les réponses sont dessous. À la fin, elle se pose dans la
/// pilule de l'accueil. La réponse conseillée est en bleu ; le noir et le blanc restent à Suki.
struct WelcomeView: View {
    @EnvironmentObject var model: AppModel
    @AppStorage(SiteLogos.settingKey) private var siteLogos = true
    @StateObject private var guide = Guide()
    @FocusState private var focus: Field?
    /// Hauteur du texte de Suki : sa pilule s'y ajuste.
    @State private var spoken: CGFloat = 90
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
            let top = max(8, (g.size.height - 540) * 0.32), tall = max(112, spoken + 40)
            ZStack(alignment: .top) {
                if guide.wide {
                    VStack(spacing: 0) {
                        Color.clear.frame(height: top + tall)
                        ScrollView {
                            answers
                                .frame(maxWidth: 440)
                                .padding(.horizontal, 20).padding(.vertical, g.size.height < 380 ? 10 : 24)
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
                bubble(g.frame(in: .global), top: top, tall: tall)
            }
            .frame(width: g.size.width, height: g.size.height, alignment: .top)
            .animation(Motion.reduced ? nil : .easeOut(duration: 0.28), value: guide.step)
            .animation(Motion.reduced ? nil : .easeOut(duration: 0.28), value: guide.remark)
            .animation(Motion.reduced ? nil : .easeOut(duration: 0.28), value: spoken)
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
            ActivitySheet(file: f) { sent in if sent { guide.note("Prêt") } }
                .presentationDetents([.medium, .large])
                .onDisappear { AppModel.eraseTemporary(f.url) }
        }
        .task {
            #if CAPTURES
            Guide.current = guide
            #endif
            guard !guide.wide else { return }
            if Motion.reduced { guide.awake = true; guide.wide = true; return }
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
                    guide.remark = .failed("Je n'arrive pas à lire cette photo.", "Choisis-en une autre, ou continue sans photo.")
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

    /// Ronde au réveil, large pour parler, puis dans la pilule de l'accueil.
    private func bubble(_ screen: CGRect, top: CGFloat, tall: CGFloat) -> some View {
        let landing = gliding ? model.sukiLanding : nil, open = guide.wide && !gliding
        let small = CGSize(width: Suki.cardFace + 6, height: 44)
        let full = min(520, screen.width - 32)
        let size = gliding ? small : guide.wide ? CGSize(width: full, height: tall) : Suki.large
        let center = landing.map { CGPoint(x: $0.midX - screen.minX, y: $0.midY - screen.minY) }
            ?? CGPoint(x: screen.width / 2, y: top + tall / 2)
        let face: CGFloat = gliding ? Suki.cardFace : guide.wide ? 84 : Suki.largeFace
        let says = guide.says
        return ZStack(alignment: .leading) {
            if open {
                VStack(alignment: .leading, spacing: 5) {
                    Text(says.title).font(.title3.weight(.semibold))
                    Text(says.detail).font(.subheadline)
                }
                .fixedSize(horizontal: false, vertical: true)
                .onGeometryChange(for: CGFloat.self) { $0.size.height } action: { spoken = $0 }
                .frame(width: full - 106 - 22, alignment: .leading)
                .padding(.leading, 106)
                .id(says.title)
                .transition(.opacity)
                .accessibilityElement(children: .combine)
                .accessibilityAddTraits(.isHeader)
            }
            SukiFace(mood: gliding ? .calm : says.mood, width: face)
                .padding(.leading, open ? 12 : (size.width - face) / 2)
        }
        .foregroundStyle(Theme.pillInk)
        .frame(width: size.width, height: size.height, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: min(56, size.height / 2), style: .continuous).fill(Theme.pillFill))
        .clipShape(RoundedRectangle(cornerRadius: min(56, size.height / 2), style: .continuous))
        .opacity(gliding && landing == nil ? 0 : 1)   // pas de pilule où se poser
        .position(center)
    }

    // MARK: Réponses

    @ViewBuilder
    private var answers: some View {
        if guide.remark == .answered { choices { main("Continuer") { guide.next() } } }
        else {
            switch guide.step {
            case .hello:
                choices {
                    main("Non, je commence") { guide.go(.name) }
                    Button("Oui, sur un autre appareil") { guide.go(.place) }
                }
            case .name: nameAnswer
            case .password: passwordAnswer
            case .again:
                choices {
                    field("Le même mot de passe", .again) { SecureField("Le même mot de passe", text: $guide.again).onSubmit(create) }
                    main("Créer mon coffre", create)
                }
            case .kit:
                choices {
                    main("Créer mon kit d'urgence…") {
                        let create: @MainActor () -> Void = { if let url = model.makeEmergencyKit() { kit = SharedFile(url: url) } }
                        if OwnerCheck.kitNeedsCheck(firstLaunch: model.guiding, hasRecovery: model.vault?.hasRecovery == true) {
                            owner = OwnerRequest(reason: "Créer un kit d'urgence", run: create)
                        } else { create() }
                    }
                    Button("Plus tard") { guide.next() }
                }
            case .faceID:
                choices {
                    main("Oui, avec \(Keychain.biometryName)") { model.setBiometry(true); guide.note("Activé") }
                    Button("Non merci") { model.setBiometry(false); guide.next() }
                }
            case .importing: importAnswer
            case .logos:
                choices {
                    main("Oui, affiche-les") { siteLogos = true; guide.note("Affichés"); guide.next() }
                    Button("Non, sans logos") { siteLogos = false; guide.next() }
                }
            case .done: summary
            case .place: choices { main("Choisir mon fichier…") { pick(.vault) } }
            case .open: openAnswer
            }
        }
    }

    private var nameAnswer: some View {
        choices {
            HStack(spacing: 14) {
                Avatar(name: guide.name, photo: guide.photo, size: 60).accessibilityHidden(true)
                if guide.photo == nil {
                    PhotosPicker("Ajouter une photo", selection: $picked, matching: .images).foregroundStyle(Theme.accent)
                } else {
                    link("Retirer la photo") { guide.photo = nil; picked = nil }
                }
            }
            .padding(.bottom, 4)
            field("Ton prénom", .name) {
                TextField("Ton prénom", text: $guide.firstName).textContentType(.givenName).textInputAutocapitalization(.words)
                    .submitLabel(.next).onSubmit { guide.checkName() }
            }
            main("C'est moi") { guide.checkName() }
        }
    }

    private var passwordAnswer: some View {
        choices {
            field("Mot de passe maître", .password) {
                SecureField("Mot de passe maître", text: $guide.password).textContentType(.newPassword)
                    .submitLabel(.next).onSubmit { guide.checkPassword() }
            }
            if !guide.password.isEmpty { StrengthBadge(password: guide.password) }
            if !guide.phrase.isEmpty {
                VStack(spacing: 4) {
                    Text(guide.phrase).font(.headline).textSelection(.enabled)
                    Text("Note-la sur papier, puis tape-la ici.").font(.footnote).foregroundStyle(Theme.quiet)
                }
                .multilineTextAlignment(.center)
                .frame(maxWidth: .infinity)
                .padding(.horizontal, 20).padding(.vertical, 14)
                .background(RoundedRectangle(cornerRadius: 26, style: .continuous).fill(Color.primary.opacity(0.06)))
            }
            main("Continuer") { guide.checkPassword() }
            Button("Une idée ?") { guide.suggest(); focus = .password }
        }
    }

    private var importAnswer: some View {
        let sources: [(String, Importers.Format)] = [
            ("Safari", .csv), ("Chrome", .csv), ("Firefox", .csv), ("Edge", .csv), ("1Password", .onePux), ("Bitwarden", .bitwarden),
            ("Proton Pass", .proton), ("KeePass", .csv), ("LastPass", .csv), ("Autre fichier", .csv),
        ]
        return choices {
            LazyVGrid(columns: [GridItem(.flexible(), spacing: 10), GridItem(.flexible())], spacing: 10) {
                ForEach(sources, id: \.0) { s in Button(s.0) { pick(.export(s.1)) } }
            }
            link("Nulle part, je pars de zéro") { guide.next() }
        }
    }

    private var openAnswer: some View {
        choices {
            if let file = guide.file { Text(file).font(.footnote).foregroundStyle(Theme.quiet).lineLimit(1).truncationMode(.middle) }
            field("Mot de passe maître", .open) {
                SecureField("Mot de passe maître", text: $guide.password).textContentType(.password).submitLabel(.go).onSubmit(open)
            }
            if guide.needsSecretKey {
                TextField("Clé secrète, depuis ton kit d'urgence", text: $guide.secretKey)
                    .font(.system(.body, design: .monospaced)).textInputAutocapitalization(.characters).autocorrectionDisabled()
                    .modifier(PillField())
            }
            main("Ouvrir mon coffre", open)
            link("Mot de passe oublié ?") { recovering = true }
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
                        Text(rows[i].result ?? "Dans les Réglages").font(.subheadline.weight(rows[i].result == nil ? .regular : .semibold))
                            .foregroundStyle(rows[i].result == nil ? Theme.quiet : Theme.good)
                    }
                    .frame(minHeight: 46)
                    .accessibilityElement(children: .combine)
                }
            }
            .padding(.horizontal, 22).padding(.vertical, 5)
            .background(RoundedRectangle(cornerRadius: 28, style: .continuous).fill(Color.primary.opacity(0.05)))
            .padding(.bottom, 10)
            main("Ouvrir asukey") { model.finishGuide() }
        }
    }

    // MARK: Bas de l'écran

    private var footer: some View {
        HStack {
            HStack { if guide.canGoBack { link("Retour") { guide.back() } } }.frame(maxWidth: .infinity, alignment: .leading)
            if let n = guide.number {
                HStack(spacing: 4) {
                    ForEach(1...guide.total, id: \.self) { i in
                        Capsule().fill(Color.primary.opacity(i <= n ? 0.85 : 0.18)).frame(width: i == n ? 24 : 8, height: 5)
                    }
                }
                .accessibilityElement()
                .accessibilityLabel("Question \(n) sur \(guide.total)")
            }
            HStack { if guide.canSkip { link("Passer") { guide.go(.done) } } }.frame(maxWidth: .infinity, alignment: .trailing)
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
            let s = done.count > 1 ? "s" : ""
            guide.note("\(done.count) élément\(s) importé\(s)")
            guide.warnings = done.warnings
        }
    }
}
