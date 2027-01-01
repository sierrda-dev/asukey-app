import AppKit
import CoffreKit
import Foundation
import SwiftUI
import UniformTypeIdentifiers

/// Rubrique affichée dans la barre latérale.
enum Filter: Hashable {
    case home, all, favorites, trash, sentinel, expiring, archive
    case category(Category)
    case vault(String)
    case tag(String)
}

/// « Seulement », dans « Filtrer » : les éléments qui ont une clé d'accès, un code 2FA, ou un mot de passe à changer.
enum ListNeed: CaseIterable {
    case passkey, totp, change

    /// Nom sur le bouton « Filtrer ».
    var short: String {
        switch self {
        case .passkey: return L("Clé d'accès")
        case .totp: return "2FA"
        case .change: return L("À changer")
        }
    }

    var label: String {
        switch self {
        case .passkey: return L("Avec une clé d'accès")
        case .totp: return L("Avec un code 2FA")
        case .change: return L("À changer")
        }
    }

    var symbol: String {
        switch self {
        case .passkey: return "person.badge.key"
        case .totp: return "clock"
        case .change: return "exclamationmark.triangle"
        }
    }
}

/// Ce que la Sentinelle signale sur un élément, en un mot, dans la liste.
struct ListIssue: Equatable {
    let word: String
    let color: Color
}

/// Champ copié : sa ligne montre une coche dans un anneau, qui se vide jusqu'à l'effacement du presse-papiers.
struct CopiedMark: Equatable {
    let id = UUID()
    let key: String
    /// 0 : jamais effacé, la coche reste un instant.
    let seconds: Int
    let at = Date()
}

/// État de l'application : coffre ouvert ou verrouillé, liste filtrée, sélection, presse-papiers, verrouillage
/// automatique, synchronisation avec les autres appareils et recherche de mises à jour.
@MainActor
final class AppModel: ObservableObject {
    enum Phase { case welcome, locked, unlocked }
    /// Coffre tout juste ouvert : Suki se réveille sur l'écran verrouillé, puis glisse à sa place en bas à droite.
    enum Waking { case rising, gliding }

    @Published private(set) var phase: Phase = .welcome
    @Published private(set) var waking: Waking?
    /// Premier démarrage : le coffre est créé, Suki pose encore ses questions.
    @Published private(set) var guiding = false
    private var wakeTask: Task<Void, Never>?
    /// Coffre ouvert et affiché : les menus peuvent agir dessus.
    var ready: Bool { phase == .unlocked && waking == nil && !guiding }
    @Published private(set) var items: [Item] = []
    @Published var filter: Filter = .all
    @Published var search = ""
    /// Catégorie choisie dans l'en-tête de la liste (« Toutes les catégories » quand nil), en plus de la rubrique.
    @Published var listCategory: Category? {
        didSet { if listCategory != oldValue { pruneSelection() } }
    }
    @Published var listNeed: ListNeed? {
        didSet { if listNeed != oldValue { pruneSelection() } }
    }
    /// Accueil : rubriques, champs épinglés et éléments ouverts sur ce Mac (des identifiants seulement).
    @Published var home = AppModel.savedHome {
        didSet { if home != oldValue, let data = try? JSONEncoder().encode(home) { UserDefaults.standard.set(data, forKey: Self.homeKey) } }
    }
    static let homeKey = "home"
    private static var savedHome: HomeLayout {
        UserDefaults.standard.data(forKey: homeKey).flatMap { try? JSONDecoder().decode(HomeLayout.self, from: $0) } ?? HomeLayout()
    }
    @Published private(set) var copied: CopiedMark?
    /// Sélection de la liste (⌘-clic / ⇧-clic pour plusieurs ; actions groupées dès 2).
    @Published var selections: Set<String> = [] {
        didSet {
            if selections.isEmpty { picking = false }
            if !picking && selections.count <= 1 { openId = selections.first }
        }
    }
    /// Éléments cochés un par un (clic sur leur icône) : la pilule de sélection paraît dès le premier.
    @Published private(set) var picking = false
    /// Élément dont la fiche est affichée ; il le reste pendant qu'on en coche d'autres.
    @Published private(set) var openId: String?
    /// Éléments ouverts récemment, le dernier d'abord.
    var recentIds: [String] { home.recentItems }
    /// Élément dont l'ouverture est déjà comptée.
    private var viewedId: String?
    /// Pilule ouverte dans la fenêtre (compte, filtre, nouvel élément, options).
    @Published var openPill: OpenPill?
    /// Conseil demandé à Suki, et éléments dont elle ne reparle plus d'elle-même jusqu'au verrouillage.
    @Published var sukiOpen: SukiAdvice?
    @Published var sukiLater: Set<String> = []
    /// Fenêtre étroite : seule la liste est affichée, même si un élément est sélectionné.
    @Published var listOnly = false {
        didSet { if listOnly != oldValue { sukiOpen = nil } }
    }
    @Published private var places: [Place] = []
    @Published private var placeIndex = 0
    /// Dernier élément cliqué seul (compatibilité menus / détail).
    var selection: String? {
        get { selections.count == 1 && !picking ? selections.first : nil }
        set {
            picking = false
            if let newValue { selections = [newValue] }
            else { selections = [] }
        }
    }
    @Published var error: String? {
        didSet { if error != nil && oldValue == nil { errorInSettings = settingsInFront } }
    }
    /// Les Réglages sont la fenêtre de devant : messages, erreurs et feuilles s'y ouvrent.
    /// Suki leur laisse la place, et revient quand on retrouve la fenêtre du coffre.
    @Published var settingsInFront = false {
        didSet { if settingsInFront { sukiOpen = nil } }
    }
    @Published private(set) var errorInSettings = false
    @Published private(set) var toastInSettings = false
    @Published private(set) var updateInSettings = false
    @Published private(set) var editingInSettings = false
    /// La barre latérale s'est rangée d'elle-même dans une fenêtre étroite.
    @Published var sidebarFolded = false
    @Published var toast: String?
    /// Action proposée avec le message (« Annuler »), le temps qu'il reste affiché.
    @Published var toastUndo: ToastAction?
    /// Le message annonce la copie d'un secret : Suki regarde ailleurs.
    @Published private(set) var toastSecret = false
    @Published var update: UpdateInfo? {
        didSet { if update != nil && oldValue == nil { updateInSettings = settingsInFront } }
    }
    @Published var editing: Item?
    @Published var editingIsNew = false
    /// Éléments dont le mot de passe apparaît dans une fuite connue (nil : pas encore vérifié).
    @Published var breached: Set<String>? { didSet { publish(report) } }
    /// Analyse de la Sentinelle, refaite à chaque changement du coffre (pastilles, points de la liste, page Sentinelle).
    @Published private(set) var report = SentinelReport()
    /// Éléments à signaler d'un point dans la liste : mot de passe à changer, ou échéance proche.
    @Published private(set) var alertIds: Set<String> = []
    @Published private(set) var expiringIds: Set<String> = []
    private(set) var issues: [String: ListIssue] = [:]
    @Published var breachStatus: String?
    /// Change à chaque analyse terminée.
    @Published private(set) var reportRevision = 0
    private var analysis: Task<Void, Never>?
    private var analysisGeneration = 0
    /// Analyse en cours pour les éléments actuels.
    private var analysing = false
    private var breachTask: Task<Set<String>, Error>?
    /// Change à chaque verrouillage : un travail lancé avant ne touche plus l'état.
    private(set) var session = 0
    private var cache = ListCache()
    /// Changement de mot de passe pas à pas affiché (Sentinelle, fiche).
    @Published var passwordChange: PasswordChangeRequest?
    /// Historique des versions affiché (fiche).
    @Published var versionsFor: Item?
    /// Fiche dont les deux versions sont comparées (1.0.2).
    @Published var conflictFor: Item?
    /// Coffre dont la fenêtre de gestion est ouverte (nom, couleur, partage).
    @Published var managedVault: ManagedVault?
    /// Élément dont la feuille d'envoi sécurisé est ouverte.
    @Published var secureSendItem: Item?
    /// Change à chaque modification du coffre (rafraîchit les réglages ouverts).
    @Published private(set) var revision = 0

