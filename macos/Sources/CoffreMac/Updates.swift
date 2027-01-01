import AppKit
import CoffreKit
import Foundation

/// Dernière version publiée (version.json sur le site de Coffre, commun à Windows et macOS), signée par l'éditeur
/// (0.1.5). La mise à jour télécharge le dmg, vérifie son empreinte SHA-256 (couverte par la signature) puis
/// l'ouvre : il reste à glisser Coffre dans Applications.
struct UpdateInfo: Identifiable, Sendable {
    static let manifestURL = "https://sierrda-dev.github.io/asukey/version.json"
    static let signatureURL = "https://sierrda-dev.github.io/asukey/version.sig"
    static let releasesURL = URL(string: "https://github.com/sierrda-dev/asukey/releases/latest")!

    let manifest: ReleaseManifest
    var version: String { manifest.version }
    var notes: [String] { manifest.notes }
    var id: String { version }

    /// Version de cette application (Info.plist), « 0.1.5 ».
    static var current: String { Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0.0.0" }

    private static func get(_ url: String) async throws -> (Data, Int) {
        var req = URLRequest(url: URL(string: url + "?t=\(Int(Date().timeIntervalSince1970 / 60))")!)
        req.timeoutInterval = 10
        req.cachePolicy = .reloadIgnoringLocalCacheData
        req.setValue("asukey-mac/\(current)", forHTTPHeaderField: "User-Agent")
        let (data, resp) = try await URLSession.shared.data(for: req)
        return (data, (resp as? HTTPURLResponse)?.statusCode ?? 0)
    }

    /// Lève VaultError("UPDATE_SIGNATURE") si la signature manque ou ne correspond pas.
    static func fetch() async throws -> UpdateInfo {
        let (data, status) = try await get(manifestURL)
        guard status == 200 else { throw URLError(.badServerResponse) }
        var signature: String?
        if ReleaseSignature.configured {
            let (sig, s) = try await get(signatureURL)
            signature = s == 200 ? String(data: sig, encoding: .utf8) : nil
        }
        return UpdateInfo(manifest: try ReleaseManifest.verified(data, signature: signature))
    }

    /// Télécharge le dmg dans Téléchargements, vérifie son empreinte, puis l'ouvre dans le Finder.
    func downloadAndOpen() async throws -> URL {
        guard let link = manifest.mac else { throw VaultError("UPDATE", L("Cette version n'a pas encore de version Mac")) }
        let expected = manifest.macSha256
        if ReleaseSignature.configured && expected == nil { throw VaultError("UPDATE_SIGNATURE", L("Empreinte du fichier Mac absente de l'annonce signée")) }
        let (tmp, resp) = try await URLSession.shared.download(from: link)
        defer { try? FileManager.default.removeItem(at: tmp) }
        guard (resp as? HTTPURLResponse)?.statusCode == 200 else { throw URLError(.badServerResponse) }
        if let expected, try ReleaseSignature.sha256(fileAt: tmp) != expected {
            throw VaultError("UPDATE_SIGNATURE", L("Le fichier téléchargé ne correspond pas à l'empreinte signée : il a été supprimé"))
        }
        let downloads = FileManager.default.urls(for: .downloadsDirectory, in: .userDomainMask).first ?? FileManager.default.temporaryDirectory
        let dest = downloads.appendingPathComponent(link.lastPathComponent)
        try? FileManager.default.removeItem(at: dest)
        try FileManager.default.moveItem(at: tmp, to: dest)
        NSWorkspace.shared.open(dest)
        return dest
    }

    static func isNewer(_ candidate: String, than current: String) -> Bool {
        func parts(_ s: String) -> [Int] {
            let core = s.trimmingCharacters(in: CharacterSet(charactersIn: "vV")).split(separator: "-").first.map(String.init) ?? s
            return core.split(separator: ".").map { Int($0) ?? 0 } + [0, 0, 0, 0]
        }
        let a = parts(candidate), b = parts(current)
        for i in 0..<4 where a[i] != b[i] { return a[i] > b[i] }
        return false
    }
}
