import AppKit
import CoffreKit
import SwiftUI

@main
struct CoffreMacApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var delegate
    @StateObject private var model = AppModel()
    @AppStorage("menuBarIcon") private var menuBarIcon = true
    @AppStorage("sidebarShown") private var sidebarShown = true

    private var menuBarInserted: Binding<Bool> {
        Binding(get: { menuBarIcon }, set: { menuBarIcon = $0 })
    }

    var body: some Scene {
        WindowGroup("asukey") {
            RootView()
                .environmentObject(model)
                .frame(minWidth: 640, minHeight: 520)
        }
        .defaultSize(width: 1200, height: 760)
        .windowToolbarStyle(.unified(showsTitle: false))
        .commands {
            CommandGroup(after: .appInfo) {
                Button("Rechercher une mise à jour…") { Task { await model.checkForUpdates(manual: true) } }
            }
            CommandGroup(replacing: .newItem) {
                Menu("Nouvel élément") {
                    ForEach(Category.allCases) { c in Button(c.label, systemImage: Theme.symbol(c)) { model.newItem(c) } }
                }
                .disabled(model.phase != .unlocked)
                Button("Nouvel identifiant") { model.newItem(.login) }
                    .keyboardShortcut("n")
                    .disabled(model.phase != .unlocked)
                Button("Nouveau coffre…") { ProfileFooter.openSettings(tab: "coffres") }
                    .disabled(model.phase != .unlocked)
            }
            CommandGroup(replacing: .sidebar) {
                Button(sidebarShown ? "Masquer la barre latérale" : "Afficher la barre latérale", systemImage: "sidebar.left") { sidebarShown.toggle() }
                    .keyboardShortcut("s", modifiers: [.command, .control])
                    .disabled(model.phase != .unlocked)
                Button("Page précédente", systemImage: "arrow.left") { model.goBack() }
                    .keyboardShortcut("[").disabled(model.phase != .unlocked || !model.canGoBack)
                Button("Page suivante", systemImage: "arrow.right") { model.goForward() }
                    .keyboardShortcut("]").disabled(model.phase != .unlocked || !model.canGoForward)
                Divider()
            }
            CommandMenu("asukey") {
                // ⇧⌘, : Réglages › Compte (dédié ; ⌘, reste le raccourci système des Réglages).
                Button("Compte…", systemImage: "person.crop.circle") { ProfileFooter.openSettings(tab: "compte") }
                    .keyboardShortcut(",", modifiers: [.command, .shift])
                    .disabled(model.phase != .unlocked)
                Button("Verrouiller", systemImage: "lock") { model.lock() }
                    .keyboardShortcut("l", modifiers: [.command, .shift])
                    .disabled(model.phase != .unlocked)
                Divider()
                Button("Ouvrir un autre coffre…") { model.forgetVault() }
            }
            // Après Couper/Copier/Coller/Tout sélectionner (pas de placement `.selectAll` : invalide → échec swift test).
            CommandGroup(after: .pasteboard) {
                Button("Rechercher", systemImage: "magnifyingglass") { NotificationCenter.default.post(name: .asukeySearch, object: nil) }
                    .keyboardShortcut("f")
                    .disabled(model.phase != .unlocked)
                Button("Tout sélectionner") { model.selectAllVisible() }
                    .keyboardShortcut("a")
                    .disabled(model.phase != .unlocked || model.filter == .sentinel)
                Button("Tout désélectionner") { model.clearSelection() }
                    .keyboardShortcut("a", modifiers: [.command, .shift])
                    .disabled(model.phase != .unlocked || model.selections.isEmpty)
            }
            // Menu Élément (0.4.1) : les actions de la fiche au clavier, sur l'élément sélectionné.
            CommandMenu("Élément") {
                let it = model.phase == .unlocked ? model.selectedItem : nil
                let live = it.map { $0.deletedAt == nil } ?? false
                let editable = live && (it.map { model.vault?.canEdit($0.vaultId) ?? false } ?? false)
                Button("Copier le nom d'utilisateur", systemImage: "person") { model.copySelected("username") }
                    .keyboardShortcut("c", modifiers: [.command, .option])
                    .disabled(!live || (it?.field("username").isEmpty ?? true) && (it?.field("email").isEmpty ?? true))
                Button("Copier le mot de passe", systemImage: "key") { model.copySelected("password") }
                    .keyboardShortcut("c", modifiers: [.command, .shift])
                    .disabled(!live || (it?.field("password").isEmpty ?? true))
                Button("Copier le code 2FA", systemImage: "clock") { model.copySelected("totp") }
                    .keyboardShortcut("c", modifiers: [.command, .control])
                    .disabled(!live || !(it.map { !$0.field("totp").isEmpty || $0.custom.contains { c in c.type == "totp" } } ?? false))
                Divider()
                Button("Ouvrir le site", systemImage: "safari") { if let u = it.flatMap({ Self.siteURL($0) }) { NSWorkspace.shared.open(u) } }
                    .keyboardShortcut("o", modifiers: [.command, .shift])
                    .disabled(!live || it.flatMap { Self.siteURL($0) } == nil)
                Button("Changer le mot de passe sur le site", systemImage: "arrow.triangle.2.circlepath") { if let it { model.openChangePassword(it) } }
                    .disabled(!live || !(it.map { !$0.field("password").isEmpty && ChangePasswordPage.canOpen($0.field("url")) } ?? false))
                Divider()
                Button("Modifier", systemImage: "pencil") { if let it { model.edit(it) } }
                    .keyboardShortcut("e")
                    .disabled(!editable)
                Button(it?.fav == true ? "Retirer des favoris" : "Ajouter aux favoris", systemImage: "star") { if let it { model.toggleFavorite(it) } }
                    .keyboardShortcut("d")
                    .disabled(!live)
                Button("Envoi sécurisé…", systemImage: "square.and.arrow.up") { model.secureSendItem = it }
                    .disabled(!live)
                // Sans raccourci : ⌘⌫ efface aussi le texte d'un champ (recherche), il ne doit jamais supprimer un élément.
                Button("Mettre à la corbeille", systemImage: "trash") { if let it { model.trash(it) } }
                    .disabled(!editable)
            }
        }

        Settings {
            SettingsView().environmentObject(model)
        }

        // Accès rapide : icône dans la barre de menus (équivalent Windows).
        MenuBarExtra(isInserted: menuBarInserted) {
            QuickAccessView()
                .environmentObject(model)
                .modifier(AccentTint())
        } label: {
            Image(systemName: model.phase == .unlocked ? "lock.open.fill" : "lock.fill")
                .accessibilityLabel("asukey — accès rapide")
        }
        .menuBarExtraStyle(.window)
    }
}

