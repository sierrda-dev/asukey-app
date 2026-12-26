import CoffreKit
import PhotosUI
import SwiftUI
import UniformTypeIdentifiers

// MARK: Coffre : création, nom, couleur, icône, voyage, partage (Windows 0.2.0 et 0.1.5.2)

/// Feuille d'un coffre. `vaultId` vide : nouveau coffre.
struct VaultEditSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let vaultId: String
    @State private var name = ""
    @State private var color = Vault.vaultColors[0]
    @State private var icon = "lock"
    @State private var loaded = false
    @State private var confirmDelete = false
    @State private var pickShareFolder = false

    private var isNew: Bool { vaultId.isEmpty }
    private var ref: Vault.VaultRef? { _ = model.revision; return model.vaultRef(vaultId) }

    var body: some View {
        NavigationStack {
            SoftForm {
                Section {
                    HStack {
                        Spacer()
                        VaultIcon(ref: Vault.VaultRef(preview: vaultId, name: name, color: color, shared: ref?.shared ?? false, icon: icon), size: 64)
                        Spacer()
                    }
                    .listRowBackground(Color.clear)
                    TextField("Nom du coffre", text: $name)
                        .font(.title3.weight(.semibold))
                        .multilineTextAlignment(.center)
                        .disabled(!canRename)
                }
                Section("Couleur") {
                    HStack(spacing: 0) {
                        ForEach(Vault.vaultColors, id: \.self) { c in
                            Button { color = c } label: {
                                Circle().fill(Theme.hex(c)).frame(width: 30, height: 30)
                                    .overlay(Circle().stroke(Color.primary.opacity(color.lowercased() == c ? 0.9 : 0), lineWidth: 2.5).padding(-4))
                                    .frame(maxWidth: .infinity)
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel(Theme.colorName(c))
                            .accessibilityAddTraits(color.lowercased() == c ? .isSelected : [])
                        }
                    }
                    .padding(.vertical, 6)
                    .disabled(!canRename)
                }
                Section("Icône") {
                    LazyVGrid(columns: Array(repeating: GridItem(.flexible()), count: 6), spacing: 14) {
                        ForEach(Vault.vaultIcons, id: \.self) { k in
                            Button { icon = k } label: {
                                Image(systemName: Theme.vaultSymbol(Vault.VaultRef(preview: "", name: "", color: color, shared: false, icon: k)))
                                    .font(.title3)
                                    .frame(width: 44, height: 44)
                                    .foregroundStyle(icon == k ? .white : .primary)
                                    .background(Circle().fill(icon == k ? Theme.hex(color) : Color(.tertiarySystemFill)))
                            }
                            .buttonStyle(.plain)
                            .accessibilityAddTraits(icon == k ? .isSelected : [])
                        }
                    }
                    .padding(.vertical, 6)
                }
                if let ref, let v = model.vault {
                    Section {
                        Toggle("Sûr pour le voyage", isOn: Binding(get: { v.isSafeForTravel(ref.id) }, set: { model.setSafeForTravel(ref.id, $0) }))
                            .disabled(v.isTravelMode || model.offline)
                    } footer: {
                        Text("En Mode voyage, seuls les coffres sûrs restent sur tes appareils (Réglages › Données).")
                    }
                    if ref.shared {
                        SharedVaultSections(vaultId: ref.id, dismissSheet: { dismiss() })
                    } else {
                        Section {
                            Button("Partager ce coffre…", systemImage: "person.crop.circle.badge.plus") { pickShareFolder = true }
                                .disabled(model.offline)
                        } header: { Text("Partage") } footer: {
                            Text("Choisis un dossier synchronisé que les autres membres voient aussi (pCloud, OneDrive, iCloud Drive…). Le coffre y est enregistré, chiffré pour chaque membre ; aucun serveur n'est utilisé.")
                        }
                        Section {
                            Button("Supprimer ce coffre…", role: .destructive) { confirmDelete = true }
                                .disabled(model.offline)
                        }
                    }
                }
            }
            .navigationTitle(isNew ? "Nouveau coffre" : "Coffre")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Annuler", role: .cancel) { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    Button(isNew ? "Créer" : "Enregistrer", role: .confirm) { save() }
                        .buttonStyle(.glassProminent).tint(Theme.accentFill).foregroundStyle(.white)
                        .disabled(name.trimmingCharacters(in: .whitespaces).isEmpty || model.offline)
                }
            }
            .confirmationDialog("Supprimer « \(name) » ?", isPresented: $confirmDelete, titleVisibility: .visible) {
                Button("Supprimer le coffre", role: .destructive) { if model.deleteVault(vaultId) { dismiss() } }
            } message: { Text("Ses éléments passent dans la corbeille d'un autre coffre : tu peux les restaurer pendant 30 jours.") }
            .fileImporter(isPresented: $pickShareFolder, allowedContentTypes: [.folder]) { result in
                if case .success(let folder) = result { model.makeShared(vaultId, folder: folder) }
            }
            .onAppear {
                guard !loaded else { return }
                loaded = true
                if let ref { name = ref.name; color = ref.color.lowercased(); icon = ref.icon.isEmpty ? (ref.shared ? "people" : "lock") : ref.icon }
            }
        }
    }

    private var canRename: Bool { isNew || ref?.shared != true || model.vault?.canEdit(vaultId) == true }

    private func save() {
        let n = name.trimmingCharacters(in: .whitespaces)
        if isNew { model.addVault(name: n, color: color, icon: icon) } else { model.updateVault(vaultId, name: n, color: color, icon: icon) }
        dismiss()
    }
}

