import AppKit
import CoffreKit
import SwiftUI

/// Gabarit commun des feuilles : un titre, le contenu, puis les boutons en bas à droite.
struct SheetLayout<Content: View, Actions: View>: View {
    let title: String
    var detail: String?
    var width: CGFloat = Theme.sheetWidth
    @ViewBuilder let content: Content
    @ViewBuilder let actions: Actions

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            VStack(alignment: .leading, spacing: 6) {
                Text(title).font(.title3.weight(.semibold)).accessibilityAddTraits(.isHeader)
                if let detail { Text(detail).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true) }
            }
            content
            SheetFooter { actions }
        }
        .padding(Theme.sheetPadding)
        .frame(width: width)
    }
}

/// Boutons d'une feuille : le secondaire et le principal ont la même hauteur.
struct SheetFooter<Actions: View>: View {
    @ViewBuilder let actions: Actions

    var body: some View {
        HStack(spacing: 8) {
            Spacer(minLength: 0)
            actions
        }
        .buttonStyle(SoftPillButton(height: 32))
    }
}

/// Champ d'une feuille, avec son libellé au-dessus.
struct SheetField<Field: View>: View {
    let label: String
    @ViewBuilder let field: Field

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(label).font(.callout.weight(.medium))
            field.labelsHidden().modifier(PillField())
        }
    }
}

private func describe(_ error: Error) -> String { (error as? LocalizedError)?.errorDescription ?? error.localizedDescription }

/// Nouveau mot de passe maître et sa confirmation.
struct NewPasswordFields: View {
    @Binding var password: String
    @Binding var confirmation: String
    var submit: () -> Void

    /// Ce qui empêche de garder ce mot de passe, ou nil s'il convient.
    static func problem(_ password: String, _ confirmation: String) -> String? {
        if password.count < 10 { return L("Choisis un mot de passe maître d'au moins 10 caractères.") }
        if Strength.evaluate(password).score <= 1 { return L("Trop facile à deviner. Allonge-le : quelques mots sans rapport entre eux suffisent.") }
        if password != confirmation { return L("Les deux mots de passe ne correspondent pas.") }
        return nil
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            SheetField(label: L("Nouveau mot de passe maître")) {
                SecureField(L("Nouveau mot de passe maître"), text: $password, prompt: Text(L("Au moins 10 caractères")))
            }
            if !password.isEmpty { StrengthBadge(password: password) }
            SheetField(label: L("Confirme le nouveau mot de passe")) {
                SecureField(L("Confirme le nouveau mot de passe"), text: $confirmation, prompt: Text(L("Encore une fois"))).onSubmit(submit)
            }
        }
    }
}

/// Feuille qui demande un nouveau mot de passe maître, avec le mot de passe actuel quand il faut le vérifier.
struct MasterPasswordSheet: View {
    @Environment(\.dismiss) private var dismiss
    let title: String
    let detail: String
    let action: String
    /// Identifiant de la clé secrète à redemander quand ce Mac ne l'a pas gardée.
    var missingSecretKey = false
    let asksCurrent: Bool
    let apply: @MainActor (_ current: String, _ next: String, _ secretKey: String) async throws -> Void

    @State private var current = ""
    @State private var secretKey = ""
    @State private var next = ""
    @State private var confirmation = ""
    @State private var problem: String?
    @State private var busy = false

    private var ready: Bool {
        !busy && !next.isEmpty && !confirmation.isEmpty && (!asksCurrent || !current.isEmpty) && (!missingSecretKey || !secretKey.isEmpty)
    }

    var body: some View {
        SheetLayout(title: title, detail: detail) {
            VStack(alignment: .leading, spacing: 12) {
                if asksCurrent {
                    SheetField(label: L("Mot de passe actuel")) {
                        SecureField(L("Mot de passe actuel"), text: $current, prompt: Text(L("Mot de passe maître")))
                    }
                }
                if missingSecretKey {
                    SheetField(label: L("Clé secrète")) {
                        TextField(L("Clé secrète"), text: $secretKey, prompt: Text(L("C7-…, depuis ton kit d'urgence"))).font(.system(.body, design: .monospaced))
                    }
                }
                NewPasswordFields(password: $next, confirmation: $confirmation) { Task { await run() } }
                if let problem { Text(problem).font(.callout).foregroundStyle(Theme.alert).fixedSize(horizontal: false, vertical: true) }
            }
            .disabled(busy)
        } actions: {
            if busy { ProgressView().controlSize(.small).padding(.trailing, 4) }
            Button(L("Annuler")) { dismiss() }.keyboardShortcut(.cancelAction).disabled(busy)
            Button(action) { Task { await run() } }.buttonStyle(PillButton()).keyboardShortcut(.defaultAction).disabled(!ready)
        }
        .interactiveDismissDisabled(busy)
    }

