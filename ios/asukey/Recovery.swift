import CoffreKit
import SwiftUI

/// Nouveau mot de passe maître, tapé deux fois.
private struct NewPasswordFields: View {
    @Binding var password: String
    @Binding var again: String
    let submit: () -> Void

    /// Ce qui empêche de garder ce mot de passe, ou nil s'il convient.
    static func problem(_ password: String, _ again: String) -> String? {
        if password.count < 10 { return L("Choisis un mot de passe maître d'au moins 10 caractères.") }
        if Strength.evaluate(password).score <= 1 { return L("Trop facile à deviner. Allonge-le : quelques mots sans rapport entre eux suffisent.") }
        if password != again { return L("Les deux mots de passe ne correspondent pas.") }
        return nil
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            SecureField(L("Nouveau mot de passe maître"), text: $password).textContentType(.newPassword).modifier(PillField())
            if !password.isEmpty { StrengthBadge(password: password) }
            SecureField(L("Le même, encore une fois"), text: $again).textContentType(.newPassword).submitLabel(.go).onSubmit(submit).modifier(PillField())
        }
    }
}

/// Feuille commune aux deux changements : une phrase, des champs en pilule, un bouton bleu.
private struct PasswordSheet<Fields: View>: View {
    @Environment(\.dismiss) private var dismiss
    let title: String
    let detail: String
    let action: String
    let ready: Bool
    let busy: Bool
    let problem: String?
    let run: () -> Void
    @ViewBuilder let fields: () -> Fields

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(alignment: .leading, spacing: 16) {
                    Text(detail).foregroundStyle(Theme.quiet).fixedSize(horizontal: false, vertical: true)
                    fields().disabled(busy)
                    if let problem { Text(problem).font(.callout).foregroundStyle(Theme.alert).fixedSize(horizontal: false, vertical: true) }
                    Button(action: run) { if busy { ProgressView().tint(.white) } else { Text(action) } }
                        .buttonStyle(AnswerButton(main: true)).disabled(!ready || busy).padding(.top, 6)
                }
                .padding(.horizontal, 22).padding(.vertical, 16)
                .frame(maxWidth: 480)
                .frame(maxWidth: .infinity)
            }
            .scrollDismissesKeyboard(.interactively)
            .background(Theme.page)
            .navigationTitle(title)
            .navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .cancellationAction) { Button(L("Annuler"), role: .cancel) { dismiss() }.disabled(busy) } }
        }
        .interactiveDismissDisabled(busy)
    }
}