    private(set) var vault: Vault?
    private var timers: [Timer] = []
    private var lastActivity = Date()
    private var eventMonitor: Any?
    private var clipboardChange = 0
    private var toastTask: Task<Void, Never>?
    /// Dernier « Annuler » proposé : il revient si un autre message l'a recouvert entre-temps.
    private var lastUndo: (text: String, action: ToastAction, until: Date)?

    /// Pourquoi les dernières modifications ne sont pas encore dans le fichier du coffre (nouvel essai toutes les 5 secondes).
    @Published private(set) var unsaved: String?
    /// Synchronisation directe du coffre ouvert (1.0.2), et ce qu'elle a fait depuis l'ouverture.
    private(set) var direct: DirectService?
    @Published private(set) var directDevices: [String: Date] = [:]
    @Published private(set) var directError: String?
    /// Nombre d'appareils qui ont reçu le coffre : referme la feuille du code.
    @Published private(set) var directJoined = 0
    private var directKnown: Set<String> = []
    /// Touch ID en cours : Suki regarde, et l'écran verrouillé ne montre rien d'autre.
    @Published var scanning = false
    /// Coffre qu'on vient de verrouiller : Touch ID ne se relance pas aussitôt de lui-même.
    private(set) var justLocked = false

    // Réglages (stockés hors du coffre, sur ce Mac).
    @AppStorage("vaultPath") var vaultPath = ""
    @AppStorage("autoLockMinutes") var autoLockMinutes = 10
    @AppStorage("clipboardSeconds") var clipboardSeconds = 30
    @AppStorage("lockOnSleep") var lockOnSleep = true
    @AppStorage("touchID") var touchIDEnabled = false
    @AppStorage("directSync") private(set) var directSync = false
    @AppStorage("lockShowPhoto") var lockShowPhoto = true
    @AppStorage("lockPhoto") var lockPhoto = ""
    @AppStorage("updatesCheck") var updatesCheck = true
    @AppStorage("breachCheck") var breachCheck = false
    @AppStorage("lastUpdateCheck") var lastUpdateCheck = 0.0
    @AppStorage("generator") private var generatorJSON = ""
    @AppStorage("autoBackup") var autoBackup = true
    @AppStorage("backupFolder") var backupFolder = ""
    @AppStorage("lastBackup") var lastBackup = 0.0

