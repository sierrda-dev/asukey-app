import CoffreKit
import SwiftUI
import UIKit
import UniformTypeIdentifiers

/// Réglages de cet iPhone, organisés en pages comme 1Password : profil, Général, Apparence, Sécurité,
/// Confidentialité, Remplissage automatique, Synchronisation, À propos.
struct SettingsView: View {
    @EnvironmentObject var model: AppModel
    @State private var editProfile = false

    var body: some View {
        List {
            Section {
                Button { editProfile = true } label: {
                    HStack(spacing: 14) {
                        Avatar(name: model.vault?.profileName ?? "", photo: model.vault?.profilePhoto, size: 52)
                        VStack(alignment: .leading, spacing: 2) {
                            Text(model.vault?.profileName.isEmpty == false ? model.vault!.profileName : "Mon coffre").font(.headline)
                            Text(model.vaultName).font(.subheadline).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
                            SyncStatus()
                        }
                        Spacer()
                        Image(systemName: "chevron.right").font(.footnote.weight(.semibold)).foregroundStyle(.tertiary)
                    }
                    .padding(.vertical, 4)
                    .foregroundStyle(.primary)
                }
                .buttonStyle(.plain)
                .accessibilityHint("Modifier le profil")
            }

            Section {
                page("Général", "gearshape.fill", .blue) { GeneralSettings() }
                page("Apparence", "paintpalette.fill", .pink) { AppearanceSettings() }
                page("Sécurité", "lock.fill", .orange) { SecuritySettings() }
                page("Confidentialité", "checkmark.shield.fill", .green) { PrivacySettings() }
                page("Remplissage automatique", "rectangle.and.pencil.and.ellipsis", .gray) { AutoFillSettings() }
                page("Générateur", "envelope.badge.shield.half.filled", .mint) { AliasSettings() }
                page("Synchronisation", "arrow.triangle.2.circlepath", .teal) { SyncSettings() }
            }

            Section {
                page("Coffres et partage", "person.2.fill", .indigo) { VaultsSettings() }
                page("Données", "externaldrive.fill", .brown) { DataSettings() }
            }

            Section {
                page("À propos", "info.circle.fill", .purple) { AboutSettings() }
            }
        }
        .navigationTitle("Réglages")
        .sheet(isPresented: $editProfile) { ProfileSheet().environmentObject(model) }
    }

    private func page<D: View>(_ title: String, _ symbol: String, _ color: Color, @ViewBuilder _ dest: @escaping () -> D) -> some View {
        NavigationLink {
            dest()
                .navigationTitle(title)
                .navigationBarTitleDisplayMode(.inline)
                .toolbar {
                    ToolbarItem(placement: .confirmationAction) {
                        Button("Terminé") { model.showSettings = false }
                    }
                }
        } label: {
            HStack(spacing: 14) {
                PastelIcon(symbol: symbol, color: color, size: 36)
                Text(title)
            }
            .padding(.vertical, 2)
        }
    }
}

// MARK: Pages

private struct GeneralSettings: View {
    @EnvironmentObject var model: AppModel
    var body: some View {
        Form {
            Section {
                Picker("Effacer après", selection: $model.clipboardSeconds) {
                    Text("30 secondes").tag(30)
                    Text("1 minute").tag(60)
                    Text("2 minutes").tag(120)
                    Text("Jamais").tag(0)
                }
            } header: { Text("Presse-papiers") } footer: {
                Text("Les mots de passe et codes copiés s'effacent après ce délai et ne passent jamais sur tes autres appareils Apple.")
            }
            Section {
                Button("Générateur de mots de passe…") {
                    model.showSettings = false
                    DispatchQueue.main.asyncAfter(deadline: .now() + 0.45) { model.showGenerator = true }
                }
            }
        }
    }
}

private struct AppearanceSettings: View {
    @AppStorage(SiteLogos.settingKey) private var logos = true
    @AppStorage(Suki.key) private var suki = Suki.always
    @State private var cleared = false
    var body: some View {
        Form {
            Section {
                Picker("Suki", selection: $suki) {
                    Text("Toujours").tag(Suki.always)
                    Text("Seulement si je la touche").tag(Suki.onClick)
                    Text("Jamais").tag(Suki.never)
                }
            } footer: {
                Text("Suki donne le conseil du moment. Elle ne parle d'elle-même que pour un mot de passe trouvé dans une fuite. Ses conseils restent sur cet appareil.")
            }
            Section {
                Toggle("Logos des sites", isOn: $logos)
                Button(cleared ? "Logos effacés" : "Effacer les logos gardés") {
                    Task { await SiteLogos.shared.clear(); cleared = true }
                }
                .disabled(cleared)
            } footer: {
                Text("Comme sur Windows, le logo d'un site est téléchargé directement depuis ce site (jamais par un service tiers) et gardé sur cet appareil. Seul le nom du site est demandé ; les adresses locales sont ignorées.")
            }
        }
    }
}

