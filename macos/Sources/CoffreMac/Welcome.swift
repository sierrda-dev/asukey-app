import AppKit
import CoffreKit
import SwiftUI
import UniformTypeIdentifiers

/// Accueil du premier démarrage : ce que Suki demande, ce qui a été répondu. Mêmes questions que Windows, sans l'extension
/// du navigateur ni les clés d'accès, que l'app Mac ne propose pas encore.
@MainActor
final class Guide: ObservableObject {
    enum Step { case hello, name, password, again, kit, touchID, importing, logos, done, place, nearby, open }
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
    @Published var file: URL?
    /// Code affiché par l'autre appareil, et où le joindre quand il vient du QR code.
    @Published var code = ""
    private var invite: PairInvite?
    /// Coffre reçu en Wi-Fi : la synchronisation directe reste active ensuite.
    private var received = false
    @Published var busy = false
    /// Réponses gardées pour le bilan.
    @Published private(set) var results: [Step: String] = [:]
    var hasTouchID = Keychain.biometryAvailable
    /// Points à vérifier après l'import.
    @Published var warnings: [String] = []

    #if CAPTURES
    static weak var current: Guide?
    #endif

    private var order: [Step] { [.hello, .name, .password, .again, .kit] + (hasTouchID ? [.touchID] : []) + [.importing, .logos, .done] }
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
        case .nearby: code = ""; invite = nil; go(.place)
        case .open: password = ""; received = false; go(.place)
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

    func create(_ model: AppModel, at url: URL) async {
        busy = true
        defer { busy = false }
        do {
            try await model.create(at: url, password: password, firstName: name, photo: photo)
            password = ""; again = ""
            next()
        } catch { remark = .failed(L("Ton coffre n'a pas pu être créé."), (error as? LocalizedError)?.errorDescription ?? error.localizedDescription) }
    }

    func open(_ model: AppModel) async {
        guard let file, !password.isEmpty, !busy else { return }
        busy = true
        defer { busy = false }
        do {
            if received { model.setDirectSync(true) }
            try await model.adopt(file, password: password, secretKey: secretKey.isEmpty ? nil : secretKey)
            password = ""; secretKey = ""
            model.finishGuide()
        } catch {
            password = ""
            remark = .wrong((error as? LocalizedError)?.errorDescription ?? error.localizedDescription)
        }
    }

    /// Code du QR : complet, l'autre appareil est joint directement.
    func scanned(_ i: PairInvite) { code = i.display; invite = i; remark = nil }

    /// Reçoit le coffre de l'appareil qui affiche le code, dans le dossier choisi.
    func receive() async {
        guard !busy else { return }
        guard let typed = PairInvite.normalize(code) else { remark = .short; return }
        guard let folder = Panels.folder(title: L("Où ranger ton coffre sur ce Mac ?")) else { return }
        busy = true
        defer { busy = false }
        let known = invite.flatMap { $0.code == typed ? $0 : nil } ?? PairInvite(code: typed, port: 1, addresses: [])
        do {
            let got = try await DirectService.join(known, folder: folder, device: Vault.deviceName)
            file = got.url; received = true
            code = ""; invite = nil; password = ""; secretKey = ""
            go(.open)
        } catch { remark = .failed(L("Ton coffre n'est pas arrivé."), (error as? LocalizedError)?.errorDescription ?? error.localizedDescription) }
    }

    // MARK: Ce que dit Suki

    private func say(_ mood: Mood, _ title: String, _ detail: String) -> (mood: Mood, title: String, detail: String) { (mood, title, detail) }

    /// Une erreur pendant l'accueil : Suki la dit elle-même.
    func fail(_ title: String, from model: AppModel) {
        guard let why = model.error else { return }
        model.error = nil
        remark = .failed(title, why)
    }

