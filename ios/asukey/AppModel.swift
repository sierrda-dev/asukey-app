import CoffreKit
import Foundation
import SwiftUI
import UIKit
#if AUTOFILL
import AuthenticationServices
#endif

/// Rubrique de la liste (mêmes entrées que la barre latérale de la version Windows).
enum Filter: Hashable {
    case all, favorites, archive, trash
    case category(Category)
    case vault(String)
    case tag(String)

    var title: String {
        switch self {
        case .all: return "Tous les éléments"
        case .favorites: return "Favoris"
        case .archive: return "Archives"
        case .trash: return "Supprimés récemment"
        case .category(let c): return Theme.plural(c)
        case .vault: return "Coffre"
        case .tag(let t): return t
        }
    }
}

/// État de l'application : coffre ouvert ou verrouillé, éléments, presse-papiers, verrouillage automatique et
/// synchronisation avec les autres appareils (même fichier que sur le PC, via OneDrive, Dropbox ou iCloud Drive).
@MainActor
final class AppModel: ObservableObject {
    enum Phase { case welcome, locked, unlocked }

    @Published private(set) var phase: Phase = .welcome
    @Published private(set) var items: [Item] = []
    @Published var error: String?
    @Published var toast: String?
    @Published var editing: Item?
    @Published var editingIsNew = false
    /// Change à chaque modification du coffre.
    @Published private(set) var revision = 0

    private(set) var vault: Vault?
    private(set) var vaultURL: URL?
    private var timer: Timer?
    private var backgroundSince: Date?

    // Réglages (sur cet iPhone, hors du coffre).
    @Published var biometryEnabled: Bool { didSet { UserDefaults.standard.set(biometryEnabled, forKey: "faceID") } }
    /// Minutes en arrière-plan avant le verrouillage (0 : dès que l'app est quittée, -1 : jamais).
    @Published var autoLockMinutes: Int { didSet { UserDefaults.standard.set(autoLockMinutes, forKey: "autoLockMinutes") } }
    /// Secondes avant l'effacement d'un secret copié (0 : jamais).
    @Published var clipboardSeconds: Int { didSet { UserDefaults.standard.set(clipboardSeconds, forKey: "clipboardSeconds") } }
    @AppStorage("lockPhoto") var lockPhoto = ""
    @AppStorage("generator") private var generatorJSON = ""

    init() {
        let d = UserDefaults.standard
        biometryEnabled = d.object(forKey: "faceID") as? Bool ?? true
        autoLockMinutes = d.object(forKey: "autoLockMinutes") as? Int ?? 5
        clipboardSeconds = d.object(forKey: "clipboardSeconds") as? Int ?? 60
        CoordinatedIO.install()
        Vault.seenStore = DefaultsSeenStore()
        Vault.sharedLocations = DefaultsSharedLocations()
        Vault.deviceName = UIDevice.current.model   // « iPhone » ou « iPad » dans le journal d'activité
        if VaultLocation.isSet { vaultURL = VaultLocation.resolve(); phase = .locked }
    }

    var vaultName: String { VaultLocation.name }

    var generator: GeneratorOptions {
        get { (try? JSONDecoder().decode(GeneratorOptions.self, from: Data(generatorJSON.utf8))) ?? GeneratorOptions() }
        set { generatorJSON = (try? String(data: JSONEncoder().encode(newValue), encoding: .utf8) ?? "") ?? "" }
    }

    // MARK: Choix du coffre

    /// Coffre existant choisi dans l'app Fichiers.
    func choose(existing url: URL) {
        _ = url.startAccessingSecurityScopedResource()
        do {
            try VaultLocation.remember(url)
            vaultURL = url
            lockPhoto = ""
            Keychain.removeDataKey()
            phase = .locked
        } catch {
            self.error = "asukey ne peut pas garder l'accès à ce fichier : \(error.readable)"
        }
    }

    /// Nouveau coffre, rangé dans « Sur mon iPhone › asukey » (déplaçable ensuite vers OneDrive avec Fichiers).
    func create(password: String, firstName: String) async throws {
        let docs = FileManager.default.urls(for: .documentDirectory, in: .userDomainMask)[0]
        var url = docs.appendingPathComponent("asukey.vault")
        var n = 2
        while FileManager.default.fileExists(atPath: url.path) { url = docs.appendingPathComponent("asukey \(n).vault"); n += 1 }
        let v = try await Vault.create(url: url, password: password, firstName: firstName)
        try VaultLocation.remember(url)
        vaultURL = url
        if biometryEnabled && Keychain.biometryAvailable { Keychain.storeDataKey(v.dataKeyForKeychain) }
        opened(v)
    }

