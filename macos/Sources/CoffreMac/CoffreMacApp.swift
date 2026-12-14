import AppKit
import CoffreKit
import SwiftUI

@main
struct CoffreMacApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var delegate
    @StateObject private var model = AppModel()

    var body: some Scene {
        WindowGroup("asukey") {
            RootView()
                .environmentObject(model)
                .frame(minWidth: 920, minHeight: 580)
        }
        .windowToolbarStyle(.unified)
        .commands {
            CommandGroup(after: .appInfo) {
                Button("Rechercher une mise à jour…") { Task { await model.checkForUpdates(manual: true) } }
            }
            CommandGroup(replacing: .newItem) {
                Menu("Nouvel élément") {
                    ForEach(Category.allCases) { c in Button(c.label) { model.newItem(c) } }
                }
                .disabled(model.phase != .unlocked)
                Button("Nouvel identifiant") { model.newItem(.login) }
                    .keyboardShortcut("n")
                    .disabled(model.phase != .unlocked)
            }
            CommandMenu("asukey") {
                Button("Verrouiller") { model.lock() }
                    .keyboardShortcut("l", modifiers: [.command, .shift])
                    .disabled(model.phase != .unlocked)
                Divider()
                Button("Ouvrir un autre coffre…") { model.forgetVault() }
            }
        }

        Settings {
            SettingsView().environmentObject(model)
        }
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

struct RootView: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("accentColor") private var accent = ""

    var body: some View {
        ZStack(alignment: .bottom) {
            switch model.phase {
            case .welcome: WelcomeView()
            case .locked: LockView()
            case .unlocked: MainView()
            }
            if let t = model.toast {
                Text(t)
                    .font(.callout)
                    .padding(.horizontal, 16).padding(.vertical, 10)
                    .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
                    .shadow(radius: 8, y: 2)
                    .padding(.bottom, 24)
                    .transition(.move(edge: .bottom).combined(with: .opacity))
            }
        }
        .animation(.easeOut(duration: 0.2), value: model.toast)
        .alert("asukey", isPresented: Binding(get: { model.error != nil }, set: { if !$0 { model.error = nil } })) {
            Button("OK", role: .cancel) {}
        } message: { Text(model.error ?? "") }
        .sheet(item: $model.update) { info in UpdateSheet(info: info) }
        .tint(accent.isEmpty ? nil : Theme.hex(accent))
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
