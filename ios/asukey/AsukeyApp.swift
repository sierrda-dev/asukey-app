import CoffreKit
import SwiftUI

/// asukey pour iPhone (0.0.1, version de test) : le même coffre que sur le PC, ouvert depuis OneDrive, Dropbox
/// ou iCloud Drive, avec Face ID, en Liquid Glass.
@main
struct AsukeyApp: App {
    @StateObject private var model = AppModel()
    @Environment(\.scenePhase) private var scenePhase

    var body: some Scene {
        WindowGroup {
            RootView()
                .environmentObject(model)
                .tint(Theme.accent)
        }
        .onChange(of: scenePhase) { _, phase in
            switch phase {
            case .background: model.didEnterBackground()
            case .active: model.didBecomeActive()
            default: break
            }
        }
    }
}

struct RootView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.scenePhase) private var scenePhase

    var body: some View {
        ZStack {
            switch model.phase {
            case .welcome: WelcomeView().transition(.opacity)
            case .locked: LockView().transition(.opacity)
            case .unlocked: MainView().transition(.opacity)
            }
        }
        .animation(.smooth(duration: 0.35), value: model.phase)
        // Cache le contenu dans le sélecteur d'apps (aperçu de l'app en arrière-plan).
        .overlay {
            if scenePhase != .active && model.phase == .unlocked {
                ZStack { AmbientBackground(); LogoMark(size: 110) }.transition(.opacity)
            }
        }
        .overlay(alignment: .top) {
            if let t = model.toast {
                Text(t)
                    .font(.subheadline.weight(.medium))
                    .padding(.horizontal, 18).padding(.vertical, 11)
                    .glassEffect(.regular, in: .capsule)
                    .padding(.top, 8)
                    .transition(.move(edge: .top).combined(with: .opacity))
                    .accessibilityAddTraits(.updatesFrequently)
            }
        }
        .alert("asukey", isPresented: Binding(get: { model.error != nil }, set: { if !$0 { model.error = nil } })) {
            Button("OK", role: .cancel) {}
        } message: { Text(model.error ?? "") }
        .alert("Ce coffre est une ancienne version", isPresented: Binding(get: { model.olderPrompt != nil }, set: { _ in })) {
            Button("Ne pas ouvrir", role: .cancel) { answerOlder(false) }
            Button("Ouvrir quand même", role: .destructive) { answerOlder(true) }
        } message: { Text(model.olderPrompt?.message ?? "") }
    }

    private func answerOlder(_ yes: Bool) {
        let p = model.olderPrompt
        model.olderPrompt = nil
        p?.answer(yes)
    }
}