/// Coffre partagé : propriétaire, rôle, fichier, membres (rôles, retrait), invitation, quitter ou arrêter.
struct SharedVaultSections: View {
    @EnvironmentObject var model: AppModel
    let vaultId: String
    let dismissSheet: () -> Void
    @State private var code = ""
    @State private var role = "editor"
    @State private var pickFile = false
    @State private var confirmEnd = false
    @State private var removing: ShareMember?

    var body: some View {
        if let v = model.vault, let ref = model.vaultRef(vaultId) {
            let owner = v.isOwner(vaultId)
            let members = v.members(vaultId)
            Section("Partage") {
                LabeledContent("Propriétaire", value: owner ? "Toi" : (v.ownerName(vaultId) ?? "—"))
                    .fileImporter(isPresented: $pickFile, allowedContentTypes: [UTType(filenameExtension: ShareCrypto.fileExtension) ?? .data, .data]) { result in
                        if case .success(let url) = result { model.chooseSharedFile(vaultId, url) }
                    }
                    .confirmationDialog(owner ? "Arrêter le partage de « \(ref.name) » ?" : "Quitter « \(ref.name) » ?", isPresented: $confirmEnd, titleVisibility: .visible) {
                        Button(owner ? "Arrêter le partage" : "Quitter le coffre", role: .destructive) {
                            let ok = owner ? model.stopSharing(vaultId) : model.leaveShared(vaultId)
                            if ok && !owner { dismissSheet() }
                        }
                    } message: {
                        Text(owner ? "Ses éléments reviennent dans ton coffre personnel et le fichier partagé est supprimé : les autres membres n'y ont plus accès."
                                   : "Ses éléments disparaissent de ton coffre. Le propriétaire pourra t'inviter de nouveau.")
                    }
                    .confirmationDialog("Retirer \(removing?.name ?? "") ?", isPresented: Binding(get: { removing != nil }, set: { if !$0 { removing = nil } }), titleVisibility: .visible) {
                        Button("Retirer", role: .destructive) { if let m = removing { model.removeMember(vaultId, m) }; removing = nil }
                    } message: { Text("La clé du coffre change : cette personne ne pourra plus lire les prochaines modifications. Change aussi les mots de passe qu'elle a pu voir.") }
                LabeledContent("Ton rôle", value: Vault.roleLabels[members.first { $0.isMe }?.role ?? ""] ?? "—")
                if let url = v.sharedFileURL(vaultId) { LabeledContent("Fichier", value: url.lastPathComponent) }
                if ref.status == "missing" || ref.status == "invalid" {
                    Label(ref.status == "missing" ? "Fichier partagé introuvable sur cet appareil" : "Fichier partagé illisible", systemImage: "exclamationmark.triangle.fill")
                        .foregroundStyle(Theme.warn)
                    Button("Choisir le fichier partagé…") { pickFile = true }
                }
            }
            if !members.isEmpty {
                Section("Membres (\(members.count))") {
                    ForEach(members) { m in
                        HStack(spacing: 12) {
                            Avatar(name: m.name, photo: nil, size: 34)
                            VStack(alignment: .leading, spacing: 2) {
                                Text(m.name + (m.isMe ? " (toi)" : ""))
                                Text(m.fingerprint).font(.caption.monospaced()).foregroundStyle(Theme.quiet).lineLimit(1).truncationMode(.middle)
                            }
                            Spacer()
                            if owner && !m.isMe && m.role != "owner" {
                                Menu {
                                    Picker("Rôle", selection: Binding(get: { m.role }, set: { model.setRole(vaultId, m, $0) })) {
                                        Text("Éditeur").tag("editor")
                                        Text("Lecteur").tag("viewer")
                                    }
                                    Button("Retirer \(m.name)…", systemImage: "person.badge.minus", role: .destructive) { removing = m }
                                } label: {
                                    Text(Vault.roleLabels[m.role] ?? m.role).font(.subheadline)
                                    Image(systemName: "chevron.up.chevron.down").font(.caption)
                                }
                            } else {
                                Text(Vault.roleLabels[m.role] ?? m.role).font(.subheadline).foregroundStyle(Theme.quiet)
                            }
                        }
                    }
                }
            }
            if owner {
                Section {
                    TextField("Code de partage (COFFRE1-…)", text: $code, axis: .vertical)
                        .font(.footnote.monospaced())
                        .textInputAutocapitalization(.never).autocorrectionDisabled()
                    Picker("Rôle", selection: $role) {
                        Text("Éditeur : ajoute et modifie").tag("editor")
                        Text("Lecteur : voit et copie").tag("viewer")
                    }
                    Button("Inviter") { if model.invite(vaultId, code: code, role: role) { code = "" } }
                        .disabled(!code.contains("COFFRE1-") || model.offline)
                } header: { Text("Inviter quelqu'un") } footer: {
                    Text("La personne t'envoie son code de partage (Réglages › Coffres et partage), puis ouvre le fichier partagé avec « Rejoindre un coffre partagé ». Compare de vive voix l'empreinte affichée.")
                }
                Section { Button("Arrêter le partage…", role: .destructive) { confirmEnd = true } }
            } else {
                Section { Button("Quitter ce coffre…", role: .destructive) { confirmEnd = true } }
            }
        }
    }
}

