import AuthenticationServices
import CoffreKit
import SwiftUI
import UIKit

/// Extension de remplissage automatique : iOS l'ouvre au-dessus de Safari ou d'une app quand on touche « Mots de
/// passe » au-dessus du clavier, ou une suggestion asukey. Elle ouvre le coffre en lecture seule (Face ID ou mot
/// de passe maître) et renvoie l'identifiant choisi. Elle n'écrit jamais dans le coffre.
final class CredentialProviderViewController: ASCredentialProviderViewController {
    private let model = AutoFillModel()

    override func viewDidLoad() {
        super.viewDidLoad()
        CoordinatedIO.install()
        model.complete = { [weak self] user, password in
            self?.extensionContext.completeRequest(withSelectedCredential: ASPasswordCredential(user: user, password: password), completionHandler: nil)
        }
        model.cancel = { [weak self] in
            self?.extensionContext.cancelRequest(withError: NSError(domain: ASExtensionErrorDomain, code: ASExtensionError.userCanceled.rawValue))
        }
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

    /// Liste des identifiants pour le site ou l'app en cours.
    override func prepareCredentialList(for serviceIdentifiers: [ASCredentialServiceIdentifier]) {
        model.hosts = serviceIdentifiers.map { id in
            let raw = id.identifier
            if id.type == .URL { return Sentinel.host(of: raw) }
            return Sentinel.host(of: raw).isEmpty ? raw.lowercased() : Sentinel.host(of: raw)
        }.filter { !$0.isEmpty }
        model.start()
    }

    /// Suggestion choisie au-dessus du clavier : Face ID est toujours demandé, donc jamais sans interface.
    override func provideCredentialWithoutUserInteraction(for credentialRequest: any ASCredentialRequest) {
        extensionContext.cancelRequest(withError: NSError(domain: ASExtensionErrorDomain, code: ASExtensionError.userInteractionRequired.rawValue))
    }

    override func prepareInterfaceToProvideCredential(for credentialRequest: any ASCredentialRequest) {
        model.wantedId = credentialRequest.credentialIdentity.recordIdentifier
        model.start()
    }

    override func prepareInterfaceForExtensionConfiguration() {
        extensionContext.completeExtensionConfigurationRequest()
    }
}

/// État de l'extension : verrouillée, ouverte ; éléments correspondant au site.
@MainActor
final class AutoFillModel: ObservableObject {
    @Published var unlocked = false
    @Published var items: [Item] = []
    @Published var error: String?
    @Published var busy = false
    /// Alerte de site trompeur (Windows 0.4.0) : la page imite un site du coffre sans en être un.
    @Published var lookalike: LookalikeHit?
    var hosts: [String] = []
    var wantedId: String?
    var complete: (String, String) -> Void = { _, _ in }
    var cancel: () -> Void = {}
    private var url: URL?
    private var started = false
    /// Face ID en cours : le bouton et le mot de passe attendent, iOS montre déjà sa demande.
    @Published private(set) var scanning = false

    var canUseBiometry: Bool { Keychain.biometryAvailable && Keychain.hasDataKey }
    var hasVault: Bool { VaultLocation.isSet }

    func start() {
        guard !started else { return }
        started = true
        url = VaultLocation.resolve()
        if canUseBiometry { Task { await unlockWithBiometry() } }
    }

    /// Fichier d'origine si joignable (le plus à jour), sinon la copie chiffrée laissée par l'app (LocalCache).
    private func candidates() -> [URL] { [url, LocalCache.exists ? LocalCache.url : nil].compactMap { $0 } }

    func unlockWithBiometry() async {
        guard !scanning else { return }
        scanning = true
        defer { scanning = false }
        guard let key = await Keychain.dataKey(reason: "Remplir avec asukey") else { return }
        for u in candidates() {
            // Hors du fil principal : la lecture du fichier d'origine peut attendre OneDrive ou pCloud.
            let v = await Task.detached(priority: .userInitiated) { try? Vault.open(url: u, dataKey: key, allowOlder: true) }.value
            if let v { opened(v); return }
        }
        error = "Coffre introuvable : ouvre l'app asukey une fois pour le préparer."
    }

    func unlock(password: String) async {
        busy = true
        defer { busy = false }
        var last: Error?
        for u in candidates() {
            let sk = Vault.secretKeyId(of: u).flatMap { Keychain.secretKey(id: $0) }
            do { opened(try await Vault.open(url: u, password: password, secretKey: sk, allowOlder: true)); return }
            catch let e as VaultError where e.code == "PASSWORD" { error = e.readable; return }
            catch { last = error }
        }
        error = last?.readable ?? "Coffre introuvable : ouvre l'app asukey une fois pour le préparer."
    }

    private func opened(_ v: Vault) {
        items = v.items.filter { $0.isActive && !$0.field("password").isEmpty }
            .sorted { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending }
        unlocked = true
        error = nil
        // Sur l'appareil, à partir des adresses du coffre (tous les éléments, pas seulement ceux qui ont un mot de passe).
        if !items.contains(where: matches) {
            let saved = v.items.filter { $0.isActive && !$0.host.isEmpty }.map { (host: $0.host, title: $0.title) }
            lookalike = hosts.lazy.compactMap { Lookalike.check($0, saved: saved) }.first
        }
        if let id = wantedId, let it = items.first(where: { $0.id == id }) { fill(it) }
    }