    func forgetVault() {
        lock()
        vaultURL?.stopAccessingSecurityScopedResource()
        vaultURL = nil
        VaultLocation.forget()
        Keychain.removeDataKey()
        lockPhoto = ""
        phase = .welcome
        #if AUTOFILL
        Task { try? await ASCredentialIdentityStore.shared.removeAllCredentialIdentities() }
        #endif
    }

    // MARK: Déverrouillage

    func needsSecretKey() -> Bool {
        guard let url = vaultURL, let id = Vault.secretKeyId(of: url) else { return false }
        return Keychain.secretKey(id: id) == nil
    }

    var canUseBiometry: Bool { biometryEnabled && Keychain.biometryAvailable && Keychain.hasDataKey }

    func unlock(password: String, secretKey: String?) async throws {
        guard let url = vaultURL else { throw VaultError("MISSING", "Fichier du coffre introuvable : choisis-le de nouveau") }
        var sk = secretKey?.trimmingCharacters(in: .whitespaces)
        if sk?.isEmpty ?? true, let id = Vault.secretKeyId(of: url) { sk = Keychain.secretKey(id: id) }
        let v: Vault
        do { v = try await Vault.open(url: url, password: password, secretKey: sk) }
        catch let e as VaultRollbackError {
            guard await confirmOlder(e) else { throw VaultError("ROLLBACK", "Ancienne version du coffre : non ouverte.") }
            v = try await Vault.open(url: url, password: password, secretKey: sk, allowOlder: true)
        }
        if let sk, !sk.isEmpty, let id = Vault.secretKeyId(of: url) { Keychain.storeSecretKey(sk, id: id) }
        if biometryEnabled && Keychain.biometryAvailable { Keychain.storeDataKey(v.dataKeyForKeychain) }
        opened(v)
    }

    func unlockWithBiometry() async {
        guard let url = vaultURL, let key = await Keychain.dataKey(reason: "Déverrouiller asukey") else { return }
        do { opened(try Vault.open(url: url, dataKey: key)) }
        catch let e as VaultRollbackError {
            if await confirmOlder(e), let v = try? Vault.open(url: url, dataKey: key, allowOlder: true) { opened(v) }
        } catch let e as VaultError where e.code == "PASSWORD" || e.code == "FORMAT" {
            Keychain.removeDataKey()
            error = "\(Keychain.biometryName) n'a pas pu ouvrir le coffre (mot de passe maître changé ?) : saisis ton mot de passe maître."
        } catch {
            self.error = "Impossible de lire le coffre : \(error.readable). Vérifie que OneDrive (ou ton dossier synchronisé) est accessible."
        }
    }

    /// Fichier plus ancien que la dernière version vue sur cet iPhone : ouvert seulement avec l'accord explicite.
    @Published var olderPrompt: OlderPrompt?
    struct OlderPrompt: Identifiable {
        let id = UUID()
        let message: String
        let answer: (Bool) -> Void
    }

    private func confirmOlder(_ e: VaultRollbackError) async -> Bool {
        func when(_ ms: Int64) -> String { Theme.date(ms) }
        let message = "Le fichier date du \(when(e.fileUpdated)), alors que cet iPhone a déjà ouvert une version plus récente (du \(when(e.lastSeen))).\n\nSi tu n'as pas restauré toi-même une ancienne copie, n'ouvre pas ce fichier : regarde l'historique des versions de ton dossier synchronisé pour retrouver la plus récente."
        return await withCheckedContinuation { cont in
            olderPrompt = OlderPrompt(message: message) { cont.resume(returning: $0) }
        }
    }

    private func opened(_ v: Vault) {
        vault = v
        lockPhoto = v.profilePhoto ?? ""
        refresh()
        phase = .unlocked
        startTimer()
        publishForAutoFill()
    }

