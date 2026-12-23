import CoffreKit
import SwiftUI
import UIKit
import UniformTypeIdentifiers

/// Écran de verrouillage épuré, comme la version Windows : photo du profil (ou logo), Face ID en bouton principal,
/// champ du mot de passe ; anneau animé autour de la photo pendant la vérification ; jamais le nom.
struct LockView: View {
    @EnvironmentObject var model: AppModel
    @State private var password = ""
    @State private var secretKey = ""
    @State private var busy = false
    @State private var failed = false
    @State private var message: String?
    @State private var shake: CGFloat = 0
    @State private var triedBiometry = false
    @State private var confirmForget = false
    @State private var needsSecretKey = false
    @FocusState private var focused: Bool
    @Environment(\.accessibilityReduceTransparency) private var reduceTransparency

    private var photo: UIImage? { Avatar.image(model.lockPhoto) }

    var body: some View {
        ZStack {
            AmbientBackground()
            GeometryReader { geo in
                ScrollView {
                    VStack(spacing: 0) {
                        Spacer(minLength: 24)
                        hero
                        Text("asukey est verrouillé").font(.title2.weight(.semibold)).padding(.top, 22)
                        Text("Déverrouille pour accéder à tes éléments")
                            .foregroundStyle(reduceTransparency ? Color.primary : Color.secondary)
                            .padding(.top, 4)
                        Spacer(minLength: 24)
                        panel
                        Text(model.vaultName).font(.footnote)
                            .foregroundStyle(reduceTransparency ? Color.primary : Color.secondary)
                            .padding(.top, 14)
                            .lineLimit(1).truncationMode(.middle)
                    }
                    .padding(.horizontal, 22)
                    .padding(.bottom, 16)
                    .frame(maxWidth: 440)
                    .frame(maxWidth: .infinity)
                    .frame(minHeight: geo.size.height)
                }
                .scrollBounceBehavior(.basedOnSize)
            }
        }
        .overlay(alignment: .topTrailing) {
            Menu {
                Button("Ouvrir un autre coffre…", systemImage: "folder") { confirmForget = true }
            } label: {
                Image(systemName: "ellipsis").font(.body.weight(.semibold)).frame(width: 44, height: 44)
            }
            .glassEffect(.regular.interactive(), in: .circle)
            .padding(.trailing, 18).padding(.top, 6)
            .accessibilityLabel("Plus d'options")
        }
        .confirmationDialog("Ouvrir un autre coffre ?", isPresented: $confirmForget, titleVisibility: .visible) {
            Button("Choisir un autre fichier", role: .destructive) { model.forgetVault() }
        } message: {
            Text("asukey oublie ce coffre sur cet appareil (le fichier n'est pas supprimé) et te propose d'en choisir un autre.")
        }
        .task {
            needsSecretKey = model.needsSecretKey()
            guard !triedBiometry else { return }
            triedBiometry = true
            if model.canUseBiometry { await model.unlockWithBiometry() } else { focused = true }
        }
    }

    // MARK: Photo ou logo, avec l'anneau de vérification

    private var hero: some View {
        ZStack {
            Circle()
                .trim(from: 0, to: 0.75)
                .stroke(AngularGradient(colors: [failed ? .red : Theme.blue, Theme.purple, .clear], center: .center), style: StrokeStyle(lineWidth: 3.5, lineCap: .round))
                .frame(width: 148, height: 148)
                .rotationEffect(.degrees(busy ? 360 : 0))
                .animation(busy ? .linear(duration: 1.1).repeatForever(autoreverses: false) : .easeOut(duration: 0.3), value: busy)
                .opacity(busy || failed ? 1 : 0)
            if let photo {
                Image(uiImage: photo).resizable().scaledToFill().frame(width: 112, height: 112)
                    .clipShape(RoundedRectangle(cornerRadius: Theme.tileRadius(112), style: .continuous))
                    .accessibilityLabel("Photo du profil")
            } else {
                LogoMark(size: 108)
            }
        }
    }

