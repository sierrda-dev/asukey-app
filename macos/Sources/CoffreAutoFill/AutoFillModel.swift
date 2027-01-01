import CoffreKit
import Foundation

/// Ce que Safari ou une app demande à asukey.
public enum AutoFillRequest {
    /// Un mot de passe ; `id` quand la personne a déjà choisi la suggestion.
    case password(id: String?)
    /// Une connexion par clé d'accès (`credential` : la clé déjà choisie). La liste montre aussi les mots de passe.
    case passkey(PasskeyChallenge, credential: Data?)
    /// Un code 2FA.
    case code(id: String?)
    /// La création d'une clé d'accès.
    case register(PasskeyCreation)
}

public struct PasskeyChallenge: Sendable {
    public var clientDataHash: Data
    public var rpId: String
    /// Vide : toutes les clés du site conviennent.
    public var allowed: [Data]
}

public struct PasskeyCreation: Sendable {
    public var clientDataHash: Data
    public var rpId: String
    public var userName: String
    public var userHandle: Data
    /// Clés que le site connaît déjà pour ce compte.
    public var excluded: [Data]
    /// Le site accepte ES256, le seul algorithme d'asukey.
    public var supported: Bool
}

/// Réponse rendue au système.
public enum AutoFillAnswer {
    case password(user: String, password: String)
    case assertion(PasskeyCrypto.Assertion, PasskeyRecord, clientDataHash: Data)
    case code(String)
    case registration(PasskeyCrypto.Registration, clientDataHash: Data)
    case cancelled
    /// Le site a déjà une clé d'accès de ce coffre.
    case alreadyRegistered
}

/// État de l'extension : verrouillée, puis ouverte sur ce qui correspond au site. Elle lit la copie chiffrée laissée par
/// l'app et n'écrit jamais dans le coffre : une clé d'accès créée ici est déposée à part, et l'app la range.
@MainActor
public final class AutoFillModel: ObservableObject {
    @Published public internal(set) var unlocked = false
    @Published public internal(set) var items: [Item] = []
    @Published public internal(set) var error: String?
    @Published public internal(set) var busy = false
    /// Touch ID en cours : macOS montre déjà sa demande.
    @Published public internal(set) var scanning = false
    /// La page imite un site du coffre sans en être un.
    @Published public internal(set) var lookalike: LookalikeHit?

    public private(set) var request: AutoFillRequest = .password(id: nil)
    public private(set) var hosts: [String] = []
    var answer: (AutoFillAnswer) -> Void = { _ in }

    private let store: AutoFillStore?
    private var dataKey: [UInt8] = []
    private var started = false

    public init(store: AutoFillStore? = .shared) {
        self.store = store
        // Lecture seule : jamais de nouvelle enveloppe ni de sauvegarde écrites d'ici.
        Kdf.targetOverride = .default
        FileIO.backups = false
        FileIO.write = { _, _ in throw CocoaError(.fileWriteNoPermission) }
    }

    public var hasVault: Bool { store?.hasVault == true }
    public var canUseBiometry: Bool { AutoFillKeychain.canUseBiometry }
    /// Site affiché en titre.
    public var site: String {
        switch request {
        case .passkey(let c, _): return c.rpId
        case .register(let c): return c.rpId
        default: return hosts.first ?? ""
        }
    }

    public func start(_ request: AutoFillRequest, hosts: [String] = []) {
        guard !started else { return }
        started = true
        self.request = request
        self.hosts = hosts
        if hasVault, canUseBiometry { Task { await unlockWithBiometry() } }
    }

    public func cancel() { answer(.cancelled) }

    // MARK: Ouverture

    private var reason: String {
        switch request {
        case .register: return L("créer une clé d'accès pour \(site)")
        default: return site.isEmpty ? L("remplir avec asukey") : L("te connecter à \(site)")
        }
    }

    public func unlockWithBiometry() async {
        guard !scanning, let url = store?.vaultURL else { return }
        scanning = true
        defer { scanning = false }
        guard let key = await AutoFillKeychain.dataKey(reason: reason), !unlocked else { return }
        do {
            let v = try await Vault.openInBackground(url: url, dataKey: key, allowOlder: true)
            if !unlocked { opened(v) }
        } catch { self.error = L("Touch ID n'a pas pu ouvrir le coffre. Saisis ton mot de passe maître.") }
    }

