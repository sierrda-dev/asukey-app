import AuthenticationServices
import CoffreKit
import SwiftUI
import UIKit

/// Extension de remplissage automatique : iOS l'ouvre au-dessus de Safari ou d'une app pour un mot de passe, une clé d'accès ou un
/// code 2FA, et pour garder une clé d'accès qu'un site vient de créer. Elle ouvre le coffre en lecture seule (Face ID, Touch ID ou mot
/// de passe maître) et n'y écrit jamais : une clé créée ici est déposée à part, chiffrée, et l'app la range à sa prochaine ouverture.
final class CredentialProviderViewController: ASCredentialProviderViewController {
    private let model = AutoFillModel()

    override func viewDidLoad() {
        super.viewDidLoad()
        CoordinatedIO.install()
        model.answer = { [weak self] in self?.finish($0) }
        let host = UIHostingController(rootView: AutoFillView().environmentObject(model).tint(Theme.accent))
        addChild(host)
        host.view.translatesAutoresizingMaskIntoConstraints = false
        host.view.backgroundColor = .clear
        view.addSubview(host.view)
        NSLayoutConstraint.activate([
            host.view.leadingAnchor.constraint(equalTo: view.leadingAnchor),
            host.view.trailingAnchor.constraint(equalTo: view.trailingAnchor),
            host.view.topAnchor.constraint(equalTo: view.topAnchor),
            host.view.bottomAnchor.constraint(equalTo: view.bottomAnchor),
        ])
        host.didMove(toParent: self)
    }

    private func finish(_ answer: AutoFillAnswer) {
        switch answer {
        case let .password(user, password):
            extensionContext.completeRequest(withSelectedCredential: ASPasswordCredential(user: user, password: password), completionHandler: nil)
        case let .assertion(signed, record, hash):
            guard let id = record.credentialID else { return fail(.failed) }
            extensionContext.completeAssertionRequest(using: ASPasskeyAssertionCredential(
                userHandle: record.userHandle, relyingParty: record.rpId, signature: signed.signature, clientDataHash: hash,
                authenticatorData: signed.authenticatorData, credentialID: id), completionHandler: nil)
        case let .registration(made, hash):
            extensionContext.completeRegistrationRequest(using: ASPasskeyRegistrationCredential(
                relyingParty: made.record.rpId, clientDataHash: hash, credentialID: made.credentialID,
                attestationObject: made.attestationObject), completionHandler: nil)
        case let .code(code):
            extensionContext.completeOneTimeCodeRequest(using: ASOneTimeCodeCredential(code: code), completionHandler: nil)
        case .cancelled: fail(.userCanceled)
        case .alreadyRegistered: fail(.matchedExcludedCredential)
        }
    }

    private func fail(_ code: ASExtensionError.Code) {
        extensionContext.cancelRequest(withError: NSError(domain: ASExtensionErrorDomain, code: code.rawValue))
    }

    private func hosts(_ services: [ASCredentialServiceIdentifier]) -> [String] {
        services.map { AutoFillMatch.host(of: $0.identifier) }.filter { !$0.isEmpty }
    }

    // MARK: Listes

    override func prepareCredentialList(for serviceIdentifiers: [ASCredentialServiceIdentifier]) {
        model.start(.password(id: nil), hosts: hosts(serviceIdentifiers))
    }

    override func prepareCredentialList(for serviceIdentifiers: [ASCredentialServiceIdentifier], requestParameters: ASPasskeyCredentialRequestParameters) {
        let challenge = PasskeyChallenge(clientDataHash: requestParameters.clientDataHash, rpId: requestParameters.relyingPartyIdentifier,
                                         allowed: requestParameters.allowedCredentials)
        model.start(.passkey(challenge, credential: nil), hosts: hosts(serviceIdentifiers))
    }

    override func prepareOneTimeCodeCredentialList(for serviceIdentifiers: [ASCredentialServiceIdentifier]) {
        model.start(.code(id: nil), hosts: hosts(serviceIdentifiers))
    }

    // MARK: Suggestion choisie au-dessus du clavier

    /// Le déverrouillage est demandé à chaque fois : jamais de réponse sans interface.
    override func provideCredentialWithoutUserInteraction(for credentialRequest: any ASCredentialRequest) { fail(.userInteractionRequired) }

