import CoffreKit
import SwiftUI
import UIKit
import UniformTypeIdentifiers

/// Réglages de cet iPhone, en pages. Le profil, le générateur et le verrouillage sont dans la liste du compte.
struct SettingsView: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        List {
            Section {
                page(L("Sécurité"), "lock", 0) { SecuritySettings() }
                page(L("Confidentialité"), "hand.raised", 1) { PrivacySettings() }
                page(L("Remplissage automatique"), "rectangle.and.pencil.and.ellipsis", 2) { AutoFillSettings() }
                page(L("Apparence"), "paintpalette", 3) { AppearanceSettings() }
            }
            Section {
                page(L("Synchronisation"), "arrow.triangle.2.circlepath", 4) { SyncSettings() }
                page(L("Coffres et partage"), "person.2", 5) { VaultsSettings() }
                page(L("Données"), "externaldrive", 6) { DataSettings() }
            } header: { GroupTitle(L("Compte et données")) }
            Section { page(L("Alias e-mail"), "envelope", 7) { AliasSettings() } } header: { GroupTitle(L("Outils")) }
            Section { page(L("À propos"), "info.circle", 8) { AboutSettings() } }
        }
        .listStyle(.plain)
        .listSectionSpacing(14)
        .scrollContentBackground(.hidden)
        .background(Theme.page)
        .navigationTitle(L("Réglages"))
        .navigationBarTitleDisplayMode(.inline)
    }

    private func page<D: View>(_ title: String, _ symbol: String, _ rank: Int, @ViewBuilder _ dest: @escaping () -> D) -> some View {
        NavigationLink {
            dest()
                .navigationTitle(title)
                .navigationBarTitleDisplayMode(.inline)
        } label: {
            HStack(spacing: 14) {
                SoftIcon(symbol: symbol, hue: Theme.cycle(rank))
                Text(title)
            }
            .frame(minHeight: 44)
        }
        .listRowSeparator(.hidden)
        .listRowBackground(Color.clear)
    }
}

// MARK: Pages

private struct AppearanceSettings: View {
    @EnvironmentObject var model: AppModel
    @AppStorage(SiteLogos.settingKey) private var logos = true
    @SukiMode private var suki
    @State private var cleared = false
    @State private var customize = false
    var body: some View {
        SoftForm {
            Section {
                Button(L("Personnaliser l'accueil")) { customize = true }
            } footer: {
                Text(L("Choisis les rubriques de l'accueil et leur ordre."))
            }
            Section {
                Button { if let url = URL(string: UIApplication.openSettingsURLString) { UIApplication.shared.open(url) } } label: {
                    LabeledContent(L("Langue"), value: Lang.all.first { $0.code == Lang.current }?.name ?? "")
                }
            } footer: {
                Text(L("asukey suit la langue de ton appareil. Pour en choisir une autre, ouvre « Langue » dans les Réglages d'iOS."))
            }
            if Suki.available { Section {
                Toggle("Suki", isOn: Binding { suki != Suki.never } set: { suki = $0 ? Suki.always : Suki.never })
            } footer: {
                Text(L("Suki surveille depuis l'accueil, et te dit ce qui ne va pas sur une fiche. Ses conseils restent sur cet appareil."))
            } }
            Section {
                Toggle(L("Logos des sites"), isOn: $logos)
                Button(cleared ? L("Logos effacés") : L("Effacer les logos gardés")) {
                    Task { await SiteLogos.shared.clear(); cleared = true }
                }
                .disabled(cleared)
            } footer: {
                Text(L("Comme sur Windows, le logo d'un site est téléchargé directement depuis ce site (jamais par un service tiers) et gardé sur cet appareil. Seul le nom du site est demandé ; les adresses locales sont ignorées."))
            }
        }
        .sheet(isPresented: $customize) { CustomizeHomeView().environmentObject(model) }
    }
}

