#if CAPTURES
import CoffreKit
import SwiftUI
import UIKit

/// Captures automatiques des écrans (scripts/captures.sh, workflow « Captures iPhone »). Compilé seulement avec
/// `-DCAPTURES` : ce code, qui ouvre un coffre d'exemple sans rien demander, n'est jamais dans l'app distribuée.
@MainActor
enum Captures {
    /// Une touche tapée sur l'écran verrouillé, pour photographier la vague.
    static let typing = Notification.Name("captures.saisie")
    /// Fait comme si Face ID était configuré, ce que le simulateur ne propose pas.
    static var faceID = false
    /// Montre un coffre partagé dont le fichier ne s'ouvre pas.
    static var brokenVault = false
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
        await wait(40)   // le simulateur finit de démarrer : avant, les images ont du retard
        for theme in ["light", "dark"] {
            style(theme == "dark" ? .dark : .light)
            model.forgetVault()
            await welcome(model, theme, copy, password)
            await lock(model, theme, password)
            await screens(model, theme)
            model.lock()
            await wait(0.6)
        }
    }

    private static func welcome(_ model: AppModel, _ theme: String, _ copy: URL, _ password: String) async {
        await take("\(theme)-01-accueil-reveil")
        await shot("\(theme)-02-accueil-bonjour", after: 3)
        guard let g = Guide.current else { print("Accueil absent"); return }
        g.go(.name); g.firstName = "Eric"
        await shot("\(theme)-03-accueil-prenom")
        g.go(.password); g.suggest()
        await shot("\(theme)-04-accueil-mot-de-passe")
        g.go(.kit)
        await shot("\(theme)-05-accueil-kit")
        g.go(.importing)
        await shot("\(theme)-06-accueil-import")
        g.note("12 éléments importés")
        await shot("\(theme)-07-accueil-importe")
        g.go(.done)
        await shot("\(theme)-08-accueil-bilan")
        g.go(.place)
        await shot("\(theme)-09-accueil-autre-appareil")
        guard await model.prepare(copy) else { print("Coffre non lu"); return }
        g.file = copy.lastPathComponent
        g.go(.open)
        await shot("\(theme)-10-accueil-ouvrir")
        // Vrai parcours : ouverture, puis Suki rejoint sa place.
        Motion.pace = 25
        g.password = password
        await g.open(model)
        await shot("\(theme)-11-accueil-arrivee", after: 3)
        while model.waking != nil { await wait(0.1) }
        Motion.pace = 1
        model.lock()
    }

    private static func lock(_ model: AppModel, _ theme: String, _ password: String) async {
        await shot("\(theme)-12-verrouillage")
        model.scanning = true
        await shot("\(theme)-16-face-id", after: 2)
        faceID = true
        model.scanning = false
        await shot("\(theme)-17-face-id-refuse", after: 2)
        faceID = false
        model.objectWillChange.send()
        Motion.pace = 12
        for _ in 0..<5 { NotificationCenter.default.post(name: typing, object: nil); await wait(0.15) }
        await take("\(theme)-13-verrouillage-saisie")
        do { try await model.unlock(password: password, secretKey: nil) } catch { print("Coffre non ouvert : \(error)"); return }
        await shot("\(theme)-14-reveil", after: 7)
        Motion.pace = 40
        while model.waking == .rising { await wait(0.05) }
        await shot("\(theme)-15-trajet", after: 8)
        while model.waking != nil { await wait(0.1) }
        Motion.pace = 1
    }

    private static func screens(_ model: AppModel, _ theme: String) async {
        for it in model.items.filter({ $0.isActive }).prefix(3) { model.viewed(it) }
        model.sukiItemId = nil
        await shot("\(theme)-20-accueil")
        model.openPill = .account
        await shot("\(theme)-21-compte")
        model.openPill = .newItem
        await shot("\(theme)-22-nouvel-element")
        model.openPill = nil
        model.sukiPage = .menu
        await shot("\(theme)-50-pilule")
        model.sukiPage = .add
        await shot("\(theme)-51-pilule-ajouter")
        model.sukiPage = .ask
        await shot("\(theme)-52-demander")
        let coded = model.items.first { $0.isActive && !$0.field("totp").isEmpty }?.title ?? ""
        for (n, q) in ["code \(coded)", "qu'est-ce qui expire", "un mot de passe solide", "ajoute une carte", "zzzzzz"].enumerated() {
            model.sukiQuery = q
            await shot("\(theme)-53-demander-\(n + 1)")
        }
        model.sukiPage = .mission
        await shot("\(theme)-54-mission")
        model.sukiPage = nil
        await wait(0.5)
        if let it = PasswordChangeFlow(report: model.sentinel, canEdit: { model.canEdit($0) }).step.flatMap({ model.item($0.id) }), model.setPendingPassword(it, "Exemple-de-mot-7-neuf") {
            model.sukiPage = .menu
            await shot("\(theme)-55-mission-reprendre")
            model.sukiPage = .mission
            await shot("\(theme)-56-mission-confirmer")
            model.sukiPage = nil
            _ = model.setPendingPassword(it, nil)
        }
        await wait(0.5)
        model.copy("exemple", secret: true, what: "Mot de passe copié")
        await shot("\(theme)-24-message", after: 0.8)
        if theme == "light" { vaultLook(model) }
        model.tab = .items
        await shot("\(theme)-25-elements", after: 3)
        brokenVault = true
        model.objectWillChange.send()
        await shot("\(theme)-29-coffre-illisible")
        brokenVault = false
        model.itemsPath = [.filter(.all)]
        await shot("\(theme)-26-liste")
        model.openPill = .filter
        await shot("\(theme)-27-filtrer")
        model.openPill = nil
        model.selecting = true
        await shot("\(theme)-28-selection")
        model.selecting = false
        let r = model.sentinel
        let first = r.reused.first ?? r.weak.first ?? model.items.first { $0.category == .login }
        if let first {
            model.itemsPath = [.filter(.all), .item(first.id)]
            await shot("\(theme)-30-fiche", after: 2.5)
            model.sukiOpen = model.sukiAdvice
            await shot("\(theme)-23-suki")
            model.sukiOpen = nil
            model.openPill = .options
            await shot("\(theme)-31-options")
            model.openPill = nil
            model.breached = [first.id]
            await shot("\(theme)-32-fuite")
            model.passwordChange = PasswordChangeRequest(itemId: first.id)
            await shot("\(theme)-33-changer", after: 2)
            model.passwordChange = nil
            model.breached = nil
            await wait(1)
        }
        for (n, c) in [(34, Category.card), (35, .wifi)] {
            guard let it = model.items.first(where: { $0.isActive && $0.category == c }) else { continue }
            model.itemsPath = [.item(it.id)]
            await shot("\(theme)-\(n)-fiche-\(c.rawValue)", after: 2.5)
        }
        if let it = model.items.first(where: { $0.isActive && $0.category == .login && !$0.field("totp").isEmpty }) {
            model.itemsPath = [.item(it.id)]
            await shot("\(theme)-36-fiche-2fa", after: 2.5)
            model.edit(it)
            await shot("\(theme)-37-modifier", after: 2)
            model.editing = nil
            await wait(1)
        }
        model.itemsPath = []
        await wait(1.5)
        model.tab = .sentinel
        await shot("\(theme)-40-sentinelle", after: 2)
        model.tab = .search
        await shot("\(theme)-41-recherche", after: 2)
        model.tab = .home
        await wait(0.6)
        model.showSettings = true
        await shot("\(theme)-42-reglages", after: 2)
        model.showSettings = false
        await wait(0.8)
        let scenes = UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }
        if let ref = model.vault?.vaults.first, let root = scenes.first?.windows.first?.rootViewController {
            root.present(UIHostingController(rootView: VaultEditSheet(vaultId: ref.id).environmentObject(model)), animated: false)
            await shot("\(theme)-45-coffre", after: 2)
            root.dismiss(animated: false)
            await wait(0.8)
        }
        model.showGenerator = true
        await shot("\(theme)-43-generateur", after: 2)
        model.showGenerator = false
        await wait(0.8)
        model.showProfile = true
        await shot("\(theme)-44-compte", after: 2)
        model.showProfile = false
        await wait(0.8)
    }

    /// Deux coffres du même bleu, jamais vus sur cet iPhone : le second doit changer de couleur. Le premier prend une icône.
    private static func vaultLook(_ model: AppModel) {
        guard let refs = model.vault?.vaults, refs.count > 1, let first = refs.first else { print("Coffres : raté"); return }
        for ref in refs.prefix(2) { try? model.vault?.renameVault(ref.id, name: ref.name, color: "#1a6ef5") }
        UserDefaults.standard.removeObject(forKey: AppModel.settledColorsKey)
        model.spreadVaultColors()
        let colors = model.vault?.vaults.map(\.color) ?? []
        print("Couleurs différentes : \(Set(colors).count == refs.count ? "ok" : "raté") \(colors)")
        model.updateVault(first.id, name: first.name, color: "#1a6ef5", icon: "home")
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
        for _ in 0..<1200 where FileManager.default.fileExists(atPath: want.path) { await wait(0.05) }
        print(name)
    }
}
#endif
