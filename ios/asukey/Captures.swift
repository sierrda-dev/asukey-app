#if CAPTURES
import CoffreKit
import SwiftUI
import UIKit

/// Captures automatiques des écrans (scripts/captures.sh, workflow « Captures iPhone »). Compilé seulement avec
/// `-DCAPTURES` : ce code, qui ouvre un coffre d'exemple sans rien demander, n'est jamais dans l'app distribuée.
@MainActor
enum Captures {
    private static var started = false
    private static var out = URL(fileURLWithPath: "/")

    static func start(_ model: AppModel) {
        let env = ProcessInfo.processInfo.environment
        guard !started, let folder = env["ASUKEY_CAPTURES"], let vault = env["ASUKEY_VAULT"], let password = env["ASUKEY_PASSWORD"] else { return }
        started = true
        out = URL(fileURLWithPath: folder)
        Task {
            await run(model, URL(fileURLWithPath: vault), password)
            try? Data().write(to: out.appendingPathComponent("fini"))
        }
    }

    private static func run(_ model: AppModel, _ vault: URL, _ password: String) async {
        model.autoBackup = false
        let copy = FileManager.default.urls(for: .documentDirectory, in: .userDomainMask)[0].appendingPathComponent("asukey-demo.vault")
        try? FileManager.default.copyItem(at: vault, to: copy)
        for theme in ["light", "dark"] {
            style(theme == "dark" ? .dark : .light)
            model.forgetVault()
            await shot("\(theme)-0-accueil")
            await model.choose(existing: copy)
            await shot("\(theme)-1-verrouillage")
            do { try await model.unlock(password: password, secretKey: nil) } catch { print("Coffre non ouvert : \(error)"); return }
            while model.waking != nil { await wait(0.1) }
            await shot("\(theme)-2-depart")
            model.sukiOpen = model.sukiAdvice
            await shot("\(theme)-3-suki")
            model.sukiOpen = nil
            model.openSentinel = true
            await shot("\(theme)-4-sentinelle")
            model.showSettings = true
            await shot("\(theme)-5-reglages")
            model.showSettings = false
            await wait(0.8)
            model.lock()
        }
    }

    private static func style(_ s: UIUserInterfaceStyle) {
        for scene in UIApplication.shared.connectedScenes { (scene as? UIWindowScene)?.windows.forEach { $0.overrideUserInterfaceStyle = s } }
    }

    static func wait(_ seconds: Double) async { try? await Task.sleep(nanoseconds: UInt64(seconds * 1_000_000_000)) }

    private static func shot(_ name: String, after seconds: Double = 1.5) async {
        await wait(seconds)
        await take(name)
    }

    /// Demande l'image au script et attend qu'elle soit prise.
    private static func take(_ name: String) async {
        let want = out.appendingPathComponent(name + ".want")
        guard (try? Data().write(to: want)) != nil else { print("Demande impossible : \(name)"); return }
        for _ in 0..<400 where FileManager.default.fileExists(atPath: want.path) { await wait(0.05) }
        print(name)
    }
}
#endif