    private func run() async {
        guard ready else { return }
        problem = NewPasswordFields.problem(next, confirmation)
        guard problem == nil else { return }
        busy = true
        defer { busy = false }
        do {
            try await apply(current, next, secretKey.trimmingCharacters(in: .whitespaces))
            current = ""; next = ""; confirmation = ""; secretKey = ""
            dismiss()
        } catch {
            problem = describe(error)
        }
    }
}

/// « Mot de passe oublié ? » : la clé du kit d'urgence rouvre le coffre et un nouveau mot de passe maître le protège.
struct RecoverySheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let file: URL?
    @State var secretKey: String
    @State private var available: Bool?
    @State private var asksSecretKey = false
    @State private var dropSecretKey = false
    @State private var code = ""
    @State private var next = ""
    @State private var confirmation = ""
    @State private var problem: String?
    @State private var busy = false

    init(file: URL? = nil, secretKey: String = "") { self.file = file; _secretKey = State(initialValue: secretKey) }

    private var ready: Bool {
        !busy && !code.trimmingCharacters(in: .whitespaces).isEmpty && !next.isEmpty && !confirmation.isEmpty
            && (!asksSecretKey || dropSecretKey || !secretKey.trimmingCharacters(in: .whitespaces).isEmpty)
    }

    var body: some View {
        Group {
            if available == false {
                SheetLayout(title: L("Mot de passe oublié"),
                            detail: L("Aucun kit d'urgence n'a été créé pour ce coffre. Sans le mot de passe maître, personne ne peut l'ouvrir, pas même asukey.")) {
                    EmptyView()
                } actions: {
                    Button(L("Fermer")) { dismiss() }.buttonStyle(PillButton()).keyboardShortcut(.cancelAction)
                }
            } else {
                form
            }
        }
        .interactiveDismissDisabled(busy)
        .onAppear {
            guard let url = file ?? model.vaultURL else { available = false; return }
            available = Vault.hasRecovery(at: url)
            asksSecretKey = Vault.secretKeyId(of: url).map { Keychain.secretKey(id: $0) == nil } ?? false
        }
    }

    private var form: some View {
        SheetLayout(title: L("Mot de passe oublié"),
                    detail: L("Saisis la clé de récupération de ton kit d'urgence, puis choisis un nouveau mot de passe maître. Ta clé de récupération restera valable.")) {
            VStack(alignment: .leading, spacing: 12) {
                SheetField(label: L("Clé de récupération")) {
                    TextField(L("Clé de récupération"), text: $code, prompt: Text("XXXXX-XXXXX-XXXXX-XXXXX-XXXXX"))
                        .font(.system(.body, design: .monospaced)).autocorrectionDisabled()
                }
                if asksSecretKey {
                    SheetField(label: L("Clé secrète")) {
                        TextField(L("Clé secrète"), text: $secretKey, prompt: Text(L("C7-…, depuis ton kit d'urgence")))
                            .font(.system(.body, design: .monospaced)).autocorrectionDisabled()
                    }
                    .disabled(dropSecretKey)
                    Toggle(L("Je n'ai plus ma clé secrète : la retirer de ce coffre"), isOn: $dropSecretKey).toggleStyle(.checkbox).tint(Theme.control)
                    if dropSecretKey {
                        Text(L("Le coffre ne sera plus protégé que par son mot de passe maître.")).font(.callout).foregroundStyle(Theme.warn)
                    }
                }
                NewPasswordFields(password: $next, confirmation: $confirmation) { Task { await run() } }
                if let problem { Text(problem).font(.callout).foregroundStyle(Theme.alert).fixedSize(horizontal: false, vertical: true) }
            }
            .disabled(busy)
        } actions: {
            if busy { ProgressView().controlSize(.small).padding(.trailing, 4) }
            Button(L("Annuler")) { dismiss() }.keyboardShortcut(.cancelAction).disabled(busy)
            Button(L("Rétablir l'accès")) { Task { await run() } }.buttonStyle(PillButton()).keyboardShortcut(.defaultAction).disabled(!ready)
        }
    }

    private func run() async {
        guard ready else { return }
        problem = NewPasswordFields.problem(next, confirmation)
        guard problem == nil else { return }
        busy = true
        defer { busy = false }
        do {
            try await model.recover(file, code: code, newPassword: next, secretKey: asksSecretKey ? secretKey : nil, dropSecretKey: dropSecretKey)
            code = ""; next = ""; confirmation = ""; secretKey = ""
            dismiss()
        } catch {
            problem = describe(error)
        }
    }
}