    init() {
        Vault.seenStore = DefaultsSeenStore()
        Vault.sharedLocations = DefaultsSharedLocations()
        Vault.keepsUnsaved = true
        phase = vaultURL.map { FileManager.default.fileExists(atPath: $0.path) } == true ? .locked : .welcome
        eventMonitor = NSEvent.addLocalMonitorForEvents(matching: [.keyDown, .leftMouseDown, .scrollWheel, .mouseMoved]) { [weak self] e in
            self?.lastActivity = Date(); return e
        }
        let ws = NSWorkspace.shared.notificationCenter
        for name in [NSWorkspace.willSleepNotification, NSWorkspace.screensDidSleepNotification, NSWorkspace.sessionDidResignActiveNotification] {
            ws.addObserver(forName: name, object: nil, queue: .main) { [weak self] _ in
                Task { @MainActor in if self?.lockOnSleep == true { self?.lock() } }
            }
        }
        // Toutes les 5 secondes : verrouillage automatique et changements venus d'un autre appareil.
        timers.append(Timer.scheduledTimer(withTimeInterval: 5, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.tick() }
        })
        AutoFill.shared.current = { [weak self] in self?.vault }
        Self.eraseOpenedAttachments()
        AppDelegate.beforeQuit = { [weak self] in
            guard let v = self?.vault, v.unsaved != nil else { return nil }
            try? v.save()
            return v.unsaved
        }
        SukiAnywhere.shared.attach(self)
        SystemReach.shared.attach(self)
        Task { await checkForUpdates(manual: false) }
    }

    var vaultURL: URL? { vaultPath.isEmpty ? nil : URL(fileURLWithPath: vaultPath) }

    var generator: GeneratorOptions {
        get { (try? JSONDecoder().decode(GeneratorOptions.self, from: Data(generatorJSON.utf8))) ?? GeneratorOptions() }
        set { generatorJSON = (try? String(data: JSONEncoder().encode(newValue), encoding: .utf8) ?? "") ?? "" }
    }

    // MARK: Ouverture

    func needsSecretKey() -> Bool {
        guard let url = vaultURL, let id = Vault.secretKeyId(of: url) else { return false }
        return Keychain.secretKey(id: id) == nil
    }

    var canUseTouchID: Bool { touchIDEnabled && vaultURL.map { Keychain.hasDataKey(for: $0) } == true }

    func unlock(password: String, secretKey: String?) async throws {
        guard let url = vaultURL else { return }
        var sk = secretKey?.trimmingCharacters(in: .whitespaces)
        if sk?.isEmpty ?? true, let id = Vault.secretKeyId(of: url) { sk = Keychain.secretKey(id: id) }
        let v: Vault
        do { v = try await Vault.open(url: url, password: password, secretKey: sk) }
        catch let e as VaultRollbackError {
            guard confirmOlder(e) else { throw VaultError("ROLLBACK", L("Ancienne version du coffre : non ouverte.")) }
            v = try await Vault.open(url: url, password: password, secretKey: sk, allowOlder: true)
        }
        if let sk, !sk.isEmpty, let id = Vault.secretKeyId(of: url) { Keychain.storeSecretKey(sk, id: id) }
        if touchIDEnabled { Keychain.storeDataKey(v.dataKeyForKeychain, for: url) }
        opened(v)
    }

    /// Kit d'urgence : ouvre le coffre avec sa clé de récupération et pose le nouveau mot de passe maître.
    /// `file` : le coffre choisi pendant l'accueil ; sinon celui de l'écran verrouillé.
    func recover(_ file: URL? = nil, code: String, newPassword: String, secretKey: String?, dropSecretKey: Bool) async throws {
        let start = phase
        guard start != .unlocked, let url = file ?? vaultURL else { return }
        let skId = Vault.secretKeyId(of: url)
        var sk = secretKey?.trimmingCharacters(in: .whitespaces)
        if sk?.isEmpty ?? true, let skId { sk = Keychain.secretKey(id: skId) }
        func attempt(_ allowOlder: Bool) async throws -> Vault {
            try await Vault.recover(url: url, code: code, newPassword: newPassword, secretKey: sk,
                                    dropSecretKey: dropSecretKey, allowOlder: allowOlder)
        }
        let v: Vault
        do { v = try await attempt(false) }
        catch let e as VaultRollbackError {
            guard confirmOlder(e) else { throw VaultError("ROLLBACK", L("Ancienne version du coffre : non ouverte.")) }
            v = try await attempt(true)
        }
        if !dropSecretKey, let sk, let skId { Keychain.storeSecretKey(sk, id: skId) }
        guard phase == start, file != nil || vaultURL == url else { return }
        if file != nil { vaultPath = url.path; lockPhoto = ""; guiding = true }
        if touchIDEnabled { Keychain.storeDataKey(v.dataKeyForKeychain, for: url) }
        opened(v)
        if file != nil { finishGuide() }
        show(L("Accès rétabli. Ta clé de récupération reste valable."))
    }

    func unlockWithTouchID() async {
        guard !scanning, let url = vaultURL else { return }
        scanning = true
        defer { scanning = false }
        guard let key = await Keychain.dataKey(for: url), phase == .locked, vaultURL == url else { return }
        func still() -> Bool { phase == .locked && vaultURL == url }
        do {
            let v = try await Vault.openInBackground(url: url, dataKey: key)
            if still() { opened(v) }
        }
        catch let e as VaultRollbackError {
            guard still(), confirmOlder(e), let v = try? await Vault.openInBackground(url: url, dataKey: key, allowOlder: true) else { return }
            if still() { opened(v) }
        }
        catch where [NSCocoaErrorDomain, NSPOSIXErrorDomain].contains((error as NSError).domain) {
            // Disque débranché, fichier pas encore synchronisé : la clé reste bonne.
            self.error = L("Le coffre n'a pas pu être lu. \(SaveErrors.explain(error, url: url))")
        }
        catch { self.error = L("Touch ID n'a pas pu ouvrir le coffre : saisis ton mot de passe maître.") ; Keychain.removeDataKey(for: url) }
    }

    /// Fichier plus ancien que la dernière version vue sur ce Mac (0.1.5) : ancienne copie remise à la place du
    /// coffre (dossier synchronisé compromis, historique d'iCloud…). Ouvert seulement avec l'accord explicite.
    private func confirmOlder(_ e: VaultRollbackError) -> Bool {
        let f = DateFormatter()
        f.locale = Lang.locale; f.dateStyle = .long; f.timeStyle = .short
        func when(_ ms: Int64) -> String { f.string(from: Date(timeIntervalSince1970: Double(ms) / 1000)) }
        let alert = NSAlert()
        alert.alertStyle = .critical
        alert.messageText = L("Ce coffre est une ancienne version")
        alert.informativeText = L("Le fichier date du \(when(e.fileUpdated)), alors que ce Mac a déjà ouvert une version plus récente (du \(when(e.lastSeen))).\n\nSi tu n'as pas restauré toi-même une ancienne copie, quelqu'un l'a peut-être mise à la place de ton coffre, par exemple avec un ancien mot de passe maître. N'ouvre pas ce fichier : regarde l'historique des versions de ton dossier synchronisé (iCloud Drive, OneDrive, Dropbox…) pour retrouver la plus récente.")
        alert.addButton(withTitle: L("Ne pas ouvrir"))
        alert.addButton(withTitle: L("Ouvrir quand même"))
        return alert.runModal() == .alertSecondButtonReturn
    }

    /// Nouveau coffre, créé pendant l'accueil : il s'affiche à la fin des questions (`finishGuide`).
    func create(at url: URL, password: String, firstName: String, photo: String?) async throws {
        let v = try await Vault.create(url: url, password: password, firstName: firstName)
        if let photo { try v.updateProfile(firstName: firstName, lastName: "", photo: photo) }
        vaultPath = url.path
        guiding = true
        opened(v)
    }

    /// Coffre d'un autre appareil, ouvert pendant l'accueil. En cas d'échec, on reste dans l'accueil.
    func adopt(_ url: URL, password: String, secretKey: String?) async throws {
        vaultPath = url.path
        lockPhoto = ""
        guiding = true
        do { try await unlock(password: password, secretKey: secretKey) }
        catch { vaultPath = ""; guiding = false; throw error }
    }

    /// Fin de l'accueil : Suki rejoint sa place pendant que le coffre s'affiche.
    func finishGuide() {
        guard guiding, waking == nil else { return }
        glide(after: 0)
    }

    private func glide(after delay: Double) {
        wakeTask?.cancel()
        wakeTask = Task {
            if delay > 0 { await Motion.wait(delay) }
            guard !Task.isCancelled else { return }
            if !Motion.reduced && Suki.present {
                withAnimation(.timingCurve(0.45, 0, 0.15, 1, duration: 0.6 * Motion.pace)) { waking = .gliding }
                await Motion.wait(0.68)
                guard !Task.isCancelled else { return }
            }
            waking = nil; guiding = false
        }
    }

    func choose(existing url: URL) {
        vaultPath = url.path
        lockPhoto = ""
        justLocked = false
        phase = .locked
    }

    private func opened(_ v: Vault) {
        vault = v
        justLocked = false
        lastActivity = Date()
        lockPhoto = lockShowPhoto ? (v.profilePhoto ?? "") : ""
        AutoFill.shared.opened(v, touchID: touchIDEnabled)
        _ = AutoFill.shared.adopt(into: v)
        refresh()
        if !guiding, !Motion.reduced, Suki.present {
            waking = .rising
            glide(after: 1.15)
        }
        phase = .unlocked
        backupIfDue()
        startDirect()
    }

    // MARK: Synchronisation directe

    func setDirectSync(_ on: Bool) {
        directSync = on
        if on { startDirect() } else { stopDirect() }
    }

    private func startDirect() {
        #if !CAPTURES
        guard directSync, direct == nil, let v = vault else { return }
        directKnown = conflictKeys(v)
        let d = DirectService(vault: v, device: Vault.deviceName)
        d.onSynced = { [weak self] r in
            guard let self, self.vault === v else { return }
            self.directDevices[r.device] = Date()
            self.directError = nil
            guard r.changed else { return }
            self.refresh()
            let now = self.conflictKeys(v)
            self.show(now.isSubset(of: self.directKnown) ? L("Ton coffre a été mis à jour depuis \(r.device.isEmpty ? L("un autre appareil") : r.device)") : Self.twoVersions)
            self.directKnown = now
        }
        d.onJoined = { [weak self] name in
            self?.directJoined += 1
            self?.show(name.isEmpty ? L("Ton coffre est arrivé sur le nouvel appareil") : L("Ton coffre est arrivé sur \(name)"))
        }
        d.onFailed = { [weak self] e in self?.directError = (e as? LocalizedError)?.errorDescription ?? e.localizedDescription }
        direct = d
        #endif
    }

    private func stopDirect() {
        direct?.stop(); direct = nil
        directDevices = [:]; directError = nil
    }

    private static let twoVersions = L("Une fiche a été modifiée sur deux appareils : asukey garde les deux versions")

    // MARK: Sauvegardes

    var backupURL: URL? {
        if !backupFolder.isEmpty { return URL(fileURLWithPath: backupFolder) }
        return vaultURL.map { Backups.defaultFolder(for: $0) }
    }

    /// Sauvegarde quotidienne automatique, au déverrouillage (en arrière-plan).
    private func backupIfDue() {
        guard autoBackup, let url = vaultURL, let folder = backupURL, Date().timeIntervalSince1970 - lastBackup > 86_400 else { return }
        lastBackup = Date().timeIntervalSince1970
        Task.detached(priority: .utility) { _ = try? Backups.run(vault: url, folder: folder) }
    }

    func backupNow() {
        guard let url = vaultURL, let folder = backupURL else { return }
        do {
            try Backups.run(vault: url, folder: folder)
            lastBackup = Date().timeIntervalSince1970
            run { try $0.recordBackup() }
            show(L("Sauvegarde créée"))
        } catch { report(error) }
    }

    /// Restaure une sauvegarde : le coffre est verrouillé, remplacé, puis à déverrouiller de nouveau.
    func restoreBackup(_ zip: URL) {
        guard let url = vaultURL else { return }
        let seen = vault?.seenKey
        lock()
        do {
            try Backups.restore(zip, to: url)
            if let seen { Vault.seenStore?.forget(seen) } // plus ancienne, et voulue : pas d'alerte au déverrouillage
            show(L("Sauvegarde restaurée : déverrouille ton coffre"))
        } catch { self.error = L("La sauvegarde n'a pas pu être restaurée. \((error as? VaultError)?.message ?? SaveErrors.explain(error, url: url))") }
    }

    func lock() {
        guard phase == .unlocked else { return }
        wakeTask?.cancel(); waking = nil; guiding = false
        if let v = vault, v.unsaved != nil {
            try? v.save()
            if let why = v.unsaved { error = L("Les dernières modifications n'ont pas pu être enregistrées. \(why)") }
        }
        stopDirect()
        Self.eraseOpenedAttachments()
        travelAsked = false
        refusalsSeen = 0
        vault = nil
        session += 1
        unsaved = nil
        justLocked = true
        items = []
        cache = ListCache()
        selections = []
        forgetPlaces()
        editing = nil
        analysis?.cancel(); analysis = nil
        analysisGeneration += 1; analysing = false; hasReport = false
        listOnly = false
        breachTask?.cancel(); breachTask = nil
        Strength.clearCache()
        Pwned.clearCache()
        SiteLogos.shared.suspend()
        versionsFor = nil; conflictFor = nil; managedVault = nil; secureSendItem = nil
        search = ""; filter = .all; listCategory = nil; listNeed = nil
        passwordChange = nil
        // Les phrases de Suki et les messages peuvent nommer un élément : rien n'en reste une fois verrouillé.
        openPill = nil; sukiOpen = nil; sukiLater = []; viewedId = nil; copied = nil; dismissToast()
        publish(SentinelReport())
        breached = nil; breachStatus = nil // vide aussi l'analyse
        phase = .locked
    }

    func forgetVault() {
        lock()
        vaultPath = ""
        lockPhoto = ""
        AutoFill.shared.forget()
        phase = .welcome
    }

    // MARK: Pièces jointes

    func addAttachment(to item: Item) {
        let panel = NSOpenPanel()
        panel.title = L("Ajouter une pièce jointe")
        panel.message = L("Fichier de 50 Mo au plus, chiffré comme le reste du coffre.")
        panel.allowsMultipleSelection = false
        panel.canChooseDirectories = false
        guard panel.runModal() == .OK, let url = panel.url else { return }
        guard let data = try? Data(contentsOf: url) else {
            error = L("Impossible de lire ce fichier.")
            return
        }
        guard data.count <= Vault.maxAttachmentBytes else {
            error = L("Fichier trop volumineux (50 Mo maximum).")
            return
        }
        let mime = mimeType(for: url)
        _ = run(L("Pièce jointe ajoutée")) { try $0.addAttachment(itemId: item.id, name: url.lastPathComponent, content: data, mime: mime) }
    }

    func exportAttachment(_ item: Item, _ att: AttachmentRef) {
        guard let data = try? vault?.readAttachment(itemId: item.id, attachmentId: att.id) else {
            error = L("Pièce jointe introuvable ou illisible.")
            return
        }
        let panel = NSSavePanel()
        panel.title = L("Enregistrer la pièce jointe")
        panel.nameFieldStringValue = att.name
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do {
            try data.write(to: url, options: .atomic)
            show(L("Pièce jointe enregistrée"))
        } catch { report(error) }
    }

    func openAttachment(_ item: Item, _ att: AttachmentRef) {
        guard let data = try? vault?.readAttachment(itemId: item.id, attachmentId: att.id) else {
            error = L("Pièce jointe introuvable ou illisible.")
            return
        }
        let dir = Self.openedAttachments.appendingPathComponent(UUID().uuidString)
        let tmp = dir.appendingPathComponent(Vault.attachmentFileName(att.name))
        do {
            try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
            try data.write(to: tmp, options: .atomic)
            try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: tmp.path)
            NSWorkspace.shared.open(tmp)
        } catch { try? FileManager.default.removeItem(at: dir); report(error) }
    }

    /// Copies en clair des pièces jointes ouvertes, effacées au verrouillage et en quittant asukey.
    private static let openedAttachments = FileManager.default.temporaryDirectory.appendingPathComponent("asukey-pieces-jointes")

    static func eraseOpenedAttachments() { try? FileManager.default.removeItem(at: openedAttachments) }

    func removeAttachment(_ item: Item, _ att: AttachmentRef) {
        let alert = NSAlert()
        alert.messageText = L("Retirer « \(att.name) » ?")
        alert.informativeText = L("La pièce jointe sera effacée de tous tes appareils.")
        alert.alertStyle = .warning
        alert.addButton(withTitle: L("Retirer"))
        alert.addButton(withTitle: L("Annuler"))
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        _ = run(L("Pièce jointe retirée")) { try $0.removeAttachment(itemId: item.id, attachmentId: att.id) }
    }

    private func mimeType(for url: URL) -> String {
        switch url.pathExtension.lowercased() {
        case "pdf": return "application/pdf"
        case "png": return "image/png"
        case "jpg", "jpeg": return "image/jpeg"
        case "gif": return "image/gif"
        case "webp": return "image/webp"
        case "txt", "md": return "text/plain"
        case "zip": return "application/zip"
        default: return "application/octet-stream"
        }
    }

    private func tick() {
        guard phase == .unlocked, let v = vault else { return }
        if autoLockMinutes > 0 && Date().timeIntervalSince(lastActivity) > Double(autoLockMinutes * 60) { lock(); return }
        if v.refusedWrites != refusalsSeen { travelAsked = false }
        if v.unsaved != nil {
            try? v.save()
            refusalsSeen = v.refusedWrites
            if v.unsaved == nil { refresh(); show(L("C'est enregistré")) } else { unsaved = v.unsaved }
            askTravel(v)
            return
        }
        let known = conflictKeys(v)
        if (try? v.syncFromDisk()) == true {
            refresh()
            show(conflictKeys(v).isSubset(of: known) ? L("Ton coffre a été mis à jour depuis un autre appareil") : Self.twoVersions)
        }
        directKnown = conflictKeys(v)
        refusalsSeen = v.refusedWrites
        askTravel(v)
        guard vault === v else { return }
        let keys = AutoFill.shared.adopt(into: v)
        if keys > 0 { refresh(); show(keys == 1 ? L("Clé d'accès ajoutée à ton coffre") : L("\(keys) clés d'accès ajoutées à ton coffre")) }
    }

    private func conflictKeys(_ v: Vault) -> Set<String> {
        Set(v.items.flatMap { it in it.conflicts.map { "\(it.id) \($0.id)" } })
    }

    private var travelAsked = false
    private var refusalsSeen = 0

    /// Mode voyage changé sur un autre appareil : l'utilisateur choisit l'état à garder.
    private func askTravel(_ v: Vault) {
        guard v.travelConflict || v.writeBlocked else { travelAsked = false; return }
        guard !travelAsked, NSApp.modalWindow == nil else { return }
        travelAsked = true
        defer { if vault === v { refusalsSeen = v.refusedWrites } }
        if !v.travelConflict {
            let b = NSAlert()
            b.messageText = L("Le fichier du coffre ne peut pas être lu")
            b.informativeText = L("Tes modifications attendent d'être enregistrées. Tu peux attendre que la synchronisation se termine, ou mettre ce fichier de côté et enregistrer l'état de cet appareil.")
            b.addButton(withTitle: L("Attendre"))
            b.addButton(withTitle: L("Mettre de côté et enregistrer")).hasDestructiveAction = true
            let pick = b.runModal()
            guard vault === v, pick == .alertSecondButtonReturn else { return }
            var aside: URL?
            if run(nil, { aside = try $0.setAsideAndSave() }) {
                show(aside.map { L("L'ancien fichier est gardé sous « \($0.lastPathComponent) »") } ?? L("C'est enregistré"))
            }
            return
        }
        let a = NSAlert()
        a.messageText = L("Le Mode voyage a changé ailleurs")
        a.informativeText = L("Un autre appareil a activé ou désactivé le Mode voyage. asukey n'écrit rien tant que tu n'as pas choisi l'état à garder.")
        a.addButton(withTitle: L("Reprendre l'autre appareil"))
        a.addButton(withTitle: L("Garder cet appareil")).hasDestructiveAction = true
        a.addButton(withTitle: L("Plus tard"))
        let answer = a.runModal()
        guard vault === v else { return }
        switch answer {
        case .alertFirstButtonReturn: run(L("État de l'autre appareil repris")) { try $0.adoptDisk() }
        case .alertSecondButtonReturn: run(L("État de cet appareil gardé")) { try $0.keepOverTravelConflict() }
        default: break
        }
    }

    func refresh() {
        spreadVaultColors()
        items = vault?.items ?? []; cache = ListCache(); unsaved = vault?.unsaved; revision += 1; analyse()
        pruneSelection()
        if let vault { AutoFill.shared.publish(vault) }
    }

    /// Retire de la sélection groupée les éléments qui ne sont plus dans la liste.
    private func pruneSelection() {
        guard bulkActive else { return }
        let kept = selections.intersection(shownIds)
        guard kept != selections else { return }
        if kept.isEmpty || (!picking && kept.count == 1) { clearSelection() } else { selections = kept }
    }

    static let settledColorsKey = "vaultColorsSettled"

    /// Un coffre vu pour la première fois sur ce Mac reçoit une couleur à lui si la sienne est déjà prise. Une seule fois :
    /// la couleur choisie ensuite n'est plus touchée, même si c'est celle d'un autre coffre.
    private func spreadVaultColors() {
        guard let v = vault, FileManager.default.isWritableFile(atPath: v.url.path) else { return }
        let settled = Set(UserDefaults.standard.stringArray(forKey: Self.settledColorsKey) ?? [])
        let ids = Set(v.vaults.map(\.id))
        guard !ids.isSubset(of: settled) else { return }
        do { try v.spreadColors(palette: Theme.vaultPresets.map(\.hex), settled: settled) } catch { report(error); return }
        UserDefaults.standard.set(settled.union(ids).sorted(), forKey: Self.settledColorsKey)
    }

    /// Analyse en arrière-plan sur une copie des éléments. Seule la dernière demandée est affichée.
    private func analyse() {
        analysis?.cancel()
        analysisGeneration += 1
        let generation = analysisGeneration
        guard vault != nil else { analysis = nil; analysing = false; publish(SentinelReport()); return }
        analysing = true
        let work = Sentinel.analyseInBackground(items)
        analysis = Task { [weak self] in
            let r = await work.value
            guard let self, !Task.isCancelled, generation == self.analysisGeneration, self.vault != nil else { return }
            self.analysing = false
            self.hasReport = true
            self.analysis = nil
            self.publish(r)
        }
    }

    /// Vrai tant que `report` ne correspond pas encore aux éléments actuels.
    var reportPending: Bool { analysing }
    private var hasReport = false
    /// Première analyse depuis l'ouverture du coffre.
    var reportStarting: Bool { analysing && !hasReport }

    /// Attend la fin de l'analyse en cours.
    func analysed() async {
        while let task = analysis { await task.value }
    }

    private func publish(_ value: SentinelReport) {
        var r = value
        r.breached = breached.map { b in items.filter { $0.isActive && b.contains($0.id) } } ?? []
        report = r
        alertIds = Set((r.weak + r.reused + r.breached).map(\.id))
        expiringIds = Set(r.expiring.map(\.id))
        // La raison la plus grave gagne : la dernière écrite.
        var words: [String: ListIssue] = [:]
        for (list, word, color) in [(r.expiring, L("Expire bientôt"), Theme.warn), (r.insecure, L("À corriger"), Theme.warn), (r.weak, L("Faible"), Theme.alert),
                                    (r.reused, L("Réutilisé"), Theme.alert), (r.breached, L("Fuite"), Theme.alert)] {
            for it in list { words[it.id] = ListIssue(word: word, color: color) }
        }
        // Deux versions à départager : passe avant le reste, l'analyse porte peut-être sur le mauvais mot de passe.
        for it in items where it.isActive && !it.conflicts.isEmpty { words[it.id] = ListIssue(word: L("2 versions"), color: Theme.warn) }
        issues = words
        cache.dropExpiring()
        if listNeed == .change { cache.dropShown() }
        reportRevision += 1
        refreshSuki()
    }

    /// Action sur le coffre ouvert, avec message de confirmation ou d'erreur.
    @discardableResult
    func run(_ done: String? = nil, _ action: (Vault) throws -> Void) -> Bool {
        guard let v = vault else { return false }
        do { try action(v); refresh(); if let done { show(done) }; return true }
        catch { report(error); refresh(); return false }
    }

    /// Dérivation d'un nouveau mot de passe maître ou d'une copie d'urgence en cours.
    @Published private(set) var deriving = false

    /// Change le mot de passe maître après avoir vérifié l'actuel : les dérivations se font en arrière-plan, puis le
    /// nouveau s'applique ici au même coffre. L'erreur revient à la feuille qui l'a demandé.
    func changeMasterPassword(current: String, to password: String, secretKey: String?) async throws {
        guard !deriving, let v = vault else { return }
        deriving = true
        defer { deriving = false }
        let check = v.passwordCheck
        guard try await check.verify(current, secretKey: secretKey) else {
            throw VaultError("PASSWORD", L("Mot de passe actuel incorrect."))
        }
        let key = try await MasterKey.prepare(password)
        guard vault === v else {
            error = L("Le coffre a été verrouillé avant la fin : le mot de passe maître n'a pas changé.")
            return
        }
        if (try? v.syncFromDisk()) == true { refresh() }
        guard v.passwordCheck == check else {
            throw VaultError("CHANGED", L("Le mot de passe maître vient de changer sur un autre appareil. Réessaie."))
        }
        do { try v.changeMasterPassword(key, secretKey: secretKey) } catch { refresh(); throw error }
        refresh()
        show(L("Mot de passe maître changé"))
    }

    /// Écrit la copie d'un accès d'urgence, hors du fil principal.
    func openEmergency(package: String, destination: URL, newPassword: String) async throws {
        guard !deriving, let contact = vault else { return }
        deriving = true
        defer { deriving = false }
        _ = try await Vault.openEmergencyInBackground(package: package, contact: contact, destination: destination, newPassword: newPassword)
        show(L("Copie enregistrée. Ouvre-la avec « Ouvrir un autre coffre »."))
    }

    func report(_ error: Error) { self.error = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription }

    // MARK: Liste

    private func shownKey(_ sort: String) -> ListCache.Shown {
        ListCache.Shown(list: .init(filter: filter, query: search), category: listCategory, need: listNeed, sort: sort)
    }

    private func unsorted() -> [Item] {
        var l = matching(filter, query: search)
        if let c = listCategory { l = l.filter { $0.category == c } }
        if let need = listNeed { l = l.filter { meets($0, need) } }
        return l
    }

    func meets(_ it: Item, _ need: ListNeed) -> Bool {
        switch need {
        case .passkey: return !it.passkeys.isEmpty
        case .totp: return !it.field("totp").isEmpty || it.custom.contains { $0.type == "totp" && !$0.value.isEmpty }
        case .change: return it.isActive && (it.pendingPassword != nil || alertIds.contains(it.id))
        }
    }

    /// Nom court du filtre en place, sur le bouton « Filtrer ».
    var filterName: String? {
        if listCategory != nil && listNeed != nil { return L("2 filtres") }
        return listCategory?.label ?? listNeed?.short
    }

    var filtered: [Item] {
        let key = shownKey("title")
        if let known = cache.filtered, known.key == key { return known.items }
        let out = ListCache.byTitle(unsorted())
        cache.filtered = (key, out)
        return out
    }

    /// Nombre d'éléments de la liste affichée, sans la trier.
    var shownCount: Int { unsorted().count }

    /// Identifiants des éléments de la liste affichée.
    var shownIds: Set<String> { Set(unsorted().map(\.id)) }

    /// La liste dans l'ordre affiché : tri choisi dans « Filtrer ».
    var displayed: [Item] {
        let sort = ItemSort(rawValue: UserDefaults.standard.string(forKey: "listSort") ?? "") ?? .updated
        let reverse = UserDefaults.standard.bool(forKey: "listSortReverse")
        let key = shownKey("\(sort.rawValue)\(reverse)")
        if let known = cache.displayed, known.key == key { return known.items }
        let out = sort.apply(unsorted(), reverse: reverse, seen: home)
        cache.displayed = (key, out, sort.opened(home))
        return out
    }

    /// Éléments déjà ouverts au moment où la liste a été rangée : la ligne qu'on ouvre ne change pas de place aussitôt.
    var displayedOpened: Set<String> { _ = displayed; return cache.displayed?.opened ?? [] }

    /// Filtres avancés présents dans le champ de recherche (`tag:`, `cat:`, `coffre:`).
    var searchQuery: SearchQuery { SearchText.parse(search) }

    /// Résultats de la recherche dans la pilule de Suki : les 20 premiers par titre.
    func quickResults(_ query: String) -> [Item] {
        if let known = cache.quick, known.query == query { return known.items }
        let out = Array(ListCache.byTitle(compute(.all, query: query)).prefix(20))
        cache.quick = (query, out)
        return out
    }

    /// Éléments d'une rubrique qui répondent à la recherche, sans tri.
    func matching(_ filter: Filter, query: String = "") -> [Item] {
        let key = ListCache.Key(filter: filter, query: query)
        if let known = cache.list(key) { return known }
        let out = compute(filter, query: query)
        cache.keep(key, out)
        return out
    }

    private func compute(_ filter: Filter, query: String) -> [Item] {
        let parsed = SearchText.parse(query)
        var list: [Item]
        switch filter {
        case .home, .all, .sentinel: list = items.filter { $0.isActive }
        case .archive: list = items.filter { $0.archived && $0.deletedAt == nil }
        case .expiring:
            if analysing {
                // Analyse en cours : les éléments signalés, dans leur état actuel.
                let now = Dictionary(items.filter(\.isActive).map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
                list = report.expiring.compactMap { now[$0.id] }
            } else { list = report.expiring }
        case .favorites: list = items.filter { $0.isActive && $0.fav }
        case .trash: list = items.filter { $0.deletedAt != nil }
        case .category(let c): list = items.filter { $0.isActive && $0.category == c }
        case .vault(let id): list = items.filter { $0.isActive && $0.vaultId == id }
        case .tag(let t): list = items.filter { $0.isActive && $0.tags.contains(t) }
        }
        if let tag = parsed.tag {
            let folded = SearchText.fold(tag)
            list = list.filter { $0.tags.contains { SearchText.fold($0) == folded } }
        }
        if let cat = parsed.category {
            list = list.filter { $0.category == cat }
        }
        if let vaultName = parsed.vault {
            let folded = SearchText.fold(vaultName)
            let ids = Set((vault?.vaults ?? []).filter { SearchText.fold($0.name).contains(folded) || SearchText.fold($0.id) == folded }.map(\.id))
            list = list.filter { ids.contains($0.vaultId) }
        }
        // Sans tenir compte des accents ni de la casse, chaque mot cherché devant apparaître (0.4.1).
        if !parsed.text.trimmingCharacters(in: .whitespaces).isEmpty {
            list = cache.search(list, parsed.text, all: items, remember: filter != .expiring)
        }
        return list
    }

    /// Titre de la fenêtre : la rubrique affichée.
    var filterTitle: String {
        switch filter {
        case .home: return L("Accueil")
        case .all: return L("Tous les éléments")
        case .favorites: return L("Favoris")
        case .trash: return L("Corbeille")
        case .sentinel: return L("Sentinelle")
        case .expiring: return L("Expire bientôt")
        case .archive: return L("Archives")
        case .category(let c): return c.label
        case .vault(let id): return vault?.vaults.first { $0.id == id }?.name ?? "asukey"
        case .tag(let t): return t
        }
    }

    var tags: [String] { Array(Set(items.filter { $0.isActive }.flatMap { $0.tags })).sorted() }

    func count(_ f: Filter) -> Int {
        if let n = cache.counts[f] { return n }
        let n = compute(f, query: "").count
        cache.counts[f] = n
        return n
    }

    /// Éléments sélectionnés encore visibles (après recherche / filtre).
    var selectedItems: [Item] {
        guard !selections.isEmpty else { return [] }
        let shown = shownIds
        return items.filter { selections.contains($0.id) && shown.contains($0.id) }
            .sorted { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending }
    }

    var bulkActive: Bool { picking ? !selections.isEmpty : selections.count > 1 }

    var openItem: Item? { openId.flatMap { id in items.first { $0.id == id } } }

    /// Fin de la sélection. Des éléments étaient cochés : la fiche ouverte reste affichée.
    func clearSelection() {
        let back = bulkActive ? openId : nil
        picking = false
        selections = back.map { [$0] } ?? []
    }

    /// Clic sur l'icône d'un élément : le cocher ou le décocher.
    func togglePick(_ id: String) {
        openPill = nil; sukiOpen = nil
        if !bulkActive {
            picking = true
            selections = [id]
        } else {
            picking = true
            if selections.contains(id) { selections.remove(id) } else { selections.insert(id) }
        }
        if selections.isEmpty, let openId { selections = [openId] }
    }

    /// Sélection faite dans la liste elle-même (clic, ⌘-clic, ⇧-clic, flèches).
    func select(_ ids: Set<String>) {
        if ids.count <= 1 { picking = false }
        selections = ids
    }

    /// Changer de rubrique : la fiche se vide, un changement de mot de passe en cours se ferme (il se reprend plus tard).
    func go(_ to: Filter) {
        passwordChange = nil; openPill = nil; sukiOpen = nil
        filter = to
        picking = false
        selections = []
    }

    /// Changer un mot de passe pas à pas, dans la fenêtre.
    func startPasswordChange(_ itemId: String? = nil) {
        openPill = nil; sukiOpen = nil
        passwordChange = PasswordChangeRequest(itemId: itemId)
    }

    // MARK: Retour et suivant

    /// Endroit visité : une rubrique et l'élément affiché.
    private struct Place: Equatable { let filter: Filter; let selection: String? }

    var canGoBack: Bool { placeIndex > 0 }
    var canGoForward: Bool { placeIndex < places.count - 1 }

    /// Note l'endroit affiché. Une visite après un retour efface la suite, comme dans un navigateur.
    func recordPlace() {
        guard selections.count <= 1, !picking else { return }
        if let id = selections.first, id != viewedId { home.viewed(id) }
        viewedId = selections.first
        let here = Place(filter: filter, selection: selections.first)
        guard places.indices.contains(placeIndex) else { places = [here]; placeIndex = 0; return }
        guard places[placeIndex] != here else { return }
        // Changer de rubrique vide la sélection dans la foulée : une seule étape pour les deux.
        places = Array(places.prefix(placeIndex + 1).suffix(50)) + [here]
        placeIndex = places.count - 1
    }

    func goBack() { visit(placeIndex - 1) }
    func goForward() { visit(placeIndex + 1) }

    private func visit(_ index: Int) {
        guard places.indices.contains(index) else { return }
        placeIndex = index
        passwordChange = nil; openPill = nil; sukiOpen = nil
        picking = false
        filter = places[index].filter
        selections = places[index].selection.map { [$0] } ?? []
    }

    private func forgetPlaces() { places = []; placeIndex = 0 }

    func selectAllVisible() {
        let ids = unsorted().map(\.id)
        guard !ids.isEmpty else { return }
        select(Set(ids))
    }

    // MARK: Modifications

    func newItem(_ c: Category) {
        guard let v = vault else { return }
        var item = Item.new(category: c, vaultId: preferredVaultId(v), by: v.profileName)
        if c == .login, UserDefaults.standard.object(forKey: "prefillUsername") as? Bool ?? true {
            let name = Self.suggestedUsername(in: v)
            if !name.isEmpty { item.setField("username", name) }
        }
        editingInSettings = settingsInFront
        editing = item
        editingIsNew = true
    }

    /// Coffre proposé pour un nouvel élément : celui choisi dans les réglages, sinon le coffre personnel.
    private func preferredVaultId(_ v: Vault) -> String {
        let wanted = UserDefaults.standard.string(forKey: "defaultVaultId") ?? ""
        if !wanted.isEmpty, v.vaults.contains(where: { $0.id == wanted && v.canEdit($0.id) }) { return wanted }
        return v.defaultVaultId
    }

    /// Nom d'utilisateur le plus souvent utilisé, sinon l'e-mail du profil.
    static func suggestedUsername(in v: Vault) -> String {
        var counts: [String: Int] = [:]
        for it in v.activeItems where it.category == .login {
            let u = it.field("username")
            if !u.isEmpty { counts[u, default: 0] += 1 }
        }
        if let best = counts.max(by: { $0.value < $1.value })?.key { return best }
        return v.data["profile"]?["email"]?.string ?? ""
    }

    func edit(_ item: Item) { editingInSettings = settingsInFront; editing = item; editingIsNew = false }

    /// Une erreur remonte à l'éditeur, qui reste ouvert : la saisie n'est pas perdue.
    func save(_ item: Item) throws {
        guard let v = vault else { return }
        defer { refresh() }
        if let old = v.item(item.id), old.vaultId != item.vaultId { try v.batch { try v.upsert(item) } }
        else { try v.upsert(item) }
        if filter == .home && editingIsNew { filter = .all }
        if filter != .home { picking = false; selections = [item.id] }
        editing = nil
    }

    /// Ouvre une fiche depuis l'accueil : la liste complète, sur cet élément.
    func openFromHome(_ id: String) {
        search = ""; listCategory = nil; listNeed = nil
        go(.all)
        selection = id
    }

    func togglePin(_ pin: String) {
        HomeLayout.flip(&home.pins, pin)
        show(home.isPinned(pin) ? L("Épinglé sur l'accueil") : L("Retiré de l'accueil"))
    }

    /// Entrée dans la recherche : le premier résultat s'ouvre.
    func openFirstResult() {
        guard ready, !search.trimmingCharacters(in: .whitespaces).isEmpty, let first = displayed.first else { return }
        select([first.id])
    }

    /// Rubrique montrée à l'ouverture du coffre (Réglages › Général).
    static var opening: Filter {
        switch UserDefaults.standard.string(forKey: "openFilter") {
        case "all": return .all
        case "favorites": return .favorites
        default: return .home
        }
    }

    /// Action qui retire des éléments de la liste affichée. Si la fiche ouverte en fait partie, celle d'à côté s'ouvre, là où on
    /// en était ; sinon elle reste.
    @discardableResult
    private func removing(_ action: (Vault) throws -> Void) -> Bool {
        let before = displayed.map(\.id), open = openId
        // La ligne retirée s'efface, les autres glissent à leur place.
        guard withAnimation(Motion.move, { run(nil, action) }) else { return false }
        let after = displayed.map(\.id)
        picking = false
        if let open, after.contains(open) { selections = [open] }
        else if filter != .sentinel, filter != .home, !after.isEmpty, let at = before.firstIndex(where: { $0 == open }) {
            selections = [after[min(at, after.count - 1)]]
        } else { selections = [] }
        return true
    }

    /// Fichier .coffre-partage d'un coffre partagé, choisi à la main (introuvable automatiquement sur ce Mac).
    func chooseSharedFile(_ vaultId: String) {
        guard let v = vault else { return }
        let panel = NSOpenPanel()
        panel.title = L("Fichier du coffre partagé")
        panel.message = L("Choisis le fichier .coffre-partage de ce coffre (dans le dossier synchronisé où il est partagé).")
        panel.allowedContentTypes = [UTType(filenameExtension: "coffre-partage") ?? .data]
        panel.allowsOtherFileTypes = true
        guard panel.runModal() == .OK, let url = panel.url else { return }
        do { try v.setSharedFile(vaultId, url: url); refresh(); show(L("Coffre partagé ouvert")) }
        catch { self.error = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription }
    }

    func move(_ item: Item, to vaultId: String) {
        guard item.vaultId != vaultId else { return }
        var moved = item
        moved.vaultId = vaultId
        perform { v in try v.batch { try v.upsert(moved) } }
    }

    func duplicate(_ item: Item) {
        let copy = item.duplicate(title: L("\(item.title) (copie)"))
        guard run(L("Copie créée"), { try $0.upsert(copy) }) else { return }
        if filter == .home { openFromHome(copy.id) } else { picking = false; selections = [copy.id] }
    }

    func toggleFavorite(_ item: Item) { perform { try $0.setFavorite(item.id, !item.fav) } }
    func trash(_ item: Item) {
        guard removing({ try $0.moveToTrash(item.id) }) else { return }
        show(L("Élément dans la corbeille"), undo: ToastAction(label: L("Annuler")) { [weak self] in
            if self?.run(nil, { try $0.restore(item.id) }) == true { self?.reopen(item.id) }
        })
    }
    func restore(_ item: Item) { removing { try $0.restore(item.id) } }

    /// « Annuler » : l'élément revenu dans la liste s'ouvre de nouveau.
    private func reopen(_ id: String) {
        if filter == .expiring && analysing {
            let started = session, before = selections
            Task { [weak self] in
                await self?.analysed()
                guard let self, self.session == started, self.selections == before else { return }
                self.reopen(id)
            }
            return
        }
        if passwordChange == nil, !picking, filter != .home, unsorted().contains(where: { $0.id == id }) { selections = [id] }
    }
    func archive(_ item: Item, _ on: Bool) {
        guard removing({ try $0.setArchived(item.id, on) }) else { return }
        show(on ? L("Élément archivé") : L("Élément sorti des archives"), undo: on ? ToastAction(label: L("Annuler")) { [weak self] in
            if self?.run(nil, { try $0.setArchived(item.id, false) }) == true { self?.reopen(item.id) }
        } : nil)
    }
    func purge(_ item: Item) { removing { try $0.purge(item.id) } }

    // MARK: Actions groupées

    private func editable(_ items: [Item]) -> [Item] {
        items.filter { vault?.canEdit($0.vaultId) ?? false }
    }

    func bulkFavorite(_ on: Bool) {
        let list = editable(selectedItems)
        guard !list.isEmpty else { return }
        guard bulk({ v in for it in list { try v.setFavorite(it.id, on) } }) else { return }
        show(on ? L("Ajoutés aux favoris") : L("Retirés des favoris"))
    }

    func bulkTrash() {
        let list = editable(selectedItems.filter { $0.deletedAt == nil })
        guard !list.isEmpty else { return }
        let ids = list.map(\.id)
        guard removing({ v in try v.batch { for id in ids { try v.moveToTrash(id) } } }) else { return }
        show(ids.count == 1 ? L("Élément dans la corbeille") : L("\(ids.count) éléments dans la corbeille"), undo: ToastAction(label: L("Annuler")) { [weak self] in
            self?.bulk { v in for id in ids { try v.restore(id) } }
        })
    }

    func bulkRestore() {
        let list = editable(selectedItems.filter { $0.deletedAt != nil })
        guard !list.isEmpty else { return }
        guard removing({ v in try v.batch { for it in list { try v.restore(it.id) } } }) else { return }
        show(list.count == 1 ? L("Élément restauré") : L("\(list.count) éléments restaurés"))
    }

    func bulkPurge() {
        let list = editable(selectedItems.filter { $0.deletedAt != nil })
        guard !list.isEmpty else { return }
        let ids = list.map(\.id)
        guard removing({ v in try v.batch { for id in ids { try v.purge(id) } } }) else { return }
        show(ids.count == 1 ? L("Élément supprimé") : L("\(ids.count) éléments supprimés"))
    }

    func bulkArchive(_ on: Bool) {
        let list = editable(selectedItems.filter { $0.deletedAt == nil })
        guard !list.isEmpty else { return }
        let ids = list.map(\.id)
        guard removing({ v in try v.batch { for id in ids { try v.setArchived(id, on) } } }) else { return }
        show(on ? L("Éléments archivés") : L("Éléments sortis des archives"), undo: on ? ToastAction(label: L("Annuler")) { [weak self] in
            self?.bulk { v in for id in ids { try v.setArchived(id, false) } }
        } : nil)
    }

    func bulkMove(to vaultId: String, name: String) {
        let list = editable(selectedItems.filter { $0.deletedAt == nil && $0.vaultId != vaultId })
        guard !list.isEmpty else { return }
        let ok = bulk { v in
            for it in list {
                var moved = it
                moved.vaultId = vaultId
                try v.upsert(moved)
            }
        }
        if ok { show(list.count == 1 ? L("Élément déplacé dans \(name)") : L("\(list.count) éléments déplacés dans \(name)")) }
    }

    func bulkAddTag(_ tag: String) {
        let clean = tag.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !clean.isEmpty else { return }
        let list = editable(selectedItems.filter { $0.deletedAt == nil && !$0.tags.contains { SearchText.fold($0) == SearchText.fold(clean) } })
        guard !list.isEmpty else { return }
        guard bulk({ v in
            for it in list {
                var copy = it
                copy.tags = it.tags + [clean]
                try v.upsert(copy)
            }
        }) else { return }
        show(L("Tag « \(clean) » ajouté"))
    }

    /// Plusieurs modifications, enregistrées en une seule fois.
    @discardableResult
    private func bulk(_ action: (Vault) throws -> Void) -> Bool { run(nil) { v in try v.batch { try action(v) } } }

    private func perform(_ action: (Vault) throws -> Void) { run(nil, action) }

    // MARK: Presse-papiers

    /// Copie ; une valeur secrète est effacée du presse-papiers après le délai choisi (si elle y est encore).
    /// `announced` : la pilule de Suki le dit déjà au-dessus des autres apps, la fenêtre ne le répète pas.
    func copy(_ value: String, secret: Bool, what: String = L("Copié"), announced: Bool = false, mark: String? = nil) {
        let pb = NSPasteboard.general
        pb.clearContents()
        pb.setString(value, forType: .string)
        if secret {
            // Exclure de l'historique des gestionnaires de presse-papiers qui respectent cette convention.
            pb.setString("", forType: NSPasteboard.PasteboardType("org.nspasteboard.ConcealedType"))
        }
        clipboardChange = pb.changeCount
        copied = mark.map { CopiedMark(key: $0, seconds: secret ? clipboardSeconds : 0) }
        if let now = copied {
            DispatchQueue.main.asyncAfter(deadline: .now() + (now.seconds > 0 ? Double(now.seconds) : 1.5)) { [weak self] in
                if self?.copied?.id == now.id { self?.copied = nil }
            }
        }
        if !announced { show(secret && clipboardSeconds > 0 ? L("\(what) · effacé dans \(clipboardSeconds) s") : what, secret: secret) }
        guard secret, clipboardSeconds > 0 else { return }
        let change = clipboardChange
        DispatchQueue.main.asyncAfter(deadline: .now() + .seconds(clipboardSeconds)) {
            if NSPasteboard.general.changeCount == change { NSPasteboard.general.clearContents() }
        }
    }

    /// Message court, le temps de le lire selon sa longueur. « Annuler » reste 10 secondes ; un autre message entre-temps passe
    /// devant, puis « Annuler » revient (mêmes durées que Windows).
    func show(_ message: String, undo: ToastAction? = nil, secret: Bool = false) {
        if let undo { lastUndo = (message, undo, Date().addingTimeInterval(10)) }
        present(message, undo, secret, undo != nil ? 10 : min(9, max(2.6, 1.4 + Double(message.count) * 0.055)))
    }

    private func present(_ message: String, _ undo: ToastAction?, _ secret: Bool, _ seconds: Double) {
        withAnimation(Motion.pop) {
            toast = message
            toastInSettings = settingsInFront
            toastUndo = undo
            toastSecret = secret
        }
        toastTask?.cancel()
        toastTask = Task { [weak self] in
            try? await Task.sleep(nanoseconds: UInt64(seconds * 1_000_000_000))
            guard !Task.isCancelled, let self else { return }
            if self.toastUndo == nil, let u = self.lastUndo, u.until.timeIntervalSinceNow > 1 {
                self.present(u.text, u.action, false, u.until.timeIntervalSinceNow)
            } else { withAnimation(Motion.pop) { self.dismissToast() } }
        }
    }

    func dismissToast() {
        toastTask?.cancel()
        toast = nil; toastUndo = nil; lastUndo = nil
    }

    // MARK: Fiche (0.4.1)

    var selectedItem: Item? { selection.flatMap { id in items.first { $0.id == id } } }

    /// Ouvre la page « changer le mot de passe » du site (liste d'Apple, sinon /.well-known/change-password).
    func openChangePassword(_ item: Item) {
        let url = item.field("url")
        guard ChangePasswordPage.canOpen(url) else { return }
        if ChangePasswordPage.knownFor(url) == nil { show(L("Recherche de la page du site…")) }
        Task {
            guard let page = await ChangePasswordPage.resolve(url) else { return }
            NSWorkspace.shared.open(page)
        }
    }

    /// « Ne plus proposer » une suggestion de la sécurité de connexion, avec « Annuler » dans le message.
    func ignoreSuggestion(_ item: Item, _ kind: String) {
        let id = item.id
        guard run(nil, { try $0.setAlertIgnored(id, kind, true) }) else { return }
        let leaked = kind == "breached" && breached?.remove(id) != nil
        show(kind == "twofa" || kind == "passkey" ? L("Suggestion ignorée") : L("Alerte ignorée"), undo: ToastAction(label: L("Annuler")) { [weak self] in
            self?.run(nil) { try $0.setAlertIgnored(id, kind, false) }
            if leaked { self?.breached?.insert(id) }
        })
    }

    /// Copie le champ demandé de l'élément sélectionné (raccourcis du menu Élément).
    func copySelected(_ key: String) {
        guard let it = selectedItem, it.deletedAt == nil else { return }
        switch key {
        case "totp":
            let raw = it.field("totp").isEmpty ? (it.custom.first { $0.type == "totp" }?.value ?? "") : it.field("totp")
            if let code = try? Totp.code(raw).code { copy(code, secret: true, what: L("Code copié")) }
        case "password":
            if !it.field("password").isEmpty { copy(it.field("password"), secret: true, what: L("Mot de passe copié")) }
        default:
            let v = it.field("username").isEmpty ? it.field("email") : it.field("username")
            if !v.isEmpty { copy(v, secret: false, what: L("Nom d'utilisateur copié")) }
        }
    }

    // MARK: Mises à jour

    /// Vérifie les fuites (Have I Been Pwned, k-anonymat) si l'option est activée.
    func checkBreaches() async {
        guard breachCheck, phase == .unlocked else { return }
        breachStatus = L("Vérification…")
        let started = session
        let task = Pwned.startCheck(items)
        breachTask?.cancel()
        breachTask = task
        let result = await withTaskCancellationHandler { await task.result } onCancel: { task.cancel() }
        guard started == session, breachTask == task else { return }
        breachTask = nil
        switch result {
        case .success(let found):
            breached = found
            breachStatus = nil
        case .failure(let error):
            breachStatus = L("Service indisponible : \(error.localizedDescription)")
        }
    }

    func checkForUpdates(manual: Bool) async {
        if !manual {
            guard updatesCheck, Date().timeIntervalSince1970 - lastUpdateCheck > 86_400 else { return }
        }
        lastUpdateCheck = Date().timeIntervalSince1970
        do {
            let info = try await UpdateInfo.fetch()
            // Une version sans dmg Mac (publiée pour Windows seulement) n'est pas proposée ici.
            if UpdateInfo.isNewer(info.version, than: UpdateInfo.current) && info.manifest.mac != nil { update = info }
            else if manual { show(L("asukey \(UpdateInfo.current) est à jour")) }
        } catch let e as VaultError where e.code == "UPDATE_SIGNATURE" {
            // Annonce non signée ou mal signée (0.1.5) : rien n'est proposé ni téléchargé.
            if manual { self.error = L("Le site d'asukey annonce une version qui n'est pas signée par l'éditeur d'asukey : elle a été ignorée et rien n'a été téléchargé. Réessaie plus tard ; si le message persiste, ne télécharge rien depuis ce site.") }
        } catch {
            if manual { self.error = L("Impossible de joindre le site d'asukey : \(error.localizedDescription)") }
        }
    }
}

