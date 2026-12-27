import AppKit
import AuthenticationServices
import CoffreKit
import SwiftUI

/// Remplissage dans Safari et les autres apps : laisse à l'extension une copie chiffrée du coffre, donne à macOS la liste
/// des sites et des noms d'utilisateur à proposer (jamais un mot de passe), et range dans le coffre les clés d'accès créées sur les sites.
/// Sans la signature Apple (version d'essai compilée à la main), `available` est faux et rien n'est écrit.
@MainActor
final class AutoFill: ObservableObject {
    static let shared = AutoFill()

    let available = AutoFillStore.shared != nil
    /// asukey est activé dans les Réglages Système.
    @Published private(set) var enabled = false
    /// Coffre à publier de nouveau quand l'extension vient d'être activée.
    var current: () -> Vault? = { nil }

    private enum Job { case publish(AutoFillCopy), forget }
    private var next: Job?
    private var working = false
    /// Clés d'accès rangées dans le coffre : leur dépôt est effacé une fois la nouvelle copie écrite.
    private var adopted: [URL] = []

    private init() {
        guard available else { return }
        NotificationCenter.default.addObserver(forName: NSApplication.didBecomeActiveNotification, object: nil, queue: .main) { _ in
            Task { @MainActor in await AutoFill.shared.check() }
        }
    }

    /// Relit l'état dans les Réglages Système ; macOS n'accepte la liste des sites qu'une fois l'extension activée.
    func check() async {
        guard available else { return }
        let on = await ASCredentialIdentityStore.shared.state().isEnabled
        let turnedOn = on && !enabled
        if on != enabled { enabled = on }
        if turnedOn, let v = current() { publish(v) }
    }

    /// Demande à macOS d'activer asukey, ou ouvre la bonne page des Réglages Système.
    func turnOn() async {
        if #available(macOS 15.0, *), await ASSettingsHelper.requestToTurnOnCredentialProviderExtension() { await check(); return }
        if #available(macOS 14.0, *), (try? await ASSettingsHelper.openCredentialProviderAppSettings()) != nil { return }
        if let url = URL(string: "x-apple.systempreferences:com.apple.Passwords-Settings.extension") { NSWorkspace.shared.open(url) }
    }

    // MARK: Coffre

    /// À l'ouverture du coffre : clés de l'extension (Touch ID seulement si la personne l'a choisi dans asukey).
    func opened(_ vault: Vault, touchID: Bool) {
        guard available else { return }
        if touchID { AutoFillKeychain.storeDataKey(vault.dataKeyForKeychain) } else { AutoFillKeychain.removeDataKey() }
        if let id = vault.secretKeyId, let key = Keychain.secretKey(id: id) { AutoFillKeychain.storeSecretKey(key, id: id) }
    }

    /// Après chaque changement du coffre. Seul le dernier état demandé est écrit, hors du fil principal.
    func publish(_ vault: Vault) {
        guard available else { return }
        enqueue(.publish(vault.autoFillCopy()))
    }

    /// Le coffre n'est plus celui de ce Mac : plus rien n'est proposé.
    func forget() {
        guard available else { return }
        AutoFillKeychain.removeDataKey()
        enqueue(.forget)
    }

    private func enqueue(_ job: Job) {
        next = job
        guard !working else { return }
        working = true
        Task {
            while let job = next {
                next = nil
                switch job {
                case .publish(let copy):
                    let done = adopted
                    if await Self.write(copy, done) { adopted.removeAll { done.contains($0) } }
                case .forget: await Self.erase()
                }
            }
            working = false
        }
    }

    /// Range les clés d'accès créées dans Safari ou une app ; renvoie leur nombre.
    func adopt(into vault: Vault) -> Int {
        guard let store = AutoFillStore.shared else { return 0 }
        var saved = 0
        for p in store.pending(dataKey: vault.dataKeyForKeychain) where !adopted.contains(p.url) {
            do { if try vault.savePasskey(p.record) != nil { saved += 1 } } catch { continue } // nouvel essai plus tard
            // Le dépôt reste tant que le coffre n'est pas vraiment enregistré.
            if vault.unsaved == nil { adopted.append(p.url) }
        }
        return saved
    }