/// Coffre ouvert dans la feuille de gestion (identifiant vide : nouveau coffre).
struct ManagedVault: Identifiable { let id: String }

// MARK: Coffres et partage (Réglages)

/// Liste des coffres, nouveau coffre, code de partage de cet appareil et « Rejoindre un coffre partagé ».
struct VaultsSettings: View {
    @EnvironmentObject var model: AppModel
    @State private var pickJoin = false
    @State private var joining: JoinPreview?
    @State private var managing: ManagedVault?

    var body: some View {
        SoftForm {
            Section {
                ForEach(model.vault?.vaults ?? []) { ref in
                    Button { managing = ManagedVault(id: ref.id) } label: {
                        HStack(spacing: 14) {
                            VaultDot(ref: ref, size: 13).frame(width: 30, height: 36)
                            VStack(alignment: .leading, spacing: 2) {
                                Text(ref.name).foregroundStyle(.primary)
                                Text(ref.shared ? (model.vault?.isOwner(ref.id) == true ? "Partagé par toi" : "Partagé avec toi") : "Personnel")
                                    .font(.caption).foregroundStyle(Theme.quiet)
                            }
                            Spacer()
                            Text("\(model.count(.vault(ref.id)))").foregroundStyle(Theme.quiet).monospacedDigit()
                            Image(systemName: "chevron.right").font(.footnote.weight(.semibold)).foregroundStyle(.tertiary)
                        }
                    }
                }
                Button("Nouveau coffre…", systemImage: "plus") { managing = ManagedVault(id: "") }
                    .disabled(model.offline)
            } header: { Text("Coffres") }

            Section {
                Button("Rejoindre un coffre partagé…", systemImage: "tray.and.arrow.down") { pickJoin = true }
                    .disabled(model.offline)
                let code = model.myShareCode
                if !code.isEmpty {
                    VStack(alignment: .leading, spacing: 6) {
                        Text("Mon code de partage").font(.subheadline).foregroundStyle(Theme.quiet)
                        Text(code).font(.caption.monospaced()).lineLimit(3).textSelection(.enabled)
                    }
                    .padding(.vertical, 2)
                    HStack {
                        Button("Copier", systemImage: "doc.on.doc") { model.copy(code, secret: false, what: "Code de partage copié") }
                        Spacer()
                        ShareLink(item: code) { Label("Envoyer", systemImage: "square.and.arrow.up") }
                    }
                    .buttonStyle(.borderless)
                }
                if let fp = model.vault?.myFingerprint {
                    LabeledContent("Mon empreinte") { Text(fp).font(.caption.monospaced()).multilineTextAlignment(.trailing) }
                }
            } header: { Text("Partage") } footer: {
                Text("Envoie ton code au propriétaire d'un coffre partagé : il t'invite, puis tu ouvres le fichier .coffre-partage qu'il a placé dans un dossier synchronisé commun.")
            }
        }
        .sheet(item: $managing) { m in VaultEditSheet(vaultId: m.id).environmentObject(model) }
        .fileImporter(isPresented: $pickJoin, allowedContentTypes: [UTType(filenameExtension: ShareCrypto.fileExtension) ?? .data, .data]) { result in
            if case .success(let url) = result { joining = model.previewJoin(url) }
        }
        .alert("Rejoindre « \(joining?.name ?? "") » ?", isPresented: Binding(get: { joining != nil }, set: { if !$0 { joining = nil } })) {
            Button("Annuler", role: .cancel) { joining = nil }
            Button("Rejoindre") { if let p = joining { model.join(p) }; joining = nil }
        } message: {
            if let p = joining {
                Text("Coffre de \(p.owner) · \(p.count) élément\(p.count > 1 ? "s" : "") · \(p.members) membre\(p.members > 1 ? "s" : "") · ton rôle : \(Vault.roleLabels[p.role] ?? p.role).\n\nVérifie avec \(p.owner), de vive voix, que son empreinte est bien :\n\(p.ownerFingerprint)")
            }
        }
    }
}

