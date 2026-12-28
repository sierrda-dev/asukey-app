import CoffreKit
import Foundation

/// Le SDK iOS expose aussi un type « Category » (Objective-C) : celui d'asukey est prioritaire.
typealias Category = CoffreKit.Category

/// Groupe d'apps partagé entre asukey et son extension de remplissage automatique (version « asukey + remplissage »,
/// qui demande un compte Apple Developer payant). Dans la version gratuite, tout reste dans l'application.
enum AppGroup {
    /// À changer aussi dans Config/*.entitlements si cet identifiant est déjà pris.
    static let id = "group.dev.sierrda.asukey"

    #if AUTOFILL
    static let enabled = true
    #else
    static let enabled = false
    #endif

    static var defaults: UserDefaults { enabled ? (UserDefaults(suiteName: id) ?? .standard) : .standard }

    static var container: URL? { enabled ? FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: id) : nil }

    /// Copie chiffrée du coffre (voir LocalCache), dans le groupe d'apps pour que le remplissage automatique la lise.
    static var cachedVault: URL? { container?.appendingPathComponent("Library/Application Support/asukey/coffre.vault") }

    /// Dépôt chiffré des clés d'accès créées par le remplissage automatique, que l'app range dans le coffre.
    static var autoFill: AutoFillStore? {
        container.map { AutoFillStore(folder: $0.appendingPathComponent("Library/Application Support/asukey", isDirectory: true)) }
    }
}

/// Copie locale du coffre, chiffrée exactement comme le fichier d'origine (mêmes clés : elle ne s'ouvre qu'avec le
/// mot de passe maître ou Face ID). Elle sert quand le fichier n'est pas joignable (métro, avion, OneDrive ou pCloud
/// qui n'a pas encore téléchargé le fichier) : le coffre s'ouvre alors en lecture seule. Elle est mise à jour après
/// chaque ouverture, enregistrement et synchronisation, protégée par le chiffrement de l'iPhone (illisible quand il
/// est verrouillé) et exclue des sauvegardes.
enum LocalCache {
    static var url: URL {
        if let shared = AppGroup.cachedVault { return shared }
        let support = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        return support.appendingPathComponent("asukey/coffre.vault")
    }

    static var exists: Bool { FileManager.default.fileExists(atPath: url.path) }

    /// Date de la dernière copie (affichée en mode hors ligne).
    static var date: Date? { (try? FileManager.default.attributesOfItem(atPath: url.path))?[.modificationDate] as? Date }

    /// Recopie le fichier d'origine (déjà chiffré), hors du fil principal : la lecture peut attendre le réseau.
    static func update(from source: URL) async {
        let ticket = cache.ticket()
        await Task.detached(priority: .utility) {
            guard let data = try? CoordinatedIO.read(source), !data.isEmpty else { return }
            cache.store(data, ticket: ticket, write: write)
        }.value
    }

    private static let cache = VaultCache()

    static func store(_ data: Data) { cache.store(data, write: write) }

    private static func write(_ data: Data) {
        var dest = url
        try? FileManager.default.createDirectory(at: dest.deletingLastPathComponent(), withIntermediateDirectories: true)
        guard (try? data.write(to: dest, options: [.atomic, .completeFileProtection])) != nil else { return }
        var values = URLResourceValues()
        values.isExcludedFromBackup = true
        try? dest.setResourceValues(values)
    }

    static func remove() { cache.remove { try? FileManager.default.removeItem(at: url) } }
}

/// Emplacement du coffre choisi dans l'app Fichiers (OneDrive, Dropbox, iCloud Drive, Sur mon iPhone) : un signet
/// donne de nouveau accès au même fichier à chaque lancement, sans le copier.
enum VaultLocation {
    private static let bookmarkKey = "vaultBookmark"
    private static let nameKey = "vaultName"

    static var isSet: Bool { AppGroup.defaults.data(forKey: bookmarkKey) != nil }
    static var name: String { AppGroup.defaults.string(forKey: nameKey) ?? "" }

    /// Garde un signet vers le fichier. Avec pCloud (et d'autres services), le fichier choisi dans Fichiers n'est
    /// souvent qu'un emplacement réservé tant qu'il n'a pas été téléchargé : le signet échoue alors avec « le fichier
    /// n'existe pas ». On le crée donc après une lecture coordonnée (qui le télécharge), et on essaie aussi l'adresse
    /// donnée par le coordinateur et un signet minimal.
    static func remember(_ url: URL) throws {
        var lastError: Error?
        func attempt(_ u: URL, _ options: URL.BookmarkCreationOptions) -> Data? {
            do { return try u.bookmarkData(options: options, includingResourceValuesForKeys: nil, relativeTo: nil) }
            catch { lastError = error; return nil }
        }
        var data = attempt(url, []) ?? attempt(url, [.minimalBookmark])
        if data == nil {
            var coordError: NSError?
            NSFileCoordinator().coordinate(readingItemAt: url, options: [], error: &coordError) { u in
                data = attempt(u, []) ?? attempt(u, [.minimalBookmark])
            }
            if let coordError { lastError = coordError }
        }
        guard let data else { throw lastError ?? CocoaError(.fileNoSuchFile) }
        AppGroup.defaults.set(data, forKey: bookmarkKey)
        AppGroup.defaults.set(url.lastPathComponent, forKey: nameKey)
    }

