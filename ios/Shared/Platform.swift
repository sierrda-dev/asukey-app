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

    /// Copie chiffrée du coffre, lue par le remplissage automatique quand le fichier d'origine n'est pas joignable
    /// (OneDrive pas encore synchronisé…). Elle reste chiffrée exactement comme le fichier d'origine.
    static var cachedVault: URL? { container?.appendingPathComponent("Library/Caches/coffre.vault") }
}

/// Emplacement du coffre choisi dans l'app Fichiers (OneDrive, Dropbox, iCloud Drive, Sur mon iPhone) : un signet
/// donne de nouveau accès au même fichier à chaque lancement, sans le copier.
enum VaultLocation {
    private static let bookmarkKey = "vaultBookmark"
    private static let nameKey = "vaultName"

    static var isSet: Bool { AppGroup.defaults.data(forKey: bookmarkKey) != nil }
    static var name: String { AppGroup.defaults.string(forKey: nameKey) ?? "" }

    static func remember(_ url: URL) throws {
        let data = try url.bookmarkData(options: [], includingResourceValuesForKeys: nil, relativeTo: nil)
        AppGroup.defaults.set(data, forKey: bookmarkKey)
        AppGroup.defaults.set(url.lastPathComponent, forKey: nameKey)
    }

    static func forget() {
        AppGroup.defaults.removeObject(forKey: bookmarkKey)
        AppGroup.defaults.removeObject(forKey: nameKey)
        if let c = AppGroup.cachedVault { try? FileManager.default.removeItem(at: c) }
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