// MARK: Profil (Windows : Profil et réglages)

struct ProfileSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State private var first = ""
    @State private var last = ""
    @State private var photo: String?
    @State private var picked: PhotosPickerItem?
    @State private var loaded = false
    private var photoTitle: String { photo == nil ? "Ajouter une photo" : "Changer la photo" }

    var body: some View {
        NavigationStack {
            SoftForm {
                Section {
                    VStack(spacing: 12) {
                        Avatar(name: "\(first) \(last)", photo: photo, size: 96)
                        HStack(spacing: 16) {
                            let title = photoTitle
                            PhotosPicker(selection: $picked, matching: .images) { Text(title) }
                            if photo != nil { Button("Retirer", role: .destructive) { photo = nil } }
                        }
                        .buttonStyle(.borderless)
                    }
                    .frame(maxWidth: .infinity)
                    .listRowBackground(Color.clear)
                }
                Section {
                    TextField("Prénom", text: $first).textContentType(.givenName)
                    TextField("Nom", text: $last).textContentType(.familyName)
                } footer: {
                    Text("Ton nom et ta photo sont enregistrés dans le coffre chiffré : ils apparaissent aussi sur tes autres appareils et auprès des membres de tes coffres partagés.")
                }
            }
            .navigationTitle("Profil")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Annuler", role: .cancel) { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    Button("Enregistrer", role: .confirm) {
                        model.saveProfile(firstName: first, lastName: last, photo: photo ?? "")
                        dismiss()
                    }
                    .buttonStyle(.glassProminent).tint(Theme.accentFill).foregroundStyle(.white)
                    .disabled(model.offline)
                }
            }
            .onChange(of: picked) { _, item in
                Task {
                    if let data = try? await item?.loadTransferable(type: Data.self), let url = AppModel.photoDataURL(data) { photo = url }
                }
            }
            .onAppear {
                guard !loaded, let v = model.vault else { return }
                loaded = true
                first = v.profileFirstName; last = v.profileLastName; photo = v.profilePhoto
            }
        }
    }
}

extension Theme {
    /// Nom des couleurs de coffre (lecteur d'écran).
    static func colorName(_ hex: String) -> String {
        switch hex.lowercased() {
        case "#1a6ef5": return "Bleu"
        case "#7c4dff": return "Violet"
        case "#e5484d": return "Rouge"
        case "#f5a623": return "Orange"
        case "#1fa463": return "Vert"
        case "#00a3bf": return "Turquoise"
        case "#d6409f": return "Rose"
        case "#596273": return "Gris"
        default: return "Couleur"
        }
    }
}