    override func prepareInterfaceToProvideCredential(for credentialRequest: any ASCredentialRequest) {
        let identity = credentialRequest.credentialIdentity
        let site = hosts([identity.serviceIdentifier])
        if let request = credentialRequest as? ASPasskeyCredentialRequest, let key = identity as? ASPasskeyCredentialIdentity {
            let challenge = PasskeyChallenge(clientDataHash: request.clientDataHash, rpId: key.relyingPartyIdentifier, allowed: [key.credentialID])
            model.start(.passkey(challenge, credential: key.credentialID), hosts: site)
        } else if credentialRequest.type == .oneTimeCode {
            model.start(.code(id: identity.recordIdentifier), hosts: site)
        } else {
            model.start(.password(id: identity.recordIdentifier), hosts: site)
        }
    }

    // MARK: Nouvelle clé d'accès

    override func prepareInterface(forPasskeyRegistration registrationRequest: any ASCredentialRequest) {
        guard let request = registrationRequest as? ASPasskeyCredentialRequest, let key = request.credentialIdentity as? ASPasskeyCredentialIdentity else {
            return fail(.failed)
        }
        model.start(.register(PasskeyCreation(clientDataHash: request.clientDataHash, rpId: key.relyingPartyIdentifier, userName: key.userName,
                                              userHandle: key.userHandle, excluded: request.excludedCredentials?.map(\.credentialID) ?? [],
                                              supported: request.supportedAlgorithms.isEmpty || request.supportedAlgorithms.contains(.ES256))))
    }

    override func prepareInterfaceForExtensionConfiguration() {
        extensionContext.completeExtensionConfigurationRequest()
    }
}

/// Ce que Safari ou une app demande ; `id` et `credential` : la suggestion déjà choisie. Mêmes cas que sur Mac.
enum AutoFillRequest {
    case password(id: String?)
    /// La liste montre aussi les mots de passe du site.
    case passkey(PasskeyChallenge, credential: Data?)
    case code(id: String?)
    case register(PasskeyCreation)
}

struct PasskeyChallenge {
    let clientDataHash: Data
    let rpId: String
    /// Vide : toutes les clés du site conviennent.
    let allowed: [Data]
}

struct PasskeyCreation {
    let clientDataHash: Data
    let rpId: String
    let userName: String
    let userHandle: Data
    /// Clés que le site connaît déjà pour ce compte.
    let excluded: [Data]
    /// Le site accepte ES256, le seul algorithme d'asukey.
    let supported: Bool
}

enum AutoFillAnswer {
    case password(user: String, password: String)
    case assertion(PasskeyCrypto.Assertion, PasskeyRecord, clientDataHash: Data)
    case code(String)
    case registration(PasskeyCrypto.Registration, clientDataHash: Data)
    case cancelled
    case alreadyRegistered
}

/// État de l'extension : verrouillée, puis ouverte sur ce qui correspond au site.
@MainActor
final class AutoFillModel: ObservableObject {
    @Published private(set) var unlocked = false
    @Published private(set) var items: [Item] = []
    @Published private(set) var error: String?
    @Published private(set) var busy = false
    /// Alerte de site trompeur (Windows 0.4.0) : la page imite un site du coffre sans en être un.
    @Published private(set) var lookalike: LookalikeHit?
    /// Face ID en cours : le bouton et le mot de passe attendent, iOS montre déjà sa demande.
    @Published private(set) var scanning = false
    @Published private(set) var request = AutoFillRequest.password(id: nil)
    private(set) var hosts: [String] = []
    var answer: (AutoFillAnswer) -> Void = { _ in }
    private var url: URL?
    private var dataKey: [UInt8] = []
    private var started = false

    var canUseBiometry: Bool { Keychain.biometryAvailable && Keychain.hasDataKey }
    var hasVault: Bool { VaultLocation.isSet }
    var site: String {
        switch request {
        case .passkey(let c, _): return c.rpId
        case .register(let c): return c.rpId
        default: return hosts.first ?? ""
        }
    }

    func start(_ request: AutoFillRequest, hosts: [String] = []) {
        guard !started else { return }
        started = true
        self.request = request
        self.hosts = hosts
        url = VaultLocation.resolve()
        if canUseBiometry { Task { await unlockWithBiometry() } }
    }

    func cancel() { answer(.cancelled) }

    // MARK: Ouverture

    /// Fichier d'origine si joignable (le plus à jour), sinon la copie chiffrée laissée par l'app (LocalCache).
    private func candidates() -> [URL] { [url, LocalCache.exists ? LocalCache.url : nil].compactMap { $0 } }

    private var reason: String {
        if case .register = request { return L("Garder une clé d'accès pour \(site)") }
        return site.isEmpty ? L("Remplir avec asukey") : L("Te connecter à \(site)")
    }