/// Retours des actions lancées depuis les Réglages : message, erreur, mise à jour et éditeur s'ouvrent sur cette fenêtre.
struct SettingsFeedback: ViewModifier {
    @EnvironmentObject var model: AppModel
    @SukiMode private var mode

    func body(content: Content) -> some View {
        let corner = mode != Suki.never && model.ready // sans son visage : Suki n'est pas dans les Réglages
        content
            .background(SettingsWindowWatch { front in
                if model.settingsInFront != front { model.settingsInFront = front }
            } closed: {
                model.settingsInFront = false
                if model.errorInSettings { model.error = nil }
                if model.updateInSettings { model.update = nil }
                if model.editingInSettings { model.editing = nil }
                if model.toastInSettings { model.dismissToast() }
            })
            .overlay(alignment: corner ? .bottomTrailing : .bottom) {
                if model.toastInSettings, let text = model.toast {
                    PillBubble(mood: .calm, face: false, title: text,
                               action: model.toastUndo?.label, run: {
                                   let action = model.toastUndo
                                   withAnimation(Motion.pop) { model.dismissToast() }
                                   action?.perform()
                               })
                        .frame(maxWidth: 560, alignment: corner ? .trailing : .center)
                        .allowsHitTesting(model.toastUndo != nil)
                        .padding(Theme.dockBottom)
                        .id(text)
                        .transition(Motion.popping(from: corner ? .bottomTrailing : .bottom))
                }
            }
            .animation(Motion.pop, value: model.toastInSettings ? model.toast : nil)
            .alert("asukey", isPresented: Binding(get: { model.errorInSettings && model.error != nil }, set: { if !$0 && model.errorInSettings { model.error = nil } })) {
                Button(L("OK"), role: .cancel) {}
            } message: { Text(model.error ?? "") }
            .sheet(item: Binding(get: { model.updateInSettings ? model.update : nil }, set: { if $0 == nil && model.updateInSettings { model.update = nil } })) { info in
                UpdateSheet(info: info).modifier(AccentTint())
            }
            .background {
                Color.clear.sheet(item: Binding(get: { model.editingInSettings ? model.editing : nil }, set: { if $0 == nil && model.editingInSettings { model.editing = nil } })) { item in
                    ItemEditorView(original: item, isNew: model.editingIsNew).environmentObject(model).modifier(AccentTint())
                }
            }
    }
}

/// Dit si la fenêtre des Réglages (ou une de ses feuilles) est devant.
private struct SettingsWindowWatch: NSViewRepresentable {
    let changed: @MainActor (Bool) -> Void
    let closed: @MainActor () -> Void

    func makeCoordinator() -> Coordinator { Coordinator() }
    func makeNSView(context: Context) -> NSView { NSView() }

    func updateNSView(_ view: NSView, context: Context) {
        let c = context.coordinator
        c.changed = changed; c.closed = closed
        DispatchQueue.main.async { c.attach(view.window) }
    }

    static func dismantleNSView(_ view: NSView, coordinator: Coordinator) { coordinator.detach() }

    @MainActor
    final class Coordinator: NSObject {
        var changed: @MainActor (Bool) -> Void = { _ in }
        var closed: @MainActor () -> Void = {}
        private weak var window: NSWindow?
        private var watching = false

        func attach(_ w: NSWindow?) {
            guard let w, w !== window || !watching else { return }
            NotificationCenter.default.removeObserver(self)
            window = w; watching = true
            let center = NotificationCenter.default
            center.addObserver(self, selector: #selector(moved), name: NSWindow.didBecomeMainNotification, object: nil)
            center.addObserver(self, selector: #selector(moved), name: NSWindow.didBecomeKeyNotification, object: nil)
            center.addObserver(self, selector: #selector(closing), name: NSWindow.willCloseNotification, object: w)
            moved()
        }

        func detach() {
            NotificationCenter.default.removeObserver(self)
            if watching { watching = false; let done = closed; DispatchQueue.main.async { done() } }
        }

        @objc private func moved() {
            guard let window else { return }
            let key = NSApp.keyWindow
            let front = window.isVisible && (NSApp.mainWindow === window || key === window || key?.sheetParent === window)
            // Un panneau d'ouverture ou une alerte ne change pas la fenêtre de devant.
            if !front, let key, key is NSPanel, key.sheetParent == nil { return }
            changed(front)
        }

        @objc private func closing() { closed() }
    }
}
