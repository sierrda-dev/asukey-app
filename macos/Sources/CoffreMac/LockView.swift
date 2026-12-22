import AppKit
import CoffreKit
import SwiftUI
import UniformTypeIdentifiers

/// Écran de verrouillage épuré, comme la version Windows : photo du profil (ou logo), Touch ID en bouton principal,
/// champ du mot de passe ; anneau animé autour de la photo pendant la vérification ; jamais le nom.
struct LockView: View {
    @EnvironmentObject var model: AppModel
    @State private var password = ""
    @State private var secretKey = ""
    @State private var busy = false
    @State private var failed = false
    @State private var message: String?
    @State private var spin = false
    @State private var shake: CGFloat = 0
    @FocusState private var focused: Bool

    private var photo: NSImage? { model.lockShowPhoto ? Avatar.image(model.lockPhoto) : nil }

    var body: some View {
        VStack(spacing: 16) {
            ZStack {
                RoundedRectangle(cornerRadius: Theme.tileRadius(106), style: .continuous)
                    .strokeBorder(AngularGradient(colors: [failed ? .red : Theme.accent, Theme.hex("#2A8BFF"), .clear], center: .center), lineWidth: 3)
                    .frame(width: 106, height: 106)
                    .rotationEffect(.degrees(spin ? 360 : 0))
                    .opacity(busy || failed ? 1 : 0)
                    .animation(busy ? .linear(duration: 1.1).repeatForever(autoreverses: false) : .easeOut(duration: 0.3), value: spin)
                if let photo {
                    Image(nsImage: photo).resizable().scaledToFill().frame(width: 88, height: 88)
                        .clipShape(RoundedRectangle(cornerRadius: Theme.tileRadius(88), style: .continuous))
                        .accessibilityLabel("Photo du profil")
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
                        Label("Déverrouiller avec Touch ID", systemImage: "touchid").frame(maxWidth: .infinity)
                    }
                    .controlSize(.large).buttonStyle(.borderedProminent)
                    HStack { line; Text("ou").font(.caption).foregroundStyle(.secondary); line }
                }
                HStack(spacing: 0) {
                    SecureField("Mot de passe maître", text: $password)
                        .textFieldStyle(.plain).withoutFocusRing().padding(.horizontal, 12)
                        .focused($focused)
                        .onSubmit { Task { await unlock() } }
                    Divider().frame(height: 22)
                    Button { Task { await unlock() } } label: {
                        if busy { ProgressView().controlSize(.small) } else { Image(systemName: "arrow.right").fontWeight(.semibold) }
                    }
                    .buttonStyle(.plain).foregroundStyle(Theme.accent).frame(width: 44, height: 40)
                    .disabled(busy || password.isEmpty)
                    .help("Déverrouiller (Entrée)")
                }
                .frame(height: 42)
                .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(Color(nsColor: .textBackgroundColor)))
                .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).strokeBorder(failed ? Color.red : (focused ? Theme.accent : Color.primary.opacity(0.16)), lineWidth: focused || failed ? 1.5 : 1))
                .offset(x: shake)

                if model.needsSecretKey() {
                    TextField("Clé secrète (C7-…), depuis ton kit d'urgence", text: $secretKey)
                        .textFieldStyle(.roundedBorder).font(.system(.body, design: .monospaced))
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
                    TextField("Prénom (facultatif)", text: $firstName).textFieldStyle(.roundedBorder)
                    SecureField("Mot de passe maître (10 caractères au moins)", text: $password).textFieldStyle(.roundedBorder)
                    SecureField("Confirme le mot de passe maître", text: $confirm).textFieldStyle(.roundedBorder)
                    Text("Ce mot de passe ne peut pas être récupéré : note-le en lieu sûr.").font(.callout).foregroundStyle(.secondary)
                    HStack {
                        Button("Retour") { creating = false }
                        Spacer()
                        Button("Créer le coffre…") { Task { await create() } }
                            .buttonStyle(.borderedProminent)
                            .disabled(busy || password.count < 10 || password != confirm)
                    }
                }.frame(width: 360)
            } else {
                HStack(spacing: 12) {
                    Button("Ouvrir un coffre existant…") { openExisting() }.controlSize(.large)
                    Button("Créer un coffre") { creating = true }.controlSize(.large).buttonStyle(.borderedProminent)
                }
                Text("Pour retrouver le coffre de ton PC, place son fichier .vault dans un dossier synchronisé (iCloud Drive, OneDrive, Dropbox) et ouvre-le ici avec le même mot de passe maître.")
                    .font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.center).frame(width: 460)
            }
        }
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
