import AppKit
import AuthenticationServices
import CoffreKit
import LocalAuthentication
import Security
import SwiftUI

/// Extension de remplissage macOS (Credential Provider) : Safari et les apps proposent asukey
/// pour les mots de passe (et les clés d'accès sous macOS 14+).
///
/// Emballage `.appex` + signature d'équipe payante + App Group : voir `docs/MAC-AUTOFILL.md`.
/// Cette cible compile en bibliothèque dans la CI ; elle n'est pas embarquée dans le dmg ad hoc.
@MainActor
public final class CredentialProviderViewController: ASCredentialProviderViewController {
    private let model = AutoFillModel()

    public override func loadView() {
        view = NSView(frame: NSRect(x: 0, y: 0, width: 420, height: 520))
        model.completePassword = { [weak self] user, password in
            self?.extensionContext.completeRequest(
                withSelectedCredential: ASPasswordCredential(user: user, password: password),
                completionHandler: nil
            )
        }
        model.cancel = { [weak self] in
            self?.extensionContext.cancelRequest(
                withError: NSError(domain: ASExtensionErrorDomain, code: ASExtensionError.userCanceled.rawValue)
            )
        }
        if #available(macOS 14.0, *) {
            model.onPasskeyAssertion = { [weak self] userHandle, relyingParty, signature, clientDataHash, authenticatorData, credentialID in
                let credential = ASPasskeyAssertionCredential(
                    userHandle: userHandle,
                    relyingParty: relyingParty,
                    signature: signature,
                    clientDataHash: clientDataHash,
                    authenticatorData: authenticatorData,
                    credentialID: credentialID
                )
                self?.extensionContext.completeAssertionRequest(using: credential, completionHandler: nil)
            }
        }
        let host = NSHostingView(rootView: AutoFillView().environmentObject(model))
        host.translatesAutoresizingMaskIntoConstraints = false
        view.addSubview(host)
        NSLayoutConstraint.activate([
            host.leadingAnchor.constraint(equalTo: view.leadingAnchor),
            host.trailingAnchor.constraint(equalTo: view.trailingAnchor),
            host.topAnchor.constraint(equalTo: view.topAnchor),
            host.bottomAnchor.constraint(equalTo: view.bottomAnchor),
        ])
    }

    public override func prepareCredentialList(for serviceIdentifiers: [ASCredentialServiceIdentifier]) {
        model.hosts = serviceIdentifiers.map { AutoFillMatch.host(of: $0.identifier) }.filter { !$0.isEmpty }
        model.start()
    }

    public override func provideCredentialWithoutUserInteraction(for credentialIdentity: ASPasswordCredentialIdentity) {
        extensionContext.cancelRequest(
            withError: NSError(domain: ASExtensionErrorDomain, code: ASExtensionError.userInteractionRequired.rawValue)
        )
    }

    public override func prepareInterfaceToProvideCredential(for credentialIdentity: ASPasswordCredentialIdentity) {
        model.wantedId = credentialIdentity.recordIdentifier
        model.start()
    }

    public override func prepareInterfaceForExtensionConfiguration() {
        extensionContext.completeExtensionConfigurationRequest()
    }

    @available(macOS 14.0, *)
    public override func prepareCredentialList(
        for serviceIdentifiers: [ASCredentialServiceIdentifier],
        requestParameters: ASPasskeyCredentialRequestParameters
    ) {
        prepareCredentialList(for: serviceIdentifiers)
        model.passkeyChallenge = PasskeyChallenge(
            clientDataHash: requestParameters.clientDataHash,
            relyingPartyIdentifier: requestParameters.relyingPartyIdentifier,
            allowedCredentials: requestParameters.allowedCredentials
        )
        model.start()
    }

    @available(macOS 14.0, *)
    public override func provideCredentialWithoutUserInteraction(for credentialRequest: any ASCredentialRequest) {
        extensionContext.cancelRequest(
            withError: NSError(domain: ASExtensionErrorDomain, code: ASExtensionError.userInteractionRequired.rawValue)
        )
    }

    @available(macOS 14.0, *)
    public override func prepareInterfaceToProvideCredential(for credentialRequest: any ASCredentialRequest) {
        if let passkey = credentialRequest as? ASPasskeyCredentialRequest,
           let identity = passkey.credentialIdentity as? ASPasskeyCredentialIdentity {
            model.passkeyChallenge = PasskeyChallenge(
                clientDataHash: passkey.clientDataHash,
                relyingPartyIdentifier: identity.relyingPartyIdentifier,
                allowedCredentials: [identity.credentialID]
            )
            model.wantedPasskeyId = identity.credentialID
        } else if let pwd = credentialRequest as? ASPasswordCredentialRequest {
            model.wantedId = pwd.credentialIdentity.recordIdentifier
        }
        model.start()
    }
}