    func unlockWithBiometry() async {
        guard !scanning else { return }
        scanning = true
        defer { scanning = false }
        guard let key = await Keychain.dataKey(reason: reason) else { return }
        for u in candidates() {
            // Hors du fil principal : la lecture du fichier d'origine peut attendre OneDrive ou pCloud.
            let v = await Task.detached(priority: .userInitiated) { try? Vault.open(url: u, dataKey: key, allowOlder: true) }.value
            if let v { opened(v); return }
        }
        error = L("Coffre introuvable : ouvre l'app asukey une fois pour le préparer.")
    }

    func unlock(password: String) async {
        guard !busy, !password.isEmpty else { return }
        busy = true
        defer { busy = false }
        var last: Error?
        for u in candidates() {
            let sk = Vault.secretKeyId(of: u).flatMap { Keychain.secretKey(id: $0) }
            do { opened(try await Vault.open(url: u, password: password, secretKey: sk, allowOlder: true)); return }
            catch let e as VaultError where e.code == "PASSWORD" { error = e.readable; return }
            catch { last = error }
        }
        error = last?.readable ?? L("Coffre introuvable : ouvre l'app asukey une fois pour le préparer.")
    }

    private func opened(_ v: Vault) {
        guard !unlocked else { return }
        dataKey = v.dataKeyForKeychain
        items = v.items.filter(\.isActive)
        // Clés d'accès créées ici et pas encore rangées par l'app : utilisables tout de suite.
        let known = Set(items.flatMap { $0.passkeyRecords.map(\.id) })
        for p in AppGroup.autoFill?.pending(dataKey: dataKey) ?? [] where !known.contains(p.record.id) { items.append(Self.item(for: p.record)) }
        items.sort { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending }
        error = nil
        // Sur l'appareil, à partir des adresses du coffre.
        if !hosts.isEmpty, !items.contains(where: matches) {
            let saved = items.filter { !$0.host.isEmpty }.map { (host: $0.host, title: $0.title) }
            lookalike = hosts.lazy.compactMap { Lookalike.check($0, saved: saved) }.first
        }
        unlocked = true
        finishIfChosen()
    }

    private static func item(for record: PasskeyRecord) -> Item {
        var it = Item.new(category: .login, vaultId: "", by: "")
        it.title = record.rpId
        it.setField("username", record.userName)
        it.setField("url", "https://" + record.rpId)
        it.json["passkeys"] = .array([record.json])
        return it
    }

    /// Suggestion déjà choisie, ou création demandée : rien d'autre à montrer.
    private func finishIfChosen() {
        switch request {
        case .password(let id?), .code(let id?):
            if let it = items.first(where: { $0.id == id }) { choose(it) }
        case .passkey(_, let wanted?):
            if let hit = passkeys.first(where: { $0.record.credentialID == wanted }) { sign(hit.record) }
            else { error = L("Cette clé d'accès n'est plus dans ton coffre.") }
        case .register(let creation): register(creation)
        default: break
        }
    }

    // MARK: Ce qui correspond

    struct Key: Identifiable {
        let item: Item
        let record: PasskeyRecord
        var id: String { record.id }
    }

    /// Clés d'accès du site : son nom doit être exactement celui de la clé (règle WebAuthn).
    var passkeys: [Key] {
        guard case .passkey(let c, _) = request else { return [] }
        return items.flatMap { it in it.passkeyRecords.map { Key(item: it, record: $0) } }.filter { k in
            guard k.record.rpId == c.rpId, let id = k.record.credentialID else { return false }
            return c.allowed.isEmpty || c.allowed.contains(id)
        }
    }

    /// Éléments qui peuvent répondre : ceux qui ont un mot de passe, ou un code 2FA.
    func usable(_ query: String) -> [Item] {
        let words = SearchText.words(query)
        return items.filter { it in
            if case .code = request { if SukiAsk.totp(of: it).isEmpty { return false } } else if it.field("password").isEmpty { return false }
            return words.isEmpty || SearchText.matches(SearchText.fold([it.title, user(it), it.host].joined(separator: "\n")), words: words)
        }
    }

    func matches(_ item: Item) -> Bool { AutoFillMatch.matches(item, hosts: hosts) }

    func user(_ item: Item) -> String { AutoFillMatch.user(of: item) }

    // MARK: Réponses

    func choose(_ item: Item) {
        if case .code = request {
            do { answer(.code(try Totp.code(SukiAsk.totp(of: item)).code)) } catch { self.error = error.readable }
        } else if !item.field("password").isEmpty {
            answer(.password(user: user(item), password: item.field("password")))
        }
    }