private struct SecuritySettings: View {
    @EnvironmentObject var model: AppModel
    @State private var changing = false
    private var newFace: String { Keychain.biometrySymbol == "touchid" ? L("si une nouvelle empreinte est ajoutée") : L("si un nouveau visage est ajouté") }
    var body: some View {
        SoftForm {
            Section {
                if Keychain.biometryAvailable {
                    Toggle(L("Déverrouiller avec \(Keychain.biometryName)"), isOn: Binding(get: { model.biometryEnabled }, set: { model.setBiometry($0) }))
                } else {
                    Text(L("\(Keychain.biometryName) n'est pas configuré sur cet appareil")).foregroundStyle(Theme.quiet)
                }
            } footer: {
                Text(L("Le mot de passe maître n'est jamais enregistré. \(Keychain.biometryName) libère une clé gardée dans le trousseau de cet appareil ; elle est effacée \(newFace)."))
            }
            Section {
                Button(L("Changer le mot de passe maître…")) { changing = true }.disabled(model.offline)
            }
            Section {
                Picker(L("Verrouillage automatique"), selection: $model.autoLockMinutes) {
                    Text(L("Dès que je quitte l'app")).tag(0)
                    Text(L("Après 1 minute")).tag(1)
                    Text(L("Après 5 minutes")).tag(5)
                    Text(L("Après 15 minutes")).tag(15)
                    Text(L("Après 1 heure")).tag(60)
                    Text(L("Jamais")).tag(-1)
                }
            } footer: { Text(L("Le contenu est toujours masqué dans le sélecteur d'apps.")) }
            Section {
                Picker(L("Effacer ce qui est copié"), selection: $model.clipboardSeconds) {
                    Text(L("Après 30 secondes")).tag(30)
                    Text(L("Après 1 minute")).tag(60)
                    Text(L("Après 2 minutes")).tag(120)
                    Text(L("Jamais")).tag(0)
                }
            } footer: {
                Text(L("Les mots de passe et codes copiés s'effacent du presse-papiers et ne passent jamais sur tes autres appareils Apple. Pendant un enregistrement ou un partage d'écran, asukey masque tous les secrets."))
            }
        }
        .sheet(isPresented: $changing) { MasterPasswordSheet().environmentObject(model) }
    }
}

private struct PrivacySettings: View {
    @EnvironmentObject var model: AppModel
    @AppStorage(SystemReach.key) private var spotlight = false
    var body: some View {
        SoftForm {
            Section {
                Toggle(L("Vérifier les fuites de mots de passe"), isOn: $model.breachCheck)
            } header: { Text(L("Sentinelle")) } footer: {
                Text(L("Have I Been Pwned, par k-anonymat : seuls les 5 premiers caractères d'une empreinte SHA-1 de chaque mot de passe sont envoyés, jamais le mot de passe."))
            }
            Section {
                Toggle(L("Rappels d'échéance"), isOn: $model.expiryReminders)
            } footer: {
                Text(L("Une notification 30 jours avant l'expiration d'une carte, d'une pièce d'identité ou d'un document, puis le jour même. Le texte ne dit jamais de quel élément il s'agit."))
            }
            Section {
                Toggle(L("Mes fiches dans Spotlight et Siri"), isOn: $spotlight)
                    .onChange(of: spotlight) { _, _ in SystemReach.shared.settingChanged() }
            } footer: {
                Text(L("Trouve une fiche depuis l'écran d'accueil, ou demande-la à Siri. Son nom et son site sortent alors du coffre chiffré et restent sur cet appareil ; jamais un identifiant, un mot de passe ou un code."))
            }
            Section {
                LabeledContent(L("Données envoyées à asukey"), value: L("Aucune"))
            } footer: {
                Text(L("asukey n'a pas de serveur : ton coffre reste dans ton fichier, synchronisé par ton propre service (pCloud, OneDrive…). Les éléments consultés et les champs épinglés sont gardés sur cet appareil uniquement."))
            }
        }
    }
}