/// Dernière version vue de chaque coffre, gardée dans les préférences de ce Mac (0.1.5).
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
    func forget(_ vaultKey: String) {
        lock.lock(); defer { lock.unlock() }
        var d = UserDefaults.standard.dictionary(forKey: key) ?? [:]
        d[vaultKey] = nil
        UserDefaults.standard.set(d, forKey: key)
    }
}

/// Emplacements des fichiers partagés sur ce Mac (préférences).
final class DefaultsSharedLocations: SharedLocationStore {
    private let key = "sharedLocations"
    func get(_ vaultId: String) -> String? { UserDefaults.standard.dictionary(forKey: key)?[vaultId] as? String }
    func set(_ vaultId: String, _ path: String) {
        var d = UserDefaults.standard.dictionary(forKey: key) ?? [:]
        d[vaultId] = path
        UserDefaults.standard.set(d, forKey: key)
    }
}

/// Bouton d'un message (par exemple « Annuler »).
struct ToastAction {
    let label: String
    let perform: () -> Void
}

/// Coffre affiché dans la fenêtre de gestion.
struct ManagedVault: Identifiable { let id: String }

/// Changer un mot de passe pas à pas : un élément précis, ou tous ceux de la Sentinelle.
struct PasswordChangeRequest: Identifiable {
    let id = UUID()
    var itemId: String?
}
