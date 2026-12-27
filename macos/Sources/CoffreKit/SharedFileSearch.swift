import Foundation

/// Recherche des fichiers .coffre-partage introuvables à leur emplacement connu. Un seul parcours sert à tous les
/// coffres manquants d'une ouverture, et chaque fichier trouvé n'est lu qu'une fois.
struct SharedFileSearch {
    /// Plafond par dossier de départ. nil : sans plafond.
    struct Limit {
        var entries: Int
        var seconds: TimeInterval
        var totalSeconds: TimeInterval
    }

    static let macLimit = Limit(entries: 20_000, seconds: 0.5, totalSeconds: 1.5)

    private let candidates: [URL]
    private var ids: [String: String?] = [:]

    init(roots: [URL], limit: Limit?) {
        let fm = FileManager.default
        let begin = Date()
        var found: [URL] = []
        var seen = Set<String>()
        var walked = Set<String>()
        for root in roots where fm.fileExists(atPath: root.path) {
            let rootPath = root.standardizedFileURL.path
            if limit != nil {
                if walked.contains(rootPath) { continue }
                if Date().timeIntervalSince(begin) > limit!.totalSeconds { break }
            }
            guard let e = fm.enumerator(at: root, includingPropertiesForKeys: [.isRegularFileKey], options: [.skipsHiddenFiles, .skipsPackageDescendants]) else { continue }
            let start = Date()
            var visited = 0
            for case let f as URL in e {
                if let limit {
                    visited += 1
                    if visited > limit.entries { break }
                    if visited % 256 == 0 {
                        let now = Date()
                        if now.timeIntervalSince(start) > limit.seconds || now.timeIntervalSince(begin) > limit.totalSeconds { break }
                    }
                    if e.level == 1, !walked.isEmpty, walked.contains(f.standardizedFileURL.path) { e.skipDescendants(); continue }
                }
                if e.level > 5 { e.skipDescendants(); continue }
                guard f.pathExtension.lowercased() == ShareCrypto.fileExtension, seen.insert(f.path).inserted else { continue }
                found.append(f)
                if found.count > 200 { break }
            }
            walked.insert(rootPath)
        }
        candidates = found
    }

    /// Même nom d'abord, puis n'importe quel fichier du même coffre (vérifié par son identifiant).
    mutating func find(_ vaultId: String, name: String) -> URL? {
        let ordered = candidates.filter { $0.lastPathComponent == name } + candidates.filter { $0.lastPathComponent != name }
        for f in ordered {
            let id: String?
            if let known = ids[f.path] { id = known }
            else {
                id = (try? String(contentsOf: f, encoding: .utf8)).flatMap { ShareCrypto.vaultId(ofFile: $0) }
                ids[f.path] = .some(id)
            }
            if id == vaultId { return f }
        }
        return nil
    }
}

/// Coffres partagés cherchés sans succès depuis le lancement : on ne reparcourt pas les dossiers à chaque ouverture.
final class SharedSearchMemory: @unchecked Sendable {
    static let shared = SharedSearchMemory()
    static let pause: TimeInterval = 15 * 60
    private let lock = NSLock()
    private var missed: [String: Date] = [:]

    func recentlyMissed(_ key: String, now: Date = Date()) -> Bool {
        lock.lock(); defer { lock.unlock() }
        guard let at = missed[key] else { return false }
        return now.timeIntervalSince(at) < SharedSearchMemory.pause
    }

    func record(_ key: String, found: Bool, now: Date = Date()) {
        lock.lock(); defer { lock.unlock() }
        missed[key] = found ? nil : now
    }
}
