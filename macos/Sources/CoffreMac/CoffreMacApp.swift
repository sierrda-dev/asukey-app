import AppKit
import CoffreKit
import CoreSpotlight
import SwiftUI

@main
struct CoffreMacApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var delegate
    @StateObject private var model = AppModel()
    @AppStorage("sidebarShown") private var sidebarShown = true

    var body: some Scene {
        WindowGroup("asukey", id: MainWindowMark.id) {
            RootView()
                .environmentObject(model)
                .frame(minWidth: 640, minHeight: 520)
        }
        .defaultSize(width: 1200, height: 760)
        .windowToolbarStyle(.unified(showsTitle: false))
        .commands {
            CommandGroup(after: .appInfo) {
                Button(L("Rechercher une mise à jour…")) { Task { await model.checkForUpdates(manual: true) } }
            }
            CommandGroup(replacing: .newItem) {
                Menu(L("Nouvel élément")) {
                    ForEach(Category.allCases) { c in Button(c.label, systemImage: Theme.symbol(c)) { model.newItem(c) } }
                }
                .disabled(!model.ready)
                Button(L("Nouvel identifiant")) { model.newItem(.login) }
                    .keyboardShortcut("n")
                    .disabled(!model.ready)
                Divider()
                Button(L("Nouveau coffre…")) { ProfileFooter.openSettings(tab: "coffres") }
                    .disabled(!model.ready)
                Button(L("Ouvrir un autre coffre…")) { model.forgetVault() }
            }
            CommandGroup(replacing: .sidebar) {
                Button(sidebarShown && !model.sidebarFolded ? L("Masquer la barre latérale") : L("Afficher la barre latérale"), systemImage: "sidebar.left") {
                    let visible = sidebarShown && !model.sidebarFolded
                    sidebarShown = !visible
                    if !visible { model.sidebarFolded = false }
                }
                    .keyboardShortcut("s", modifiers: [.command, .control])
                    .disabled(!model.ready)
                Button(L("Page précédente"), systemImage: "arrow.left") { model.goBack() }
                    .keyboardShortcut("[").disabled(!model.ready || !model.canGoBack)
                Button(L("Page suivante"), systemImage: "arrow.right") { model.goForward() }
                    .keyboardShortcut("]").disabled(!model.ready || !model.canGoForward)
                Divider()
            }
            // Dans le menu asukey, sous « Réglages… » (un menu à part ferait deux « asukey » côte à côte).
            CommandGroup(after: .appSettings) {
                // ⇧⌘, : Réglages › Compte (dédié ; ⌘, reste le raccourci système des Réglages).
                Button(L("Compte…"), systemImage: "person.crop.circle") { ProfileFooter.openSettings(tab: "compte") }
                    .keyboardShortcut(",", modifiers: [.command, .shift])
                    .disabled(!model.ready)
                Button(L("Verrouiller"), systemImage: "lock") { model.lock() }
                    .keyboardShortcut("l", modifiers: [.command, .shift])
                    .disabled(!model.ready)
            }
            // Après Couper/Copier/Coller/Tout sélectionner (pas de placement `.selectAll` : invalide → échec swift test).
            CommandGroup(after: .pasteboard) {
                Button(L("Rechercher"), systemImage: "magnifyingglass") { NotificationCenter.default.post(name: .asukeySearch, object: nil) }
                    .keyboardShortcut("f")
                    .disabled(!model.ready)
                Button(L("Tout sélectionner")) { model.selectAllVisible() }
                    .keyboardShortcut("a")
                    .disabled(!model.ready || model.filter == .sentinel)
                Button(L("Tout désélectionner")) { model.clearSelection() }
                    .keyboardShortcut("a", modifiers: [.command, .shift])
                    .disabled(!model.ready || model.selections.isEmpty)
            }
            // Menu Élément (0.4.1) : les actions de la fiche au clavier, sur l'élément sélectionné.
            CommandMenu(L("Élément")) {
                let it = model.ready ? model.selectedItem : nil
                let live = it.map { $0.deletedAt == nil } ?? false
                let editable = live && (it.map { model.vault?.canEdit($0.vaultId) ?? false } ?? false)
                Button(L("Copier le nom d'utilisateur"), systemImage: "person") { model.copySelected("username") }
                    .keyboardShortcut("c", modifiers: [.command, .option])
                    .disabled(!live || (it?.field("username").isEmpty ?? true) && (it?.field("email").isEmpty ?? true))
                Button(L("Copier le mot de passe"), systemImage: "key") { model.copySelected("password") }
                    .keyboardShortcut("c", modifiers: [.command, .shift])
                    .disabled(!live || (it?.field("password").isEmpty ?? true))
                Button(L("Copier le code 2FA"), systemImage: "clock") { model.copySelected("totp") }
                    .keyboardShortcut("c", modifiers: [.command, .control])
                    .disabled(!live || !(it.map { !$0.field("totp").isEmpty || $0.custom.contains { c in c.type == "totp" } } ?? false))
                Divider()
                Button(L("Ouvrir le site"), systemImage: "safari") { if let u = it.flatMap({ Self.siteURL($0) }) { NSWorkspace.shared.open(u) } }
                    .keyboardShortcut("o", modifiers: [.command, .shift])
                    .disabled(!live || it.flatMap { Self.siteURL($0) } == nil)
                Button(L("Changer le mot de passe sur le site"), systemImage: "arrow.triangle.2.circlepath") { if let it { model.openChangePassword(it) } }
                    .disabled(!live || !(it.map { !$0.field("password").isEmpty && ChangePasswordPage.canOpen($0.field("url")) } ?? false))
                Divider()
                Button(L("Modifier"), systemImage: "pencil") { if let it { model.edit(it) } }
                    .keyboardShortcut("e")
                    .disabled(!editable)
                Button(it?.fav == true ? L("Retirer des favoris") : L("Ajouter aux favoris"), systemImage: "star") { if let it { model.toggleFavorite(it) } }
                    .keyboardShortcut("d")
                    .disabled(!live)
                Button(L("Envoi sécurisé…"), systemImage: "square.and.arrow.up") { model.secureSendItem = it }
                    .disabled(!live)
                // Sans raccourci : ⌘⌫ efface aussi le texte d'un champ (recherche), il ne doit jamais supprimer un élément.
                Button(L("Mettre à la corbeille"), systemImage: "trash") { if let it { model.trash(it) } }
                    .disabled(!editable)
            }
        }

        Settings {
            SettingsView().environmentObject(model)
        }
    }
}

