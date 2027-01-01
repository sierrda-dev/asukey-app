import Foundation

/// Archives zip (sauvegardes, Mode voyage, import .1pux) avec l'outil « ditto » de macOS : archives standard,
/// lisibles par la version Windows, sans fichiers « __MACOSX ». Sur iPhone (pas de « ditto »), ZipLite.
enum Zip {
    /// Crée `zip` avec le contenu du dossier `folder` (à la racine de l'archive).
    static func create(from folder: URL, to zip: URL) throws {
        try? FileManager.default.removeItem(at: zip)
        #if !os(macOS)
        try ZipLite.create(from: folder, to: zip)
        return
        #else
        try run(["-c", "-k", "--norsrc", "--noextattr", "--noqtn", folder.path, zip.path])
        #endif
    }

    /// Extrait `zip` dans un dossier temporaire neuf, renvoyé (à supprimer par l'appelant).
    static func extract(_ zip: URL) throws -> URL {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("asukey-" + UUID().uuidString)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        #if !os(macOS)
        do { try ZipLite.extract(zip, to: dir) }
        catch { try? FileManager.default.removeItem(at: dir); throw error }
        return dir
        #else
        do { try run(["-x", "-k", "--norsrc", "--noqtn", zip.path, dir.path]) }
        catch { try? FileManager.default.removeItem(at: dir); throw error }
        return dir
        #endif
    }

    static func tempFolder() throws -> URL {
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("asukey-" + UUID().uuidString)
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        return dir
    }

    private static func run(_ args: [String]) throws {
        #if os(macOS)
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/bin/ditto")
        p.arguments = args
        let err = Pipe()
        p.standardError = err
        p.standardOutput = FileHandle.nullDevice
        try p.run()
        p.waitUntilExit()
        guard p.terminationStatus == 0 else {
            let msg = String(decoding: err.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines)
            throw VaultError("ZIP", msg.isEmpty ? L("Archive zip illisible ou impossible à écrire") : L("Archive zip : \(msg)"))
        }
        #else
        throw VaultError("ZIP", L("Les archives zip ne sont pas encore disponibles sur cet appareil"))
        #endif
    }
}
