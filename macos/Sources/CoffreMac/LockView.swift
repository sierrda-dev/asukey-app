import AppKit
import CoffreKit
import SwiftUI
import UniformTypeIdentifiers

/// Écran de verrouillage épuré, comme la version Windows : photo du profil, sinon Suki endormie (ou le logo si elle est
/// désactivée), Touch ID en bouton principal, champ du mot de passe ; anneau animé pendant la vérification ; jamais le nom.
/// Suki regarde ailleurs pendant la saisie du mot de passe maître.
struct LockView: View {
    @EnvironmentObject var model: AppModel
    @AppStorage(Suki.key) private var suki = Suki.always
    @State private var password = ""
    @State private var secretKey = ""
    @State private var busy = false
    @State private var failed = false
    @State private var message: String?
    @State private var spin = false
    @State private var shake: CGFloat = 0
    @FocusState private var focused: Bool

    private var showsSuki: Bool { photo == nil && suki != Suki.never }
    private var mood: Mood { busy || !password.isEmpty ? .away : failed || message != nil ? .worried : .asleep }

    private var photo: NSImage? { model.lockShowPhoto ? Avatar.image(model.lockPhoto) : nil }

    var body: some View {
        VStack(spacing: 16) {
            ZStack {
                RoundedRectangle(cornerRadius: showsSuki ? 49 : Theme.tileRadius(106), style: showsSuki ? .circular : .continuous)
                    .strokeBorder(AngularGradient(colors: [failed ? .red : Theme.accent, Theme.hex("#2A8BFF"), .clear], center: .center), lineWidth: 3)
                    .frame(width: showsSuki ? 160 : 106, height: showsSuki ? 98 : 106)
                    // La pilule n'est pas ronde : son anneau respire au lieu de tourner.
                    .rotationEffect(.degrees(spin && !showsSuki ? 360 : 0))
                    .scaleEffect(spin && showsSuki ? 1.05 : 1)
                    .opacity(busy || failed ? 1 : 0)
                    .animation(busy ? .linear(duration: 1.1).repeatForever(autoreverses: false) : .easeOut(duration: 0.3), value: spin)
                if let photo {
                    Image(nsImage: photo).resizable().scaledToFill().frame(width: 88, height: 88)
                        .clipShape(RoundedRectangle(cornerRadius: Theme.tileRadius(88), style: .continuous))
                        .accessibilityLabel("Photo du profil")
                } else if showsSuki {
                    SukiFace(mood: mood, width: 140).frame(width: 148, height: 86).background(Capsule().fill(Theme.pillFill))
                } else {
                    LogoTile(size: 88).accessibilityLabel("asukey")
                }
            }
            VStack(spacing: 4) {
                Text("asukey est verrouillé").font(.title2.weight(.semibold))
                Text("Déverrouille pour accéder à tes éléments").foregroundStyle(.secondary)
            }
            .padding(.bottom, 6)

            VStack(spacing: 10) {
                if model.canUseTouchID {
                    Button { Task { await model.unlockWithTouchID() } } label: {
                        Label("Déverrouiller avec Touch ID", systemImage: "touchid")
                    }
                    .buttonStyle(PillButton(height: 42))
                    HStack { line; Text("ou").font(.caption).foregroundStyle(.secondary); line }
                }
                HStack(spacing: 0) {
                    SecureField("Mot de passe maître", text: $password)
                        .textFieldStyle(.plain).withoutFocusRing().padding(.leading, 18).padding(.trailing, 12)
                        .focused($focused)
                        .onSubmit { Task { await unlock() } }
                    Divider().frame(height: 22)
                    Button { Task { await unlock() } } label: {
                        if busy { ProgressView().controlSize(.small) } else { Image(systemName: "arrow.right").fontWeight(.semibold) }
                    }
                    .buttonStyle(.plain).foregroundStyle(Theme.link).frame(width: 48, height: 40)
                    .disabled(busy || password.isEmpty)
                    .help("Déverrouiller (Entrée)")
                }
                .frame(height: 42)
                .background(Capsule().fill(Color(nsColor: .textBackgroundColor)))
                .overlay(Capsule().strokeBorder(failed ? Theme.alert : Color.primary.opacity(focused ? 0.9 : 0.25), lineWidth: focused || failed ? 1.5 : 1))
                .offset(x: shake)

                if model.needsSecretKey() {
                    TextField("Clé secrète (C7-…), depuis ton kit d'urgence", text: $secretKey)
                        .modifier(PillField()).font(.system(.body, design: .monospaced))
                }
                if let message {
                    Text(message).font(.callout).foregroundStyle(.red).frame(maxWidth: .infinity, alignment: .leading)
                }
                if NSEvent.modifierFlags.contains(.capsLock) && focused {
                    Text("Verr. Maj est activée").font(.callout).foregroundStyle(.orange).frame(maxWidth: .infinity, alignment: .leading)
                }
            }
            .frame(width: 320)
            .disabled(busy)
        }
        .padding(40)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Theme.page.ignoresSafeArea())
        .toolbarBackground(.hidden, for: .windowToolbar)
        .navigationTitle("")
        .overlay(alignment: .bottom) {
            Text(model.autoLockMinutes > 0 ? "Verrouillé automatiquement après \(model.autoLockMinutes) min d'inactivité · ⌘Q pour quitter" : "⌘Q pour quitter")
                .font(.caption).foregroundStyle(.secondary).padding(.bottom, 14)
        }
        .overlay(alignment: .topTrailing) {
            Menu {
                Button("Ouvrir un autre coffre…", systemImage: "folder") { model.forgetVault() }
                Button("Rechercher une mise à jour…", systemImage: "arrow.down.circle") { Task { await model.checkForUpdates(manual: true) } }
            } label: { Image(systemName: "ellipsis").font(.system(size: 14, weight: .medium)) }
            .menuStyle(.borderlessButton).tint(.secondary).menuIndicator(.hidden).fixedSize().padding(14)
            .accessibilityLabel("Menu")
        }
        .onAppear {
            focused = true
            if model.canUseTouchID { Task { await model.unlockWithTouchID() } }
        }
    }

    private var line: some View { Rectangle().fill(Color.secondary.opacity(0.3)).frame(height: 1) }

    private func unlock() async {
        guard !password.isEmpty, !busy else { return }
        busy = true; failed = false; message = nil; spin = true
        defer { busy = false; spin = false }
        do {
            try await model.unlock(password: password, secretKey: secretKey.isEmpty ? nil : secretKey)
            password = ""
        } catch {
            failed = true
            message = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription
            password = ""
            withAnimation(.default) { shake = 8 }
            for x in [-8.0, 6, -4, 0] {
                try? await Task.sleep(nanoseconds: 60_000_000)
                withAnimation(.default) { shake = x }
            }
            try? await Task.sleep(nanoseconds: 600_000_000)
            failed = false
        }
    }
}

