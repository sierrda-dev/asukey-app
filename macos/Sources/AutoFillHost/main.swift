// Point d'entrée de l'extension de remplissage (asukey-autofill.appex). SwiftPM ne sait pas construire d'extension : ce
// programme passe la main au système, qui lit Resources/AutoFill-Info.plist et crée CredentialProviderViewController.
// Assemblage et signature : scripts/build-app.sh.
import CoffreAutoFill
import Foundation

#if CAPTURES
let env = ProcessInfo.processInfo.environment
guard let vault = env["ASUKEY_VAULT"], let password = env["ASUKEY_PASSWORD"], let out = env["ASUKEY_CAPTURES"] else { exit(2) }
do {
    try await AutoFillCaptures.run(vault: URL(fileURLWithPath: vault), password: password, out: URL(fileURLWithPath: out))
} catch { print("Remplissage : raté, \(error)"); exit(1) }
#else
@_silgen_name("NSExtensionMain")
private func NSExtensionMain(_ argc: Int32, _ argv: UnsafeMutablePointer<UnsafeMutablePointer<CChar>?>) -> Int32

exit(NSExtensionMain(CommandLine.argc, CommandLine.unsafeArgv))
#endif
