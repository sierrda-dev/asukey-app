#if CAPTURES
import AppKit
import CoffreKit
import SwiftUI

/// Images de la fenêtre de l'extension avec le coffre d'exemple (scripts/captures.sh). Compilé seulement avec `-DCAPTURES`.
@MainActor
public enum AutoFillCaptures {
    public static func run(vault: URL, password: String, out: URL) async throws {
        let app = NSApplication.shared
        app.setActivationPolicy(.accessory)
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("asukey-remplissage-\(UUID().uuidString)")
        let store = AutoFillStore(folder: folder)
        defer { try? FileManager.default.removeItem(at: folder) }

        // Comme l'app : copie réduite et chiffrée, puis ouverte par l'extension avec le mot de passe maître.
        let source = try await Vault.open(url: vault, password: password, allowOlder: true)
        let copy = source.autoFillCopy()
        try store.write(try copy.encrypted())
        guard let login = copy.items.first(where: { !$0.host.isEmpty && !$0.field("password").isEmpty && !$0.field("totp").isEmpty })
                ?? copy.items.first(where: { !$0.host.isEmpty && !$0.field("password").isEmpty }) else { print("Remplissage : raté, coffre sans identifiant"); return }
        let site = login.host, hash = Data(repeating: 7, count: 32)

        func model(_ request: AutoFillRequest, _ hosts: [String], open: Bool = true) async -> (AutoFillModel, () -> AutoFillAnswer?) {
            let m = AutoFillModel(store: store)
            let box = Box()
            m.answer = { box.answer = $0 }
            m.start(request, hosts: hosts)
            if open { await m.unlock(password: password) }
            return (m, { box.answer })
        }
        func check(_ what: String, _ ok: Bool) { print("Remplissage, \(what) : \(ok ? "ok" : "raté")") }

        let creation = PasskeyCreation(clientDataHash: hash, rpId: site, userName: "camille@example.com", userHandle: Data("camille".utf8), excluded: [], supported: true)
        let locked = await model(.password(id: nil), [site], open: false).0
        let registering = await model(.register(creation), [], open: false).0
        let (_, chosen) = await model(.password(id: login.id), [site])
        if case .password(_, let p)? = chosen() { check("mot de passe choisi", p == login.field("password")) } else { check("mot de passe choisi", false) }
        // Créée, déposée, puis relue par une nouvelle ouverture de l'extension.
        let (_, made) = await model(.register(creation), [])
        var credential = Data()
        if case .registration(let r, _)? = made() { credential = r.credentialID }
        check("clé d'accès créée", !credential.isEmpty)
        let (_, signed) = await model(.passkey(PasskeyChallenge(clientDataHash: hash, rpId: site, allowed: []), credential: credential), [site])
        if case .assertion? = signed() { check("connexion par clé d'accès", true) } else { check("connexion par clé d'accès", false) }
        let list = await model(.passkey(PasskeyChallenge(clientDataHash: hash, rpId: site, allowed: []), credential: nil), [site]).0
        let codes = await model(.code(id: nil), [site]).0
        let trap = await model(.password(id: nil), [site.replacingOccurrences(of: ".", with: "-verif.")]).0

        for (theme, name) in [("light", NSAppearance.Name.aqua), ("dark", .darkAqua)] {
            for (label, m) in [("verrou", locked), ("nouvelle-cle", registering), ("liste", list), ("codes", codes), ("trompeur", trap)] {
                shot(m, NSAppearance(named: name), out.appendingPathComponent("\(theme)-20-remplissage-\(label).png"))
            }
        }
    }

    private final class Box { var answer: AutoFillAnswer? }

    private static func shot(_ model: AutoFillModel, _ appearance: NSAppearance?, _ file: URL) {
        let window = NSWindow(contentRect: NSRect(origin: .zero, size: AutoFillView.size), styleMask: [.borderless], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.appearance = appearance
        let view = NSHostingView(rootView: AutoFillView().environmentObject(model))
        window.contentView = view
        window.orderFrontRegardless()
        RunLoop.main.run(until: Date().addingTimeInterval(0.6))
        view.layoutSubtreeIfNeeded()
        guard let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { return }
        view.cacheDisplay(in: view.bounds, to: rep)
        try? rep.representation(using: .png, properties: [:])?.write(to: file)
        window.close()
        print("\(file.lastPathComponent)")
    }
}
#endif