/// Défi d'assertion passkey transmis par le système.
public struct PasskeyChallenge {
    public var clientDataHash: Data
    public var relyingPartyIdentifier: String
    public var allowedCredentials: [Data]
}

/// État de l'extension : verrouillée, ouverte ; éléments du site.
///
/// Les types passkey (macOS 14+) sont évités dans les signatures stockées : callback à six `Data`/`String`
/// pour rester compilable avec le deployment target 13 du paquet.
@MainActor
public final class AutoFillModel: ObservableObject {
    @Published public var unlocked = false
    @Published public var items: [Item] = []
    @Published public var error: String?
    @Published public var busy = false
    public var hosts: [String] = []
    public var wantedId: String?
    public var wantedPasskeyId: Data?
    public var passkeyChallenge: PasskeyChallenge?
    public var completePassword: (String, String) -> Void = { _, _ in }
    /// (userHandle, relyingParty, signature, clientDataHash, authenticatorData, credentialID)
    public var onPasskeyAssertion: ((Data, String, Data, Data, Data, Data) -> Void)?
    public var cancel: () -> Void = {}
    private var vaultURL: URL?
    private var started = false

    public init() {}

    public var canUseBiometry: Bool {
        KeychainBridge.biometryAvailable && vaultURL.map { KeychainBridge.hasDataKey(for: $0) } == true
    }

    public var hasVault: Bool { vaultURL != nil || AutoFillVaultPath.resolve() != nil }

    public func start() {
        guard !started else { return }
        started = true
        vaultURL = AutoFillVaultPath.resolve()
        if canUseBiometry { Task { await unlockWithBiometry() } }
    }

    public func unlockWithBiometry() async {
        guard let url = vaultURL ?? AutoFillVaultPath.resolve() else {
            error = "Coffre introuvable : ouvre l'app asukey une fois pour le préparer."
            return
        }
        vaultURL = url
        guard let key = await KeychainBridge.dataKey(for: url), !unlocked else { return }
        do {
            let v = try await Vault.openInBackground(url: url, dataKey: key, allowOlder: true)
            guard !unlocked, vaultURL == url else { return }
            opened(v)
        } catch {
            self.error = "Touch ID n'a pas pu ouvrir le coffre : saisis ton mot de passe maître."
        }
    }

    public func unlock(password: String) async {
        busy = true
        defer { busy = false }
        guard let url = vaultURL ?? AutoFillVaultPath.resolve() else {
            error = "Coffre introuvable : ouvre l'app asukey une fois pour le préparer."
            return
        }
        vaultURL = url
        let sk = Vault.secretKeyId(of: url).flatMap { KeychainBridge.secretKey(id: $0) }
        do {
            opened(try await Vault.open(url: url, password: password, secretKey: sk, allowOlder: true))
        } catch let e as VaultError where e.code == "PASSWORD" {
            error = e.message
        } catch {
            self.error = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription
        }
    }

    private func opened(_ v: Vault) {
        items = v.items
        unlocked = true
        error = nil
        if let id = wantedId, let it = items.first(where: { $0.id == id }) {
            fillPassword(it)
            return
        }
        tryCompletePasskeyIfSingle()
    }

    public func matches(_ item: Item) -> Bool { AutoFillMatch.matches(item, hosts: hosts) }
    public func user(_ item: Item) -> String { AutoFillMatch.user(of: item) }
    public func fillPassword(_ item: Item) { completePassword(user(item), item.field("password")) }

