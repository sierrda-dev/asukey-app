import CoffreKit
import SwiftUI
import UIKit

/// asukey pour iPhone, iPad et iPhone Duo (1.0.0) : le même coffre que sur le PC, ouvert depuis pCloud, OneDrive, Dropbox ou
/// iCloud Drive (copie chiffrée hors ligne), avec Face ID, Suki et le design Liquid Glass.
@main
struct AsukeyApp: App {
    @UIApplicationDelegateAdaptor(AppDelegate.self) private var appDelegate
    @StateObject private var model = AppModel()
    @Environment(\.scenePhase) private var scenePhase

    var body: some Scene {
        WindowGroup {
            RootView()
                .environmentObject(model)
                .tint(Theme.accent)
                .onAppear {
                    #if CAPTURES
                    Captures.start(model)
                    #endif
                    AppModel.installQuickActions()
                    AppDelegate.handler = { [model] type in model.handleQuickAction(type) }
                    if let t = AppDelegate.pending { AppDelegate.pending = nil; model.handleQuickAction(t) }
                }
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
            case .unlocked:
                if model.waking != nil { LockView().transition(.opacity) }
                else { MainView().transition(.opacity) }
            }
        }
        .animation(.smooth(duration: 0.35), value: model.phase)
        // Cache le contenu dans le sélecteur d'apps (aperçu de l'app en arrière-plan).
        .overlay {
            if scenePhase != .active && model.phase == .unlocked {
                ZStack { AmbientBackground(); LogoMark(size: 110) }.transition(.opacity)
            }
        }
        // Mode présentation : contour ambré et rappel en haut, comme sous Windows.
        .overlay {
            if model.hidesSecrets && model.phase == .unlocked {
                Rectangle().strokeBorder(Color.orange.opacity(0.85), lineWidth: 3)
                    .ignoresSafeArea()
                    .allowsHitTesting(false)
                    .transition(.opacity)
            }
        }
        .overlay(alignment: .bottom) {
            if model.hidesSecrets && model.phase == .unlocked && model.toast == nil {
                Label(model.presentationMode ? "Mode présentation" : "Écran partagé : secrets masqués", systemImage: "eye.slash")
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(.orange)
                    .padding(.horizontal, 12).padding(.vertical, 6)
                    .glassEffect(.regular.tint(.orange.opacity(0.15)), in: .capsule)
                    .padding(.bottom, 2)
                    .allowsHitTesting(false)
                    .accessibilityAddTraits(.isStaticText)
            }
        }
        .animation(.smooth, value: model.hidesSecrets)
        .overlay(alignment: .top) {
            // Coffre ouvert : Suki porte le message, en bas à droite.
            if let t = model.toast, model.phase != .unlocked || model.waking != nil {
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

/// Actions rapides de l'icône d'accueil (maintenir le doigt sur asukey) : Rechercher, Générer un mot de passe,
/// Nouvel identifiant. Elles attendent le déverrouillage.
@MainActor
final class AppDelegate: NSObject, UIApplicationDelegate {
    static var handler: (@MainActor (String) -> Void)?
    static var pending: String?

    static func deliver(_ type: String) {
        if let handler { handler(type) } else { pending = type }
    }

    func application(_ application: UIApplication, configurationForConnecting connectingSceneSession: UISceneSession,
                     options: UIScene.ConnectionOptions) -> UISceneConfiguration {
        if let item = options.shortcutItem { AppDelegate.deliver(item.type) }
        let config = UISceneConfiguration(name: nil, sessionRole: connectingSceneSession.role)
        config.delegateClass = QuickActionSceneDelegate.self
        return config
    }
}

@MainActor
final class QuickActionSceneDelegate: NSObject, UIWindowSceneDelegate {
    func windowScene(_ windowScene: UIWindowScene, performActionFor shortcutItem: UIApplicationShortcutItem,
                     completionHandler: @escaping (Bool) -> Void) {
        AppDelegate.deliver(shortcutItem.type)
        completionHandler(true)
    }
}
