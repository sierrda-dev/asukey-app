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
        case .all: return L("Tous les éléments")
        case .favorites: return L("Favoris")
        case .archive: return L("Archives")
        case .trash: return L("Supprimés récemment")
        case .category(let c): return Theme.plural(c)
        case .vault: return L("Coffre")
        case .tag(let t): return t
        }
    }
}

/// État de l'application : coffre ouvert ou verrouillé, éléments, presse-papiers, verrouillage automatique et
/// synchronisation avec les autres appareils (même fichier que sur le PC, via OneDrive, pCloud, Dropbox ou iCloud Drive).
///
/// Hors ligne (fichier d'origine injoignable), le coffre s'ouvre depuis sa copie locale chiffrée, en lecture seule ;
/// asukey se reconnecte tout seul au fichier d'origine dès qu'il redevient lisible.
@MainActor
final class AppModel: ObservableObject {
    /// Un seul modèle : Siri peut lancer asukey sans fenêtre.
    static let shared = AppModel()

    enum Phase { case welcome, locked, unlocked }
    enum Waking { case rising, gliding }

    @Published private(set) var phase: Phase = .welcome
    /// Fin du premier démarrage : Suki rejoint la pilule de l'accueil.
    @Published var waking: Waking?
    /// Premier démarrage : le coffre est créé, Suki pose encore ses questions.
    @Published var guiding = false
    var wakeTask: Task<Void, Never>?
    @Published var sukiOpen: SukiAdvice?
    /// Le visage de la pilule de l'accueil, à l'écran : c'est là que Suki arrive. Pas publié : seul le départ du trajet le lit.
    var sukiLanding: CGRect?
    /// Pilule de Suki ouverte (`SukiPanel`), ce qu'on lui demande, et sa place sur l'accueil.
    @Published var sukiPage: SukiPage?
    @Published var sukiQuery = ""
    var sukiFrame = CGRect.zero
    /// Réglages à l'écran : Suki s'en va, et revient quand ils sont refermés.
    @Published var sukiAway = false {
        didSet { if sukiAway { sukiOpen = nil } }
    }
    /// La pilule de l'accueil est dans la liste affichée, et le haut de cette liste, sous la barre.
    var sukiShown = false
    var homeTop: CGFloat = 0
    enum TabID: Hashable { case home, items, sentinel, search }
    @Published var tab = TabID.home
    /// Écrans ouverts dans chaque onglet ; vidés au verrouillage. Le même chemin sert à une ou deux colonnes (`Columns`).
    @Published var paths: [TabID: [Route]] = [:]
    /// Assez de largeur pour la liste et la fiche côte à côte : iPad, iPhone Duo ouvert.
    @Published var split = false
    /// Gardée ici : plier l'appareil reconstruit l'écran de recherche.
    @Published var searchQuery = ""
    /// Pilule ouverte sous la barre du haut : une seule à la fois.
    @Published var openPill: OpenPill?
    /// Sélection de plusieurs éléments : sa pilule prend la place de Suki.
    @Published var selecting = false
    /// Verrouillé à la main : Face ID attend qu'on le demande, sinon le coffre se rouvrirait aussitôt.
    private(set) var lockedByHand = false
    @Published var toastSecret = false
    @Published private(set) var items: [Item] = []
    @Published var error: String?
    @Published var toast: String?
    /// « Annuler » dans le message court.
    private(set) var toastUndo: (() -> Void)?
    private var toastTask: Task<Void, Never>?
    @Published var editing: Item?
    @Published var editingIsNew = false
    /// Historique des versions affiché (fiche).
    @Published var versionsFor: Item?
    /// Changement de mot de passe pas à pas affiché.
    @Published var passwordChange: PasswordChangeRequest?
    /// Feuilles ouvertes depuis n'importe quel onglet (comme 1Password : réglages et générateur depuis le compte).
    @Published var showSettings = false
    @Published var showGenerator = false
    @Published var moving: Item?
    /// Valeur affichée en grand (caractères numérotés).
    @Published var largeType: LargeTypeValue?
    struct LargeTypeValue: Identifiable {
        let id = UUID()
        let label: String
        let value: String
    }
    /// Change à chaque modification du coffre.
    @Published private(set) var revision = 0
    /// Coffre ouvert depuis la copie locale : lecture seule jusqu'au retour du fichier d'origine.
    @Published private(set) var offline = false
    /// Une modification n'a pas pu être écrite dans le fichier : asukey réessaie à chaque synchronisation.
    @Published private(set) var pendingSave = false
    @Published private(set) var lastSync: Date?
    @Published private(set) var syncing = false
    /// Sentinelle : éléments dont le mot de passe apparaît dans une fuite connue (nil : pas encore vérifié).
    @Published var breached: Set<String>? { didSet { analyse() } }
    /// Rapport de la Sentinelle, recalculé quand le coffre change et non à chaque affichage.
    @Published private(set) var sentinel = SentinelReport()
    /// En un mot, ce que la Sentinelle signale sur un élément : pour les listes.
    private(set) var issues: [String: ListIssue] = [:]
    @Published private(set) var copied: CopiedMark?
    private var copiedTask: Task<Void, Never>?
    /// Éléments à changer (fuite, réutilisé, faible), et ceux qui expirent bientôt.
    private(set) var alertIds = Set<String>()
    private(set) var expiringIds = Set<String>()
    @Published private(set) var breachStatus: String?

    private(set) var vault: Vault?
    private(set) var vaultURL: URL?
    private var timer: Timer?
    private var backgroundSince: Date?
    /// Hors ligne : dernière tentative de reconnexion automatique (une toutes les 30 secondes, pas toutes les 5).
    private var lastReconnect = Date.distantPast