private struct AutoFillSettings: View {
    @EnvironmentObject var model: AppModel
    @State private var on = false
    var body: some View {
        SoftForm {
            Section {
                #if AUTOFILL
                LabeledContent(L("asukey dans les mots de passe")) {
                    Text(on ? L("Activé") : L("Désactivé")).foregroundStyle(on ? Theme.good : Theme.quiet)
                }
                if !on { Button(L("Activer…")) { Task { await model.turnOnAutoFill(); on = await model.autoFillEnabled() } } }
                #else
                Text(L("Disponible dans la version « asukey + remplissage », qui demande un compte Apple Developer (99 € par an). Voir ios/LISEZMOI.md."))
                    .font(.callout).foregroundStyle(Theme.quiet)
                #endif
            } footer: {
                Text(L("Mots de passe, clés d'accès et codes 2FA, dans Safari et les apps. Seuls les sites et noms d'utilisateur sont proposés au-dessus du clavier ; les mots de passe restent dans le coffre chiffré jusqu'au déverrouillage."))
            }
        }
        .task {
            #if AUTOFILL
            on = await model.autoFillEnabled()
            #endif
        }
    }
}

/// Alias e-mail (Windows 0.4.1, Réglages › Alias e-mail) : service, jeton d'API (trousseau de cet iPhone), domaine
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
        SoftForm {
            Section {
                Picker(L("Service d'alias e-mail"), selection: $service) {
                    Text(L("Aucun")).tag("")
                    ForEach(EmailAliases.services, id: \.self) { Text(EmailAliases.label($0)).tag($0) }
                }
            } footer: {
                Text(L("Une adresse différente pour chaque site, qui transfère vers ta boîte. Tu la coupes chez le service si le site envoie du spam ou fuit. Le bouton apparaît à côté de l'adresse e-mail dans l'éditeur."))
            }
            if !service.isEmpty {
                Section {
                    SecureField(hasToken ? L("Jeton enregistré (••••)") : L("Colle ton jeton d'API"), text: $token)
                        .textInputAutocapitalization(.never).autocorrectionDisabled()
                        .onSubmit(saveToken)
                    if !token.isEmpty { Button(L("Enregistrer le jeton"), action: saveToken) }
                    if let page = URL(string: EmailAliases.tokenPage(service)) {
                        Button(L("Créer un jeton chez \(EmailAliases.label(service))")) { openURL(page) }
                    }
                    if hasToken { Button(L("Effacer le jeton"), role: .destructive) { Keychain.aliasToken = ""; hasToken = false } }
                } header: { Text(L("Jeton d'API")) } footer: {
                    Text(L("Gardé dans le trousseau de cet appareil. asukey ne l'utilise que pour créer un alias, coffre ouvert, et n'envoie que le nom du site."))
                }
                if service == EmailAliases.addy {
                    Section {
                        TextField("anonaddy.me", text: $domain).textInputAutocapitalization(.never).autocorrectionDisabled().keyboardType(.URL)
                    } header: { Text(L("Domaine des alias")) } footer: { Text(L("anonaddy.me par défaut, ou ton propre domaine configuré chez addy.io.")) }
                }
                if service != EmailAliases.fastmail {
                    Section {
                        TextField(EmailAliases.defaultServer(service), text: $server).textInputAutocapitalization(.never).autocorrectionDisabled().keyboardType(.URL)
                    } header: { Text(L("Serveur auto-hébergé")) } footer: { Text(L("Laisse vide pour utiliser le service en ligne.")) }
                }
                Section {
                    Button {
                        testing = true
                        Task {
                            if let alias = await model.createEmailAlias(site: "asukey.com") {
                                model.copy(alias, secret: false, what: L("Alias créé et copié : \(alias)"))
                            }
                            testing = false
                        }
                    } label: {
                        HStack { Text(L("Créer un alias d'essai")); Spacer(); if testing { ProgressView() } }
                    }
                    .disabled(testing || !hasToken)
                } footer: { Text(L("Crée un vrai alias « asukey.com » pour vérifier le jeton. Tu pourras le supprimer chez le service.")) }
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
        SoftForm {
            Section {
                LabeledContent(L("Fichier"), value: model.vaultName)
                LabeledContent(L("État")) { SyncStatus() }
                Button { Task { await model.sync(quiet: false, fetch: true) } } label: {
                    Label(L("Synchroniser maintenant"), systemImage: "arrow.triangle.2.circlepath")
                }
                .disabled(model.syncing)
            } footer: {
                Text(L("Les modifications faites sur le PC apparaissent ici dès que pCloud, OneDrive (ou ton dossier synchronisé) a récupéré le fichier. Sans connexion, asukey ouvre la copie chiffrée gardée sur cet appareil, en lecture seule."))
            }
            Section {
                if let name = model.folderName {
                    LabeledContent(L("Dossier autorisé"), value: name)
                    if !FolderAccess.covers(model.vaultURL) {
                        Label(L("Ce dossier ne contient pas le fichier du coffre"), systemImage: "exclamationmark.triangle.fill").foregroundStyle(Theme.warn)
                    }
                    Button(L("Changer de dossier…")) { pickFolder = true }
                    Button(L("Retirer l'accès"), role: .destructive) { model.forgetFolder() }
                } else {
                    Button(L("Donner accès au dossier du coffre…"), systemImage: "folder.badge.plus") { pickFolder = true }
                }
            } header: { Text(L("Dossier du coffre")) } footer: {
                Text(L("Nécessaire pour les pièces jointes et les coffres partagés, rangés à côté du coffre. Choisis le dossier qui contient « \(model.vaultName) » (par exemple pCloud › asukey) ou un dossier parent."))
            }
            Section {
                Button(L("Ouvrir un autre coffre…"), role: .destructive) { confirmForget = true }
            }
        }
        .fileImporter(isPresented: $pickFolder, allowedContentTypes: [.folder]) { result in
            if case .success(let url) = result { model.grantFolder(url) }
        }
        .confirmationDialog(L("Ouvrir un autre coffre ?"), isPresented: $confirmForget, titleVisibility: .visible) {
            Button(L("Choisir un autre fichier"), role: .destructive) { model.forgetVault() }
        } message: {
            Text(L("asukey oublie ce coffre sur cet appareil (le fichier n'est pas supprimé)."))
        }
    }
}