    static func forget() {
        AppGroup.defaults.removeObject(forKey: bookmarkKey)
        AppGroup.defaults.removeObject(forKey: nameKey)
        LocalCache.remove()
    }

    /// Adresse du coffre avec l'accès ouvert ; nil si le signet ne mène plus à rien.
    static func resolve() -> URL? {
        guard let data = AppGroup.defaults.data(forKey: bookmarkKey) else { return nil }
        var stale = false
        guard let url = try? URL(resolvingBookmarkData: data, options: [], relativeTo: nil, bookmarkDataIsStale: &stale) else { return nil }
        _ = url.startAccessingSecurityScopedResource()
        if stale { try? remember(url) }
        return url
    }
}

/// Dossier synchronisé autorisé (0.3.0) : sur iPhone, le signet du coffre ne donne accès qu'à ce fichier. Pour
/// les coffres partagés (fichiers .coffre-partage) et les pièces jointes (dossier « …vault.pj »), il faut l'accès au
/// dossier qui les contient, choisi une fois dans Fichiers (par exemple pCloud › asukey).
enum FolderAccess {
    private static let bookmarkKey = "folderBookmark"
    nonisolated(unsafe) private static var current: URL?

    static var isSet: Bool { AppGroup.defaults.data(forKey: bookmarkKey) != nil }
    static var name: String? { isSet ? AppGroup.defaults.string(forKey: "folderName") : nil }

    static func remember(_ url: URL) throws {
        _ = url.startAccessingSecurityScopedResource()
        let data = try url.bookmarkData(options: [], includingResourceValuesForKeys: nil, relativeTo: nil)
        AppGroup.defaults.set(data, forKey: bookmarkKey)
        AppGroup.defaults.set(url.lastPathComponent, forKey: "folderName")
        current?.stopAccessingSecurityScopedResource()
        current = url
    }

    @discardableResult
    static func resolve() -> URL? {
        if let current { return current }
        guard let data = AppGroup.defaults.data(forKey: bookmarkKey) else { return nil }
        var stale = false
        guard let url = try? URL(resolvingBookmarkData: data, options: [], relativeTo: nil, bookmarkDataIsStale: &stale) else { return nil }
        _ = url.startAccessingSecurityScopedResource()
        current = url
        if stale { try? remember(url) }
        return url
    }

    static func forget() {
        current?.stopAccessingSecurityScopedResource()
        current = nil
        AppGroup.defaults.removeObject(forKey: bookmarkKey)
        AppGroup.defaults.removeObject(forKey: "folderName")
    }

    /// Le dossier autorisé contient-il ce fichier ?
    static func covers(_ file: URL?) -> Bool {
        guard let file, let folder = resolve() else { return false }
        let f = file.resolvingSymlinksInPath().standardizedFileURL.path
        let d = folder.resolvingSymlinksInPath().standardizedFileURL.path
        return f.hasPrefix(d.hasSuffix("/") ? d : d + "/")
    }
}

/// Accès coordonnés aux fichiers (NSFileCoordinator) : le fichier est téléchargé par OneDrive, Dropbox ou iCloud
/// Drive avant d'être lu, et le fournisseur est prévenu quand il est réécrit, pour l'envoyer aux autres appareils.
enum CoordinatedIO {
    static func install() {
        // Réglage Argon2id de la version Windows (64 Mio) : un iPhone ne renforce pas le coffre de lui-même, pour
        // que le remplissage automatique (mémoire limitée) puisse toujours l'ouvrir.
        Kdf.targetOverride = Kdf.default
        FileIO.backups = false
        FileIO.read = { try read($0) }
        FileIO.write = { try write($0, $1) }
    }

    static func read(_ url: URL) throws -> Data {
        var coordError: NSError?
        var result: Result<Data, Error> = .failure(CocoaError(.fileReadUnknown))
        NSFileCoordinator().coordinate(readingItemAt: url, options: [], error: &coordError) { u in
            result = Result { try Data(contentsOf: u) }
        }
        if let coordError { throw coordError }
        return try result.get()
    }

    static func write(_ data: Data, _ url: URL) throws {
        var coordError: NSError?
        var result: Result<Void, Error> = .failure(CocoaError(.fileWriteUnknown))
        NSFileCoordinator().coordinate(writingItemAt: url, options: [.forReplacing], error: &coordError) { u in
            result = Result {
                // Écriture atomique quand le dossier le permet, sinon directement dans le fichier choisi.
                do { try data.write(to: u, options: [.atomic]) } catch { try data.write(to: u, options: []) }
            }
        }
        if let coordError { throw coordError }
        try result.get()
    }
}

extension Error {
    /// Message lisible (en français pour les erreurs d'asukey).
    var readable: String { (self as? LocalizedError)?.errorDescription ?? localizedDescription }
}