    func sign(_ record: PasskeyRecord) {
        guard case .passkey(let c, _) = request else { return }
        do { answer(.assertion(try PasskeyCrypto.assert(record: record, clientDataHash: c.clientDataHash, rpId: c.rpId), record, clientDataHash: c.clientDataHash)) }
        catch { self.error = error.readable }
    }

    private func register(_ c: PasskeyCreation) {
        guard c.supported else { error = L("Ce site demande un type de clé d'accès qu'asukey ne sait pas créer."); return }
        let mine = Set(items.flatMap { $0.passkeyRecords.compactMap(\.credentialID) })
        guard mine.isDisjoint(with: c.excluded) else { answer(.alreadyRegistered); return }
        do {
            let made = try PasskeyCrypto.create(rpId: c.rpId, userHandle: c.userHandle, userName: c.userName)
            // Déposée avant de répondre au site : une clé que le site connaît est toujours gardée.
            guard let store = AppGroup.autoFill else { throw VaultError("PASSKEY", L("La clé d'accès n'a pas pu être enregistrée.")) }
            try store.addPending(made.record, dataKey: dataKey)
            answer(.registration(made, clientDataHash: c.clientDataHash))
        } catch { self.error = error.readable }
    }
}

/// Interface de l'extension : déverrouillage, puis ce qui correspond au site en premier.
struct AutoFillView: View {
    @EnvironmentObject var model: AutoFillModel
    /// Élément choisi malgré l'alerte de site trompeur : confirmation demandée avant de remplir.
    @State private var risky: Item?
    @State private var password = ""
    @State private var query = ""
    @FocusState private var focused: Bool