    // Réglages (sur cet iPhone, hors du coffre).
    @Published var biometryEnabled: Bool { didSet { UserDefaults.standard.set(biometryEnabled, forKey: "faceID") } }
    /// Minutes en arrière-plan avant le verrouillage (0 : dès que l'app est quittée, -1 : jamais).
    @Published var autoLockMinutes: Int { didSet { UserDefaults.standard.set(autoLockMinutes, forKey: "autoLockMinutes") } }
    /// Secondes avant l'effacement d'un secret copié (0 : jamais).
    @Published var clipboardSeconds: Int { didSet { UserDefaults.standard.set(clipboardSeconds, forKey: "clipboardSeconds") } }
    /// Vérification des fuites (Have I Been Pwned, k-anonymat), désactivée par défaut comme sous Windows.
    @Published var breachCheck: Bool {
        didSet {
            UserDefaults.standard.set(breachCheck, forKey: "breachCheck")
            if breachCheck { Task { await checkBreaches() } } else { breached = nil; breachStatus = nil }
        }
    }
    @AppStorage("lockPhoto") var lockPhoto = ""
    /// Champs épinglés à l'accueil (« idÉlément|clé ») et éléments ouverts récemment : identifiants seulement, jamais
    /// de valeur, gardés sur cet iPhone.
    @Published private(set) var pinned: [String] { didSet { UserDefaults.standard.set(pinned, forKey: "pinnedFields") } }
    /// Favoris rangés à la main sur l'accueil : des identifiants tirés au hasard, comme ci-dessus.
    @Published private(set) var favoriteOrder: [String] { didSet { UserDefaults.standard.set(favoriteOrder, forKey: "favoriteOrder") } }
    @Published private(set) var recent: [String] { didSet { UserDefaults.standard.set(recent, forKey: "recentItems") } }
    /// Nombre d'ouvertures par élément (« Fréquemment utilisé »), sur cet iPhone.
    @Published private(set) var usage: [String: Int] { didSet { UserDefaults.standard.set(usage, forKey: "itemUsage") } }
    @AppStorage("generator") private var generatorJSON = ""

    // 0.3.0 : équité avec Windows 0.3.0.
    /// L'écran est enregistré, diffusé ou recopié (AirPlay, câble) : aucun secret ne peut s'afficher, copier fonctionne toujours.
    @Published private(set) var screenCaptured = false
    var hidesSecrets: Bool { screenCaptured }
    /// Sauvegarde automatique quotidienne sur cet iPhone (dossier « Sauvegardes » de l'app, visible dans Fichiers).
    @Published var autoBackup: Bool { didSet { UserDefaults.standard.set(autoBackup, forKey: "autoBackup") } }
    /// Rappels d'échéance (cartes, pièces d'identité, documents) : notifications locales, sans détail sur l'écran verrouillé.
    @Published var expiryReminders: Bool { didSet { UserDefaults.standard.set(expiryReminders, forKey: "expiryReminders"); scheduleExpiryReminders() } }
    /// Dossier synchronisé autorisé (coffres partagés, pièces jointes) : nom affiché.
    @Published var folderName: String? = FolderAccess.name
    /// Action rapide de l'icône d'accueil en attente du déverrouillage.
    @Published var pendingQuickAction: String?
    @Published var showProfile = false
    /// Action rapide « Rechercher » : MainView ouvre l'onglet Recherche.
    @Published var searchRequested = false

    init() {
        let d = UserDefaults.standard
        biometryEnabled = d.object(forKey: "faceID") as? Bool ?? true
        autoLockMinutes = d.object(forKey: "autoLockMinutes") as? Int ?? 5
        clipboardSeconds = d.object(forKey: "clipboardSeconds") as? Int ?? 60
        breachCheck = d.bool(forKey: "breachCheck")
        pinned = d.stringArray(forKey: "pinnedFields") ?? []
        favoriteOrder = d.stringArray(forKey: "favoriteOrder") ?? []
        recent = d.stringArray(forKey: "recentItems") ?? []
        usage = d.dictionary(forKey: "itemUsage") as? [String: Int] ?? [:]
        autoBackup = d.object(forKey: "autoBackup") as? Bool ?? true
        expiryReminders = d.bool(forKey: "expiryReminders")
        _ = FolderAccess.resolve()   // avant toute ouverture : coffres partagés et pièces jointes du dossier
        CoordinatedIO.install()
        Vault.seenStore = DefaultsSeenStore()
        Vault.sharedLocations = DefaultsSharedLocations()
        Vault.deviceName = UIDevice.current.model   // « iPhone » ou « iPad » dans le journal d'activité
        if VaultLocation.isSet { vaultURL = VaultLocation.resolve(); phase = .locked }
        NotificationCenter.default.addObserver(forName: UIScreen.capturedDidChangeNotification, object: nil, queue: .main) { [weak self] _ in
            Task { @MainActor in self?.updateCaptured() }
        }
    }

    var vaultName: String { VaultLocation.name }

    var generator: GeneratorOptions {
        get { (try? JSONDecoder().decode(GeneratorOptions.self, from: Data(generatorJSON.utf8))) ?? GeneratorOptions() }
        set { generatorJSON = (try? String(data: JSONEncoder().encode(newValue), encoding: .utf8) ?? "") ?? "" }
    }

    // MARK: Choix du coffre

    /// Coffre choisi dans Fichiers en cours de téléchargement (pCloud, OneDrive…).
    @Published private(set) var importing = false

    /// Coffre existant choisi dans l'app Fichiers. Le fichier est d'abord lu (ce qui demande au service de le
    /// télécharger s'il ne l'est pas encore) et vérifié, puis asukey garde un signet pour le rouvrir.
    func choose(existing url: URL) async {
        if await prepare(url) { phase = .locked }
    }

    /// Lit, vérifie et retient le fichier choisi, sans changer d'écran : l'accueil demande ensuite le mot de passe.
    func prepare(_ url: URL) async -> Bool {
        _ = url.startAccessingSecurityScopedResource()
        importing = true
        defer { importing = false }
        let read = await Task.detached(priority: .userInitiated) { () -> Result<Data, Error> in
            Result { try CoordinatedIO.read(url) }
        }.value
        let data: Data
        switch read {
        case .success(let d): data = d
        case .failure(let e):
            error = L("asukey ne peut pas lire ce fichier : \(e.readable)\n\nOuvre l'app pCloud (ou OneDrive…), vérifie que tu es connecté, rends le fichier disponible hors ligne si l'option existe, puis réessaie.")
            return false
        }
        guard (try? VaultFile.parse(data)) != nil else {
            error = L("« \(url.lastPathComponent) » n'est pas un coffre asukey (fichier .vault créé par asukey sur Windows, Mac, iPhone ou iPad).")
            return false
        }
        do {
            try VaultLocation.remember(url)
        } catch {
            self.error = L("asukey ne peut pas garder l'accès à ce fichier : \(error.readable)\n\nDans l'app pCloud, rends le fichier (ou son dossier) disponible hors ligne, puis choisis-le de nouveau.")
            return false
        }
        vaultURL = url
        lockPhoto = ""
        Keychain.removeDataKey()
        LocalCache.store(data)   // copie hors ligne dès maintenant
        return true
    }