    public func passkeyCandidates() -> [(item: Item, record: PasskeyRecord)] {
        guard let challenge = passkeyChallenge else { return [] }
        var out: [(Item, PasskeyRecord)] = []
        for it in items where it.isActive {
            for rec in it.passkeyRecords
                where rec.rpId == challenge.relyingPartyIdentifier
                    || challenge.relyingPartyIdentifier.hasSuffix("." + rec.rpId) {
                if !challenge.allowedCredentials.isEmpty {
                    guard let raw = Data(base64URLEncoded: rec.id) ?? Data(base64Encoded: rec.id) else { continue }
                    guard challenge.allowedCredentials.contains(raw) else { continue }
                }
                out.append((it, rec))
            }
        }
        return out
    }

    public func fillPasskey(_ record: PasskeyRecord) {
        guard let challenge = passkeyChallenge else {
            error = "Les clés d'accès système demandent macOS 14 ou plus récent."
            return
        }
        guard let onPasskeyAssertion else {
            error = "Remplissage des clés d'accès indisponible dans cette version."
            return
        }
        do {
            let assertion = try PasskeyCrypto.assert(
                record: record,
                clientDataHash: challenge.clientDataHash,
                rpId: challenge.relyingPartyIdentifier
            )
            guard let credId = Data(base64URLEncoded: assertion.credentialId) ?? Data(base64Encoded: assertion.credentialId) else {
                throw VaultError("PASSKEY", "Identifiant de clé d'accès illisible")
            }
            let userHandle = Data(base64URLEncoded: assertion.userHandle) ?? Data(assertion.userHandle.utf8)
            onPasskeyAssertion(
                userHandle,
                record.rpId,
                assertion.signature,
                challenge.clientDataHash,
                assertion.authenticatorData,
                credId
            )
        } catch {
            self.error = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription
        }
    }

    private func tryCompletePasskeyIfSingle() {
        let c = passkeyCandidates()
        if let wanted = wantedPasskeyId,
           let hit = c.first(where: {
               (Data(base64URLEncoded: $0.record.id) ?? Data(base64Encoded: $0.record.id)) == wanted
           }) {
            fillPasskey(hit.record)
        }
    }
}

// MARK: - Pont trousseau / chemin (sans dépendre de CoffreMac)

/// Accès trousseau pour l'extension : mêmes comptes que l'app (`dev.sierrda.asukey`, migration depuis `com.sierrda.coffre`).
enum KeychainBridge {
    static let service = "dev.sierrda.asukey"
    static let legacyService = "com.sierrda.coffre"

    static var biometryAvailable: Bool {
        var error: NSError?
        return LAContext().canEvaluatePolicy(.deviceOwnerAuthenticationWithBiometrics, error: &error)
    }

    static func hasDataKey(for url: URL) -> Bool { get(kind: "dek", key: url.standardizedFileURL.path) != nil }

    static func dataKey(for url: URL) async -> [UInt8]? {
        guard let d = get(kind: "dek", key: url.standardizedFileURL.path) else { return nil }
        let ctx = LAContext()
        ctx.localizedFallbackTitle = "Utiliser le mot de passe maître"
        do {
            guard try await ctx.evaluatePolicy(.deviceOwnerAuthentication, localizedReason: "Remplir avec asukey") else { return nil }
        } catch { return nil }
        return [UInt8](d)
    }

    static func secretKey(id: String) -> String? {
        get(kind: "sk", key: id).flatMap { String(data: $0, encoding: .utf8) }
    }

    private static func get(kind: String, key: String) -> Data? {
        let acc = "\(kind):\(key)"
        if let d = copy(service: service, account: acc) { return d }
        return copy(service: legacyService, account: acc)
    }

    private static func copy(service: String, account: String) -> Data? {
        let q: [String: Any] = [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: account,
            kSecReturnData as String: true,
            kSecMatchLimit as String: kSecMatchLimitOne,
        ]
        var out: CFTypeRef?
        guard SecItemCopyMatching(q as CFDictionary, &out) == errSecSuccess else { return nil }
        return out as? Data
    }
}

extension Data {
    init?(base64URLEncoded s: String) {
        var t = s.replacingOccurrences(of: "-", with: "+").replacingOccurrences(of: "_", with: "/")
        while t.count % 4 != 0 { t.append("=") }
        self.init(base64Encoded: t)
    }
}
