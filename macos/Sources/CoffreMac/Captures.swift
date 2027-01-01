#if CAPTURES
import AppIntents
import AppKit
import CoffreKit
import SwiftUI

/// Captures automatiques des écrans (scripts/captures.sh, workflow « Captures Mac »). Compilé seulement avec
/// `-DCAPTURES` : ce code, qui ouvre un coffre d'exemple sans rien demander, n'est jamais dans l'app distribuée.
@MainActor
enum Captures {
    private static var started = false
    /// Mots de passe refusés par l'écran verrouillé.
    static var lockFailures = 0

    static func start(_ model: AppModel) {
        let env = ProcessInfo.processInfo.environment
        guard !started, let out = env["ASUKEY_CAPTURES"], let vault = env["ASUKEY_VAULT"], let password = env["ASUKEY_PASSWORD"] else { return }
        started = true
        Task {
            await run(model, URL(fileURLWithPath: out), URL(fileURLWithPath: vault), password)
            exit(0)
        }
    }

    private static func run(_ model: AppModel, _ out: URL, _ vault: URL, _ password: String) async {
        let main = NSApp.windows.first { $0.canBecomeMain }
        print("Animations réduites sur cette machine : \(NSWorkspace.shared.accessibilityDisplayShouldReduceMotion)")
        main?.setFrame(NSRect(x: 60, y: 60, width: 1280, height: 800), display: true)
        for theme in ["light", "dark"] {
            Theme.applyAppearance(theme)
            await guide(model, main, out, theme, vault.deletingLastPathComponent())
            model.lock()
            model.lockShowPhoto = theme == "light"
            model.choose(existing: vault)
            model.lockPhoto = theme == "light" ? portrait() : ""
            await shot(main, out, "\(theme)-1-verrouillage")
            if theme == "light" {
                model.show(L("Sauvegarde restaurée"))
                await shot(main, out, "\(theme)-1-message")
                model.dismissToast()
            }
            model.scanning = true // comme pendant Touch ID, que cette machine n'a pas
            await shot(main, out, "\(theme)-1-touch-id")
            model.scanning = false
            try? await Task.sleep(nanoseconds: 700_000_000)
            // Vraie saisie dans le champ : la vague, puis un mauvais mot de passe, puis le réveil et le glissement.
            Motion.pace = 8
            for letter in ["e", "x", "e"] { (main?.firstResponder as? NSTextView)?.insertText(letter, replacementRange: NSRange(location: NSNotFound, length: 0)) }
            await moment(main, out, "\(theme)-1-saisie", 1_000)
            Motion.pace = 1
            let failures = lockFailures
            (main?.firstResponder as? NSTextView)?.insertNewline(nil)
            for _ in 0..<1200 where lockFailures == failures { try? await Task.sleep(nanoseconds: 50_000_000) } // une minute au plus
            if lockFailures == failures { print("Erreur de déverrouillage : raté") }
            await moment(main, out, "\(theme)-1-erreur", 500)
            try? await Task.sleep(nanoseconds: 2_000_000_000)
            Motion.pace = 8
            do { try await model.unlock(password: password, secretKey: nil) } catch { print("Coffre non ouvert : \(error)"); exit(1) }
            if Suki.available {
                await moment(main, out, "\(theme)-1-reveil", 5_500)
                while model.waking == .rising { try? await Task.sleep(nanoseconds: 10_000_000) }
                await moment(main, out, "\(theme)-1-glisse", 1_800)
                while model.waking != nil { try? await Task.sleep(nanoseconds: 10_000_000) }
                await moment(main, out, "\(theme)-1-arrivee", 0)
            }
            Motion.pace = 1
            try? await Task.sleep(nanoseconds: 600_000_000)
            print("Ouvert sur l'accueil : \(model.filter == .home ? "ok" : "raté")")
            await home(model, main, out, theme)
            model.filter = .all; model.selections = []
            await shot(main, out, "\(theme)-2-vide")
            if let item = model.items.first(where: { $0.title.hasPrefix("Nébula Mail") }) {
                model.selections = [item.id]
                focusList(main)
                await shot(main, out, "\(theme)-3-fiche")
                if theme == "light" { await fieldClicks(main); await sidebar(main, out) }
                scrollList(main, 150)
                await shot(main, out, "\(theme)-3-defilement")
                scrollList(main, 0)
                if theme == "light" { vaultLook(model) }
                if let ref = model.vault?.vaults.first {
                    model.managedVault = ManagedVault(id: ref.id)
                    await shot(main, out, "\(theme)-15-coffre", sheetOf: main)
                    model.managedVault = nil
                    await panel(VaultIconPicker(vaultId: ref.id, name: ref.name, color: ref.color).environmentObject(model), out, "\(theme)-15-icones")
                    try? await Task.sleep(nanoseconds: 700_000_000)
                }
                model.edit(item)
                await shot(main?.attachedSheet ?? main, out, "\(theme)-4-editeur", sheetOf: main)
                model.editing = nil
                try? await Task.sleep(nanoseconds: 700_000_000)
            }
            model.selections = []
            NotificationCenter.default.post(name: .asukeySearch, object: nil)
            model.search = "nébula"
            await shot(main, out, "\(theme)-9-recherche")
            (main?.firstResponder as? NSTextView)?.doCommand(by: #selector(NSResponder.insertNewline(_:)))
            try? await Task.sleep(nanoseconds: 300_000_000)
            print("Entrée ouvre le premier résultat : \(model.openId != nil && model.openId == model.displayed.first?.id ? "ok" : "raté")")
            model.search = "introuvable"
            await shot(main, out, "\(theme)-9-sans-resultat")
            model.search = ""
            model.selections = []
            main?.makeFirstResponder(nil)
            // Retour et suivant : on revient à la fiche, puis on repart.
            let before = model.filter
            model.filter = .favorites
            try? await Task.sleep(nanoseconds: 300_000_000)
            model.goBack()
            print("Retour : \(model.filter == before ? "ok" : "raté")")
            model.filter = .sentinel
            await shot(main, out, "\(theme)-5-sentinelle")
            // Changement de mot de passe pas à pas : étape 1, puis étape 3 (changement commencé).
            model.passwordChange = PasswordChangeRequest()
            await shot(main, out, "\(theme)-11-changer-1")
            model.passwordChange = nil
            await model.analysed()
            if let first = model.report.reused.first ?? model.report.weak.first {
                model.run { try $0.setPendingPassword(first.id, "Exemple-7#captures-Kp9") }
                model.passwordChange = PasswordChangeRequest(itemId: first.id)
                await shot(main, out, "\(theme)-11-changer-3")
                model.passwordChange = nil
                model.run { try $0.setPendingPassword(first.id, nil) }
            }
            model.filter = .all
            if let main, let item = model.items.first(where: { $0.title.hasPrefix("Nébula Mail") }) {
                // Fenêtre étroite : barre latérale rangée, recherche raccourcie.
                let frame = main.frame
                model.selections = [item.id]
                main.setFrame(NSRect(x: frame.minX, y: frame.minY, width: 760, height: frame.height), display: true)
                await shot(main, out, "\(theme)-10-etroite")
                model.go(.home)
                await shot(main, out, "\(theme)-10-etroite-accueil")
                main.setFrame(frame, display: true)
                model.selections = []
            }
            // Pilules ouvertes dans la fenêtre, puis plusieurs éléments cochés.
            model.go(.all)
            try? await Task.sleep(nanoseconds: 400_000_000) // changer d'élément referme les pilules
            for (pill, name) in [(OpenPill.account, "compte"), (.filter, "filtrer"), (.sort, "trier"), (.newItem, "nouvel-element")] {
                model.openPill = pill
                await shot(main, out, "\(theme)-7-\(name)")
            }
            model.openPill = nil
            if let item = model.items.first(where: { $0.title.hasPrefix("Nébula Mail") }) {
                model.selections = [item.id]
                try? await Task.sleep(nanoseconds: 300_000_000)
                model.openPill = .options
                await shot(main, out, "\(theme)-7-options")
                model.openPill = nil
            }
            // Les plus récents : ce sont ceux qu'on voit en haut de la liste.
            for item in model.filtered.filter({ !$0.title.hasPrefix("Nébula Mail") }).sorted(by: { $0.updated > $1.updated }).prefix(3) { model.togglePick(item.id) }
            await shot(main, out, "\(theme)-12-selection")
            model.clearSelection()
            await alerts(model, main, out, theme)
            // Suki : conseil sur un élément à changer, fuite (simulée), copie d'un mot de passe.
            await model.analysed()
            if Suki.available, let bad = model.report.reused.first {
                model.selections = [bad.id]
                try? await Task.sleep(nanoseconds: 300_000_000)
                model.sukiOpen = model.sukiAdvice
                await shot(main, out, "\(theme)-13-suki-conseil")
                model.sukiOpen = nil
                model.breached = [bad.id]
                await shot(main, out, "\(theme)-13-suki-fuite")
                model.breached = nil
                model.copy("exemple", secret: true, what: L("Mot de passe copié"))
                await shot(main, out, "\(theme)-13-suki-copie")
                try? await Task.sleep(nanoseconds: 1_500_000_000)
            }
            await stability(model, main, out, theme, vault.deletingLastPathComponent())
            if theme == "light" { await details(model, main, out, theme, vault) }
            await anywhere(model, main, out, theme, password)
            model.setDirectSync(true) // dans l'app des captures, rien ne part sur le réseau
            await panel(PairView(invite: PairInvite(code: "ABCDEFGHJKLMNPQR", port: 47923, addresses: ["192.168.1.20"])).environmentObject(model), out, "\(theme)-17-associer")
            if Suki.available { await settingsAway(model, main, out, theme) }
            for tab in SettingsView.groups.flatMap(\.panes).map(\.id) {
                ProfileFooter.openSettings(tab: tab)
                try? await Task.sleep(nanoseconds: 900_000_000)
                let settings = NSApp.windows.first { $0 !== main && $0.isVisible && $0.styleMask.contains(.titled) }
                await shot(settings, out, "\(theme)-6-reglages-\(tab)")
            }
            if theme == "light", let settings = NSApp.windows.first(where: { $0 !== main && $0.isVisible && $0.styleMask.contains(.titled) }) {
                ProfileFooter.openSettings(tab: "securite")
                settings.makeKeyAndOrderFront(nil)
                try? await Task.sleep(nanoseconds: 600_000_000)
                model.show(L("Mot de passe maître changé"))
                print("Message dans les Réglages : \(model.toastInSettings ? "ok" : "raté")")
                await shot(settings, out, "\(theme)-6-reglages-message")
                model.dismissToast()
                model.newItem(.sshkey)
                print("Éditeur dans les Réglages : \(model.editingInSettings ? "ok" : "raté")")
                await shot(settings, out, "\(theme)-6-reglages-editeur", sheetOf: settings)
                model.editing = nil
                try? await Task.sleep(nanoseconds: 700_000_000)
            }
            NSApp.windows.filter { $0 !== main && $0.isVisible && $0.styleMask.contains(.titled) }.forEach { $0.close() }
        }
        await logos(model, main, out)
        await reopen(model, main, vault, password)
        await closing(model, main)
        await system(model, password)
    }

    /// Ce que macOS connaît du coffre, et les actions de Spotlight, Raccourcis et Siri, coffre ouvert puis verrouillé.
    private static func system(_ model: AppModel, _ password: String) async {
        func check(_ what: String, _ ok: Bool) { print("Spotlight et Siri, \(what) : \(ok ? "ok" : "raté")") }
        let reach = SystemReach.shared, suki = SukiAnywhere.shared
        guard let item = model.items.first(where: { $0.title.hasPrefix("Nébula Mail") }) else { check("fiche d'exemple", false); return }
        check("rien sans le réglage", reach.suggested.isEmpty)
        UserDefaults.standard.set(true, forKey: SystemReach.key)
        await reach.sync()
        check("fiches confiées", reach.suggested.count == model.items.filter(\.isActive).count)
        func query() async -> [ItemEntity] { (try? await ItemQuery().entities(matching: "nebula")) ?? [] }
        let open = await query().contains { $0.id == item.id }
        check("trouvée par son nom", open)
        NSPasteboard.general.clearContents()
        _ = try? await GeneratePasswordIntent().perform()
        check("mot de passe copié", NSPasteboard.general.string(forType: .string)?.count ?? 0 > 7)
        _ = try? await LockIntent().perform()
        check("verrouillé", model.phase == .locked)
        let locked = await query().contains { $0.id == item.id }
        check("trouvée coffre verrouillé", locked)
        // La fiche demandée attend le déverrouillage.
        reach.open(item.id)
        check("rien ne s'ouvre avant", model.openId == nil)
        do { try await model.unlock(password: password, secretKey: nil) } catch { check("réouverture", false) }
        try? await Task.sleep(nanoseconds: 4_000_000_000)
        check("fiche ouverte après", model.openId == item.id)
        let ask = AskSukiIntent()
        ask.request = "code nébula"
        _ = try? await ask.perform()
        try? await Task.sleep(nanoseconds: 500_000_000)
        check("demande à asukey", suki.page == .ask && suki.query == "code nébula" && suki.answer.rows.first?.code != nil)
        suki.close()
        UserDefaults.standard.set(false, forKey: SystemReach.key)
        reach.settingChanged()
        check("tout s'efface", reach.suggested.isEmpty)
        let gone = await query().isEmpty
        check("recherche encore possible, coffre ouvert", !gone)
    }

    /// Suki au-dessus des autres apps : demande au clavier, copie, changement à côté du site, verrouillage.
    private static func anywhere(_ model: AppModel, _ main: NSWindow?, _ out: URL, _ theme: String, _ password: String) async {
        let suki = SukiAnywhere.shared
        func check(_ what: String, _ ok: Bool) { print("Recherche rapide, \(what) : \(ok ? "ok" : "raté")") }
        func pause(_ ms: UInt64) async { try? await Task.sleep(nanoseconds: ms * 1_000_000) }
        func picture(_ name: String) async { await pause(900); await take(suki.panel, out, "\(theme)-8-recherche-rapide-\(name)") }
        /// L'écran entier ou un morceau : l'icône appartient à la barre des menus, pas à asukey.
        func screen(_ name: String, _ area: [String] = []) async {
            let p = Process()
            p.executableURL = URL(fileURLWithPath: "/usr/sbin/screencapture")
            p.arguments = ["-x"] + area + [out.appendingPathComponent("\(theme)-8-recherche-rapide-\(name).png").path]
            try? p.run()
            while p.isRunning { await pause(50) }
        }
        func press(_ code: UInt16, _ letters: String, _ flags: NSEvent.ModifierFlags = []) {
            guard let panel = suki.panel, let event = NSEvent.keyEvent(with: .keyDown, location: .zero, modifierFlags: flags, timestamp: 0, windowNumber: panel.windowNumber,
                                                                      context: nil, characters: letters, charactersIgnoringModifiers: letters, isARepeat: false, keyCode: code) else { return }
            panel.sendEvent(event)
        }
        func ask(_ text: String) async {
            suki.query = ""
            await pause(200)
            (suki.panel?.firstResponder as? NSTextView)?.insertText(text, replacementRange: NSRange(location: NSNotFound, length: 0))
            await pause(200)
            if suki.query != text { check("saisie de « \(text) »", false); suki.query = text }
        }
        await model.analysed()
        check("icône dans la barre des menus", suki.statusWindow != nil)
        check("raccourci accepté", !suki.shortcutRefused)
        await screen("icone", ["-R1500,0,420,30"])
        suki.call()
        await picture("ouverte")
        await screen("ecran")
        check("clavier dans la pilule", suki.panel?.isKeyWindow == true)
        let count = suki.answer.rows.count
        press(125, "\u{F701}")
        check("flèche bas", suki.pick == min(1, count - 1))
        press(126, "\u{F700}"); press(126, "\u{F700}")
        check("flèche haut", suki.pick == count - 1)
        await ask("code nébula"); await picture("code")
        await ask("horizon"); await picture("plusieurs")
        await ask("solide"); await picture("generer")
        await ask("zzzz"); await picture("rien")
        await ask("nébula mail"); await picture("un")
        NSPasteboard.general.clearContents()
        let wanted = suki.answer.rows.first?.item?.field("password")
        press(36, "\r")
        await pause(100)
        check("Entrée copie", wanted != nil && NSPasteboard.general.string(forType: .string) == wanted)
        check("clavier rendu", suki.panel?.isKeyWindow == false)
        await picture("copie")
        await pause(2_400)
        check("elle s'en va", suki.page == nil && suki.panel?.isVisible == false)
        check("rien ne reste", suki.query.isEmpty && suki.password.isEmpty)
        // Changement à côté du site. La fiche choisie perd son adresse le temps de l'essai : aucun navigateur ne s'ouvre.
        if var item = model.report.reused.first ?? model.report.weak.first, let vault = model.vault {
            let before = item
            item.setField("url", "")
            try? vault.upsert(item); model.refresh()
            suki.call()
            await pause(300)
            if let now = model.items.first(where: { $0.id == item.id }) { suki.begin(now) }
            await picture("mission-1")
            check("la mission laisse le clavier", suki.panel?.isKeyWindow == false)
            suki.missionCopy(.old)
            check("ancien copié", NSPasteboard.general.string(forType: .string) == before.field("password"))
            await picture("mission-2")
            suki.missionCopy(.new)
            let new = suki.mission?.proposed
            check("nouveau gardé puis copié", new != nil && NSPasteboard.general.string(forType: .string) == new && suki.missionItem?.pendingPassword == new)
            await picture("mission-3")
            suki.close()
            suki.call()
            check("changement à reprendre", suki.answer.rows.first?.title == L("Finir le changement"))
            await picture("reprendre")
            suki.answer.rows.first?.run()
            await pause(300)
            check("même mot de passe repris", suki.mission?.proposed == new)
            suki.missionDone()
            check("fiche à jour", model.items.first { $0.id == item.id }?.field("password") == new)
            await picture("mission-faite")
            suki.close()
            try? vault.upsert(before); model.refresh()
        }
        // Suki masquée : ni visage, ni première personne.
        if Suki.available {
            UserDefaults.standard.set(Suki.never, forKey: Suki.key)
            suki.call()
            await picture("sans-visage")
            await screen("icone-sans-visage", ["-R1500,0,420,30"])
            suki.close()
            UserDefaults.standard.set(Suki.always, forKey: Suki.key)
        }
        suki.call()
        await pause(300)
        model.lock()
        await pause(300)
        check("verrouillée, elle attend", suki.page == .locked && suki.answer.rows.isEmpty)
        await picture("verrou")
        await screen("icone-verrou", ["-R1500,0,420,30"])
        press(53, "\u{1B}")
        check("Échap referme", suki.page == nil)
        do { try await model.unlock(password: password, secretKey: nil) } catch { check("réouverture", false) }
        while model.waking != nil { await pause(20) }
        main?.makeKeyAndOrderFront(nil)
        await pause(500)
    }

    /// Fermer la fenêtre ne quitte pas asukey, et « Ouvrir la fiche » en rouvre une.
    private static func closing(_ model: AppModel, _ main: NSWindow?) async {
        let suki = SukiAnywhere.shared
        main?.close()
        try? await Task.sleep(nanoseconds: 1_500_000_000)
        print("Fenêtre fermée, app ouverte : \(main?.isVisible == false && model.phase == .unlocked ? "ok" : "raté")")
        guard let item = model.items.first(where: \.isActive) else { return }
        suki.call()
        try? await Task.sleep(nanoseconds: 500_000_000)
        suki.openItem(item)
        try? await Task.sleep(nanoseconds: 2_000_000_000)
        print("Fenêtre rouverte sur la fiche : \(suki.mainWindow?.isVisible == true && model.openId == item.id ? "ok" : "raté")")
    }

    /// Mauvais mot de passe, ouverture, défilement, verrouillage, de nombreuses fois de suite : un plantage rare se voit ici.
    private static func reopen(_ model: AppModel, _ main: NSWindow?, _ vault: URL, _ password: String) async {
        for _ in 0..<25 {
            model.lock()
            model.choose(existing: vault)
            try? await Task.sleep(nanoseconds: 500_000_000)
            (main?.firstResponder as? NSTextView)?.insertText("exe", replacementRange: NSRange(location: NSNotFound, length: 0))
            (main?.firstResponder as? NSTextView)?.insertNewline(nil)
            try? await Task.sleep(nanoseconds: 1_200_000_000)
            do { try await model.unlock(password: password, secretKey: nil) } catch { print("Réouverture : raté \(error)"); return }
            try? await Task.sleep(nanoseconds: 600_000_000)
            model.go(.all)
            itemTable(main)?.scrollRowToVisible(12)
            try? await Task.sleep(nanoseconds: 200_000_000)
        }
        print("Ouvert et verrouillé 25 fois : ok")
    }

    /// Dossier du coffre en lecture seule : la modification reste, Suki le dit, puis tout s'enregistre quand il redevient accessible.
    /// Mise à la corbeille : la fiche d'à côté s'ouvre, et « Annuler » rouvre l'élément.
    private static func stability(_ model: AppModel, _ main: NSWindow?, _ out: URL, _ theme: String, _ folder: URL) async {
        func lockFolder(_ on: Bool) { try? FileManager.default.setAttributes([.posixPermissions: on ? 0o555 : 0o755], ofItemAtPath: folder.path) }
        model.go(.all)
        let list = model.displayed.map(\.id)
        guard list.count > 3 else { return }
        model.selections = [list[1]]
        model.dismissToast()
        lockFolder(true)
        if let item = model.openItem { model.toggleFavorite(item) }
        await shot(main, out, "\(theme)-14-non-enregistre")
        print("Écriture impossible : \(model.unsaved ?? "raté, rien de signalé")")
        lockFolder(false)
        if let item = model.openItem { model.toggleFavorite(item) }
        print("Enregistré ensuite : \(model.unsaved == nil ? "ok" : "raté")")
        try? await Task.sleep(nanoseconds: 300_000_000)
        let order = model.displayed.map(\.id)
        guard let at = order.firstIndex(where: { $0 == model.openId }), let item = model.openItem else { return }
        model.trash(item)
        print("Fiche d'à côté : \(model.openId == order[at + 1] ? "ok" : "raté")")
        await shot(main, out, "\(theme)-14-corbeille")
        model.show(L("Copié"))
        try? await Task.sleep(nanoseconds: 3_200_000_000)
        print("Annuler revient : \(model.toastUndo != nil ? "ok" : "raté")")
        let undo = model.toastUndo
        model.dismissToast()
        undo?.perform()
        print("Annulé : \(model.openId == item.id ? "ok" : "raté")")
        model.selections = []
    }

    /// Accueil : vide, puis avec des champs épinglés, des favoris rangés et des éléments ouverts ; épingles, rangement et réglages.
    private static func home(_ model: AppModel, _ main: NSWindow?, _ out: URL, _ theme: String) async {
        func check(_ what: String, _ ok: Bool) { print("Accueil, \(what) : \(ok ? "ok" : "raté")") }
        model.home = HomeLayout()
        model.go(.home)
        if theme == "light" { await shot(main, out, "\(theme)-2-accueil-debut") }
        guard let mail = model.items.first(where: { $0.title.hasPrefix("Nébula Mail") }) else { check("fiche d'exemple", false); return }
        for item in model.items.filter(\.isActive).prefix(9) {
            model.selection = nil
            try? await Task.sleep(nanoseconds: 60_000_000)
            model.selection = item.id
            try? await Task.sleep(nanoseconds: 60_000_000)
        }
        model.openFromHome(mail.id)
        try? await Task.sleep(nanoseconds: 300_000_000)
        check("fiche ouverte dans la liste", model.filter == .all && model.openId == mail.id && model.home.recentItems.first == mail.id)
        model.go(.home); model.openFromHome(mail.id)
        try? await Task.sleep(nanoseconds: 300_000_000)
        check("deuxième ouverture comptée", (model.home.usage[mail.id] ?? 0) >= 2)
        for key in ["password", "username"] where !mail.field(key).isEmpty { model.togglePin(HomeLayout.pin(mail.id, key)) }
        if let code = model.items.first(where: { $0.isActive && !$0.field("totp").isEmpty }) { model.togglePin(HomeLayout.pin(code.id, "totp")) }
        model.dismissToast()
        let pins = model.home.pinned(model.items)
        check("champs épinglés", pins.count >= 2)
        check("rien que des identifiants", !(UserDefaults.standard.data(forKey: AppModel.homeKey).map { String(decoding: $0, as: UTF8.self) } ?? "Nébula").contains("Nébula"))
        model.go(.home)
        await shot(main, out, "\(theme)-2-accueil")
        if let first = pins.first {
            model.copy(first.value, secret: true, what: L("Mot de passe copié"), mark: first.id)
            await shot(main, out, "\(theme)-2-accueil-copie")
            model.dismissToast()
        }
        await panel(HomeSettings().environmentObject(model), out, "\(theme)-2-accueil-reglages")
        main?.makeKeyAndOrderFront(nil)
        // Les cinq ordres, dans les deux sens, avec les lignes qui glissent.
        model.go(.all)
        for sort in ItemSort.allCases {
            for reverse in [false, true] {
                UserDefaults.standard.set(sort.rawValue, forKey: "listSort"); UserDefaults.standard.set(reverse, forKey: "listSortReverse")
                try? await Task.sleep(nanoseconds: 450_000_000)
                if model.displayed.count != model.count(.all) { check("ordre \(sort.rawValue)", false) }
            }
            if sort == .recent {
                UserDefaults.standard.set(false, forKey: "listSortReverse")
                await shot(main, out, "\(theme)-2-tri-recent")
            }
        }
        UserDefaults.standard.set("updated", forKey: "listSort"); UserDefaults.standard.set(false, forKey: "listSortReverse")
        for need in ListNeed.allCases {
            withAnimation(Motion.move) { model.listNeed = need }
            try? await Task.sleep(nanoseconds: 400_000_000)
            check("filtre \(need.label)", model.displayed.allSatisfy { model.meets($0, need) })
        }
        await model.analysed()
        await shot(main, out, "\(theme)-2-filtre-a-changer")
        withAnimation(Motion.move) { model.listNeed = nil }
    }

    /// Fiches à problème : une raison, plusieurs, puis une copie avec son anneau.
    private static func alerts(_ model: AppModel, _ main: NSWindow?, _ out: URL, _ theme: String) async {
        await model.analysed()
        model.go(.all)
        guard let bad = model.report.reused.first else { print("Fiche à changer absente : raté"); return }
        model.selections = [bad.id]
        await shot(main, out, "\(theme)-13-alerte")
        model.breached = [bad.id]
        await shot(main, out, "\(theme)-13-alerte-plusieurs")
        model.breached = nil
        if let key = model.items.first(where: { $0.isActive && !$0.passkeys.isEmpty }) {
            model.selections = [key.id]
            model.copy("exemple", secret: true, what: L("Mot de passe copié"), mark: HomeLayout.pin(key.id, "password"))
            await shot(main, out, "\(theme)-13-cle-dacces")
            model.dismissToast()
        } else { print("Aucune clé d'accès dans le coffre d'exemple") }
        model.selections = []
    }

    /// Écrans plus rares : petite fenêtre, densité Compact, corbeille et feuilles.
    private static func details(_ model: AppModel, _ main: NSWindow?, _ out: URL, _ theme: String, _ vault: URL) async {
        guard let main, let item = model.items.first(where: { $0.title.hasPrefix("Nébula Mail") }) else { return }
        model.go(.all)
        model.selections = []
        let frame = main.frame
        main.setFrame(NSRect(x: frame.minX, y: frame.minY, width: 640, height: 520), display: true)
        await shot(main, out, "\(theme)-16-petite-liste")
        if let table = itemTable(main), let scroll = table.enclosingScrollView {
            table.scrollRowToVisible(table.numberOfRows - 1)
            try? await Task.sleep(nanoseconds: 300_000_000)
            let clip = scroll.contentView
            let bottom = clip.constrainBoundsRect(NSRect(origin: NSPoint(x: clip.bounds.minX, y: table.bounds.maxY), size: clip.bounds.size))
            clip.scroll(to: bottom.origin)
            scroll.reflectScrolledClipView(clip)
            await shot(main, out, "\(theme)-16-petite-liste-bas")
            scrollList(main, 0)
        } else { print("Liste introuvable : raté") }
        model.selections = [item.id]
        await shot(main, out, "\(theme)-16-petite-fiche")
        model.selections = []
        model.filter = .sentinel
        await shot(main, out, "\(theme)-16-petite-sentinelle")
        model.go(.all)
        main.setFrame(frame, display: true)
        try? await Task.sleep(nanoseconds: 500_000_000)

        UserDefaults.standard.set("compact", forKey: "density")
        model.selections = [item.id]
        await shot(main, out, "\(theme)-16-compact")
        UserDefaults.standard.set("comfortable", forKey: "density")

        model.trash(item)
        model.dismissToast()
        model.go(.trash)
        model.selections = [item.id]
        await shot(main, out, "\(theme)-16-corbeille")
        if let gone = model.openItem { model.restore(gone) }
        model.dismissToast()
        model.go(.all)
        model.selections = []

        model.secureSendItem = item
        await shot(main, out, "\(theme)-16-envoi", sheetOf: main)
        model.secureSendItem = nil
        try? await Task.sleep(nanoseconds: 700_000_000)
        var old = item
        old.json["versions"] = .array([.object(["t": .number(Double(item.updated)), "item": item.json])])
        model.versionsFor = old
        await shot(main, out, "\(theme)-16-historique", sheetOf: main)
        model.versionsFor = nil
        try? await Task.sleep(nanoseconds: 700_000_000)

        // Fiche modifiée sur deux appareils : la saisie part d'une version que l'autre a déjà remplacée.
        if let base = model.vault?.item(item.id) {
            var first = base, second = base
            first.setField("password", "Autre-Version-2027!"); first.notes = "Dossier de juillet"
            second.setField("username", "camille.voyages")
            try? model.vault?.upsert(first); try? model.vault?.upsert(second)
            model.refresh(); model.selections = [item.id]
            await model.analysed()
            await shot(main, out, "\(theme)-16-deux-versions")
            model.conflictFor = model.vault?.item(item.id)
            await shot(main, out, "\(theme)-16-comparer", sheetOf: main)
            model.conflictFor = nil
            try? await Task.sleep(nanoseconds: 700_000_000)
            for c in model.vault?.item(item.id)?.conflicts ?? [] { try? model.vault?.keepCurrentVersion(item.id, conflict: c.id) }
            try? model.vault?.upsert(base)
            model.refresh(); model.selections = []
        }

        if model.vault?.hasRecovery == false { _ = try? model.vault?.setupRecovery() }
        await panel(RecoverySheet(file: vault).environmentObject(model), out, "\(theme)-16-recuperation")
        await panel(MasterPasswordSheet(title: L("Changer le mot de passe maître"), detail: L("La clé de récupération reste valable."), action: L("Changer"),
                                        asksCurrent: true) { _, _, _ in }, out, "\(theme)-16-mot-de-passe-maitre")
        await panel(OpenSendSheet().environmentObject(model), out, "\(theme)-16-envoi-recu")
        await panel(GeneratorView { _ in }.environmentObject(model), out, "\(theme)-16-generateur")
        await model.analysed()
        await panel(SentinelList(kind: .reused).padding(24).frame(width: 700).environmentObject(model), out, "\(theme)-16-sentinelle-liste")
        main.makeKeyAndOrderFront(nil)
    }

    /// Accueil : chaque question, avec un vrai coffre créé dans le dossier de travail.
    private static func guide(_ model: AppModel, _ main: NSWindow?, _ out: URL, _ theme: String, _ folder: URL) async {
        Motion.pace = 8
        model.forgetVault()
        await moment(main, out, "\(theme)-0-\(Suki.available ? "dort" : "debut")", 1_000)
        guard let g = Guide.current else { print("Accueil absent : raté"); return }
        g.hasTouchID = true
        func page(_ name: String) async { await shot(main, out, "\(theme)-0-\(name)") }
        while !g.wide { try? await Task.sleep(nanoseconds: 50_000_000) }
        Motion.pace = 1
        await page("bonjour")
        g.go(.place); await page("autre-appareil")
        g.go(.nearby); await page("code")
        if theme == "light" {
            g.file = folder.appendingPathComponent("asukey-demo.vault"); g.go(.open); await page("ouvrir")
            g.file = nil
        }
        g.go(.name); g.firstName = "Camille"; await page("prenom")
        g.next(); await page("mot-de-passe")
        g.suggest(); await page("idee")
        g.password = "soleil"; try? await Task.sleep(nanoseconds: 200_000_000); g.checkPassword(); await page("faible")
        g.password = "violon marée cactus lanterne"; await page("fort")
        g.checkPassword(); await page("encore")
        await g.create(model, at: folder.appendingPathComponent("accueil-\(theme).vault"))
        print("Coffre de l'accueil : \(model.vault == nil ? "raté" : "ok")")
        await page("kit")
        g.note(L("Enregistré")); await page("kit-fait")
        g.next(); await page("touch-id")
        g.next(); await page("import")
        g.note(N(42, "\(42) élément importé", "\(42) éléments importés")); await page("import-fait")
        g.next(); await page("logos")
        g.note(L("Affichés")); g.next(); await page("fin")
        if theme == "dark", let main {
            let frame = main.frame
            main.setFrame(NSRect(x: frame.minX, y: frame.minY, width: 640, height: 552), display: true)
            await page("fin-petite")
            main.setFrame(frame, display: true)
            try? await Task.sleep(nanoseconds: 500_000_000)
        }
        Motion.pace = Suki.available ? 8 : 1
        model.finishGuide()
        if Suki.available { await moment(main, out, "\(theme)-0-glisse", 1_800) }
        while model.guiding { try? await Task.sleep(nanoseconds: 10_000_000) }
        Motion.pace = 1
        await page("coffre")
    }

    /// Photo de profil inventée : un dégradé.
    private static func portrait() -> String {
        let image = NSImage(size: NSSize(width: 192, height: 192), flipped: false) { r in
            NSGradient(colors: [.systemOrange, .systemPink])?.draw(in: r, angle: 60)
            return true
        }
        let png = image.tiffRepresentation.flatMap { NSBitmapImageRep(data: $0) }?.representation(using: .png, properties: [:])
        return png.map { "data:image/png;base64,\($0.base64EncodedString())" } ?? ""
    }

    /// Image prise pendant une animation, `ms` millisecondes plus tard.
    /// Suki s'en va quand les Réglages s'ouvrent, et remonte quand on revient au coffre, qu'ils soient fermés ou restent derrière.
    private static func settingsAway(_ model: AppModel, _ main: NSWindow?, _ out: URL, _ theme: String) async {
        model.selections = model.items.first { $0.title.hasPrefix("Nébula Mail") }.map { [$0.id] } ?? []
        await shot(main, out, "\(theme)-14-suki-avant")
        for (name, close) in [("ferme", true), ("derriere", false)] {
            ProfileFooter.openSettings(tab: "general")
            for _ in 0..<60 where !model.settingsInFront { try? await Task.sleep(nanoseconds: 50_000_000) }
            print("Réglages devant, Suki partie : \(model.settingsInFront ? "ok" : "raté")")
            await moment(main, out, "\(theme)-14-suki-partie-\(name)", 1_200)
            Motion.pace = 10
            if close { NSApp.windows.filter { $0 !== main && $0.isVisible && $0.styleMask.contains(.titled) }.forEach { $0.close() } }
            main?.makeKeyAndOrderFront(nil)
            for _ in 0..<60 where model.settingsInFront { try? await Task.sleep(nanoseconds: 50_000_000) }
            print("Retour au coffre, Suki revient : \(model.settingsInFront ? "raté" : "ok")")
            await moment(main, out, "\(theme)-14-suki-revient-\(name)-1", 300)
            await moment(main, out, "\(theme)-14-suki-revient-\(name)-2", 900)
            await moment(main, out, "\(theme)-14-suki-revient-\(name)-3", 3_500)
            Motion.pace = 1
            try? await Task.sleep(nanoseconds: 9_000_000_000)
        }
        await moment(main, out, "\(theme)-14-suki-revenue", 0)
        model.selections = []
    }

    private static func moment(_ window: NSWindow?, _ out: URL, _ name: String, _ ms: UInt64) async {
        try? await Task.sleep(nanoseconds: ms * 1_000_000)
        await take(window, out, name)
    }

    /// Logos des sites : le coffre d'exemple n'a que des adresses inventées, donc de vrais sites y sont ajoutés
    /// (dans la copie de travail) et leurs logos sont téléchargés comme à l'usage.
    private static func logos(_ model: AppModel, _ main: NSWindow?, _ out: URL) async {
        guard let vaultId = model.items.first(where: { $0.title.hasPrefix("Nébula Mail") })?.vaultId else { return }
        let sites = [("GitHub", "github.com"), ("Wikipédia", "fr.wikipedia.org"), ("Apple", "www.apple.com"), ("asukey", "asukey.com"),
                     ("Spotify", "open.spotify.com"), ("La Poste", "www.laposte.fr"), ("Mozilla", "www.mozilla.org"), ("Box de la maison", "192.168.1.1")]
        for (title, site) in sites {
            var item = Item.new(category: .login, vaultId: vaultId, by: "captures")
            item.title = title
            item.setField("url", "https://\(site)")
            item.setField("username", "camille.martin")
            try? model.save(item)
            print("Logo de \(site) : \(await SiteLogos.shared.logo(for: item.host) == nil ? "aucun" : "ok")")
        }
        model.filter = .all
        for theme in ["light", "dark"] {
            Theme.applyAppearance(theme)
            model.selections = model.items.first { $0.title == "GitHub" }.map { [$0.id] } ?? []
            focusList(main)
            await shot(main, out, "\(theme)-11-logos")
        }
    }

    /// Un popover ou un panneau de la barre des menus, posé seul dans une fenêtre.
    private static func panel(_ view: some View, _ out: URL, _ name: String) async {
        let host = NSHostingController(rootView: view.background(Color(nsColor: .windowBackgroundColor)).modifier(AccentTint()))
        let w = NSWindow(contentViewController: host)
        w.isReleasedWhenClosed = false
        await shot(w, out, name)
        w.close()
    }

    /// Couleur et icône d'un coffre, par les mêmes appels que le menu du clic droit ; le dernier coffre garde sa première lettre.
    private static func vaultLook(_ model: AppModel) {
        guard let refs = model.vault?.vaults, refs.count > 1, let first = refs.first else { print("Coffres : raté"); return }
        // Deux coffres du même bleu, jamais vus sur ce Mac : le second doit changer de couleur.
        for ref in refs.prefix(2) { try? model.vault?.renameVault(ref.id, name: ref.name, color: "#1a6ef5") }
        UserDefaults.standard.removeObject(forKey: AppModel.settledColorsKey)
        model.refresh()
        let colors = model.vault?.vaults.map(\.color) ?? []
        print("Couleurs différentes : \(Set(colors).count == refs.count ? "ok" : "raté") \(colors)")
        let color = Theme.vaultPresets[2].hex
        model.run { try $0.renameVault(first.id, name: first.name, color: color) }
        model.run { try $0.setVaultIcon(first.id, icon: "home") }
        let now = model.vault?.vaults.first
        print("Couleur et icône du coffre : \(now?.color == color && now?.icon == "home" && now?.name == first.name ? "ok" : "raté")")
    }

    /// La liste (la plus haute après la barre latérale) prend le focus : sélection à la couleur d'accent, comme à l'usage.
    private static func focusList(_ window: NSWindow?) {
        if let list = itemTable(window) { window?.makeFirstResponder(list) }
    }

    private static func itemTable(_ window: NSWindow?) -> NSTableView? {
        func tables(_ v: NSView) -> [NSTableView] { ((v as? NSTableView).map { [$0] } ?? []) + v.subviews.flatMap(tables) }
        guard let root = window?.contentView else { return nil }
        return tables(root).max { $0.convert($0.bounds, to: nil).minX < $1.convert($1.bounds, to: nil).minX }
    }

    /// Vrais clics sur l'e-mail et le mot de passe de Nébula Mail, sur le texte et dans le vide de la ligne : chacun copie.
    private static func fieldClicks(_ window: NSWindow?) async {
        guard let window else { return }
        for (what, x, y) in [("texte de l'e-mail", 780.0, 247.0), ("points du mot de passe", 735, 308), ("vide à droite de l'e-mail", 1000, 247), ("vide à droite du mot de passe", 1000, 300)] {
            NSPasteboard.general.clearContents()
            let at = NSPoint(x: x, y: window.frame.height - y)
            for type in [NSEvent.EventType.leftMouseDown, .leftMouseUp] {
                guard let e = NSEvent.mouseEvent(with: type, location: at, modifierFlags: [], timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: window.windowNumber,
                                                 context: nil, eventNumber: 0, clickCount: 1, pressure: type == .leftMouseDown ? 1 : 0) else { return }
                NSApp.postEvent(e, atStart: false)
                try? await Task.sleep(nanoseconds: 60_000_000)
            }
            try? await Task.sleep(nanoseconds: 600_000_000)
            let text = NSPasteboard.general.string(forType: .string) ?? ""
            print("Clic, \(what) : \(!text.isEmpty && text.contains("@") == what.contains("e-mail") ? "ok" : "raté")")
        }
        try? await Task.sleep(nanoseconds: 1_800_000_000)
    }

    /// La barre latérale se range puis revient, photographiée en route (animation ralentie).
    private static func sidebar(_ window: NSWindow?, _ out: URL) async {
        for (shown, name) in [(false, "range"), (true, "revient")] {
            Motion.pace = 10
            UserDefaults.standard.set(shown, forKey: "sidebarShown")
            for i in 1...3 { await moment(window, out, "light-16-barre-\(name)-\(i)", 700) }
            try? await Task.sleep(nanoseconds: 3_000_000_000)
            Motion.pace = 1
            await shot(window, out, "light-16-barre-\(name)-fin")
        }
    }

    /// Fait défiler la liste de `y` points depuis le haut.
    private static func scrollList(_ window: NSWindow?, _ y: CGFloat) {
        guard let scroll = itemTable(window)?.enclosingScrollView else { print("Liste introuvable : raté"); return }
        scroll.contentView.scroll(to: NSPoint(x: scroll.contentView.bounds.minX, y: y - scroll.contentInsets.top))
        scroll.reflectScrolledClipView(scroll.contentView)
        print("Mois collés en haut : \(itemTable(window)?.floatsGroupRows == false ? "ok" : "raté")")
    }

    private static func shot(_ window: NSWindow?, _ out: URL, _ name: String, sheetOf: NSWindow? = nil) async {
        if let sheetOf {
            try? await Task.sleep(nanoseconds: 900_000_000)
            await take(sheetOf.attachedSheet ?? sheetOf, out, name)
            return
        }
        NSApp.activate(ignoringOtherApps: true)
        window?.makeKeyAndOrderFront(nil)
        try? await Task.sleep(nanoseconds: 1_300_000_000)
        await take(window, out, name)
    }

    private static func take(_ window: NSWindow?, _ out: URL, _ name: String) async {
        guard let window else { print("Fenêtre absente : \(name)"); return }
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/sbin/screencapture")
        p.arguments = ["-x", "-o", "-l\(window.windowNumber)", out.appendingPathComponent(name + ".png").path]
        try? p.run()
        while p.isRunning { try? await Task.sleep(nanoseconds: 50_000_000) }
        print("\(name) : \(Int(window.frame.width))×\(Int(window.frame.height))")
    }
}
#endif