    // MARK: Face ID et mot de passe

    private var panel: some View {
        GlassEffectContainer(spacing: 14) {
            VStack(spacing: 14) {
                if model.canUseBiometry {
                    Button { Task { await model.unlockWithBiometry() } } label: {
                        Label("Déverrouiller avec \(Keychain.biometryName)", systemImage: Keychain.biometrySymbol)
                            .font(.headline).frame(maxWidth: .infinity).padding(.vertical, 6)
                    }
                    .buttonStyle(.glassProminent)
                    .controlSize(.large)
                    HStack { line; Text("ou").font(.caption).foregroundStyle(.secondary); line }
                }
                HStack(spacing: 0) {
                    SecureField("Mot de passe maître", text: $password)
                        .textContentType(.password)
                        .submitLabel(.go)
                        .focused($focused)
                        .onSubmit { Task { await unlock() } }
                        .padding(.leading, 20)
                    Button { Task { await unlock() } } label: {
                        Group {
                            if busy { ProgressView() } else { Image(systemName: "arrow.right").font(.body.weight(.bold)) }
                        }
                        .frame(width: 44, height: 44)
                    }
                    .buttonStyle(.glassProminent)
                    .buttonBorderShape(.circle)
                    .disabled(busy || password.isEmpty)
                    .padding(5)
                    .accessibilityLabel("Déverrouiller")
                }
                .frame(height: 56)
                .glassEffect(.regular.interactive(), in: .capsule)
                .overlay(Capsule().strokeBorder(failed ? Color.red.opacity(0.8) : .clear, lineWidth: 1.5))
                .offset(x: shake)

                if needsSecretKey {
                    TextField("Clé secrète (C7-…), depuis ton kit d'urgence", text: $secretKey)
                        .font(.system(.body, design: .monospaced))
                        .textInputAutocapitalization(.characters)
                        .autocorrectionDisabled()
                        .padding(.horizontal, 20).frame(height: 52)
                        .glassEffect(.regular, in: .capsule)
                }
                if let message {
                    Text(message).font(.callout).foregroundStyle(.red).multilineTextAlignment(.center)
                }
            }
        }
        .disabled(busy)
    }

    private var line: some View { Rectangle().fill(Color.secondary.opacity(0.3)).frame(height: 1) }

    private func unlock() async {
        guard !password.isEmpty, !busy else { return }
        busy = true; failed = false; message = nil
        defer { busy = false }
        do {
            try await model.unlock(password: password, secretKey: secretKey.isEmpty ? nil : secretKey)
            password = ""
        } catch {
            failed = true
            message = error.readable
            password = ""
            UINotificationFeedbackGenerator().notificationOccurred(.error)
            for x in [10.0, -8, 6, -4, 0] {
                withAnimation(.spring(duration: 0.08)) { shake = x }
                try? await Task.sleep(nanoseconds: 70_000_000)
            }
            focused = true
            try? await Task.sleep(nanoseconds: 700_000_000)
            failed = false
        }
    }
}

/// Premier lancement : ouvrir le coffre du PC (synchronisé par pCloud, OneDrive, Dropbox ou iCloud Drive) ou en créer un.
struct WelcomeView: View {
    @EnvironmentObject var model: AppModel
    @State private var importing = false
    @State private var creating = false

