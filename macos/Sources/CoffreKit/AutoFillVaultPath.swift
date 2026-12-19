import Foundation

/// Chemin du coffre partagé entre l'app et l'extension Credential Provider
/// (App Group si signé ; sinon UserDefaults standard de l'app).
public enum AutoFillVaultPath {
    public static let appGroupId = "group.dev.sierrda.asukey"
    private static let pathKey = "autofillVaultPath"

    public static var defaults: UserDefaults {
        UserDefaults(suiteName: appGroupId) ?? .standard
    }

    public static func remember(_ url: URL) {
        defaults.set(url.standardizedFileURL.path, forKey: pathKey)
        UserDefaults.standard.set(url.standardizedFileURL.path, forKey: pathKey)
    }

    public static func forget() {
        defaults.removeObject(forKey: pathKey)
        UserDefaults.standard.removeObject(forKey: pathKey)
    }

    public static func resolve() -> URL? {
        let path = defaults.string(forKey: pathKey) ?? UserDefaults.standard.string(forKey: pathKey)
        guard let path, !path.isEmpty else { return nil }
        let url = URL(fileURLWithPath: path)
        return FileManager.default.fileExists(atPath: url.path) ? url : nil
    }
}