    var says: (mood: Mood, title: String, detail: String) {
        if case .failed(let title, let why) = remark, !busy { return say(.worried, title, why) }
        switch step {
        case .hello:
            return say(awake ? .calm : .asleep, L("Bienvenue dans asukey."), L("Tu as déjà un coffre asukey ?"))
        case .name:
            return remark == .empty ? say(.curious, L("Il manque ton prénom."), L("Un surnom convient aussi. Il reste dans ton coffre."))
                : say(.curious, L("Comment tu t'appelles ?"), L("Ton prénom et ta photo restent dans ton coffre, sur ce Mac."))
        case .password:
            switch remark {
            case .short: return say(.worried, L("Un peu court."), L("Il faut au moins 10 caractères. Quelques mots sans rapport entre eux suffisent."))
            case .weak: return say(.worried, L("Trop facile à deviner."), L("Allonge-le : quelques mots sans rapport entre eux suffisent."))
            case .idea: return say(.wink, L("Cinq mots au hasard."), L("Facile à retenir pour toi, très long à deviner pour les autres."))
            default: return say(password.isEmpty ? .calm : .away, (name.count > 14 ? L("Bonjour !") : L("Bonjour \(name).")) + L(" Quel sera ton mot de passe maître ?"),
                             L("Le seul à retenir. Quelques mots sans rapport entre eux font très bien l'affaire."))
            }
        case .again:
            if busy { return say(.focused, L("Ton coffre se prépare."), L("Il est chiffré sur ce Mac. Ça prend quelques secondes.")) }
            return remark == .different ? say(.worried, L("Ce n'est pas le même."), L("Retape-le doucement, ou reviens en arrière pour en changer."))
                : say(.away, L("Retape-le pour confirmer."), L("Il n'est enregistré nulle part : autant éviter une faute de frappe. Tu choisiras ensuite où ranger ton coffre."))
        case .kit:
            return remark == .answered ? say(.happy, L("Ton kit d'urgence est enregistré."), L("Imprime-le et range-le chez toi, puis supprime le fichier."))
                : say(.calm, L("Ton coffre est créé. Et si tu oublies ton mot de passe maître ?"), L("Seul un kit d'urgence peut alors rouvrir ton coffre."))
        case .touchID:
            return remark == .answered ? say(.happy, L("Touch ID est activé."), L("Pose ton doigt, et ton coffre s'ouvre."))
                : say(.curious, L("Tu veux ouvrir asukey sans tout retaper ?"), L("Avec ton empreinte, grâce à Touch ID."))
        case .importing:
            let check = warnings.isEmpty ? "" : L("À vérifier : ") + warnings.prefix(3).joined(separator: " ; ") + (warnings.count > 3 ? L(" (et \(warnings.count - 3) autres)") : "") + "\n"
            return remark == .answered ? say(warnings.isEmpty ? .happy : .curious, "\(results[.importing] ?? "").", check + L("Supprime le fichier exporté : tes mots de passe y sont en clair."))
                : say(.curious, L("Où sont tes mots de passe aujourd'hui ?"), L("asukey les récupère à partir d'un fichier exporté."))
        case .logos: return say(.curious, L("Afficher les logos des sites ?"), L("Pour les télécharger, asukey envoie seulement le nom du site."))
        case .done:
            return say(.happy, L("C'est prêt") + (name.isEmpty || name.count > 20 ? "." : ", \(name)."), L("Tout se retrouve plus tard dans les Réglages."))
        case .place: return say(.curious, L("Où est ton coffre ?"), L("Choisis le dossier synchronisé où il est rangé, ou reçois-le de ton autre appareil par le réseau local."))
        case .nearby:
            if busy { return say(.focused, L("asukey cherche ton autre appareil."), L("Garde le code affiché là-bas jusqu'à l'arrivée du coffre.")) }
            return remark == .short ? say(.worried, L("Ce code n'est pas complet."), L("Il fait 16 caractères, affichés par quatre."))
                : say(.curious, L("Quel code affiche ton autre appareil ?"), L("Là-bas, ouvre les Réglages, « Appareils » (« Synchronisation » sous Windows), puis « Ajouter un appareil ». Les deux doivent être sur le même réseau."))
        case .open:
            if case .wrong(let why) = remark { return say(.worried, L("Ce coffre n'a pas pu être ouvert."), why) }
            return busy ? say(.focused, L("Ton coffre s'ouvre."), L("Un instant."))
                : say(.away, L("Il est là. Ouvre-le."), L("Avec le même mot de passe maître que sur ton autre appareil."))
        }
    }

