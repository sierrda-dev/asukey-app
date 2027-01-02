import CoffreKit
import SwiftUI
import UIKit

/// asukey pour iPhone, iPad et iPhone Duo (1.0.0) : le même coffre que sur le PC, ouvert depuis pCloud, OneDrive, Dropbox ou
/// iCloud Drive (copie chiffrée hors ligne), avec Face ID, Suki et le design Liquid Glass.
@main
struct AsukeyApp: App {
    @UIApplicationDelegateAdaptor(AppDelegate.self) private var appDelegate
    @StateObject private var model = AppModel.shared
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
                    Lang.share()
                    AppModel.installQuickActions()
                    _ = SystemReach.shared   // Spotlight et Siri suivent le coffre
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

    /// Coffre ouvert et app au premier plan. Face ID la rend inactive un instant : jusque-là, l'écran verrouillé reste.
    @State private var settled = false
    private var ready: Bool { model.phase == .unlocked && scenePhase == .active }

    /// Fin du premier démarrage : le coffre s'affiche dessous pendant que Suki rejoint sa place.
    private var showWelcome: Bool { model.phase == .welcome || model.guiding }
    private var showLock: Bool { !showWelcome && (model.phase == .locked || !settled) }
    private var showMain: Bool { model.phase == .unlocked && settled && (model.waking == .gliding || (model.waking == nil && !model.guiding)) }

    /// Déjà en place sous le premier démarrage : Suki sait où se poser.
    private var mountMain: Bool { showMain || (model.phase == .unlocked && model.waking == .rising) }

    var body: some View {
        ZStack {
            if mountMain { MainView().transition(.opacity).accessibilityHidden(!showMain) }
            if showLock { LockView() }
            if showWelcome { WelcomeView() }
        }
        .background(Theme.page.ignoresSafeArea())
        .onChange(of: ready, initial: true) { _, on in
            if on { withAnimation(Motion.reduced ? nil : .easeOut(duration: 0.25)) { settled = true } }
        }
        .onChange(of: model.phase) { _, phase in if phase != .unlocked { settled = false } }
        .toggleStyle(SwitchToggleStyle(tint: Theme.control))
        // Cache le contenu dans le sélecteur d'apps (aperçu de l'app en arrière-plan).
        .overlay {
            if scenePhase != .active && model.phase == .unlocked && settled {
                ZStack { Theme.page.ignoresSafeArea(); LogoMark(size: 110) }.transition(.opacity)
            }
        }
        .overlay(alignment: .bottomLeading) {
            if model.hidesSecrets && showMain && model.waking == nil {
                Label(L("Écran partagé : secrets masqués"), systemImage: "eye.slash")
                    .font(.caption.weight(.semibold))
                    .padding(.horizontal, 14).padding(.vertical, 8)
                    .background(Capsule().fill(Theme.tile))
                    .padding(.leading, 16).padding(.bottom, 82)
                    .allowsHitTesting(false)
            }
        }
        .overlay(alignment: .top) {
            // Coffre ouvert : Suki porte le message, en bas à droite.
            if let t = model.toast, !showMain {
                PillBubble(face: false, title: t).id(t)
                    .padding(.horizontal, 20).padding(.top, 8)
                    .transition(Motion.popping(from: .top))
                    .allowsHitTesting(false)
                    .accessibilityAddTraits(.updatesFrequently)
            }
        }
        .alert("asukey", isPresented: Binding(get: { model.error != nil && !showWelcome }, set: { if !$0 { model.error = nil } })) {
            Button(L("OK"), role: .cancel) {}
        } message: { Text(model.error ?? "") }
        .alert(L("Ce coffre est une ancienne version"), isPresented: Binding(get: { model.olderPrompt != nil }, set: { _ in })) {
            Button(L("Ne pas ouvrir"), role: .cancel) { answerOlder(false) }
            Button(L("Ouvrir quand même"), role: .destructive) { answerOlder(true) }
        } message: { Text(model.olderPrompt?.message ?? "") }
        .alert(L("Le Mode voyage a changé ailleurs"), isPresented: $model.travelPrompt) {
            Button(L("Reprendre l'autre appareil")) { model.resolveTravel(adopt: true) }
            Button(L("Garder cet appareil"), role: .destructive) { model.resolveTravel(adopt: false) }
            Button(L("Plus tard"), role: .cancel) {}
        } message: { Text(L("Un autre appareil a activé ou désactivé le Mode voyage. asukey n'écrit rien tant que tu n'as pas choisi l'état à garder.")) }
        .alert(L("Le fichier du coffre ne peut pas être lu"), isPresented: $model.blockedPrompt) {
            Button(L("Mettre de côté et enregistrer"), role: .destructive) { model.setAsideAndSave() }
            Button(L("Attendre"), role: .cancel) {}
        } message: { Text(L("Tes modifications attendent d'être enregistrées. Tu peux attendre que la synchronisation se termine, ou mettre ce fichier de côté et enregistrer l'état de cet appareil.")) }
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
        options.userActivities.forEach(SystemReach.shared.open)
        let config = UISceneConfiguration(name: nil, sessionRole: connectingSceneSession.role)
        config.delegateClass = QuickActionSceneDelegate.self
        return config
    }
}

@MainActor
final class QuickActionSceneDelegate: NSObject, UIWindowSceneDelegate {
    /// Fiche choisie dans Spotlight, asukey déjà lancé.
    func scene(_ scene: UIScene, continue userActivity: NSUserActivity) { SystemReach.shared.open(userActivity) }

    func windowScene(_ windowScene: UIWindowScene, performActionFor shortcutItem: UIApplicationShortcutItem,
                     completionHandler: @escaping (Bool) -> Void) {
        AppDelegate.deliver(shortcutItem.type)
        completionHandler(true)
    }
}