    func matches(_ item: Item) -> Bool {
        let h = item.host
        guard !h.isEmpty else { return false }
        return hosts.contains { $0 == h || $0.hasSuffix("." + h) || h.hasSuffix("." + $0) }
    }

    func user(_ item: Item) -> String { item.field("username").isEmpty ? item.field("email") : item.field("username") }

    func fill(_ item: Item) { complete(user(item), item.field("password")) }
}

/// Interface de l'extension : déverrouillage, puis identifiants du site en premier.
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
                    ContentUnavailableView("Aucun coffre", systemImage: "lock.rectangle.stack",
                                           description: Text("Ouvre l'app asukey et choisis ton coffre, puis reviens ici."))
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
                ToolbarItem(placement: .cancellationAction) { Button("Annuler", role: .cancel) { model.cancel() } }
            }
        }
    }

    private var lock: some View {
        GeometryReader { geo in
            ScrollView {
                VStack(spacing: 18) {
                    Spacer(minLength: 16)
                    LogoMark(size: 96)
                    Text("asukey est verrouillé").font(.title3.weight(.semibold))
                    if let h = model.hosts.first { Text("Remplir pour \(h)").foregroundStyle(.secondary) }
                    VStack(spacing: 14) {
                        if model.canUseBiometry {
                            Button { Task { await model.unlockWithBiometry() } } label: {
                                Label("Déverrouiller avec \(Keychain.biometryName)", systemImage: Keychain.biometrySymbol)
                            }
                            .buttonStyle(AnswerButton(main: true))
                        }
                        HStack(spacing: 0) {
                            SecureField("Mot de passe maître", text: $password)
                                .focused($focused)
                                .submitLabel(.go)
                                .onSubmit { Task { await model.unlock(password: password); password = "" } }
                            Button { Task { await model.unlock(password: password); password = "" } } label: {
                                if model.busy { ProgressView() } else { Image(systemName: "arrow.right").font(.body.weight(.semibold)) }
                            }
                            .frame(width: 44, height: 44)
                            .foregroundStyle(password.isEmpty ? Color.secondary : Theme.accent)
                            .disabled(model.busy || password.isEmpty)
                            .padding(.trailing, -12)
                            .accessibilityLabel("Déverrouiller")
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

    private var list: some View {
        let q = query.trimmingCharacters(in: .whitespaces)
        let fq = SearchText.fold(q)
        let filtered = q.isEmpty ? model.items : model.items.filter { it in
            [it.title, model.user(it), it.host].contains { SearchText.fold($0).contains(fq) }
        }
        let suggested = filtered.filter { model.matches($0) }
        let others = filtered.filter { !model.matches($0) }
        return List {
            if let hit = model.lookalike, let page = model.hosts.first {
                Section {
                    HStack(alignment: .top, spacing: 12) {
                        Image(systemName: "exclamationmark.triangle").font(.title2).foregroundStyle(Theme.alert)
                        VStack(alignment: .leading, spacing: 4) {
                            Text("Site peut-être trompeur").font(.headline)
                            Text("\(page) n'est pas \(hit.site). \(hit.message) Ne remplis rien si tu n'es pas sûr de l'adresse.")
                                .font(.subheadline).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                        }
                    }
                    .padding(.vertical, 4)
                    .accessibilityElement(children: .combine)
                }
                .listRowBackground(RoundedRectangle(cornerRadius: 26, style: .continuous).fill(Theme.alert.opacity(0.12)).padding(.horizontal, 8))
            }
            if !suggested.isEmpty {
                Section { ForEach(suggested) { row($0) } } header: { GroupTitle(model.hosts.first.map { "Pour \($0)" } ?? "Suggestions") }
            }
            Section { ForEach(others) { row($0) } } header: { GroupTitle(suggested.isEmpty ? "Identifiants" : "Autres identifiants") }
        }
        .quietList()
        .searchable(text: $query, placement: .navigationBarDrawer(displayMode: .always), prompt: "Rechercher")
        .confirmationDialog("Remplir sur ce site ?", isPresented: Binding(get: { risky != nil }, set: { if !$0 { risky = nil } }),
                            titleVisibility: .visible, presenting: risky) { item in
            Button("Remplir quand même", role: .destructive) { model.fill(item) }
            Button("Annuler", role: .cancel) {}
        } message: { item in
            Text("« \(item.title) » est enregistré pour \(item.host), pas pour \(model.hosts.first ?? "ce site"). Un site qui imite un autre sert souvent à voler des mots de passe.")
        }
    }

    private func row(_ item: Item) -> some View {
        Button { if model.lookalike != nil && !model.matches(item) { risky = item } else { model.fill(item) } } label: {
            HStack(spacing: 12) {
                ItemIcon(item: item, size: 40)
                VStack(alignment: .leading, spacing: 2) {
                    Text(item.title).font(.body.weight(.medium)).foregroundStyle(.primary).lineLimit(1)
                    Text(model.user(item).isEmpty ? item.host : model.user(item)).font(.subheadline).foregroundStyle(.secondary).lineLimit(1)
                }
            }
            .padding(.vertical, 4)
        }
        .listRowSeparator(.hidden)
        .listRowBackground(Color.clear)
    }
}