    #if CAPTURES
    func showLockForCaptures() { phase = .locked }
    #endif

    /// Nouveau coffre, rangé dans « Sur mon iPhone › asukey » (déplaçable ensuite vers OneDrive avec Fichiers).
    /// Il s'affiche à la fin des questions de l'accueil (`finishGuide`), qui propose aussi Face ID.
    func create(password: String, firstName: String, photo: String?) async throws {
        let docs = FileManager.default.urls(for: .documentDirectory, in: .userDomainMask)[0]
        var url = docs.appendingPathComponent("asukey.vault")
        var n = 2
        while FileManager.default.fileExists(atPath: url.path) { url = docs.appendingPathComponent("asukey \(n).vault"); n += 1 }
        let v = try await Vault.create(url: url, password: password, firstName: firstName)
        if let photo { try v.setProfile(firstName: firstName, lastName: "", photo: photo) }
        try VaultLocation.remember(url)
        vaultURL = url
        LocalCache.remove()
        Keychain.removeDataKey()
        guiding = true
        opened(v, offline: false)
    }

    /// Coffre d'un autre appareil, choisi puis ouvert pendant l'accueil.
    func adopt(password: String, secretKey: String?) async throws {
        guiding = true
        do { try await unlock(password: password, secretKey: secretKey) } catch { guiding = false; throw error }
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

    /// Identifiant de la clé secrète du coffre (lu dans le fichier d'origine, ou dans la copie locale hors ligne).
    /// La copie locale passe en premier : elle est sur l'iPhone, sa lecture n'attend jamais le réseau.
    private func secretKeyId() -> String? {
        if LocalCache.exists, let id = Vault.secretKeyId(of: LocalCache.url) { return id }
        guard let url = vaultURL else { return nil }
        return Vault.secretKeyId(of: url)
    }

    func needsSecretKey() -> Bool {
        guard let id = secretKeyId() else { return false }
        return Keychain.secretKey(id: id) == nil
    }

    /// Face ID (ou Touch ID) en cours, jusqu'à l'ouverture du coffre : iOS montre déjà sa demande, l'écran verrouillé ne la double pas.
    @Published var scanning = false

    var canUseBiometry: Bool {
        #if CAPTURES
        if Captures.faceID { return true }
        #endif
        return biometryEnabled && Keychain.biometryAvailable && Keychain.hasDataKey
    }

    func unlock(password: String, secretKey: String?) async throws {
        guard let url = vaultURL else { throw VaultError("MISSING", L("Fichier du coffre introuvable : choisis-le de nouveau")) }
        var sk = secretKey?.trimmingCharacters(in: .whitespaces)
        let skId = secretKeyId()
        if sk?.isEmpty ?? true, let skId { sk = Keychain.secretKey(id: skId) }
        let v: Vault
        var fromCache = false
        do { v = try await Vault.open(url: url, password: password, secretKey: sk) }
        catch let e as VaultRollbackError {
            guard await confirmOlder(e) else { throw VaultError("ROLLBACK", L("Ancienne version du coffre : non ouverte.")) }
            v = try await Vault.open(url: url, password: password, secretKey: sk, allowOlder: true)
        } catch let e as VaultError {
            throw e   // mot de passe incorrect, fichier illisible… : la copie locale ne changerait rien
        } catch {
            // Fichier d'origine injoignable (hors ligne, pas encore téléchargé) : copie locale, en lecture seule.
            guard LocalCache.exists else { throw unreachable(error) }
            v = try await Vault.open(url: LocalCache.url, password: password, secretKey: sk, allowOlder: true)
            fromCache = true
        }
        if let sk, !sk.isEmpty, let skId { Keychain.storeSecretKey(sk, id: skId) }
        if biometryEnabled && Keychain.biometryAvailable { Keychain.storeDataKey(v.dataKeyForKeychain) }
        opened(v, offline: fromCache)
    }

    var hasRecovery: Bool {
        guard let url = vaultURL else { return false }
        return Vault.hasRecovery(at: url) || LocalCache.exists && Vault.hasRecovery(at: LocalCache.url)
    }

    /// Kit d'urgence : ouvre le coffre avec sa clé de récupération et pose le nouveau mot de passe maître. Il faut le vrai fichier,
    /// pas la copie hors ligne : le nouveau mot de passe doit y être écrit.
    func recover(code: String, newPassword: String, secretKey: String?, dropSecretKey: Bool, welcome: Bool) async throws {
        guard phase != .unlocked, let url = vaultURL else { throw VaultError("MISSING", L("Fichier du coffre introuvable : choisis-le de nouveau")) }
        let start = phase, skId = secretKeyId()
        var sk = secretKey?.trimmingCharacters(in: .whitespaces)
        if sk?.isEmpty ?? true, let skId { sk = Keychain.secretKey(id: skId) }
        func attempt(_ allowOlder: Bool) async throws -> Vault {
            try await Vault.recover(url: url, code: code, newPassword: newPassword, secretKey: sk, dropSecretKey: dropSecretKey, allowOlder: allowOlder)
        }
        let v: Vault
        do { v = try await attempt(false) }
        catch is VaultRollbackError {
            // La question « ouvrir quand même ? » ne peut pas s'afficher au-dessus de la feuille.
            throw VaultError("ROLLBACK", L("Ce fichier est plus ancien que la dernière version vue ici. Remets la version récente depuis ton service (OneDrive, pCloud…), puis réessaie."))
        } catch let e as VaultError { throw e }
        catch { throw unreachable(error) }
        guard phase == start, vaultURL == url else { return }
        if !dropSecretKey, let sk, let skId { Keychain.storeSecretKey(sk, id: skId) }
        if biometryEnabled && Keychain.biometryAvailable { Keychain.storeDataKey(v.dataKeyForKeychain) }
        if welcome { guiding = true }
        opened(v, offline: false)
        if welcome { finishGuide() }
        show(L("Accès rétabli. Ta clé de récupération reste valable."))
    }

    /// Vérifie l'actuel, puis pose le nouveau sur le même coffre ; les calculs se font en arrière-plan.
    func changeMasterPassword(current: String, to password: String, typedSecretKey: String) async throws {
        guard let v = vault else { return }
        guard !offline else { throw VaultError("OFFLINE", L("Hors ligne : réessaie quand le fichier du coffre sera de nouveau là.")) }
        let id = v.secretKeyId, kept = id.flatMap { Keychain.secretKey(id: $0) }
        let typed = typedSecretKey.trimmingCharacters(in: .whitespaces)
        let sk = kept ?? (typed.isEmpty ? nil : typed)
        let check = v.passwordCheck
        guard try await check.verify(current, secretKey: sk) else { throw VaultError("PASSWORD", L("Mot de passe actuel incorrect.")) }
        let key = try await MasterKey.prepare(password)
        guard vault === v else { throw VaultError("LOCKED", L("Le coffre a été verrouillé avant la fin : le mot de passe maître n'a pas changé.")) }
        if (try? v.syncFromDisk()) == true { refresh() }
        guard v.passwordCheck == check else { throw VaultError("CHANGED", L("Le mot de passe maître vient de changer sur un autre appareil. Réessaie.")) }
        do { try v.changeMasterPassword(key, secretKey: sk) } catch { refresh(); rearmConflict(v); throw error }
        if kept == nil, let id, let sk { Keychain.storeSecretKey(sk, id: id) }
        refresh(); updateCache()
        show(L("Mot de passe maître changé"))
    }

    func unlockWithBiometry() async {
        guard !scanning, let url = vaultURL else { return }
        scanning = true
        defer { scanning = false }
        guard let key = await Keychain.dataKey(reason: L("Déverrouiller asukey")) else { return }
        do {
            opened(try await Self.open(url, key), offline: false)
        } catch let e as VaultRollbackError {
            if await confirmOlder(e), let v = try? await Self.open(url, key, allowOlder: true) { opened(v, offline: false) }
        } catch let e as VaultError where e.code == "PASSWORD" || e.code == "FORMAT" {
            Keychain.removeDataKey()
            error = L("\(Keychain.biometryName) n'a pas pu ouvrir le coffre (mot de passe maître changé ?) : saisis ton mot de passe maître.")
        } catch {
            if LocalCache.exists, let v = try? await Self.open(LocalCache.url, key, allowOlder: true) {
                opened(v, offline: true)
            } else {
                self.error = unreachable(error).readable
            }
        }
    }

    /// Ouverture avec la clé des données, hors du fil principal (la lecture peut attendre OneDrive ou pCloud).
    private nonisolated static func open(_ url: URL, _ key: [UInt8], allowOlder: Bool = false) async throws -> Vault {
        try await Task.detached(priority: .userInitiated) { try Vault.open(url: url, dataKey: key, allowOlder: allowOlder) }.value
    }

    private func unreachable(_ error: Error) -> VaultError {
        VaultError("UNREACHABLE", L("Impossible de lire le coffre : \(error.readable)\n\nVérifie que tu es connecté à Internet et que l'app de ton service (OneDrive, pCloud…) est connectée, puis réessaie."))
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
        let message = L("Le fichier date du \(when(e.fileUpdated)), alors que cet appareil a déjà ouvert une version plus récente (du \(when(e.lastSeen))).\n\nSi tu n'as pas restauré toi-même une ancienne copie, n'ouvre pas ce fichier : regarde l'historique des versions de ton dossier synchronisé pour retrouver la plus récente.")
        return await withCheckedContinuation { cont in
            olderPrompt = OlderPrompt(message: message) { cont.resume(returning: $0) }
        }
    }

    private func opened(_ v: Vault, offline: Bool) {
        let reopened = phase == .unlocked   // retour de la connexion : l'écran en cours reste affiché
        vault = v
        self.offline = offline
        pendingSave = false
        lockPhoto = v.profilePhoto ?? ""
        refresh()
        lockedByHand = false
        phase = .unlocked
        startTimer()
        if offline {
            show(L("Hors ligne : coffre ouvert en lecture seule"))
        } else {
            lastSync = Date()
            updateCache()
            spreadVaultColors()
        }
        publishForAutoFill()
        adoptPasskeys()
        if breachCheck { Task { await checkBreaches() } }
        backupIfDue()
        scheduleExpiryReminders()
        runPendingQuickAction()
    }

    func lock(byHand: Bool = false) {
        guard phase == .unlocked else { return }
        lockedByHand = byHand
        // Dernière tentative pour une modification restée en mémoire.
        if let v = vault, !offline, v.hasPendingWrite {
            do { try v.save(); updateCache() }
            catch { self.error = L("Tes dernières modifications n'ont pas pu être enregistrées avant le verrouillage. ") + SaveErrors.explain(error, url: v.url) }
        }
        travelPrompt = false
        blockedPrompt = false
        travelAsked = false
        timer?.invalidate(); timer = nil
        vault = nil
        items = []
        analyse()
        editing = nil
        versionsFor = nil
        passwordChange = nil
        moving = nil
        largeType = nil
        showSettings = false
        showGenerator = false
        openPill = nil
        selecting = false
        tab = .home
        paths = [:]
        searchQuery = ""
        breached = nil
        offline = false
        pendingSave = false
        showProfile = false
        cancelWake()
        sukiPage = nil
        sukiAway = false
        sukiQuery = ""
        sukiOpen = nil
        dismissToast()
        copiedTask?.cancel(); copied = nil
        Strength.clearCache()
        phase = .locked
    }

    /// Referme les feuilles et les pilules, pour montrer ce qui vient d'être demandé. Une saisie en cours reste ouverte.
    func closeSheets() {
        versionsFor = nil; passwordChange = nil; moving = nil; largeType = nil
        showSettings = false; showGenerator = false; showProfile = false
        openPill = nil; sukiPage = nil; selecting = false
    }

    /// Désactivation de Face ID dans les réglages : la clé est retirée du trousseau.
    func setBiometry(_ on: Bool) {
        biometryEnabled = on
        if !on { Keychain.removeDataKey() }
        else if let v = vault, Keychain.biometryAvailable { Keychain.storeDataKey(v.dataKeyForKeychain) }
    }

    // MARK: Cycle de vie

    func didEnterBackground() { backgroundSince = Date() }

    /// Écran enregistré, diffusé ou recopié sur un autre écran.
    func updateCaptured() {
        screenCaptured = UIApplication.shared.connectedScenes.contains { ($0 as? UIWindowScene)?.screen.isCaptured == true }
    }

    func didBecomeActive() {
        updateCaptured()
        if let since = backgroundSince, phase == .unlocked, autoLockMinutes >= 0, Date().timeIntervalSince(since) >= Double(autoLockMinutes * 60) {
            lock()
        }
        backgroundSince = nil
        lastReconnect = .distantPast   // de retour dans l'app : nouvelle tentative tout de suite si hors ligne
        if phase == .unlocked { adoptPasskeys(); Task { await sync(quiet: true, fetch: true) } }
    }

    private func startTimer() {
        timer?.invalidate()
        timer = Timer.scheduledTimer(withTimeInterval: 5, repeats: true) { [weak self] _ in
            Task { @MainActor in await self?.sync(quiet: true, fetch: false) }
        }
    }

    // MARK: Synchronisation

    /// Fusionne les changements faits sur un autre appareil : toutes les 5 secondes (fichier déjà sur l'iPhone), et en
    /// demandant au service (OneDrive, pCloud…) la dernière version au retour dans l'app et en tirant la liste.
    func sync(quiet: Bool, fetch: Bool) async {
        guard phase == .unlocked, vault != nil, !syncing else { return }
        if offline { await reconnect(quiet: quiet); return }
        guard let url = vaultURL else { return }
        syncing = true
        defer { syncing = false }
        if fetch {
            // Lecture coordonnée hors du fil principal : le service télécharge la dernière version du fichier.
            let reachable = await Task.detached(priority: .userInitiated) { (try? CoordinatedIO.read(url)) != nil }.value
            if !reachable {
                if !quiet { error = L("Fichier du coffre injoignable pour le moment : vérifie ta connexion et l'app de ton service (OneDrive, pCloud…).") }
                return
            }
        }
        guard phase == .unlocked, let v = vault else { return }   // verrouillé pendant le téléchargement
        if !quiet { travelAsked = false }
        do {
            var changed = false
            if v.hasPendingWrite {
                do { try v.save(); pendingSave = false; changed = true; adoptPasskeys() }
                catch {
                    pendingSave = v.hasPendingWrite
                    if askTravel(v) { return }
                    throw error
                }
            }
            if try v.syncFromDisk() {
                refresh(); publishForAutoFill()
                show(L("Coffre mis à jour depuis un autre appareil"))
                changed = true
            } else if !quiet { show(L("Coffre à jour")) }
            askTravel(v)
            lastSync = Date()
            if changed { updateCache(); spreadVaultColors() }
        } catch {
            if !quiet { self.error = L("Synchronisation impossible : \(error.readable)") }
        }
    }

    /// Mode voyage changé sur un autre appareil : l'utilisateur choisit l'état à garder.
    @Published var travelPrompt = false
    /// Fichier du coffre durablement illisible alors qu'une modification attend.
    @Published var blockedPrompt = false
    private var travelAsked = false

    @discardableResult
    private func askTravel(_ v: Vault) -> Bool {
        guard v.travelConflict || v.writeBlocked else { travelAsked = false; return false }
        guard !travelAsked else { return false }
        travelAsked = true
        error = nil
        if v.travelConflict { travelPrompt = true } else { blockedPrompt = true }
        return true
    }

    /// Une écriture refusée hors de `perform` repose la question à la prochaine synchronisation.
    func rearmConflict(_ v: Vault) { if v.travelConflict || v.writeBlocked { travelAsked = false } }

    func setAsideAndSave() {
        blockedPrompt = false
        travelAsked = false
        let folder = FileManager.default.urls(for: .documentDirectory, in: .userDomainMask)[0].appendingPathComponent("Mis de côté")
        perform(L("C'est enregistré")) { v in try v.setAsideAndSave(folder: folder) }
    }

    func resolveTravel(adopt: Bool) {
        travelPrompt = false
        travelAsked = false
        perform(adopt ? L("État de l'autre appareil repris") : L("État de cet appareil gardé")) { v in
            if adopt { try v.adoptDisk() } else { try v.keepOverTravelConflict() }
        }
    }

    /// Hors ligne : rouvre le fichier d'origine dès qu'il est de nouveau lisible (même clé, sans Face ID).
    private func reconnect(quiet: Bool) async {
        guard let url = vaultURL, let key = vault?.dataKeyForKeychain, !syncing else { return }
        if quiet && Date().timeIntervalSince(lastReconnect) < 30 { return }
        lastReconnect = Date()
        syncing = true
        defer { syncing = false }
        do {
            let v = try await Self.open(url, key)
            guard phase == .unlocked, offline else { return }
            opened(v, offline: false)
            show(L("Connexion retrouvée : coffre à jour"))
        } catch is VaultRollbackError {
            if !quiet { error = L("Le fichier du coffre est une version plus ancienne que ta copie : asukey reste en lecture seule. Verrouille puis déverrouille pour choisir.") }
        } catch {
            if !quiet { self.error = L("Toujours hors ligne : \(error.readable)") }
        }
    }

    private func updateCache() {
        guard let url = vaultURL else { return }
        Task { await LocalCache.update(from: url) }
    }

    func refresh() { items = vault?.items ?? []; revision += 1; analyse() }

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
            // Sans tenir compte des accents ni de la casse, chaque mot cherché séparément (comme Windows 0.3.1).
            let words = SearchText.words(q)
            list = list.filter { SearchText.matches(SearchText.haystack($0), words: words) }
        }
        return list.sorted { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending }
    }

    func count(_ f: Filter) -> Int { list(for: f).count }

    var tags: [String] { Array(Set(items.filter { $0.isActive }.flatMap { $0.tags })).sorted() }

    func item(_ id: String) -> Item? { items.first { $0.id == id } }

    func vaultRef(_ id: String) -> Vault.VaultRef? { vault?.vaults.first { $0.id == id } }

    /// Faux hors ligne (lecture seule) et pour un coffre partagé en lecture seule.
    func canEdit(_ item: Item) -> Bool { !offline && (vault?.canEdit(item.vaultId) ?? false) }

    var canCreate: Bool { !offline && vault != nil }

    // MARK: Modifications

    func newItem(_ c: Category) {
        guard let v = vault, canCreate else { return }
        editing = Item.new(category: c, vaultId: v.defaultVaultId, by: v.profileName)
        editingIsNew = true
    }

    func edit(_ item: Item) { guard canEdit(item) else { return }; editing = item; editingIsNew = false }

    /// Copie d'un élément (« … (copie) »), sans son historique ni ses pièces jointes et passkeys.
    func duplicate(_ item: Item) {
        guard canEdit(item) else { return }
        var copy = item.duplicate(title: L("\(item.title) (copie)"))
        copy.json["fav"] = .bool(false)
        copy.json["updated"] = copy.json["created"]
        perform(L("Élément dupliqué")) { try $0.upsert(copy) }
    }

    /// Coffres où l'élément peut aller (modifiables, autres que le sien).
    func destinations(for item: Item) -> [Vault.VaultRef] {
        guard let v = vault else { return [] }
        return v.vaults.filter { $0.id != item.vaultId && v.canEdit($0.id) }
    }

    func move(_ item: Item, to vaultId: String) {
        var it = item
        it.vaultId = vaultId
        perform(L("Élément déplacé vers « \(vaultRef(vaultId)?.name ?? L("Coffre")) »")) { v in try v.batch { try v.upsert(it) } }
    }

    // MARK: Accueil : champs épinglés et éléments récents

    func pinKey(_ itemId: String, _ field: String) -> String { "\(itemId)|\(field)" }
    func isPinned(_ itemId: String, _ field: String) -> Bool { pinned.contains(pinKey(itemId, field)) }

    func togglePin(_ itemId: String, _ field: String) {
        let k = pinKey(itemId, field)
        if let i = pinned.firstIndex(of: k) { pinned.remove(at: i); show(L("Retiré de l'accueil")) }
        else { pinned.append(k); show(L("Épinglé à l'accueil")) }
    }

    /// Les champs affichés dans leur nouvel ordre ; ceux d'un élément archivé ou d'un coffre absent gardent leur place.
    func movePinned(from: IndexSet, to: Int) {
        var shown = pinnedFields.map(\.key), keys = pinned
        shown.move(fromOffsets: from, toOffset: to)
        HomeLayout.arrange(&keys, shown)
        pinned = keys
    }

    struct PinnedField: Identifiable {
        let key: String
        let item: Item
        let field: String
        let label: String
        let secret: Bool
        var id: String { key }
    }

    /// Champs épinglés encore valables (élément actif, champ non vide).
    var pinnedFields: [PinnedField] {
        pinned.compactMap { k in
            let parts = k.split(separator: "|", maxSplits: 1).map(String.init)
            guard parts.count == 2, let it = item(parts[0]), it.isActive else { return nil }
            if let f = it.category.fields.first(where: { $0.key == parts[1] }), !it.field(f.key).isEmpty {
                return PinnedField(key: k, item: it, field: f.key, label: f.key == "totp" ? L("Code 2FA") : f.label, secret: f.secret || f.key == "totp")
            }
            if let c = it.custom.first(where: { $0.id == parts[1] }), !c.value.isEmpty {
                return PinnedField(key: k, item: it, field: c.id, label: c.label.isEmpty ? L("champ") : c.label, secret: c.isSecret)
            }
            return nil
        }
    }

    /// Valeur d'un champ (champ de la catégorie ou champ personnalisé).
    func value(_ item: Item, _ field: String) -> String {
        let v = item.field(field)
        return v.isEmpty ? (item.custom.first { $0.id == field }?.value ?? "") : v
    }

    func viewed(_ item: Item) {
        var r = recent.filter { $0 != item.id }
        r.insert(item.id, at: 0)
        recent = Array(r.prefix(200))
        var u = usage
        u[item.id, default: 0] += 1
        if u.count > 300 { u = Dictionary(uniqueKeysWithValues: u.sorted { $0.value > $1.value }.prefix(200).map { ($0.key, $0.value) }) }
        usage = u
    }

    /// Éléments ouverts au moins deux fois, les plus utilisés d'abord.
    var frequentItems: [Item] {
        usage.filter { $0.value >= 2 }.sorted { $0.value > $1.value }.compactMap { item($0.key) }.filter { $0.isActive }
    }

    var recentItems: [Item] { Array(recent.lazy.compactMap { self.item($0) }.filter(\.isActive).prefix(12)) }

    /// Ce qui a été ouvert sur cet appareil, pour les tris « Fréquemment utilisé » et « Récemment utilisé ».
    var seen: HomeLayout {
        var h = HomeLayout()
        h.recentItems = recent; h.usage = usage; h.favoriteOrder = favoriteOrder
        return h
    }

    /// Favoris dans l'ordre choisi sur l'accueil, puis par nom.
    var homeFavorites: [Item] { seen.items(.favorites, items, most: .max) }

    /// Met `id` à la place de `target`, sur l'accueil.
    func moveFavorite(_ id: String, onto target: String) {
        var ids = homeFavorites.map(\.id)
        guard Self.move(&ids, id, onto: target) else { return }
        withAnimation(Motion.move) { favoriteOrder = ids }
    }

    func movePin(_ key: String, onto target: String) {
        var keys = pinned
        guard Self.move(&keys, key, onto: target) else { return }
        withAnimation(Motion.move) { pinned = keys }
    }

    func moveFavorites(from: IndexSet, to: Int) {
        var ids = homeFavorites.map(\.id)
        ids.move(fromOffsets: from, toOffset: to)
        favoriteOrder = ids
    }

    private static func move(_ list: inout [String], _ value: String, onto target: String) -> Bool {
        guard value != target, let from = list.firstIndex(of: value), let to = list.firstIndex(of: target) else { return false }
        list.remove(at: from)
        list.insert(value, at: to)
        return true
    }

    func meets(_ it: Item, _ need: ListNeed) -> Bool {
        switch need {
        case .passkey: return !it.passkeys.isEmpty
        case .totp: return !SukiAsk.totp(of: it).isEmpty
        case .change: return it.isActive && (it.pendingPassword != nil || alertIds.contains(it.id))
        }
    }

    /// Efface les éléments consultés récemment, sur cet iPhone seulement.
    func clearRecentItems() { recent = [] }

    /// Enregistre et ferme l'éditeur. En cas d'échec, il reste ouvert avec la saisie, et la raison lui revient.
    func save(_ item: Item) -> String? {
        if perform(editingIsNew ? L("Élément créé") : L("Modifications enregistrées"), { v in try v.batch { try v.upsert(item) } }) { editing = nil; return nil }
        let why = error
        error = nil   // l'alerte de l'app ne peut pas s'afficher sous la feuille
        return why ?? L("Cet élément n'a pas pu être enregistré.")
    }

    func toggleFavorite(_ item: Item) { perform(nil) { try $0.setFavorite(item.id, !item.fav) } }
    func trash(_ item: Item) {
        let id = item.id
        performUndoable(L("Élément mis à la corbeille"), undo: { [weak self] in self?.perform(L("Élément restauré")) { try $0.restore(id) } }) { try $0.moveToTrash(id) }
    }
    func restore(_ item: Item) { perform(L("Élément restauré")) { try $0.restore(item.id) } }
    func archive(_ item: Item, _ on: Bool) {
        let id = item.id
        performUndoable(on ? L("Élément archivé") : L("Élément sorti des archives"), undo: { [weak self] in
            self?.perform(on ? L("Élément sorti des archives") : L("Élément archivé")) { try $0.setArchived(id, !on) }
        }) { try $0.setArchived(id, on) }
    }
    func purge(_ item: Item) { perform(L("Élément supprimé définitivement")) { try $0.purge(item.id) } }
    @discardableResult
    func restoreVersion(_ item: Item, index: Int) -> Bool { perform(L("Version remise")) { try $0.restoreVersion(item.id, index: index) } }

    /// Applique une modification et l'enregistre ; `message` est affiché une fois le fichier écrit.
    @discardableResult
    func perform(_ message: String?, _ action: (Vault) throws -> Void) -> Bool { perform(message, undo: nil, action) }

    private func performUndoable(_ message: String, undo: @escaping () -> Void, _ action: (Vault) throws -> Void) { perform(message, undo: undo, action) }

    @discardableResult
    private func perform(_ message: String?, undo: (() -> Void)?, _ action: (Vault) throws -> Void) -> Bool {
        guard let v = vault else { return false }
        guard !offline else { error = L("Hors ligne : le coffre est en lecture seule jusqu'au retour du fichier d'origine."); return false }
        do {
            let waiting = try v.apply { try action(v) }
            pendingSave = v.hasPendingWrite
            refresh(); publishForAutoFill()
            if waiting {
                // La modification est faite en mémoire mais le fichier n'a pas pu être écrit : nouvel essai à chaque
                // synchronisation (5 secondes), et au verrouillage.
                show(L("Pas encore enregistré : asukey réessaie…"))
                if v.travelConflict || v.writeBlocked { travelAsked = false; askTravel(v) }
                return true
            }
            updateCache()
            lastSync = Date()
            if let message { show(message, undo: undo) }
            return true
        } catch {
            pendingSave = v.hasPendingWrite
            self.error = error.readable
            refresh()
            if v.travelConflict { travelAsked = false }
            askTravel(v)
            return false
        }
    }

    // MARK: Sentinelle

    private func analyse() {
        var r = Sentinel.analyse(items)
        if let b = breached { r.breached = items.filter { $0.isActive && b.contains($0.id) } }
        sentinel = r
        alertIds = Set((r.breached + r.reused + r.weak).map(\.id))
        // La raison la plus grave gagne : la dernière écrite.
        var words: [String: ListIssue] = [:]
        for (list, word, color) in [(r.expiring, L("Expire bientôt"), Theme.warn), (r.insecure, L("À corriger"), Theme.warn), (r.weak, L("Faible"), Theme.alert),
                                    (r.reused, L("Réutilisé"), Theme.alert), (r.breached, L("Fuite"), Theme.alert)] {
            for it in list { words[it.id] = ListIssue(word: word, color: color) }
        }
        issues = words
        expiringIds = Set(r.expiring.map(\.id))
        // Un conseil ouvert suit le coffre.
        if let open = sukiOpen {
            let now = sukiAdvice
            if now != open || now.mood != open.mood { sukiOpen = now }
        }
    }

    func checkBreaches() async {
        guard breachCheck, phase == .unlocked else { return }
        breachStatus = L("Vérification…")
        do {
            breached = try await Pwned.check(items)
            breachStatus = nil
        } catch {
            breachStatus = L("Service indisponible : \(error.readable)")
        }
    }

    // MARK: Presse-papiers

    /// Copie ; une valeur secrète expire du presse-papiers après le délai choisi et n'est pas envoyée aux autres
    /// appareils Apple (presse-papiers universel).
    /// `mark` : champ copié (`pinKey`), dont la ligne montre la coche.
    func copy(_ value: String, secret: Bool, what: String = L("Copié"), mark: String? = nil) {
        var options: [UIPasteboard.OptionsKey: Any] = [.localOnly: secret]
        if secret && clipboardSeconds > 0 { options[.expirationDate] = Date().addingTimeInterval(TimeInterval(clipboardSeconds)) }
        UIPasteboard.general.setItems([["public.utf8-plain-text": value]], options: options)
        UIImpactFeedbackGenerator(style: .light).impactOccurred()
        show(secret && clipboardSeconds > 0 ? L("\(what) · effacé dans \(clipboardSeconds) s") : what)
        toastSecret = secret
        guard let mark else { return }
        let seconds = secret ? clipboardSeconds : 0, now = CopiedMark(key: mark, seconds: seconds)
        withAnimation(Motion.pop) { copied = now }
        copiedTask?.cancel()
        copiedTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(max(2, seconds)) * 1_000_000_000)
            guard !Task.isCancelled, self?.copied == now else { return }
            withAnimation(Motion.pop) { self?.copied = nil }
        }
    }

    func show(_ message: String, undo: (() -> Void)? = nil) {
        toastTask?.cancel()
        toastUndo = undo
        toastSecret = false
        withAnimation(Motion.pop) { toast = message }
        // VoiceOver lit chaque message, où qu'il s'affiche, sans déplacer le focus.
        Suki.say(undo == nil ? message : L("\(message). Annuler disponible."))
        let seconds = undo != nil ? 6 : min(9, max(2.6, 1.4 + Double(message.count) * 0.055))
        toastTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(seconds * 1_000_000_000))
            guard !Task.isCancelled else { return }
            withAnimation(Motion.reduced ? nil : .easeOut(duration: 0.25)) { self?.dismissToast() }
        }
    }

    func dismissToast() {
        toastTask?.cancel()
        toastTask = nil
        toastUndo = nil
        toast = nil
        toastSecret = false
    }

    func undoToast() {
        let undo = toastUndo
        dismissToast()
        undo?()
    }

    // MARK: Remplissage automatique

    /// Version « asukey + remplissage » : liste des sites et noms d'utilisateur proposés au-dessus du clavier (jamais
    /// les mots de passe, qui restent dans le coffre chiffré). L'extension lit la copie locale (LocalCache), dans le
    /// groupe d'apps.
    /// Range dans le coffre les clés d'accès créées dans Safari ou une app. Le dépôt n'est effacé qu'une fois le fichier écrit.
    private func adoptPasskeys() {
        guard let v = vault, !offline, let store = AppGroup.autoFill else { return }
        guard !store.pending(dataKey: v.dataKeyForKeychain).isEmpty else { return }
        var result: (saved: Int, written: [URL]) = (0, [])
        guard perform(nil, { v in result = try v.adoptPendingPasskeys(from: store) }) else { return }
        store.removePending(result.written)
        let n = result.saved
        if n > 0 && !pendingSave { show(N(n, "Clé d'accès rangée dans ton coffre", "\(n) clés d'accès rangées dans ton coffre")) }
    }

    func publishForAutoFill() {
        #if AUTOFILL
        let items = items.filter(\.isActive)
        Task.detached {
            let store = ASCredentialIdentityStore.shared
            guard await store.state().isEnabled else { return }
            try? await store.replaceCredentialIdentities(Self.identities(items))
        }
        #endif
    }

    #if AUTOFILL
    /// Mots de passe, clés d'accès et codes 2FA à proposer : site, nom d'utilisateur et identifiant de l'élément.
    private nonisolated static func identities(_ items: [Item]) -> [any ASCredentialIdentity] {
        var all: [any ASCredentialIdentity] = []
        for it in items {
            let user = AutoFillMatch.user(of: it), site = ASCredentialServiceIdentifier(identifier: it.host, type: .domain)
            if !it.host.isEmpty && !it.field("password").isEmpty { all.append(ASPasswordCredentialIdentity(serviceIdentifier: site, user: user, recordIdentifier: it.id)) }
            if !it.host.isEmpty && !SukiAsk.totp(of: it).isEmpty {
                all.append(ASOneTimeCodeCredentialIdentity(serviceIdentifier: site, label: user.isEmpty ? it.title : user, recordIdentifier: it.id))
            }
            for key in it.passkeyRecords {
                guard let id = key.credentialID, !key.rpId.isEmpty else { continue }
                all.append(ASPasskeyCredentialIdentity(relyingPartyIdentifier: key.rpId, userName: key.userName.isEmpty ? it.title : key.userName,
                                                       credentialID: id, userHandle: key.userHandle, recordIdentifier: it.id))
            }
        }
        return all
    }

    /// Demande à iOS d'activer asukey ; si la question a déjà été posée, ouvre la bonne page des Réglages.
    func turnOnAutoFill() async {
        if await ASSettingsHelper.requestToTurnOnCredentialProviderExtension() { publishForAutoFill() }
        else { try? await ASSettingsHelper.openCredentialProviderAppSettings() }
    }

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