    func lock() {
        guard phase == .unlocked else { return }
        timer?.invalidate(); timer = nil
        vault = nil
        items = []
        editing = nil
        Strength.clearCache()
        phase = .locked
    }

    /// Désactivation de Face ID dans les réglages : la clé est retirée du trousseau.
    func setBiometry(_ on: Bool) {
        biometryEnabled = on
        if !on { Keychain.removeDataKey() }
        else if let v = vault, Keychain.biometryAvailable { Keychain.storeDataKey(v.dataKeyForKeychain) }
    }

    // MARK: Cycle de vie

    func didEnterBackground() { backgroundSince = Date() }

    func didBecomeActive() {
        if let since = backgroundSince, phase == .unlocked, autoLockMinutes >= 0, Date().timeIntervalSince(since) >= Double(autoLockMinutes * 60) {
            lock()
        }
        backgroundSince = nil
        if phase == .unlocked { syncNow(quiet: true) }
    }

    private func startTimer() {
        timer?.invalidate()
        timer = Timer.scheduledTimer(withTimeInterval: 5, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.syncNow(quiet: true) }
        }
    }

    /// Fusionne les changements faits sur un autre appareil (toutes les 5 secondes et au retour dans l'app).
    func syncNow(quiet: Bool) {
        guard phase == .unlocked, let v = vault else { return }
        do {
            if try v.syncFromDisk() {
                refresh(); publishForAutoFill()
                show("Coffre mis à jour depuis un autre appareil")
            } else if !quiet { show("Coffre à jour") }
        } catch {
            if !quiet { self.error = "Synchronisation impossible : \(error.readable)" }
        }
    }

    func refresh() { items = vault?.items ?? []; revision += 1 }

    // MARK: Liste

    func list(for filter: Filter, query: String = "") -> [Item] {
        let q = query.trimmingCharacters(in: .whitespaces)
        var list: [Item]
        switch filter {
        case .all: list = items.filter { $0.isActive }
        case .archive: list = items.filter { $0.archived && $0.deletedAt == nil }
        case .favorites: list = items.filter { $0.isActive && $0.fav }
        case .trash: list = items.filter { $0.deletedAt != nil }
        case .category(let c): list = items.filter { $0.isActive && $0.category == c }
        case .vault(let id): list = items.filter { $0.isActive && $0.vaultId == id }
        case .tag(let t): list = items.filter { $0.isActive && $0.tags.contains(t) }
        }
        if !q.isEmpty {
            list = list.filter { it in
                [it.title, it.field("username"), it.field("email"), it.host, it.notes, it.tags.joined(separator: " ")]
                    .contains { $0.localizedCaseInsensitiveContains(q) }
            }
        }
        return list.sorted { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending }
    }

    func count(_ f: Filter) -> Int { list(for: f).count }

    var tags: [String] { Array(Set(items.filter { $0.isActive }.flatMap { $0.tags })).sorted() }

    func item(_ id: String) -> Item? { items.first { $0.id == id } }

    func vaultRef(_ id: String) -> Vault.VaultRef? { vault?.vaults.first { $0.id == id } }

    func canEdit(_ item: Item) -> Bool { vault?.canEdit(item.vaultId) ?? false }

    // MARK: Modifications

    func newItem(_ c: Category) {
        guard let v = vault else { return }
        editing = Item.new(category: c, vaultId: v.defaultVaultId, by: v.profileName)
        editingIsNew = true
    }

    func edit(_ item: Item) { editing = item; editingIsNew = false }

    func save(_ item: Item) {
        if perform({ try $0.upsert(item) }) { show(editingIsNew ? "Élément créé" : "Modifications enregistrées") }
        editing = nil
    }

    func toggleFavorite(_ item: Item) { perform { try $0.setFavorite(item.id, !item.fav) } }
    func trash(_ item: Item) { if perform({ try $0.moveToTrash(item.id) }) { show("Élément mis à la corbeille") } }
    func restore(_ item: Item) { if perform({ try $0.restore(item.id) }) { show("Élément restauré") } }
    func archive(_ item: Item, _ on: Bool) { if perform({ try $0.setArchived(item.id, on) }) { show(on ? "Élément archivé" : "Élément sorti des archives") } }
    func purge(_ item: Item) { if perform({ try $0.purge(item.id) }) { show("Élément supprimé définitivement") } }

    @discardableResult
    private func perform(_ action: (Vault) throws -> Void) -> Bool {
        guard let v = vault else { return false }
        do { try action(v); refresh(); publishForAutoFill(); return true }
        catch { self.error = error.readable; refresh(); return false }
    }

    // MARK: Presse-papiers

    /// Copie ; une valeur secrète expire du presse-papiers après le délai choisi et n'est pas envoyée aux autres
    /// appareils Apple (presse-papiers universel).
    func copy(_ value: String, secret: Bool, what: String = "Copié") {
        var options: [UIPasteboard.OptionsKey: Any] = [.localOnly: secret]
        if secret && clipboardSeconds > 0 { options[.expirationDate] = Date().addingTimeInterval(TimeInterval(clipboardSeconds)) }
        UIPasteboard.general.setItems([["public.utf8-plain-text": value]], options: options)
        UIImpactFeedbackGenerator(style: .light).impactOccurred()
        show(secret && clipboardSeconds > 0 ? "\(what) · effacé dans \(clipboardSeconds) s" : what)
    }

    func show(_ message: String) {
        withAnimation(.spring(duration: 0.35)) { toast = message }
        let m = message
        DispatchQueue.main.asyncAfter(deadline: .now() + 2.4) { [weak self] in
            if self?.toast == m { withAnimation(.easeOut(duration: 0.25)) { self?.toast = nil } }
        }
    }

    // MARK: Remplissage automatique

    /// Version « asukey + remplissage » : copie chiffrée du coffre pour l'extension, et liste des sites et noms
    /// d'utilisateur proposés au-dessus du clavier (jamais les mots de passe, qui restent dans le coffre chiffré).
    func publishForAutoFill() {
        #if AUTOFILL
        if let url = vaultURL, let dest = AppGroup.cachedVault, let data = try? FileIO.read(url) {
            try? FileManager.default.createDirectory(at: dest.deletingLastPathComponent(), withIntermediateDirectories: true)
            try? data.write(to: dest, options: [.atomic, .completeFileProtection])
        }
        let identities: [ASPasswordCredentialIdentity] = items.compactMap { it in
            guard it.isActive, !it.field("password").isEmpty, !it.host.isEmpty else { return nil }
            let user = it.field("username").isEmpty ? it.field("email") : it.field("username")
            return ASPasswordCredentialIdentity(serviceIdentifier: ASCredentialServiceIdentifier(identifier: it.host, type: .domain), user: user, recordIdentifier: it.id)
        }
        Task.detached {
            let store = ASCredentialIdentityStore.shared
            guard await store.state().isEnabled else { return }
            try? await store.replaceCredentialIdentities(identities.map { $0 as any ASCredentialIdentity })
        }
        #endif
    }

    #if AUTOFILL
    func autoFillEnabled() async -> Bool { await ASCredentialIdentityStore.shared.state().isEnabled }
    #endif
}