    var body: some View {
        ZStack {
            AmbientBackground()
            GeometryReader { geo in
                ScrollView {
                    VStack(spacing: 0) {
                        Spacer(minLength: 20)
                        LogoMark(size: 128)
                        Text("Bienvenue dans asukey").font(.largeTitle.weight(.bold)).multilineTextAlignment(.center).padding(.top, 26)
                        Text("Tes mots de passe, chiffrés sur tes appareils. Aucun compte en ligne.")
                            .foregroundStyle(.secondary).multilineTextAlignment(.center).padding(.top, 8)
                        Spacer(minLength: 20)
                        VStack(alignment: .leading, spacing: 12) {
                            step("1", "Sur ton PC, ton coffre (fichier .vault) doit être dans un dossier synchronisé : pCloud, OneDrive, Dropbox ou iCloud Drive.")
                            step("2", "Sur cet appareil, installe l'app du service (pCloud, OneDrive…) et connecte-toi.")
                            step("3", "Touche « Ouvrir mon coffre » et choisis le fichier .vault dans Fichiers.")
                        }
                        .padding(20)
                        .glassCard()
                        GlassEffectContainer(spacing: 12) {
                            VStack(spacing: 12) {
                                Button { importing = true } label: {
                                    Group {
                                        if model.importing {
                                            HStack(spacing: 8) { ProgressView(); Text("Téléchargement du coffre…") }
                                        } else {
                                            Label("Ouvrir mon coffre", systemImage: "folder")
                                        }
                                    }
                                    .font(.headline).frame(maxWidth: .infinity).padding(.vertical, 6)
                                }
                                .buttonStyle(.glassProminent).controlSize(.large)
                                .disabled(model.importing)
                                Button { creating = true } label: {
                                    Text("Créer un nouveau coffre").font(.headline).frame(maxWidth: .infinity).padding(.vertical, 6)
                                }
                                .buttonStyle(.glass).controlSize(.large)
                            }
                        }
                        .padding(.top, 18)
                    }
                    .padding(.horizontal, 22).padding(.bottom, 16)
                    .frame(maxWidth: 520)
                    .frame(maxWidth: .infinity)
                    .frame(minHeight: geo.size.height)
                }
                .scrollBounceBehavior(.basedOnSize)
            }
        }
        .fileImporter(isPresented: $importing, allowedContentTypes: [UTType(filenameExtension: "vault") ?? .data, .data], allowsMultipleSelection: false) { result in
            switch result {
            case .success(let urls): if let u = urls.first { Task { await model.choose(existing: u) } }
            case .failure(let e): model.error = e.readable
            }
        }
        .sheet(isPresented: $creating) { CreateVaultView().environmentObject(model) }
    }

    private func step(_ n: String, _ text: String) -> some View {
        HStack(alignment: .firstTextBaseline, spacing: 12) {
            Text(n).font(.subheadline.weight(.bold)).foregroundStyle(.white)
                .frame(width: 24, height: 24).background(Circle().fill(Theme.brand))
            Text(text).font(.subheadline).fixedSize(horizontal: false, vertical: true)
        }
    }
}

/// Création d'un coffre sur cet iPhone.
struct CreateVaultView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var firstName = ""
    @State private var password = ""
    @State private var confirm = ""
    @State private var busy = false

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    TextField("Prénom (facultatif)", text: $firstName).textContentType(.givenName)
                }
                Section {
                    SecureField("Mot de passe maître (10 caractères au moins)", text: $password).textContentType(.newPassword)
                    SecureField("Confirme le mot de passe maître", text: $confirm).textContentType(.newPassword)
                    if !password.isEmpty { StrengthBar(password: password).padding(.vertical, 4) }
                } footer: {
                    Text("Ce mot de passe ne peut pas être récupéré : note-le en lieu sûr. Le coffre est créé dans Fichiers › asukey ; tu pourras le déplacer vers pCloud ou OneDrive pour le retrouver sur ton PC.")
                }
            }
            .navigationTitle("Nouveau coffre")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Annuler", role: .cancel) { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    Button("Créer") { Task { await create() } }
                        .disabled(busy || password.count < 10 || password != confirm)
                }
            }
            .overlay { if busy { ProgressView().controlSize(.large).padding(30).glassEffect(.regular, in: .rect(cornerRadius: 20)) } }
        }
    }

    private func create() async {
        busy = true
        defer { busy = false }
        do { try await model.create(password: password, firstName: firstName); dismiss() }
        catch { model.error = error.readable }
    }
}