/// « Mot de passe oublié ? » : la clé du kit d'urgence rouvre le coffre et un nouveau mot de passe maître le protège.
struct RecoverySheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    /// Pendant l'accueil : le coffre s'ouvre, puis les questions se terminent.
    var welcome = false
    @State private var available = true
    @State private var asksSecretKey = false
    @State private var dropSecretKey = false
    @State private var code = ""
    @State private var secretKey = ""
    @State private var next = ""
    @State private var again = ""
    @State private var problem: String?
    @State private var busy = false

    private func empty(_ s: String) -> Bool { s.trimmingCharacters(in: .whitespaces).isEmpty }
    private var ready: Bool { !empty(code) && !next.isEmpty && !again.isEmpty && (!asksSecretKey || dropSecretKey || !empty(secretKey)) }

    var body: some View {
        Group {
            if available {
                PasswordSheet(title: L("Mot de passe oublié"),
                              detail: L("Saisis la clé de récupération de ton kit d'urgence, puis choisis un nouveau mot de passe maître. Ta clé de récupération restera valable."),
                              action: L("Rétablir l'accès"), ready: ready, busy: busy, problem: problem, run: { Task { await run() } }) {
                    VStack(alignment: .leading, spacing: 12) {
                        TextField(L("Clé de récupération"), text: $code, prompt: Text(L("Clé : XXXXX-XXXXX-XXXXX…")))
                            .font(.system(.body, design: .monospaced)).textInputAutocapitalization(.characters).autocorrectionDisabled()
                            .modifier(PillField())
                        if asksSecretKey {
                            TextField(L("Clé secrète"), text: $secretKey, prompt: Text(L("Clé secrète : C7-…")))
                                .font(.system(.body, design: .monospaced)).textInputAutocapitalization(.characters).autocorrectionDisabled()
                                .modifier(PillField()).disabled(dropSecretKey).opacity(dropSecretKey ? 0.4 : 1)
                            Toggle(L("Je n'ai plus ma clé secrète : la retirer de ce coffre"), isOn: $dropSecretKey)
                            if dropSecretKey {
                                Text(L("Le coffre ne sera plus protégé que par son mot de passe maître.")).font(.callout).foregroundStyle(Theme.warn)
                            }
                        }
                        NewPasswordFields(password: $next, again: $again) { Task { await run() } }
                    }
                }
            } else {
                NavigationStack {
                    ContentUnavailableView(L("Pas de kit d'urgence"), systemImage: "cross.case",
                                           description: Text(L("Aucun kit n'a été créé pour ce coffre. Sans le mot de passe maître, personne ne peut l'ouvrir, pas même asukey.")))
                        .background(Theme.page)
                        .navigationTitle(L("Mot de passe oublié")).navigationBarTitleDisplayMode(.inline)
                        .toolbar { ToolbarItem(placement: .confirmationAction) { Button(L("OK"), role: .close) { dismiss() } } }
                }
            }
        }
        .onAppear {
            available = model.hasRecovery
            asksSecretKey = model.needsSecretKey()
        }
    }

    private func run() async {
        guard ready, !busy else { return }
        problem = NewPasswordFields.problem(next, again)
        guard problem == nil else { return }
        busy = true
        defer { busy = false }
        do {
            try await model.recover(code: code, newPassword: next, secretKey: asksSecretKey ? secretKey : nil, dropSecretKey: dropSecretKey, welcome: welcome)
            code = ""; next = ""; again = ""; secretKey = ""
            dismiss()
        } catch { problem = error.readable }
    }
}

/// Réglages › Sécurité : l'ancien mot de passe maître, puis le nouveau deux fois.
struct MasterPasswordSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var current = ""
    @State private var secretKey = ""
    @State private var next = ""
    @State private var again = ""
    @State private var problem: String?
    @State private var busy = false
    private var asksSecretKey: Bool { model.vault?.secretKeyId.map { Keychain.secretKey(id: $0) == nil } ?? false }

    var body: some View {
        PasswordSheet(title: L("Mot de passe maître"), detail: L("Le même coffre, avec un nouveau mot de passe sur tous tes appareils. La clé de récupération reste valable."),
                      action: L("Changer"), ready: !current.isEmpty && !next.isEmpty && !again.isEmpty && (!asksSecretKey || !secretKey.isEmpty),
                      busy: busy, problem: problem, run: { Task { await run() } }) {
            VStack(alignment: .leading, spacing: 12) {
                SecureField(L("Mot de passe actuel"), text: $current).textContentType(.password).modifier(PillField())
                if asksSecretKey {
                    TextField(L("Clé secrète"), text: $secretKey, prompt: Text(L("Clé secrète : C7-…")))
                        .font(.system(.body, design: .monospaced)).textInputAutocapitalization(.characters).autocorrectionDisabled().modifier(PillField())
                }
                NewPasswordFields(password: $next, again: $again) { Task { await run() } }
            }
        }
    }

    private func run() async {
        guard !busy else { return }
        problem = NewPasswordFields.problem(next, again)
        guard problem == nil else { return }
        busy = true
        defer { busy = false }
        do {
            try await model.changeMasterPassword(current: current, to: next, typedSecretKey: secretKey)
            current = ""; next = ""; again = ""; secretKey = ""
            dismiss()
        } catch { problem = error.readable }
    }
}
