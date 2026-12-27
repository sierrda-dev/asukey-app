import AppKit
import AuthenticationServices
import CoffreKit
import SwiftUI

/// Extension de remplissage du Mac (Credential Provider) : Safari et les apps proposent asukey pour les mots de passe,
/// les clés d'accès (macOS 14) et les codes 2FA (macOS 15). Voir docs/MAC-AUTOFILL.md.
///
/// Touch ID ou le mot de passe maître est demandé à chaque fois : aucune réponse ne part sans interface.
@objc(CredentialProviderViewController)
@MainActor
public final class CredentialProviderViewController: ASCredentialProviderViewController {
    private let model = AutoFillModel()

    public override func loadView() {
        view = NSView(frame: NSRect(origin: .zero, size: AutoFillView.size))
        preferredContentSize = AutoFillView.size
        model.answer = { [weak self] in self?.finish($0) }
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

    private func finish(_ answer: AutoFillAnswer) {
        let context = extensionContext
        switch answer {
        case let .password(user, password):
            context.completeRequest(withSelectedCredential: ASPasswordCredential(user: user, password: password), completionHandler: nil)
        case let .assertion(signed, record, hash):
            guard #available(macOS 14.0, *), let id = record.credentialID else { return fail(.failed) }
            context.completeAssertionRequest(using: ASPasskeyAssertionCredential(
                userHandle: record.userHandle, relyingParty: record.rpId, signature: signed.signature, clientDataHash: hash,
                authenticatorData: signed.authenticatorData, credentialID: id), completionHandler: nil)
        case let .registration(made, hash):
            guard #available(macOS 14.0, *) else { return fail(.failed) }
            context.completeRegistrationRequest(using: ASPasskeyRegistrationCredential(
                relyingParty: made.record.rpId, clientDataHash: hash, credentialID: made.credentialID,
                attestationObject: made.attestationObject), completionHandler: nil)
        case let .code(code):
            guard #available(macOS 15.0, *) else { return fail(.failed) }
            context.completeOneTimeCodeRequest(using: ASOneTimeCodeCredential(code: code), completionHandler: nil)
        case .cancelled: fail(.userCanceled)
        case .alreadyRegistered:
            if #available(macOS 15.0, *) { fail(.matchedExcludedCredential) } else { fail(.failed) }
        }
    }

    private func fail(_ code: ASExtensionError.Code) {
        extensionContext.cancelRequest(withError: NSError(domain: ASExtensionErrorDomain, code: code.rawValue))
    }

    private func hosts(_ services: [ASCredentialServiceIdentifier]) -> [String] {
        services.map { AutoFillMatch.host(of: $0.identifier) }.filter { !$0.isEmpty }
    }

    // MARK: Listes

    public override func prepareCredentialList(for serviceIdentifiers: [ASCredentialServiceIdentifier]) {
        model.start(.password(id: nil), hosts: hosts(serviceIdentifiers))
    }

    @available(macOS 14.0, *)
    public override func prepareCredentialList(for serviceIdentifiers: [ASCredentialServiceIdentifier],
                                               requestParameters: ASPasskeyCredentialRequestParameters) {
        let challenge = PasskeyChallenge(clientDataHash: requestParameters.clientDataHash, rpId: requestParameters.relyingPartyIdentifier,
                                         allowed: requestParameters.allowedCredentials)
        model.start(.passkey(challenge, credential: nil), hosts: hosts(serviceIdentifiers))
    }

    @available(macOS 15.0, *)
    public override func prepareOneTimeCodeCredentialList(for serviceIdentifiers: [ASCredentialServiceIdentifier]) {
        model.start(.code(id: nil), hosts: hosts(serviceIdentifiers))
    }

    // MARK: Suggestion choisie

    public override func provideCredentialWithoutUserInteraction(for credentialIdentity: ASPasswordCredentialIdentity) {
        fail(.userInteractionRequired)
    }

    @available(macOS 14.0, *)
    public override func provideCredentialWithoutUserInteraction(for credentialRequest: any ASCredentialRequest) {
        fail(.userInteractionRequired)
    }

    public override func prepareInterfaceToProvideCredential(for credentialIdentity: ASPasswordCredentialIdentity) {
        model.start(.password(id: credentialIdentity.recordIdentifier), hosts: hosts([credentialIdentity.serviceIdentifier]))
    }

    @available(macOS 14.0, *)
    public override func prepareInterfaceToProvideCredential(for credentialRequest: any ASCredentialRequest) {
        let identity = credentialRequest.credentialIdentity
        let site = hosts([identity.serviceIdentifier])
        if let request = credentialRequest as? ASPasskeyCredentialRequest, let key = identity as? ASPasskeyCredentialIdentity {
            let challenge = PasskeyChallenge(clientDataHash: request.clientDataHash, rpId: key.relyingPartyIdentifier, allowed: [key.credentialID])
            model.start(.passkey(challenge, credential: key.credentialID), hosts: site)
            return
        }
        if #available(macOS 15.0, *), credentialRequest.type == .oneTimeCode {
            model.start(.code(id: identity.recordIdentifier), hosts: site)
        } else {
            model.start(.password(id: identity.recordIdentifier), hosts: site)
        }
    }

    // MARK: Nouvelle clé d'accès

    @available(macOS 14.0, *)
    public override func prepareInterface(forPasskeyRegistration registrationRequest: any ASCredentialRequest) {
        guard let request = registrationRequest as? ASPasskeyCredentialRequest, let key = request.credentialIdentity as? ASPasskeyCredentialIdentity else {
            return fail(.failed)
        }
        var excluded: [Data] = []
        if #available(macOS 15.0, *) { excluded = request.excludedCredentials?.map(\.credentialID) ?? [] }
        model.start(.register(PasskeyCreation(clientDataHash: request.clientDataHash, rpId: key.relyingPartyIdentifier, userName: key.userName,
                                              userHandle: key.userHandle, excluded: excluded,
                                              supported: request.supportedAlgorithms.isEmpty || request.supportedAlgorithms.contains(.ES256))))
    }

    public override func prepareInterfaceForExtensionConfiguration() {
        extensionContext.completeExtensionConfigurationRequest()
    }
}
