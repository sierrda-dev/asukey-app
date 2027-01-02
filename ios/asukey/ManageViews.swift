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
    @State private var color = Theme.vaultPresets[0].hex
    @State private var icon = ""
    @State private var loaded = false
    @State private var confirmDelete = false
    @State private var pickShareFolder = false

    private var isNew: Bool { vaultId.isEmpty }

    private func tile<Content: View>(on: Bool, _ label: String, _ run: @escaping () -> Void, @ViewBuilder content: () -> Content) -> some View {
        Button(action: run) {
            content()
                .frame(width: 44, height: 44)
                .foregroundStyle(on ? .white : .primary)
                .background(Circle().fill(on ? Theme.hex(color) : Color(.tertiarySystemFill)))
        }
        .buttonStyle(.plain)
        .accessibilityLabel(label)
        .accessibilityAddTraits(on ? .isSelected : [])
    }

    private var ref: Vault.VaultRef? { _ = model.revision; return model.vaultRef(vaultId) }

    var body: some View {
        NavigationStack {
            SoftForm {
                Section {
                    HStack {
                        Spacer()
                        VaultPill(name: name, color: color, icon: icon, height: 60)
                        Spacer()
                    }
                    .listRowBackground(Color.clear)
                    TextField(L("Nom du coffre"), text: $name)
                        .font(.title3.weight(.semibold))
                        .multilineTextAlignment(.center)
                        .disabled(!canRename)
                }
                Section(L("Couleur")) {
                    LazyVGrid(columns: Array(repeating: GridItem(.flexible()), count: 5), spacing: 8) {
                        ForEach(colors, id: \.hex) { c in
                            let on = color.lowercased() == c.hex
                            Button { color = c.hex } label: {
                                Capsule().fill(Theme.hex(c.hex)).frame(width: 44, height: 30)
                                    .overlay(Capsule().stroke(Color.primary.opacity(on ? 0.9 : 0), lineWidth: 2.5).padding(-4))
                                    .frame(maxWidth: .infinity, minHeight: 44).contentShape(Rectangle())
                            }
                            .buttonStyle(.plain)
                            .accessibilityLabel(c.name)
                            .accessibilityAddTraits(on ? .isSelected : [])
                        }
                    }
                    .padding(.vertical, 6)
                    .disabled(!canRename)
                }
                Section(L("Icône")) {
                    VStack(alignment: .leading, spacing: 10) {
                        tile(on: !Vault.vaultIcons.contains(icon), L("Première lettre du nom")) { icon = "" } content: {
                            Text(name.first(where: \.isLetter).map { String($0).uppercased() } ?? "A").font(.system(.title3, design: .rounded, weight: .bold))
                        }
                        // Toutes les icônes du Mac, par thème.
                        ForEach(Vault.vaultIconGroups, id: \.title) { group in
                            Text(group.title).font(.footnote).foregroundStyle(Theme.quiet).padding(.top, 6).accessibilityAddTraits(.isHeader)
                            LazyVGrid(columns: [GridItem(.adaptive(minimum: 44), spacing: 8)], alignment: .leading, spacing: 10) {
                                ForEach(group.icons) { choice in
                                    tile(on: icon == choice.key, choice.name) { icon = choice.key } content: { Image(systemName: choice.symbol).font(.title3) }
                                }
                            }
                        }
                    }
                    .padding(.vertical, 6)
                }
                if let ref, let v = model.vault {
                    Section {
                        Toggle(L("Sûr pour le voyage"), isOn: Binding(get: { v.isSafeForTravel(ref.id) }, set: { model.setSafeForTravel(ref.id, $0) }))
                            .disabled(v.isTravelMode || model.offline)
                    } footer: {
                        Text(L("En Mode voyage, seuls les coffres sûrs restent sur tes appareils (Réglages › Données)."))
                    }
                    if ref.shared {
                        SharedVaultSections(vaultId: ref.id, dismissSheet: { dismiss() })
                    } else {
                        Section {
                            Button(L("Partager ce coffre…"), systemImage: "person.crop.circle.badge.plus") { pickShareFolder = true }
                                .disabled(model.offline)
                        } header: { Text(L("Partage")) } footer: {
                            Text(L("Choisis un dossier synchronisé que les autres membres voient aussi (pCloud, OneDrive, iCloud Drive…). Le coffre y est enregistré, chiffré pour chaque membre ; aucun serveur n'est utilisé."))
                        }
                        Section {
                            Button(L("Supprimer ce coffre…"), role: .destructive) { confirmDelete = true }
                                .disabled(model.offline)
                        }
                    }
                }
            }
            .navigationTitle(isNew ? L("Nouveau coffre") : L("Coffre"))
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button(L("Annuler"), role: .cancel) { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    Button(role: .confirm) { save() } label: { Text(isNew ? L("Créer") : L("Enregistrer")).foregroundStyle(.white) }
                        .buttonStyle(.glassProminent).tint(Theme.accentFill).foregroundStyle(.white)
                        .disabled(name.trimmingCharacters(in: .whitespaces).isEmpty || model.offline)
                }
            }
            .confirmationDialog(L("Supprimer « \(name) » ?"), isPresented: $confirmDelete, titleVisibility: .visible) {
                Button(L("Supprimer le coffre"), role: .destructive) { if model.deleteVault(vaultId) { dismiss() } }
            } message: { Text(L("Ses éléments passent dans la corbeille d'un autre coffre : tu peux les restaurer pendant 30 jours.")) }
            .fileImporter(isPresented: $pickShareFolder, allowedContentTypes: [.folder]) { result in
                if case .success(let folder) = result { model.makeShared(vaultId, folder: folder) }
            }
            .onAppear {
                guard !loaded else { return }
                loaded = true
                if let ref { name = ref.name; color = ref.color.lowercased(); icon = ref.icon }
                else { color = Vault.distinctColor(from: Theme.vaultPresets.map(\.hex), used: (model.vault?.vaults ?? []).map(\.color)) }
            }
        }
    }

    /// Les couleurs proposées, et celle du coffre si elle vient d'ailleurs (ancienne palette ou couleur personnalisée).
    private var colors: [(hex: String, name: String)] {
        guard let mine = ref?.color.lowercased(), !Theme.vaultPresets.contains(where: { $0.hex == mine }) else { return Theme.vaultPresets }
        return Theme.vaultPresets + [(mine, L("Couleur actuelle"))]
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
            Section(L("Partage")) {
                LabeledContent(L("Propriétaire"), value: owner ? L("Toi") : (v.ownerName(vaultId) ?? "—"))
                    .fileImporter(isPresented: $pickFile, allowedContentTypes: [UTType(filenameExtension: ShareCrypto.fileExtension) ?? .data, .data]) { result in
                        if case .success(let url) = result { model.chooseSharedFile(vaultId, url) }
                    }
                    .confirmationDialog(owner ? L("Arrêter le partage de « \(ref.name) » ?") : L("Quitter « \(ref.name) » ?"), isPresented: $confirmEnd, titleVisibility: .visible) {
                        Button(owner ? L("Arrêter le partage") : L("Quitter le coffre"), role: .destructive) {
                            let ok = owner ? model.stopSharing(vaultId) : model.leaveShared(vaultId)
                            if ok && !owner { dismissSheet() }
                        }
                    } message: {
                        Text(owner ? L("Ses éléments reviennent dans ton coffre personnel et le fichier partagé est supprimé : les autres membres n'y ont plus accès.")
                                   : L("Ses éléments disparaissent de ton coffre. Le propriétaire pourra t'inviter de nouveau."))
                    }
                    .confirmationDialog(L("Retirer \(removing?.name ?? "") ?"), isPresented: Binding(get: { removing != nil }, set: { if !$0 { removing = nil } }), titleVisibility: .visible) {
                        Button(L("Retirer"), role: .destructive) { if let m = removing { model.removeMember(vaultId, m) }; removing = nil }
                    } message: { Text(L("La clé du coffre change : cette personne ne pourra plus lire les prochaines modifications. Change aussi les mots de passe qu'elle a pu voir.")) }
                LabeledContent(L("Ton rôle"), value: Vault.roleLabels[members.first { $0.isMe }?.role ?? ""] ?? "—")
                if let url = v.sharedFileURL(vaultId) { LabeledContent(L("Fichier"), value: url.lastPathComponent) }
                if ref.status == "missing" || ref.status == "invalid" {
                    Label(ref.status == "missing" ? L("Fichier partagé introuvable sur cet appareil") : L("Fichier partagé illisible"), systemImage: "exclamationmark.triangle.fill")
                        .foregroundStyle(Theme.warn)
                    Button(L("Choisir le fichier partagé…")) { pickFile = true }
                }
            }
            if !members.isEmpty {
                Section(L("Membres (\(members.count))")) {
                    ForEach(members) { m in
                        HStack(spacing: 12) {
                            Avatar(name: m.name, photo: nil, size: 34)
                            VStack(alignment: .leading, spacing: 2) {
                                Text(m.name + (m.isMe ? L(" (toi)") : ""))
                                Text(m.fingerprint).font(.caption.monospaced()).foregroundStyle(Theme.quiet).lineLimit(1).truncationMode(.middle)
                            }
                            Spacer()
                            if owner && !m.isMe && m.role != "owner" {
                                Menu {
                                    Picker("Rôle", selection: Binding(get: { m.role }, set: { model.setRole(vaultId, m, $0) })) {
                                        Text(L("Éditeur")).tag("editor")
                                        Text(L("Lecteur")).tag("viewer")
                                    }
                                    Button(L("Retirer \(m.name)…"), systemImage: "person.badge.minus", role: .destructive) { removing = m }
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
                    TextField(L("Code de partage (COFFRE1-…)"), text: $code, axis: .vertical)
                        .font(.footnote.monospaced())
                        .textInputAutocapitalization(.never).autocorrectionDisabled()
                    Picker("Rôle", selection: $role) {
                        Text(L("Éditeur : ajoute et modifie")).tag("editor")
                        Text(L("Lecteur : voit et copie")).tag("viewer")
                    }
                    Button(L("Inviter")) { if model.invite(vaultId, code: code, role: role) { code = "" } }
                        .disabled(!code.contains("COFFRE1-") || model.offline)
                } header: { Text(L("Inviter quelqu'un")) } footer: {
                    Text(L("La personne t'envoie son code de partage (Réglages › Coffres et partage), puis ouvre le fichier partagé avec « Rejoindre un coffre partagé ». Compare de vive voix l'empreinte affichée."))
                }
                Section { Button(L("Arrêter le partage…"), role: .destructive) { confirmEnd = true } }
            } else {
                Section { Button(L("Quitter ce coffre…"), role: .destructive) { confirmEnd = true } }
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
                            VaultPill(ref: ref).frame(height: 36)
                            VStack(alignment: .leading, spacing: 2) {
                                Text(ref.name).foregroundStyle(.primary)
                                Text(ref.shared ? (model.vault?.isOwner(ref.id) == true ? L("Partagé par toi") : L("Partagé avec toi")) : L("Personnel"))
                                    .font(.caption).foregroundStyle(Theme.quiet)
                            }
                            Spacer()
                            Text("\(model.count(.vault(ref.id)))").foregroundStyle(Theme.quiet).monospacedDigit()
                            Image(systemName: "chevron.right").font(.footnote.weight(.semibold)).foregroundStyle(.tertiary)
                        }
                    }
                }
                Button(L("Nouveau coffre…"), systemImage: "plus") { managing = ManagedVault(id: "") }
                    .disabled(model.offline)
            } header: { Text(L("Coffres")) }

            Section {
                Button(L("Rejoindre un coffre partagé…"), systemImage: "tray.and.arrow.down") { pickJoin = true }
                    .disabled(model.offline)
                let code = model.myShareCode
                if !code.isEmpty {
                    VStack(alignment: .leading, spacing: 6) {
                        Text(L("Mon code de partage")).font(.subheadline).foregroundStyle(Theme.quiet)
                        Text(code).font(.caption.monospaced()).lineLimit(3).textSelection(.enabled)
                    }
                    .padding(.vertical, 2)
                    HStack {
                        Button(L("Copier"), systemImage: "doc.on.doc") { model.copy(code, secret: false, what: L("Code de partage copié")) }
                        Spacer()
                        ShareLink(item: code) { Label(L("Envoyer"), systemImage: "square.and.arrow.up") }
                    }
                    .buttonStyle(.borderless)
                }
                if let fp = model.vault?.myFingerprint {
                    LabeledContent(L("Mon empreinte")) { Text(fp).font(.caption.monospaced()).multilineTextAlignment(.trailing) }
                }
            } header: { Text(L("Partage")) } footer: {
                Text(L("Envoie ton code au propriétaire d'un coffre partagé : il t'invite, puis tu ouvres le fichier .coffre-partage qu'il a placé dans un dossier synchronisé commun."))
            }
        }
        .sheet(item: $managing) { m in VaultEditSheet(vaultId: m.id).environmentObject(model) }
        .fileImporter(isPresented: $pickJoin, allowedContentTypes: [UTType(filenameExtension: ShareCrypto.fileExtension) ?? .data, .data]) { result in
            if case .success(let url) = result { joining = model.previewJoin(url) }
        }
        .alert(L("Rejoindre « \(joining?.name ?? "") » ?"), isPresented: Binding(get: { joining != nil }, set: { if !$0 { joining = nil } })) {
            Button(L("Annuler"), role: .cancel) { joining = nil }
            Button(L("Rejoindre")) { if let p = joining { model.join(p) }; joining = nil }
        } message: {
            if let p = joining {
                Text([[L("Coffre de \(p.owner)"), N(p.count, "\(p.count) élément", "\(p.count) éléments"), N(p.members, "\(p.members) membre", "\(p.members) membres"),
                       L("Ton rôle : \(Vault.roleLabels[p.role] ?? p.role)")].joined(separator: " · "), "",
                      L("Vérifie avec \(p.owner), de vive voix, que son empreinte est bien :"), p.ownerFingerprint].joined(separator: "\n"))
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
    private var photoTitle: String { photo == nil ? L("Ajouter une photo") : L("Changer la photo") }

    var body: some View {
        NavigationStack {
            SoftForm {
                Section {
                    VStack(spacing: 12) {
                        Avatar(name: "\(first) \(last)", photo: photo, size: 96)
                        HStack(spacing: 16) {
                            let title = photoTitle
                            PhotosPicker(selection: $picked, matching: .images) { Text(title) }
                            if photo != nil { Button(L("Retirer"), role: .destructive) { photo = nil } }
                        }
                        .buttonStyle(.borderless)
                    }
                    .frame(maxWidth: .infinity)
                    .listRowBackground(Color.clear)
                }
                Section {
                    TextField(L("Prénom"), text: $first).textContentType(.givenName)
                    TextField(L("Nom"), text: $last).textContentType(.familyName)
                } footer: {
                    Text(L("Ton nom et ta photo sont enregistrés dans le coffre chiffré : ils apparaissent aussi sur tes autres appareils et auprès des membres de tes coffres partagés."))
                }
            }
            .navigationTitle(L("Profil"))
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button(L("Annuler"), role: .cancel) { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    Button(role: .confirm) {
                        model.saveProfile(firstName: first, lastName: last, photo: photo ?? "")
                        dismiss()
                    } label: { Text(L("Enregistrer")).foregroundStyle(.white) }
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
