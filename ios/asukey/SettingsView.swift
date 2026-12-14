import CoffreKit
import SwiftUI
import UIKit

/// Réglages de cet iPhone : Face ID, verrouillage automatique, presse-papiers, remplissage automatique, coffre.
struct SettingsView: View {
    @EnvironmentObject var model: AppModel
    @State private var confirmForget = false
    @State private var autoFillOn = false

    private let version = (Bundle.main.infoDictionary?["CFBundleShortVersionString"] as? String) ?? "0.0.1"

    var body: some View {
        Form {
            Section {
                HStack(spacing: 14) {
                    Avatar(name: model.vault?.profileName ?? "", photo: model.vault?.profilePhoto, size: 48)
                    VStack(alignment: .leading, spacing: 2) {
                        Text(model.vault?.profileName.isEmpty == false ? model.vault!.profileName : "Mon coffre").font(.headline)
                        Text(model.vaultName).font(.subheadline).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
                    }
                }
                .padding(.vertical, 4)
            }

            Section {
                if Keychain.biometryAvailable {
                    Toggle(isOn: Binding(get: { model.biometryEnabled }, set: { model.setBiometry($0) })) {
                        Label("Déverrouiller avec \(Keychain.biometryName)", systemImage: Keychain.biometrySymbol)
                    }
                } else {
                    Label("Face ID n'est pas configuré sur cet iPhone", systemImage: "faceid").foregroundStyle(.secondary)
                }
                Picker(selection: $model.autoLockMinutes) {
                    Text("Dès que je quitte l'app").tag(0)
                    Text("Après 1 minute").tag(1)
                    Text("Après 5 minutes").tag(5)
                    Text("Après 15 minutes").tag(15)
                    Text("Après 1 heure").tag(60)
                    Text("Jamais").tag(-1)
                } label: { Label("Verrouillage automatique", systemImage: "lock.badge.clock") }
                Picker(selection: $model.clipboardSeconds) {
                    Text("30 secondes").tag(30)
                    Text("1 minute").tag(60)
                    Text("2 minutes").tag(120)
                    Text("Jamais").tag(0)
                } label: { Label("Effacer le presse-papiers", systemImage: "doc.on.clipboard") }
            } header: { Text("Sécurité") } footer: {
                Text("Le mot de passe maître n'est jamais enregistré. \(Keychain.biometryName) libère une clé gardée dans le trousseau de cet iPhone ; elle est effacée si un nouveau visage est ajouté.")
            }

            Section {
                #if AUTOFILL
                LabeledContent {
                    Text(autoFillOn ? "Activé" : "Désactivé").foregroundStyle(autoFillOn ? .green : .secondary)
                } label: { Label("asukey dans les mots de passe", systemImage: "key.viewfinder") }
                if !autoFillOn {
                    Text("Réglages › Général › Remplissage automatique et mots de passe › active « asukey ».")
                        .font(.callout).foregroundStyle(.secondary)
                }
                #else
                Label("Remplissage automatique", systemImage: "key.viewfinder")
                Text("Disponible dans la version « asukey + remplissage », qui demande un compte Apple Developer (99 $ par an). Voir ios/LISEZMOI.md.")
                    .font(.callout).foregroundStyle(.secondary)
                #endif
            } header: { Text("Remplissage automatique") }

            Section {
                Button { model.syncNow(quiet: false) } label: { Label("Synchroniser maintenant", systemImage: "arrow.triangle.2.circlepath") }
                Button { model.lock() } label: { Label("Verrouiller", systemImage: "lock.fill") }
                Button(role: .destructive) { confirmForget = true } label: { Label("Ouvrir un autre coffre…", systemImage: "folder") }
            } header: { Text("Coffre") } footer: {
                Text("Les modifications faites sur le PC apparaissent ici dès que OneDrive (ou ton dossier synchronisé) a récupéré le fichier.")
            }

            Section {
                LabeledContent("Version", value: "\(version) (test)")
                LabeledContent("Éditeur", value: "sierrda-dev")
            } header: { Text("À propos") }
        }
        .scrollContentBackground(.hidden)
        .background(AmbientBackground())
        .navigationTitle("Réglages")
        .confirmationDialog("Ouvrir un autre coffre ?", isPresented: $confirmForget, titleVisibility: .visible) {
            Button("Choisir un autre fichier", role: .destructive) { model.forgetVault() }
        } message: {
            Text("asukey oublie ce coffre sur cet iPhone (le fichier n'est pas supprimé).")
        }
        .task {
            #if AUTOFILL
            autoFillOn = await model.autoFillEnabled()
            #endif
        }
    }
}