/// Champ de saisie en capsule, pour les écrans sans formulaire.
private struct PillField: ViewModifier {
    @FocusState private var focused: Bool

    func body(content: Content) -> some View {
        content.textFieldStyle(.plain).withoutFocusRing().focused($focused)
            .padding(.horizontal, 18).frame(height: 38)
            .background(Capsule().fill(Color(nsColor: .textBackgroundColor)))
            .overlay(Capsule().strokeBorder(Color.primary.opacity(focused ? 0.9 : 0.25), lineWidth: focused ? 1.5 : 1))
    }
}

/// Premier lancement : ouvrir un coffre existant (par exemple dans iCloud Drive ou OneDrive, partagé avec Windows)
/// ou en créer un nouveau.
struct WelcomeView: View {
    @EnvironmentObject var model: AppModel
    @State private var creating = false
    @State private var firstName = ""
    @State private var password = ""
    @State private var confirm = ""
    @State private var busy = false

    var body: some View {
        VStack(spacing: 18) {
            LogoTile(size: 96)
            Text("Bienvenue dans asukey").font(.largeTitle.weight(.semibold))
            Text("Tes mots de passe, chiffrés sur ton Mac. Aucun compte en ligne.")
                .font(.title3)
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
            if creating {
                VStack(spacing: 10) {
                    TextField("Prénom (facultatif)", text: $firstName).modifier(PillField())
                    SecureField("Mot de passe maître (10 caractères au moins)", text: $password).modifier(PillField())
                    SecureField("Confirme le mot de passe maître", text: $confirm).modifier(PillField())
                    Text("Ce mot de passe ne peut pas être récupéré : note-le en lieu sûr.").font(.callout).foregroundStyle(.secondary)
                    HStack {
                        Button("Retour") { creating = false }
                        Spacer()
                        Button("Créer le coffre…") { Task { await create() } }
                            .buttonStyle(PillButton(height: 36))
                            .disabled(busy || password.count < 10 || password != confirm)
                    }
                }.frame(width: 360)
            } else {
                HStack(spacing: 12) {
                    Button("Ouvrir un coffre existant…") { openExisting() }
                    Button("Créer un coffre") { creating = true }.buttonStyle(PillButton(height: 36))
                }
                Text("Pour retrouver le coffre de ton PC, place son fichier .vault dans un dossier synchronisé (iCloud Drive, OneDrive, Dropbox) et ouvre-le ici avec le même mot de passe maître.")
                    .font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.center).frame(width: 460)
            }
        }
        .buttonStyle(SoftPillButton(height: 36))
        .padding(40)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Theme.page.ignoresSafeArea())
        .toolbarBackground(.hidden, for: .windowToolbar)
        .navigationTitle("")
    }

    private func openExisting() {
        let panel = NSOpenPanel()
        panel.title = "Ouvrir un coffre"
        panel.message = "Choisis ton fichier .vault. Tes coffres partagés (.coffre-partage) s'ouvrent ensuite avec lui, dans la barre latérale."
        panel.allowedContentTypes = [UTType(filenameExtension: "vault") ?? .data]
        panel.allowsMultipleSelection = false
        if panel.runModal() == .OK, let url = panel.url { model.choose(existing: url) }
    }

    private func create() async {
        let panel = NSSavePanel()
        panel.title = "Enregistrer le coffre"
        panel.nameFieldStringValue = "asukey.vault"
        panel.allowedContentTypes = [UTType(filenameExtension: "vault") ?? .data]
        guard panel.runModal() == .OK, let url = panel.url else { return }
        busy = true
        defer { busy = false }
        do { try await model.create(at: url, password: password, firstName: firstName) }
        catch { model.error = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription }
    }
}