    /// Bilan : ce qui est fait, et ce qui attend dans les Réglages.
    var summary: [(label: String, result: String?)] {
        var out: [(label: String, result: String?)] = [(L("Kit d'urgence"), results[.kit])]
        if hasTouchID { out.append(("Touch ID", results[.touchID])) }
        out.append((L("Mots de passe importés"), results[.importing]))
        out.append((L("Logos des sites"), results[.logos]))
        return out
    }
}

/// Premier démarrage : Suki pose ses questions une à une, les réponses sont dessous. À la fin, elle rejoint sa place en bas à
/// droite du coffre. La réponse conseillée est en bleu ; le noir et le blanc restent à Suki.
struct WelcomeView: View {
    @EnvironmentObject var model: AppModel
    @AppStorage(SiteLogos.settingKey) private var siteLogos = true
    @StateObject private var guide = Guide()
    @FocusState private var focus: Field?
    @State private var recovering = false

    @State private var scanning = false

    private enum Field { case name, password, again, open, code }

    /// Hauteur du texte de Suki : sa pilule s'y ajuste.
    @State private var spoken: CGFloat = 60
    /// Hauteur de la pilule de Suki quand elle parle.
    private var tall: CGFloat { max(104, spoken + 36) }

    private var gliding: Bool { model.waking == .gliding }

    var body: some View {
        GeometryReader { g in
            let top = max(20, min(g.size.height * 0.22, g.size.height - 520))
            ZStack(alignment: .top) {
                Group {
                    if guide.wide {
                        answers
                            .id(guide.remark == .answered ? "\(guide.step)-ok" : "\(guide.step)")
                            .transition(Motion.reduced ? AnyTransition.opacity : AnyTransition.opacity.combined(with: .offset(y: 10)))
                            .frame(maxWidth: .infinity)
                            .padding(.top, top + tall + 28)
                        if guide.number != nil || guide.canGoBack { footer.frame(maxHeight: .infinity, alignment: .bottom).padding(.bottom, 24) }
                    }
                }
                .opacity(gliding ? 0 : 1)
                bubble(g.size, top: top)
            }
            .frame(width: g.size.width, height: g.size.height, alignment: .top)
            .animation(Motion.reduced ? nil : .easeOut(duration: 0.28), value: guide.step)
            .animation(Motion.reduced ? nil : .easeOut(duration: 0.28), value: guide.remark)
            .animation(Motion.reduced ? nil : .easeOut(duration: 0.28), value: spoken)
        }
        .disabled(guide.busy)
        .background(Theme.page.opacity(gliding ? 0 : 1).ignoresSafeArea())
        .toolbarBackground(.hidden, for: .windowToolbar)
        // Vide, mais présente : les boutons de la fenêtre restent à la même place que dans le coffre.
        .toolbar {
            if !gliding { ToolbarItem(placement: .primaryAction) { Color.clear.frame(width: 1, height: 28).accessibilityHidden(true) }.plain() }
        }
        .navigationTitle("")
        .allowsHitTesting(!gliding)
        .sheet(isPresented: $recovering) {
            RecoverySheet(file: guide.file, secretKey: guide.secretKey).environmentObject(model).modifier(AccentTint())
        }
        .task {
            #if CAPTURES
            Guide.current = guide
            #endif
            guard !guide.wide else { return }
            if !Suki.present {
                guide.awake = true
                withAnimation(Motion.reduced ? nil : .easeOut(duration: 0.28)) { guide.wide = true }
                return
            }
            if Motion.reduced { guide.awake = true; guide.wide = true; return }
            await Motion.wait(0.9)
            guide.awake = true
            await Motion.wait(0.6)
            withAnimation(.spring(response: 0.5, dampingFraction: 0.8)) { guide.wide = true }
        }
        .onChange(of: guide.step) { step in
            let to: Field? = step == .name ? .name : step == .password ? .password : step == .again ? .again : step == .open ? .open : step == .nearby ? .code : nil
            // Le champ vient d'apparaître, et celui d'avant emporte le focus en disparaissant : on le redonne ensuite.
            Task {
                for pause in [0.05, 0.35] {
                    await Motion.wait(pause)
                    if guide.step == step, focus == nil { focus = to }
                }
            }
        }
        .onChange(of: guide.says.title) { _ in SukiDock.announce("\(guide.says.title) \(guide.says.detail)") }
        // Une saisie efface la remarque de Suki ; la phrase proposée reste affichée.
        .onChange(of: guide.code) { _ in if guide.remark != nil { guide.remark = nil } }
        .onChange(of: guide.firstName) { _ in guide.remark = nil }
        .onChange(of: guide.password) { if !$0.isEmpty { guide.remark = nil } }
        .onChange(of: guide.again) { if !$0.isEmpty { guide.remark = nil } }
    }