    // MARK: Hors du fil principal

    private nonisolated static func write(_ copy: AutoFillCopy, _ adopted: [URL]) async -> Bool {
        await Task.detached(priority: .utility) {
            guard let store = AutoFillStore.shared, let data = try? copy.encrypted(), (try? store.write(data)) != nil else { return false }
            store.removePending(adopted)
            await register(copy.items)
            return true
        }.value
    }

    private nonisolated static func erase() async {
        await Task.detached(priority: .utility) {
            AutoFillStore.shared?.removeVault()
            try? await ASCredentialIdentityStore.shared.removeAllCredentialIdentities()
        }.value
    }

    /// Suggestions de Safari et des apps : site, nom d'utilisateur et identifiant de l'élément.
    private nonisolated static func register(_ items: [Item]) async {
        let store = ASCredentialIdentityStore.shared
        guard await store.state().isEnabled else { return }
        func site(_ it: Item) -> ASCredentialServiceIdentifier { ASCredentialServiceIdentifier(identifier: it.host, type: .domain) }
        let passwords = items.filter { !$0.field("password").isEmpty && !$0.host.isEmpty }.map {
            ASPasswordCredentialIdentity(serviceIdentifier: site($0), user: AutoFillMatch.user(of: $0), recordIdentifier: $0.id)
        }
        guard #available(macOS 14.0, *) else {
            try? await store.replaceCredentialIdentities(with: passwords)
            return
        }
        var all: [any ASCredentialIdentity] = passwords
        for it in items {
            for key in it.passkeyRecords {
                guard let id = key.credentialID, !key.rpId.isEmpty else { continue }
                all.append(ASPasskeyCredentialIdentity(relyingPartyIdentifier: key.rpId, userName: key.userName.isEmpty ? it.title : key.userName,
                                                       credentialID: id, userHandle: key.userHandle, recordIdentifier: it.id))
            }
            if #available(macOS 15.0, *), !it.field("totp").isEmpty, !it.host.isEmpty {
                let user = AutoFillMatch.user(of: it)
                all.append(ASOneTimeCodeCredentialIdentity(serviceIdentifier: site(it), label: user.isEmpty ? it.title : user, recordIdentifier: it.id))
            }
        }
        try? await store.replaceCredentialIdentities(all)
    }
}

/// Réglages › Navigateur : état du remplissage et bouton pour l'activer.
struct AutoFillSettings: View {
    @ObservedObject private var autoFill = AutoFill.shared
    @AppStorage("touchID") private var touchID = false

    var body: some View {
        if autoFill.available {
            Section {
                LabeledContent {
                    if autoFill.enabled { Text("Activé").foregroundStyle(Theme.good) }
                    else { Button("Activer…") { Task { await autoFill.turnOn() } } }
                } label: {
                    Text("Remplissage dans Safari et les apps")
                    Text(autoFill.enabled ? "Mots de passe, clés d'accès et codes 2FA. \(touchID ? "Touch ID" : "Ton mot de passe maître") est demandé à chaque fois."
                         : "Dans les Réglages Système, active asukey sous « Remplissage automatique et mots de passe ».")
                }
            } footer: {
                Text("macOS connaît seulement les sites et les noms d'utilisateur à proposer. Les mots de passe restent chiffrés jusqu'au déverrouillage.")
            }
            .task { await autoFill.check() }
        } else {
            Section {
                Label {
                    VStack(alignment: .leading, spacing: 4) {
                        Text("Remplissage dans Safari et les apps")
                        Text("Absent de cette version d'essai : il demande l'app signée par Apple.")
                            .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    }
                } icon: { Image(systemName: "safari").foregroundStyle(.secondary) }
            }
        }
    }
}