private struct SecuritySettings: View {
    @EnvironmentObject var model: AppModel
    var body: some View {
        Form {
            Section {
                if Keychain.biometryAvailable {
                    Toggle("Déverrouiller avec \(Keychain.biometryName)", isOn: Binding(get: { model.biometryEnabled }, set: { model.setBiometry($0) }))
                } else {
                    Text("Face ID n'est pas configuré sur cet appareil").foregroundStyle(.secondary)
                }
            } footer: {
                Text("Le mot de passe maître n'est jamais enregistré. \(Keychain.biometryName) libère une clé gardée dans le trousseau de cet appareil ; elle est effacée si un nouveau visage est ajouté.")
            }
            Section {
                Picker("Verrouillage automatique", selection: $model.autoLockMinutes) {
                    Text("Dès que je quitte l'app").tag(0)
                    Text("Après 1 minute").tag(1)
                    Text("Après 5 minutes").tag(5)
                    Text("Après 15 minutes").tag(15)
                    Text("Après 1 heure").tag(60)
                    Text("Jamais").tag(-1)
                }
            } footer: { Text("Le contenu est toujours masqué dans le sélecteur d'apps.") }
            Section {
                Toggle("Mode présentation", isOn: $model.presentationMode)
            } footer: {
                Text("Pour une démonstration ou un partage d'écran : aucun secret ne peut s'afficher, copier fonctionne toujours. Activé tout seul pendant un enregistrement, une recopie AirPlay ou un partage d'écran. Arrêté au verrouillage.")
            }
            Section {
                Button("Verrouiller maintenant", role: .destructive) { model.lock() }
            }
        }
    }
}

private struct PrivacySettings: View {
    @EnvironmentObject var model: AppModel
    var body: some View {
        Form {
            Section {
                Toggle("Vérifier les fuites de mots de passe", isOn: $model.breachCheck)
            } header: { Text("Sentinelle") } footer: {
                Text("Have I Been Pwned, par k-anonymat : seuls les 5 premiers caractères d'une empreinte SHA-1 de chaque mot de passe sont envoyés, jamais le mot de passe.")
            }
            Section {
                Toggle("Rappels d'échéance", isOn: $model.expiryReminders)
            } footer: {
                Text("Une notification 30 jours avant l'expiration d'une carte, d'une pièce d'identité ou d'un document, puis le jour même. Le texte ne dit jamais de quel élément il s'agit.")
            }
            Section {
                LabeledContent("Données envoyées à asukey", value: "Aucune")
            } footer: {
                Text("asukey n'a pas de serveur : ton coffre reste dans ton fichier, synchronisé par ton propre service (pCloud, OneDrive…). Les éléments consultés et les champs épinglés sont gardés sur cet appareil uniquement.")
            }
        }
    }
}

private struct AutoFillSettings: View {
    @EnvironmentObject var model: AppModel
    @State private var on = false
    var body: some View {
        Form {
            Section {
                #if AUTOFILL
                LabeledContent("asukey dans les mots de passe") {
                    Text(on ? "Activé" : "Désactivé").foregroundStyle(on ? .green : .secondary)
                }
                if !on {
                    Text("Réglages › Général › Remplissage automatique et mots de passe › active « asukey ».")
                        .font(.callout).foregroundStyle(.secondary)
                }
                #else
                Text("Disponible dans la version « asukey + remplissage », qui demande un compte Apple Developer (99 € par an). Voir ios/LISEZMOI.md.")
                    .font(.callout).foregroundStyle(.secondary)
                #endif
            } footer: {
                Text("Seuls les sites et noms d'utilisateur sont proposés au-dessus du clavier ; les mots de passe restent dans le coffre chiffré jusqu'à Face ID.")
            }
        }
        .task {
            #if AUTOFILL
            on = await model.autoFillEnabled()
            #endif
        }
    }
}

/// Alias e-mail (Windows 0.4.1, Réglages › Générateur) : service, jeton d'API (trousseau de cet iPhone), domaine
/// addy.io, serveur auto-hébergé, alias d'essai.
private struct AliasSettings: View {
    @EnvironmentObject var model: AppModel
    @AppStorage(AppModel.aliasServiceKey) private var service = ""
    @AppStorage(AppModel.aliasDomainKey) private var domain = ""
    @AppStorage(AppModel.aliasServerKey) private var server = ""
    @State private var token = ""
    @State private var hasToken = !Keychain.aliasToken.isEmpty
    @State private var testing = false
    @Environment(\.openURL) private var openURL