    public func unlock(password: String) async {
        guard !busy, let url = store?.vaultURL else { return }
        busy = true
        defer { busy = false }
        let secret = Vault.secretKeyId(of: url).flatMap { AutoFillKeychain.secretKey(id: $0) }
        do {
            let v = try await Vault.open(url: url, password: password, secretKey: secret, allowOlder: true)
            if !unlocked { opened(v) }
        } catch { self.error = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription }
    }

    func opened(_ v: Vault) {
        dataKey = v.dataKeyForKeychain
        items = v.items
        // Clés d'accès créées ici et pas encore rangées par l'app : utilisables tout de suite.
        let known = Set(items.flatMap { $0.passkeyRecords.map(\.id) })
        for p in store?.pending(dataKey: dataKey) ?? [] where !known.contains(p.record.id) { items.append(Self.item(for: p.record)) }
        error = nil
        if !hosts.isEmpty, !items.contains(where: { AutoFillMatch.matches($0, hosts: hosts) }) {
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
        case .password(let id?):
            if let it = items.first(where: { $0.id == id }), !it.field("password").isEmpty { fill(it) }
        case .code(let id?):
            if let it = items.first(where: { $0.id == id }) { fillCode(it) }
        case .passkey(_, let wanted?):
            if let hit = passkeys.first(where: { $0.record.credentialID == wanted }) { sign(hit.record) }
            else { error = L("Cette clé d'accès n'est plus dans ton coffre.") }
        case .register(let creation): register(creation)
        default: break
        }
    }

    // MARK: Ce qui correspond

    public struct Key: Identifiable {
        public let item: Item
        public let record: PasskeyRecord
        public var id: String { record.id }
    }

    /// Clés d'accès du site. Le nom de site d'une clé doit être exactement celui demandé (règle WebAuthn).
    public var passkeys: [Key] {
        guard case .passkey(let c, _) = request else { return [] }
        return items.filter(\.isActive).flatMap { it in it.passkeyRecords.map { Key(item: it, record: $0) } }.filter { k in
            guard k.record.rpId == c.rpId, let id = k.record.credentialID else { return false }
            return c.allowed.isEmpty || c.allowed.contains(id)
        }
    }

    public func logins(_ query: String) -> (suggested: [Item], others: [Item]) {
        let q = SearchText.fold(query.trimmingCharacters(in: .whitespaces))
        var usable = items
        if case .code = request { usable = items.filter { !$0.field("totp").isEmpty } } else { usable = items.filter { !$0.field("password").isEmpty } }
        usable = usable.filter { it in it.isActive && (q.isEmpty || [it.title, user(it), it.host].contains { SearchText.fold($0).contains(q) }) }
            .sorted { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending }
        return (usable.filter { AutoFillMatch.matches($0, hosts: hosts) }, usable.filter { !AutoFillMatch.matches($0, hosts: hosts) })
    }

    public func user(_ item: Item) -> String { AutoFillMatch.user(of: item) }

    // MARK: Réponses

    public func choose(_ item: Item) {
        if case .code = request { fillCode(item) } else { fill(item) }
    }

    private func fill(_ item: Item) { answer(.password(user: user(item), password: item.field("password"))) }

    private func fillCode(_ item: Item) {
        do { answer(.code(try Totp.code(item.field("totp")).code)) }
        catch { self.error = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription }
    }

    public func sign(_ record: PasskeyRecord) {
        guard case .passkey(let c, _) = request else { return }
        do { answer(.assertion(try PasskeyCrypto.assert(record: record, clientDataHash: c.clientDataHash, rpId: c.rpId), record, clientDataHash: c.clientDataHash)) }
        catch { self.error = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription }
    }

    private func register(_ c: PasskeyCreation) {
        guard c.supported else { error = L("Ce site demande un type de clé d'accès qu'asukey ne sait pas créer."); return }
        let mine = Set(items.flatMap { $0.passkeyRecords.compactMap(\.credentialID) })
        guard mine.isDisjoint(with: c.excluded) else { answer(.alreadyRegistered); return }
        do {
            let made = try PasskeyCrypto.create(rpId: c.rpId, userHandle: c.userHandle, userName: c.userName)
            // Déposée avant de répondre au site : une clé que le site connaît est toujours gardée.
            guard let store else { throw VaultError("PASSKEY", L("La clé d'accès n'a pas pu être enregistrée.")) }
            try store.addPending(made.record, dataKey: dataKey)
            answer(.registration(made, clientDataHash: c.clientDataHash))
        } catch { self.error = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription }
    }
}