    // MARK: Suki

    /// Ronde au réveil, large pour parler, puis à la taille et à la place de SukiDock.
    private func bubble(_ window: CGSize, top: CGFloat) -> some View {
        let size = gliding ? CGSize(width: 88, height: Theme.dockHeight)
            : guide.wide ? CGSize(width: min(560, window.width - 40), height: tall) : Suki.large
        let center = gliding ? CGPoint(x: window.width - 24 - 44, y: window.height - Theme.dockBottom - Theme.dockHeight / 2)
            : CGPoint(x: window.width / 2, y: top + tall / 2)
        let face: CGFloat = gliding ? 80 : guide.wide ? 104 : Suki.largeFace
        let says = guide.says
        return ZStack(alignment: .leading) {
            if guide.wide && !gliding {
                VStack(alignment: .leading, spacing: 5) {
                    Text(says.title).font(.system(size: 19, weight: .semibold))
                    Text(says.detail).font(.system(size: 14))
                }
                .fixedSize(horizontal: false, vertical: true)
                .background(GeometryReader { t in
                    Color.clear
                        .onAppear { spoken = t.size.height }
                        .onChange(of: t.size.height) { spoken = $0 }
                })
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(.leading, Suki.present ? 126 : 114).padding(.trailing, 28)
                .id(says.title)
                .transition(.opacity)
                .accessibilityElement(children: .combine)
                .accessibilityAddTraits(.isHeader)
            }
            if Suki.present {
                SukiFace(mood: gliding ? .calm : says.mood, width: face)
                    .padding(.leading, guide.wide && !gliding ? 13 : (size.width - face) / 2)
            } else {
                LogoTile(size: 64).padding(.leading, guide.wide ? 28 : (size.width - 64) / 2)
            }
        }
        .foregroundStyle(Theme.pillInk)
        .frame(width: size.width, height: size.height, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: min(52, size.height / 2), style: .circular).fill(Theme.pillFill))
        .clipShape(RoundedRectangle(cornerRadius: min(52, size.height / 2), style: .circular))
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
                VStack(spacing: 20) {
                    field(L("Le même mot de passe")) { SecureField("", text: $guide.again).focused($focus, equals: .again) }
                    choices { main(L("Créer mon coffre…"), create) }
                }
            case .kit:
                choices {
                    main(L("Enregistrer mon kit d'urgence…")) {
                        model.makeEmergencyKit(explained: true)
                        if model.error != nil { guide.fail(L("Ton kit n'a pas pu être enregistré."), from: model) }
                        else if model.vault?.hasRecovery == true { guide.note(L("Enregistré")) }
                    }
                    Button(L("Plus tard")) { guide.next() }
                }
            case .touchID:
                choices {
                    main(L("Oui, avec Touch ID")) {
                        guard let url = model.vaultURL, let v = model.vault else { return }
                        model.touchIDEnabled = true
                        Keychain.storeDataKey(v.dataKeyForKeychain, for: url)
                        guide.note(L("Activé"))
                    }
                    Button(L("Non merci")) { guide.next() }
                }
            case .importing: importAnswer
            case .logos:
                choices {
                    main(L("Oui, affiche-les")) { siteLogos = true; guide.note(L("Affichés")); guide.next() }
                    Button(L("Non, sans logos")) { siteLogos = false; guide.next() }
                }
            case .done: summary
            case .place: placeAnswer
            case .nearby: nearbyAnswer
            case .open: openAnswer
            }
        }
    }

    private var nameAnswer: some View {
        VStack(spacing: 20) {
            HStack(spacing: 14) {
                Avatar(name: guide.name, photo: guide.photo, size: 68).accessibilityHidden(true)
                Button(guide.photo == nil ? L("Ajouter une photo…") : L("Retirer la photo")) {
                    guide.photo = guide.photo == nil ? model.pickPhoto() : nil
                    if guide.photo != nil { guide.remark = nil }
                    guide.fail(L("Cette image est illisible."), from: model)
                }
                .buttonStyle(LinkButton())
            }
            field(L("Ton prénom")) { TextField("", text: $guide.firstName).focused($focus, equals: .name) }
            choices { main(L("C'est moi")) { guide.checkName() } }
        }
    }

    private var passwordAnswer: some View {
        VStack(spacing: 20) {
            VStack(spacing: 10) {
                field(L("Mot de passe maître")) { SecureField("", text: $guide.password).focused($focus, equals: .password) }
                StrengthBadge(password: guide.password).opacity(guide.password.isEmpty ? 0 : 1).accessibilityHidden(guide.password.isEmpty)
            }
            if !guide.phrase.isEmpty {
                VStack(spacing: 4) {
                    Text(guide.phrase).font(.system(size: 17, weight: .semibold)).textSelection(.enabled)
                    Text(L("Note-la sur papier, puis tape-la ici.")).font(.system(size: 12.5)).foregroundStyle(.secondary)
                }
                .multilineTextAlignment(.center)
                .padding(.horizontal, 24).padding(.vertical, 14)
                .background(RoundedRectangle(cornerRadius: 26, style: .continuous).fill(Color.primary.opacity(0.06)))
            }
            choices {
                Button(L("Une idée ?")) { guide.suggest(); focus = .password }
                main(L("Continuer")) { guide.checkPassword() }
            }
        }
    }

    private var importAnswer: some View {
        let rows: [[(String, Importers.Format)]] = [
            [("Safari", .csv), ("Chrome", .csv), ("Firefox", .csv), ("Edge", .csv)],
            [("1Password", .onePux), ("Bitwarden", .bitwarden), ("Proton Pass", .proton)],
            [("KeePass", .csv), ("LastPass", .csv), (L("Autre fichier CSV"), .csv)],
        ]
        return VStack(spacing: 10) {
            ForEach(rows.indices, id: \.self) { i in
                choices { ForEach(rows[i], id: \.0) { row in Button(row.0) { bring(row.1) } } }
            }
            Button(L("Nulle part, je pars de zéro")) { guide.next() }.buttonStyle(LinkButton()).padding(.top, 4)
        }
    }

    private var placeAnswer: some View {
        let places = Self.places
        return VStack(spacing: 10) {
            if !places.isEmpty { choices { ForEach(places, id: \.name) { p in Button(p.name + "…") { find(in: p.folder) } } } }
            choices {
                Button(L("Choisir un fichier…")) { find(in: nil) }
                Button(L("En Wi-Fi, avec un code")) { guide.go(.nearby) }
            }
        }
    }

    private var nearbyAnswer: some View {
        VStack(spacing: 20) {
            field(L("Code affiché par l'autre appareil")) {
                TextField("ABCD-EFGH-JKLM-NPQR", text: $guide.code).font(.system(size: 15, design: .monospaced)).focused($focus, equals: .code)
            }
            choices {
                if PairScanner.available { Button(L("Scanner le QR code…")) { scanning = true } }
                main(L("Recevoir mon coffre…")) { Task { await guide.receive() } }
            }
        }
        .sheet(isPresented: $scanning) { PairScanner { guide.scanned($0) }.modifier(AccentTint()) }
    }

    private var openAnswer: some View {
        VStack(spacing: 20) {
            field(guide.file?.lastPathComponent ?? L("Mot de passe maître")) {
                SecureField(L("Mot de passe maître"), text: $guide.password).focused($focus, equals: .open)
            }
            if let id = guide.file.flatMap({ Vault.secretKeyId(of: $0) }), Keychain.secretKey(id: id) == nil {
                field(L("Clé secrète, depuis ton kit d'urgence")) { TextField("C7-…", text: $guide.secretKey).font(.system(.body, design: .monospaced)) }
            }
            choices {
                Button(L("Mot de passe oublié ?")) { recovering = true }
                main(L("Ouvrir mon coffre")) { Task { await guide.open(model); if guide.remark != nil { focus = .open } } }
            }
        }
    }

    private var summary: some View {
        let rows = guide.summary
        return VStack(spacing: 24) {
            VStack(spacing: 0) {
                ForEach(rows.indices, id: \.self) { i in
                    if i > 0 { Rectangle().fill(Theme.hairline).frame(height: 1) }
                    HStack {
                        Text(rows[i].label)
                        Spacer()
                        Text(rows[i].result ?? L("Dans les Réglages")).font(.system(size: 13, weight: rows[i].result == nil ? .regular : .semibold))
                            .foregroundStyle(rows[i].result == nil ? Color.secondary : Theme.good)
                    }
                    .font(.system(size: 14)).frame(height: 42)
                    .accessibilityElement(children: .combine)
                }
            }
            .padding(.horizontal, 26).padding(.vertical, 5)
            .background(RoundedRectangle(cornerRadius: 28, style: .continuous).fill(Color.primary.opacity(0.05)))
            .frame(width: 460)
            choices { main(L("Ouvrir asukey")) { model.finishGuide() } }
        }
    }

    // MARK: Bas de la fenêtre

    private var footer: some View {
        HStack {
            HStack { if guide.canGoBack { Button(L("Retour")) { guide.back() }.buttonStyle(LinkButton()) } }
                .frame(maxWidth: .infinity, alignment: .leading)
            if let n = guide.number {
                VStack(spacing: 7) {
                    HStack(spacing: 4) {
                        ForEach(1...guide.total, id: \.self) { i in
                            Capsule().fill(Color.primary.opacity(i <= n ? 0.85 : 0.18)).frame(width: i == n ? 24 : 8, height: 5)
                        }
                    }
                    .accessibilityHidden(true)
                    Text(L("Question \(n) sur \(guide.total)")).font(.system(size: 12.5)).foregroundStyle(.secondary)
                }
            }
            HStack { if guide.canSkip { Button(L("Passer la suite")) { guide.go(.done) }.buttonStyle(LinkButton()) } }
                .frame(maxWidth: .infinity, alignment: .trailing)
        }
        .frame(height: 44)
        .frame(maxWidth: 640).padding(.horizontal, 20)
    }

    // MARK: Pièces

    private func choices<Content: View>(@ViewBuilder _ content: () -> Content) -> some View {
        HStack(spacing: 10) { content() }.buttonStyle(AnswerButton())
    }

    /// Réponse conseillée : bleue, et choisie par Entrée.
    private func main(_ title: String, _ action: @escaping () -> Void) -> some View {
        Button(title, action: action).buttonStyle(AnswerButton(main: true)).keyboardShortcut(.defaultAction)
    }

    private func field<Content: View>(_ label: String, @ViewBuilder _ content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 7) {
            Text(label).font(.system(size: 12.5)).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle).padding(.leading, 18)
                .accessibilityHidden(true)
            content().font(.system(size: 15)).modifier(PillField(height: 48)).accessibilityLabel(label)
        }
        .frame(width: 420)
    }

    // MARK: Actions

    private func create() {
        guard guide.again == guide.password else { guide.again = ""; guide.remark = .different; focus = .again; return }
        guard let url = Panels.save("asukey.vault", ext: "vault", title: L("Ranger ton coffre"),
                                    message: L("Dans un dossier synchronisé (iCloud Drive, OneDrive, Dropbox…), tu le retrouves sur tes autres appareils.")) else { return }
        Task { await guide.create(model, at: url) }
    }

    private func bring(_ format: Importers.Format) {
        guard let v = model.vault else { return }
        guard let done = model.readImport(format, into: v.defaultVaultId) else {
            guide.fail(L("Ce fichier est illisible."), from: model)
            return
        }
        guide.warnings = done.warnings
        guide.note(N(done.count, "\(done.count) élément importé", "\(done.count) éléments importés"))
    }

    private func find(in folder: URL?) {
        let panel = NSOpenPanel()
        panel.title = L("Ouvrir un coffre")
        panel.message = L("Choisis ton fichier .vault. Tes coffres partagés s'ouvrent ensuite avec lui.")
        panel.allowedContentTypes = [UTType(filenameExtension: "vault") ?? .data]
        panel.allowsMultipleSelection = false
        if let folder { panel.directoryURL = folder }
        guard panel.runModal() == .OK, let url = panel.url else { return }
        guide.file = url
        guide.password = ""; guide.secretKey = ""
        guide.go(.open)
    }

    /// Dossiers synchronisés présents sur ce Mac. Leur contenu n'est pas lu : macOS demanderait une autorisation pour chacun.
    private static var places: [(name: String, folder: URL)] {
        let files = FileManager.default, home = files.homeDirectoryForCurrentUser
        let cloud = home.appendingPathComponent("Library/CloudStorage")
        let mounted = (try? files.contentsOfDirectory(atPath: cloud.path)) ?? []
        var out: [(name: String, folder: URL)] = []
        let icloud = home.appendingPathComponent("Library/Mobile Documents/com~apple~CloudDocs")
        if files.fileExists(atPath: icloud.path) { out.append(("iCloud Drive", icloud)) }
        for (name, prefix) in [("OneDrive", "OneDrive"), ("Google Drive", "GoogleDrive"), ("Dropbox", "Dropbox")] {
            if let found = mounted.first(where: { $0.hasPrefix(prefix) }) { out.append((name, cloud.appendingPathComponent(found))) }
            else if files.fileExists(atPath: home.appendingPathComponent(name).path) { out.append((name, home.appendingPathComponent(name))) }
        }
        return out
    }
}

/// Réponse à Suki : capsule grise, ou bleue pour la réponse conseillée.
private struct AnswerButton: ButtonStyle {
    var main = false
    @Environment(\.isEnabled) private var enabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 14.5, weight: main ? .semibold : .medium))
            .foregroundStyle(main ? Color.white : Color.primary)
            .lineLimit(1).fixedSize()
            .padding(.horizontal, main ? 26 : 22).frame(height: 46)
            .background(Capsule().fill(main ? Theme.accent : Color.primary.opacity(configuration.isPressed ? 0.13 : 0.07)))
            .opacity(!enabled ? 0.45 : main && configuration.isPressed ? 0.8 : 1)
            .contentShape(Capsule())
    }
}

/// Action discrète : texte bleu, sans fond.
private struct LinkButton: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label.font(.system(size: 14)).foregroundStyle(Theme.link).lineLimit(1).fixedSize()
            .padding(.horizontal, 12).frame(height: 40)
            .opacity(configuration.isPressed ? 0.6 : 1)
            .contentShape(Capsule())
    }
}
