import Foundation

/// Identifiants d'extension et droits attendus une fois le projet Xcode / signature en place.
/// Voir `docs/MAC-AUTOFILL.md` — la CI compile ce module sans produire d'appex signé.
public enum AutoFillManifest {
    public static let extensionBundleId = "dev.sierrda.asukey.autofill"
    public static let appGroupId = "group.dev.sierrda.asukey"
    public static let principalClass = "CredentialProviderViewController"
}