private struct AboutSettings: View {
    private let version = (Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String) ?? ""
    var body: some View {
        SoftForm {
            Section {
                VStack(spacing: 10) {
                    LogoMark(size: 72)
                    Text("asukey").font(.title2.weight(.bold))
                    Text(L("Version \(version)")).foregroundStyle(Theme.quiet)
                }
                .frame(maxWidth: .infinity)
                .padding(.vertical, 8)
                .listRowBackground(Color.clear)
            }
            Section {
                LabeledContent(L("Éditeur"), value: "sierrda-dev")
                Link(L("Site d'asukey"), destination: URL(string: "https://sierrda-dev.github.io/asukey/")!)
                Link(L("Confidentialité"), destination: ThirdPartyNotices.privacyURL)
            }
            Section(L("Composants tiers")) {
                NavigationLink(ThirdPartyNotices.appleResourcesTitle) {
                    ScrollView {
                        VStack(alignment: .leading, spacing: 16) {
                            Text(ThirdPartyNotices.appleResourcesLicense).font(.callout).textSelection(.enabled)
                            Link(L("Voir le projet"), destination: ThirdPartyNotices.appleResourcesURL)
                        }
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .padding(20)
                    }
                    .background(Theme.page)
                    .navigationTitle(L("Licence MIT"))
                    .navigationBarTitleDisplayMode(.inline)
                }
            }
        }
    }
}