/// Emplacements des fichiers partagés sur cet iPhone, avec un signet de sécurité pour chacun : sur iPhone, un
/// chemin seul ne suffit pas pour relire un fichier de pCloud ou OneDrive après un redémarrage de l'app.
final class DefaultsSharedLocations: SharedLocationStore {
    private let key = "sharedLocations"
    private let bookmarks = "sharedBookmarks"
    private var opened = Set<String>()

    func get(_ vaultId: String) -> String? {
        if let data = (UserDefaults.standard.dictionary(forKey: bookmarks)?[vaultId] as? Data) {
            var stale = false
            if let url = try? URL(resolvingBookmarkData: data, options: [], relativeTo: nil, bookmarkDataIsStale: &stale) {
                if !opened.contains(url.path), url.startAccessingSecurityScopedResource() { opened.insert(url.path) }
                if stale { store(vaultId, url) }
                return url.path
            }
        }
        return UserDefaults.standard.dictionary(forKey: key)?[vaultId] as? String
    }

    func set(_ vaultId: String, _ path: String) {
        var d = UserDefaults.standard.dictionary(forKey: key) ?? [:]
        d[vaultId] = path
        UserDefaults.standard.set(d, forKey: key)
        store(vaultId, URL(fileURLWithPath: path))
    }

    /// Fichier choisi dans Fichiers : son accès est ouvert avant d'en garder le signet.
    func remember(_ vaultId: String, picked url: URL) {
        if url.startAccessingSecurityScopedResource() { opened.insert(url.path) }
        store(vaultId, url)
    }

    private func store(_ vaultId: String, _ url: URL) {
        guard let data = try? url.bookmarkData(options: [], includingResourceValuesForKeys: nil, relativeTo: nil) else { return }
        var b = UserDefaults.standard.dictionary(forKey: bookmarks) ?? [:]
        b[vaultId] = data
        UserDefaults.standard.set(b, forKey: bookmarks)
    }
}