/// Dernière version vue de chaque coffre, gardée dans les préférences de cet iPhone.
final class DefaultsSeenStore: VaultSeenStore {
    private let key = "vaultSeen"
    private let lock = NSLock()
    func get(_ vaultKey: String) -> Int64 {
        lock.lock(); defer { lock.unlock() }
        return (UserDefaults.standard.dictionary(forKey: key)?[vaultKey] as? NSNumber)?.int64Value ?? 0
    }
    func put(_ vaultKey: String, _ updated: Int64) {
        lock.lock(); defer { lock.unlock() }
        var d = UserDefaults.standard.dictionary(forKey: key) ?? [:]
        if updated > ((d[vaultKey] as? NSNumber)?.int64Value ?? 0) {
            d[vaultKey] = NSNumber(value: updated)
            UserDefaults.standard.set(d, forKey: key)
        }
    }
}

/// Emplacements des fichiers partagés sur cet iPhone.
final class DefaultsSharedLocations: SharedLocationStore {
    private let key = "sharedLocations"
    func get(_ vaultId: String) -> String? { UserDefaults.standard.dictionary(forKey: key)?[vaultId] as? String }
    func set(_ vaultId: String, _ path: String) {
        var d = UserDefaults.standard.dictionary(forKey: key) ?? [:]
        d[vaultId] = path
        UserDefaults.standard.set(d, forKey: key)
    }
}
