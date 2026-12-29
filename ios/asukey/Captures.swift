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
    /// Ouvre (true) ou ferme la barre latérale de l'iPad.
    static let menu = Notification.Name("captures.menu")
    /// Montre le bas de l'accueil (true), ou revient en haut.
    static let bottom = Notification.Name("captures.bas")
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
            if let poses = env["ASUKEY_POSES"] { await formats(model, URL(fileURLWithPath: vault), password, poses.split(separator: ",").map(String.init)) }
            else { await run(model, URL(fileURLWithPath: vault), password) }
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

    /// Les mêmes écrans dans chaque posture d'un appareil : portrait et paysage sont demandés à iOS ; pour les autres (ferme, demi,
    /// ouvert), le script plie l'iPhone Duo. À la fin, une fiche traverse les changements de posture.
    private static func formats(_ model: AppModel, _ vault: URL, _ password: String, _ poses: [String]) async {
        model.autoBackup = false
        let copy = FileManager.default.urls(for: .documentDirectory, in: .userDomainMask)[0].appendingPathComponent("asukey-demo.vault")
        try? FileManager.default.copyItem(at: vault, to: copy)
        await wait(40)
        func all(_ name: String) async {
            for pose in poses { await turn(pose); await shot("\(name)-\(pose)") }
        }
        await all("01-bonjour")
        Guide.current?.go(.name)
        await all("02-prenom")
        guard await model.prepare(copy) else { print("Coffre non lu"); return }
        model.showLockForCaptures()
        await all("03-verrouille")
        do { try await model.unlock(password: password, secretKey: nil) } catch { print("Coffre non ouvert : \(error)"); return }
        while model.waking != nil { await wait(0.1) }
        await fill(model)
        guard let coded = model.items.first(where: { $0.isActive && $0.category == .login && !$0.field("totp").isEmpty }),
              let bad = model.sentinel.weak.first ?? model.sentinel.reused.first else { print("Coffre d'exemple incomplet"); return }
        for pose in poses {
            await turn(pose)
            func snap(_ name: String) async { await shot("\(name)-\(pose)") }
            await snap("04-accueil")
            NotificationCenter.default.post(name: bottom, object: true)
            await snap("04-accueil-bas")
            NotificationCenter.default.post(name: bottom, object: false)
            await wait(0.6)
            model.toggle(.newItem)
            await snap("05-nouvel-element")
            model.sukiPage = nil
            await wait(0.6)
            model.toggle(.account)
            await snap("06-compte")
            model.sukiPage = nil; model.openPill = nil
            await wait(0.6)
            model.sukiPage = .menu
            await snap("07-pilule")
            model.sukiPage = nil
            model.tab = .items
            await snap("08-elements")
            model.paths[.items] = [.filter(.all)]
            if model.sidebar, let ref = model.vault?.vaults.last { model.go(.vault(ref.id)) }
            await snap("09-liste")
            if model.sidebar && pose == "portrait" {
                NotificationCenter.default.post(name: menu, object: true)
                await snap("09-menu")
                NotificationCenter.default.post(name: menu, object: false)
                await wait(0.6)
            }
            model.paths[.items] = [.filter(.all)]
            model.openPill = .filter
            await snap("10-filtrer")
            model.openPill = nil
            model.open(item: coded.id, in: .items)
            await snap("11-fiche")
            model.sukiOpen = model.sukiAdvice
            await snap("12-suki")
            model.sukiOpen = nil
            model.openPill = .options
            await snap("13-options")
            model.openPill = nil
            model.edit(coded)
            await snap("14-modifier")
            model.editing = nil
            await wait(1)
            model.tab = .sentinel
            await snap("15-sentinelle")
            model.toggle(.newItem)
            await snap("19-sentinelle-nouvel-element")
            model.openPill = nil
            model.paths[.sentinel] = [.item(bad.id)]
            await snap("16-sentinelle-fiche")
            model.tab = .search
            model.searchQuery = "a"
            await snap("17-recherche")
            model.searchQuery = ""
            model.tab = .home
            model.showSettings = true
            await snap("18-reglages")
            model.showSettings = false
            await wait(1)
            model.paths = [:]
        }
        model.tab = .items
        model.paths[.items] = [.filter(.all), .item(coded.id)]
        for (i, pose) in (poses + poses.reversed()).enumerated() {
            await turn(pose)
            await shot("2\(i)-traversee-\(pose)", after: 2)
        }
    }

    private static func turn(_ pose: String) async {
        guard pose == "portrait" || pose == "paysage" else { return await take("pli-\(pose)") }
        for scene in UIApplication.shared.connectedScenes.compactMap({ $0 as? UIWindowScene }) {
            scene.requestGeometryUpdate(.iOS(interfaceOrientations: pose == "portrait" ? .portrait : .landscapeRight)) { print("Rotation refusée : \($0)") }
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
        Motion.pace = 1
        do { try await model.unlock(password: password, secretKey: nil) } catch { print("Coffre non ouvert : \(error)"); return }
        await wait(1)
    }

    /// De quoi remplir l'accueil : éléments ouverts, champs épinglés, favoris.
    private static func fill(_ model: AppModel) async {
        let live = model.items.filter(\.isActive)
        for it in live.prefix(4) { model.viewed(it) }
        for it in live.suffix(3) { model.viewed(it); model.viewed(it) }
        let pins = [live.first { !$0.field("totp").isEmpty }.map { ($0, "totp") }, live.first { $0.category == .card }.map { ($0, "number") },
                    live.first { $0.category == .wifi }.map { ($0, "password") }].compactMap { $0 }
        for (item, field) in pins where !model.isPinned(item.id, field) { model.togglePin(item.id, field) }
        for it in live.prefix(5) where !it.fav { model.toggleFavorite(it) }
        model.dismissToast()
        await wait(1)
    }

    /// Réglages refermés : Suki revient une fois l'écran dégagé.
    private static func settingsAway(_ model: AppModel, _ theme: String, _ name: String) async {
        print("Réglages ouverts, Suki partie : \(model.sukiAway ? "ok" : "raté")")
        Motion.pace = 12
        model.showSettings = false
        for _ in 0..<100 where model.sukiAway { await wait(0.05) }
        print("Réglages refermés, Suki revient : \(model.sukiAway ? "raté" : "ok")")
        await take("\(theme)-48-suki-revient-\(name)-1")
        await shot("\(theme)-48-suki-revient-\(name)-2", after: 1)
        await shot("\(theme)-48-suki-revient-\(name)-3", after: 4)
        await wait(8)
        Motion.pace = 1
        await take("\(theme)-48-suki-revient-\(name)-4")
    }

    private static func screens(_ model: AppModel, _ theme: String) async {
        await fill(model)
        await shot("\(theme)-20-accueil")
        NotificationCenter.default.post(name: bottom, object: true)
        await shot("\(theme)-20-accueil-bas")
        NotificationCenter.default.post(name: bottom, object: false)
        await wait(0.6)
        model.toggle(.account)
        await shot("\(theme)-21-compte")
        model.toggle(.newItem)
        await shot("\(theme)-22-nouvel-element")
        model.sukiPage = nil; model.openPill = nil
        await wait(0.6)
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
        model.paths[.items] = [.filter(.all)]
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
            model.paths[.items] = [.filter(.all), .item(first.id)]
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
            model.paths[.items] = [.item(it.id)]
            await shot("\(theme)-\(n)-fiche-\(c.rawValue)", after: 2.5)
        }
        if let it = model.items.first(where: { $0.isActive && $0.category == .login && !$0.field("totp").isEmpty }) {
            model.paths[.items] = [.item(it.id)]
            await shot("\(theme)-36-fiche-2fa", after: 2.5)
            model.edit(it)
            await shot("\(theme)-37-modifier", after: 2)
            model.editing = nil
            await wait(1)
        }
        model.paths[.items] = []
        await wait(1.5)
        model.tab = .sentinel
        await shot("\(theme)-40-sentinelle", after: 2)
        model.toggle(.account)
        await shot("\(theme)-46-sentinelle-compte")
        model.toggle(.newItem)
        await shot("\(theme)-47-sentinelle-nouvel-element")
        model.openPill = nil
        model.tab = .search
        await shot("\(theme)-41-recherche", after: 2)
        model.tab = .home
        await wait(0.6)
        model.showSettings = true
        await shot("\(theme)-42-reglages", after: 2)
        await settingsAway(model, theme, "accueil")
        if let it = model.items.first(where: { $0.isActive && $0.category == .login }) {
            model.paths[.home] = [.item(it.id)]
            await wait(1.5)
            model.showSettings = true
            await wait(2)
            await settingsAway(model, theme, "fiche")
            model.paths[.home] = []
            await wait(1)
        }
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
        for _ in 0..<2400 where FileManager.default.fileExists(atPath: want.path) { await wait(0.05) }
        print(name)
    }
}
#endif