    var body: some View {
        NavigationStack {
            Group {
                if !model.hasVault {
                    ContentUnavailableView(L("Aucun coffre"), systemImage: "lock.rectangle.stack",
                                           description: Text(L("Ouvre l'app asukey et choisis ton coffre, puis reviens ici.")))
                } else if model.unlocked, case .register = model.request {
                    ContentUnavailableView(L("Clé d'accès non créée"), systemImage: "person.badge.key", description: Text(model.error ?? ""))
                } else if model.unlocked {
                    list
                } else {
                    lock
                }
            }
            .background(Theme.page.ignoresSafeArea())
            .navigationTitle("asukey")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button(L("Annuler"), role: .cancel) { model.cancel() } }
            }
        }
    }

    private var lock: some View {
        GeometryReader { geo in
            ScrollView {
                VStack(spacing: 18) {
                    Spacer(minLength: 16)
                    LogoMark(size: 96)
                    VStack(spacing: 5) {
                        Text(L("asukey est verrouillé")).font(.title3.weight(.semibold))
                        if !purpose.isEmpty { Text(purpose).foregroundStyle(Theme.quiet) }
                    }
                    .multilineTextAlignment(.center)
                    VStack(spacing: 14) {
                        if model.canUseBiometry {
                            Button { Task { await model.unlockWithBiometry() } } label: {
                                Label(L("Déverrouiller avec \(Keychain.biometryName)"), systemImage: Keychain.biometrySymbol)
                            }
                            .buttonStyle(AnswerButton(main: true))
                        }
                        HStack(spacing: 0) {
                            SecureField(L("Mot de passe maître"), text: $password)
                                .focused($focused)
                                .submitLabel(.go)
                                .onSubmit { Task { await model.unlock(password: password); password = "" } }
                            Button { Task { await model.unlock(password: password); password = "" } } label: {
                                if model.busy { ProgressView() } else { Image(systemName: "arrow.right").font(.body.weight(.semibold)) }
                            }
                            .frame(width: 44, height: 44)
                            .foregroundStyle(password.isEmpty ? Theme.quiet : Theme.accent)
                            .disabled(model.busy || password.isEmpty)
                            .padding(.trailing, -12)
                            .accessibilityLabel(L("Déverrouiller"))
                        }
                        .modifier(PillField(on: focused))
                    }
                    .padding(.top, 10)
                    .opacity(model.scanning ? 0 : 1).disabled(model.scanning).accessibilityHidden(model.scanning)
                    if let e = model.error { Text(e).font(.callout).foregroundStyle(Theme.alert).multilineTextAlignment(.center) }
                    Spacer(minLength: 16)
                }
                .padding(.horizontal, 22)
                .frame(maxWidth: 440)
                .frame(maxWidth: .infinity)
                .frame(minHeight: geo.size.height)
            }
            .scrollBounceBehavior(.basedOnSize)
        }
        .onAppear { if !model.canUseBiometry { focused = true } }
    }

    /// Ce que le déverrouillage va permettre.
    private var purpose: String {
        let site = model.site
        switch model.request {
        case .register(let c): return c.userName.isEmpty ? L("Pour garder une clé d'accès de \(site)") : L("Pour garder la clé d'accès de \(c.userName) sur \(site)")
        case .code: return site.isEmpty ? L("Pour choisir un code 2FA") : L("Pour le code 2FA de \(site)")
        default: return site.isEmpty ? "" : L("Pour te connecter à \(site)")
        }
    }

    private var list: some View {
        let filtered = model.usable(query)
        let keys = query.trimmingCharacters(in: .whitespaces).isEmpty ? model.passkeys : []
        let suggested = filtered.filter { model.matches($0) }
        let others = filtered.filter { !model.matches($0) }
        return List {
            if let hit = model.lookalike, let page = model.hosts.first {
                Section {
                    HStack(alignment: .top, spacing: 12) {
                        Image(systemName: "exclamationmark.triangle").font(.title2).foregroundStyle(Theme.alert)
                        VStack(alignment: .leading, spacing: 4) {
                            Text(L("Site peut-être trompeur")).font(.headline)
                            Text(L("\(page) n'est pas \(hit.site). \(hit.message) Ne remplis rien si tu n'es pas sûr de l'adresse."))
                                .font(.subheadline).foregroundStyle(Theme.quiet).fixedSize(horizontal: false, vertical: true)
                        }
                    }
                    .padding(.vertical, 4)
                    .accessibilityElement(children: .combine)
                }
                .listRowBackground(RoundedRectangle(cornerRadius: 26, style: .continuous).fill(Theme.alert.opacity(0.12)).padding(.horizontal, 8))
            }
            if let e = model.error {
                Text(e).font(.callout).foregroundStyle(Theme.alert).listRowSeparator(.hidden).listRowBackground(Color.clear)
            }
            if !keys.isEmpty {
                Section {
                    ForEach(keys) { k in
                        Button { model.sign(k.record) } label: {
                            HStack(spacing: 12) {
                                SoftIcon(symbol: "person.badge.key", size: 40)
                                VStack(alignment: .leading, spacing: 2) {
                                    Text(k.record.userName.isEmpty ? k.item.title : k.record.userName).font(.body.weight(.medium)).foregroundStyle(.primary).lineLimit(1)
                                    Text(k.record.rpId).font(.subheadline).foregroundStyle(Theme.quiet).lineLimit(1)
                                }
                            }
                            .padding(.vertical, 4)
                        }
                        .listRowSeparator(.hidden).listRowBackground(Color.clear)
                    }
                } header: { GroupTitle(L("Clés d'accès")) }
            }
            if !suggested.isEmpty {
                Section { ForEach(suggested) { row($0) } } header: { GroupTitle(model.hosts.first.map { L("Pour \($0)") } ?? L("Suggestions")) }
            }
            if !others.isEmpty {
                Section { ForEach(others) { row($0) } } header: { GroupTitle(suggested.isEmpty && keys.isEmpty ? L("Tous tes identifiants") : L("Autres identifiants")) }
            }
        }
        .quietList()
        .overlay {
            if keys.isEmpty && filtered.isEmpty {
                ContentUnavailableView(query.isEmpty ? L("Rien pour ce site") : L("Aucun résultat"), systemImage: "magnifyingglass")
            }
        }
        .searchable(text: $query, placement: .navigationBarDrawer(displayMode: .always), prompt: L("Rechercher"))
        .confirmationDialog(L("Remplir sur ce site ?"), isPresented: Binding(get: { risky != nil }, set: { if !$0 { risky = nil } }),
                            titleVisibility: .visible, presenting: risky) { item in
            Button(L("Remplir quand même"), role: .destructive) { model.choose(item) }
            Button(L("Annuler"), role: .cancel) {}
        } message: { item in
            Text(L("« \(item.title) » est enregistré pour \(item.host), pas pour \(model.hosts.first ?? L("ce site")). Un site qui imite un autre sert souvent à voler des mots de passe."))
        }
    }

    private func row(_ item: Item) -> some View {
        Button { if model.lookalike != nil && !model.matches(item) { risky = item } else { model.choose(item) } } label: {
            HStack(spacing: 12) {
                ItemIcon(item: item, size: 40)
                VStack(alignment: .leading, spacing: 2) {
                    Text(item.title).font(.body.weight(.medium)).foregroundStyle(.primary).lineLimit(1)
                    Text(model.user(item).isEmpty ? item.host : model.user(item)).font(.subheadline).foregroundStyle(Theme.quiet).lineLimit(1)
                }
            }
            .padding(.vertical, 4)
        }
        .listRowSeparator(.hidden)
        .listRowBackground(Color.clear)
    }
}