    var body: some View {
        Form {
            Section {
                Picker("Service d'alias e-mail", selection: $service) {
                    Text("Aucun").tag("")
                    ForEach(EmailAliases.services, id: \.self) { Text(EmailAliases.label($0)).tag($0) }
                }
            } footer: {
                Text("Une adresse différente pour chaque site, qui transfère vers ta boîte. Tu la coupes chez le service si le site envoie du spam ou fuit. Le bouton apparaît à côté de l'adresse e-mail dans l'éditeur.")
            }
            if !service.isEmpty {
                Section {
                    SecureField(hasToken ? "Jeton enregistré (••••)" : "Colle ton jeton d'API", text: $token)
                        .textInputAutocapitalization(.never).autocorrectionDisabled()
                        .onSubmit(saveToken)
                    if !token.isEmpty { Button("Enregistrer le jeton", action: saveToken) }
                    if let page = URL(string: EmailAliases.tokenPage(service)) {
                        Button("Créer un jeton chez \(EmailAliases.label(service))") { openURL(page) }
                    }
                    if hasToken { Button("Effacer le jeton", role: .destructive) { Keychain.aliasToken = ""; hasToken = false } }
                } header: { Text("Jeton d'API") } footer: {
                    Text("Gardé dans le trousseau de cet appareil. asukey ne l'utilise que pour créer un alias, coffre ouvert, et n'envoie que le nom du site.")
                }
                if service == EmailAliases.addy {
                    Section {
                        TextField("anonaddy.me", text: $domain).textInputAutocapitalization(.never).autocorrectionDisabled().keyboardType(.URL)
                    } header: { Text("Domaine des alias") } footer: { Text("anonaddy.me par défaut, ou ton propre domaine configuré chez addy.io.") }
                }
                if service != EmailAliases.fastmail {
                    Section {
                        TextField(EmailAliases.defaultServer(service), text: $server).textInputAutocapitalization(.never).autocorrectionDisabled().keyboardType(.URL)
                    } header: { Text("Serveur auto-hébergé") } footer: { Text("Laisse vide pour utiliser le service en ligne.") }
                }
                Section {
                    Button {
                        testing = true
                        Task {
                            if let alias = await model.createEmailAlias(site: "asukey.com") {
                                model.copy(alias, secret: false, what: "Alias créé et copié : \(alias)")
                            }
                            testing = false
                        }
                    } label: {
                        HStack { Text("Créer un alias d'essai"); Spacer(); if testing { ProgressView() } }
                    }
                    .disabled(testing || !hasToken)
                } footer: { Text("Crée un vrai alias « asukey.com » pour vérifier le jeton. Tu pourras le supprimer chez le service.") }
            }
        }
    }

    private func saveToken() {
        guard !token.trimmingCharacters(in: .whitespaces).isEmpty else { return }
        Keychain.aliasToken = token
        token = ""
        hasToken = true
    }
}

private struct SyncSettings: View {
    @EnvironmentObject var model: AppModel
    @State private var confirmForget = false
    @State private var pickFolder = false
    var body: some View {
        Form {
            Section {
                LabeledContent("Fichier", value: model.vaultName)
                LabeledContent("État") { SyncStatus() }
                Button { Task { await model.sync(quiet: false, fetch: true) } } label: {
                    Label("Synchroniser maintenant", systemImage: "arrow.triangle.2.circlepath")
                }
                .disabled(model.syncing)
            } footer: {
                Text("Les modifications faites sur le PC apparaissent ici dès que pCloud, OneDrive (ou ton dossier synchronisé) a récupéré le fichier. Sans connexion, asukey ouvre la copie chiffrée gardée sur cet appareil, en lecture seule.")
            }
            Section {
                if let name = model.folderName {
                    LabeledContent("Dossier autorisé", value: name)
                    if !FolderAccess.covers(model.vaultURL) {
                        Label("Ce dossier ne contient pas le fichier du coffre", systemImage: "exclamationmark.triangle.fill").foregroundStyle(.orange)
                    }
                    Button("Changer de dossier…") { pickFolder = true }
                    Button("Retirer l'accès", role: .destructive) { model.forgetFolder() }
                } else {
                    Button("Donner accès au dossier du coffre…", systemImage: "folder.badge.plus") { pickFolder = true }
                }
            } header: { Text("Dossier du coffre") } footer: {
                Text("Nécessaire pour les pièces jointes et les coffres partagés, rangés à côté du coffre. Choisis le dossier qui contient « \(model.vaultName) » (par exemple pCloud › asukey) ou un dossier parent.")
            }
            Section {
                Button("Ouvrir un autre coffre…", role: .destructive) { confirmForget = true }
            }
        }
        .fileImporter(isPresented: $pickFolder, allowedContentTypes: [.folder]) { result in
            if case .success(let url) = result { model.grantFolder(url) }
        }
        .confirmationDialog("Ouvrir un autre coffre ?", isPresented: $confirmForget, titleVisibility: .visible) {
            Button("Choisir un autre fichier", role: .destructive) { model.forgetVault() }
        } message: {
            Text("asukey oublie ce coffre sur cet appareil (le fichier n'est pas supprimé).")
        }
    }
}

private struct AboutSettings: View {
    private let version = (Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String) ?? "0.3.0"
    var body: some View {
        Form {
            Section {
                VStack(spacing: 10) {
                    LogoMark(size: 72)
                    Text("asukey").font(.title2.weight(.bold))
                    Text("Version \(version)").foregroundStyle(.secondary)
                }
                .frame(maxWidth: .infinity)
                .padding(.vertical, 8)
                .listRowBackground(Color.clear)
            }
            Section {
                LabeledContent("Éditeur", value: "sierrda-dev")
                Link("Site d'asukey", destination: URL(string: "https://sierrda-dev.github.io/asukey/")!)
                Link("Confidentialité", destination: URL(string: "https://sierrda-dev.github.io/asukey/confidentialite.html")!)
            }
        }
    }
}