/// Application normale du Dock même lancée hors d'un paquet .app (swift run). Fermer la fenêtre ne la quitte pas : Suki reste
/// dans la barre des menus, et le verrouillage automatique continue.
@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.regular)
        Theme.applyAppearance(UserDefaults.standard.string(forKey: "theme") ?? "system")
        // Lancé pour répondre à Siri ou à un raccourci : l'app d'avant reste devant.
        if notification.userInfo?[NSApplication.launchIsDefaultUserInfoKey] as? Bool ?? true { NSApp.activate(ignoringOtherApps: true) }
    }

    /// Fiche choisie dans Spotlight.
    func application(_ application: NSApplication, continue userActivity: NSUserActivity,
                     restorationHandler: @escaping ([any NSUserActivityRestoring]) -> Void) -> Bool {
        SystemReach.shared.open(userActivity)
    }

    /// Dernier essai d'enregistrement avant de quitter ; renvoie ce qui l'empêche, s'il reste des modifications non écrites.
    static var beforeQuit: (@MainActor () -> String?)?

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        guard let why = Self.beforeQuit?() else { return .terminateNow }
        let a = NSAlert()
        a.alertStyle = .critical
        a.messageText = L("Tes dernières modifications ne sont pas enregistrées")
        a.informativeText = L("\(why) Si tu quittes maintenant, elles seront perdues.")
        a.addButton(withTitle: L("Rester dans asukey"))
        a.addButton(withTitle: L("Quitter quand même")).hasDestructiveAction = true
        return a.runModal() == .alertFirstButtonReturn ? .terminateCancel : .terminateNow
    }

    func applicationWillTerminate(_ notification: Notification) { AppModel.eraseOpenedAttachments() }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { false }

    /// Clic sur l'icône du Dock : la pilule de Suki ne compte pas comme une fenêtre ouverte.
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows: Bool) -> Bool {
        let suki = SukiAnywhere.shared
        guard suki.openWindow != nil else { return true }
        suki.showMain()
        return false
    }
}