/// Application normale du Dock même lancée hors d'un paquet .app (swift run), et fermeture avec la dernière fenêtre.
final class AppDelegate: NSObject, NSApplicationDelegate {
    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.regular)
        Theme.applyAppearance(UserDefaults.standard.string(forKey: "theme") ?? "system")
        NSApp.activate(ignoringOtherApps: true)
    }

    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }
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
        ZStack(alignment: .bottom) {
            switch model.phase {
            case .welcome: WelcomeView()
            case .locked: LockView()
            case .unlocked: MainView()
            }
            if let t = model.toast {
                HStack(spacing: 12) {
                    Text(t).font(.callout)
                    if let undo = model.toastUndo {
                        Button(undo.label) {
                            undo.perform()
                            withAnimation(.spring(response: 0.34, dampingFraction: 0.88)) {
                                model.toast = nil
                                model.toastUndo = nil
                            }
                        }
                        .buttonStyle(.borderless).font(.callout.weight(.semibold))
                    }
                }
                .padding(.horizontal, 16).padding(.vertical, 10)
                .background(.regularMaterial, in: Capsule())
                .overlay(Capsule().strokeBorder(Theme.hairline))
                .shadow(color: .black.opacity(0.14), radius: 14, y: 5)
                .padding(.bottom, 24)
                .transition(.asymmetric(
                    insertion: .move(edge: .bottom).combined(with: .opacity).combined(with: .scale(scale: 0.96, anchor: .bottom)),
                    removal: .opacity.combined(with: .scale(scale: 0.98, anchor: .bottom))
                ))
                .accessibilityAddTraits(.isStaticText)
                .accessibilityLabel(t)
            }
        }
        // Animation discrète (wave 3) : ressort amorti, sans rebond visible.
        .animation(.spring(response: 0.34, dampingFraction: 0.88), value: model.toast)
        .alert("asukey", isPresented: Binding(get: { model.error != nil }, set: { if !$0 { model.error = nil } })) {
            Button("OK", role: .cancel) {}
        } message: { Text(model.error ?? "") }
        .sheet(item: $model.update) { info in UpdateSheet(info: info) }
        .modifier(AccentTint())
        .modifier(SettingsOpener())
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
        VStack(alignment: .leading, spacing: 14) {
            Text("Mise à jour disponible").font(.title2.bold())
            Text("asukey \(info.version) est disponible. Tu utilises la version \(UpdateInfo.current).")
            if !info.notes.isEmpty {
                Text("Nouveautés").font(.headline)
                ScrollView {
                    VStack(alignment: .leading, spacing: 6) {
                        ForEach(info.notes, id: \.self) { n in Text("•  " + n).fixedSize(horizontal: false, vertical: true) }
                    }
                }.frame(maxHeight: 220)
            }
            Text("asukey télécharge le fichier .dmg, vérifie qu'il est bien celui signé par l'éditeur, puis l'ouvre : glisse asukey dans Applications pour remplacer l'ancienne version. Ton coffre est conservé.")
                .font(.callout).foregroundStyle(.secondary)
            if let problem { Text(problem).font(.callout).foregroundStyle(.red) }
            HStack {
                if busy { ProgressView().controlSize(.small); Text("Téléchargement et vérification…").font(.callout).foregroundStyle(.secondary) }
                Spacer()
                Button("Plus tard") { dismiss() }.disabled(busy)
                Button("Télécharger") {
                    busy = true; problem = nil
                    Task {
                        defer { busy = false }
                        do { _ = try await info.downloadAndOpen(); dismiss() }
                        catch { problem = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription }
                    }
                }
                .keyboardShortcut(.defaultAction).disabled(busy)
            }
        }
        .padding(24)
        .frame(width: 460)
    }
}