extension Notification.Name {
    static let asukeySearch = Notification.Name("asukeySearch")
}

extension CoffreMacApp {
    /// Adresse du site d'un élément, complétée en https si besoin.
    static func siteURL(_ item: Item) -> URL? {
        let raw = item.field("url").trimmingCharacters(in: .whitespaces)
        guard !raw.isEmpty, let u = URL(string: raw.contains("://") ? raw : "https://" + raw), u.host != nil else { return nil }
        return u
    }
}

struct RootView: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        ZStack {
            // Pendant le réveil de Suki, l'écran verrouillé (ou l'accueil) reste posé au-dessus du coffre et s'efface.
            if model.phase == .unlocked && (model.waking == .gliding || model.waking == nil && !model.guiding) { MainView() }
            if model.phase == .locked || model.waking != nil && !model.guiding { LockView() }
            if model.phase == .welcome || model.guiding { WelcomeView() }
            SukiDock()
        }
        .alert("asukey", isPresented: Binding(get: { !model.errorInSettings && model.error != nil }, set: { if !$0 && !model.errorInSettings { model.error = nil } })) {
            Button(L("OK"), role: .cancel) {}
        } message: { Text(model.error ?? "") }
        .sheet(item: Binding(get: { model.updateInSettings ? nil : model.update }, set: { if $0 == nil && !model.updateInSettings { model.update = nil } })) { info in
            UpdateSheet(info: info)
        }
        .modifier(AccentTint())
        .modifier(SettingsOpener())
        .modifier(MainWindowMark())
        .onContinueUserActivity(CSSearchableItemActionType) { _ = SystemReach.shared.open($0) }
        .onAppear {
            CapturePrivacy.apply()
            #if CAPTURES
            Captures.start(model)
            #endif
        }
    }
}

struct UpdateSheet: View {
    let info: UpdateInfo
    @Environment(\.dismiss) private var dismiss
    @State private var busy = false
    @State private var problem: String?

    var body: some View {
        SheetLayout(title: L("Mise à jour disponible"), detail: L("asukey \(info.version) est disponible. Tu utilises la version \(UpdateInfo.current).")) {
            VStack(alignment: .leading, spacing: 12) {
                if !info.notes.isEmpty {
                    Text(L("Nouveautés")).font(.headline)
                    ScrollView {
                        VStack(alignment: .leading, spacing: 6) {
                            ForEach(info.notes, id: \.self) { n in Text("•  " + n).fixedSize(horizontal: false, vertical: true) }
                        }
                        .frame(maxWidth: .infinity, alignment: .leading)
                    }.frame(maxHeight: 220)
                }
                Text(L("asukey télécharge le fichier .dmg, vérifie qu'il est bien celui signé par l'éditeur, puis l'ouvre : glisse asukey dans Applications pour remplacer l'ancienne version. Ton coffre est conservé."))
                    .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                if let problem { Text(problem).font(.callout).foregroundStyle(Theme.alert).fixedSize(horizontal: false, vertical: true) }
            }
        } actions: {
            if busy { ProgressView().controlSize(.small); Text(L("Téléchargement et vérification…")).font(.callout).foregroundStyle(.secondary).padding(.trailing, 4) }
            Button(L("Plus tard")) { dismiss() }.keyboardShortcut(.cancelAction).disabled(busy)
            Button(L("Télécharger")) {
                busy = true; problem = nil
                Task {
                    defer { busy = false }
                    do { _ = try await info.downloadAndOpen(); dismiss() }
                    catch { problem = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription }
                }
            }
            .keyboardShortcut(.defaultAction).disabled(busy).buttonStyle(PillButton())
        }
    }
}
