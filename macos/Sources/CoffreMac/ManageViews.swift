import AppKit
import CoffreKit
import SwiftUI
import UniformTypeIdentifiers

// MARK: - Historique des versions

struct VersionsView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let item: Item
    @State private var restoring: Int?
    @State private var room = Theme.sheetHeight(480)

    private struct Row: Identifiable {
        let id: Int
        let json: JSON
    }

    var body: some View {
        let rows = Array((item.json["versions"]?.array ?? []).enumerated().map { Row(id: $0.offset, json: $0.element) }.reversed())
        let canEdit = model.vault?.canEdit(item.vaultId) ?? false
        SheetLayout(title: L("Historique de « \(item.title) »"),
                    detail: L("asukey garde les 20 dernières versions de chaque élément. Remettre une ancienne version garde la version actuelle dans l'historique."),
                    width: Theme.sheetWide) {
            List(rows) { r in
                let snap = Item(json: r.json["item"] ?? .object([:]))
                HStack(alignment: .top) {
                    VStack(alignment: .leading, spacing: 3) {
                        Text(Theme.date(r.json["t"]?.int64 ?? 0)).font(.body.weight(.medium))
                        Text(details(snap)).font(.callout).foregroundStyle(.secondary)
                    }
                    Spacer()
                    if canEdit {
                        Button(L("Remettre cette version")) { restoring = r.id }.buttonStyle(SoftPillButton())
                    }
                }
                .padding(.vertical, 3)
                .listRowBackground(Color.clear)
            }
            .listStyle(.plain).scrollContentBackground(.hidden) // pas de boîte blanche au milieu de la feuille
        } actions: {
            Button(L("Fermer")) { dismiss() }.keyboardShortcut(.cancelAction)
        }
        .frame(height: room)
        .confirmationDialog(L("Remettre cette version ?"), isPresented: Binding(get: { restoring != nil }, set: { if !$0 { restoring = nil } }), presenting: restoring) { index in
            Button(L("Remettre")) { if model.run(L("Version remise"), { try $0.restoreVersion(item.id, index: index) }) { dismiss() } }
            Button(L("Annuler"), role: .cancel) {}
        } message: { _ in
            Text(L("La version actuelle est conservée dans l'historique."))
        }
    }

    private func details(_ snap: Item) -> String {
        var parts = [L("« \(snap.title) »")]
        if let by = snap.json["by"]?.string, !by.isEmpty { parts.append(L("par \(by)")) }
        if snap.field("password") != item.field("password") && !snap.field("password").isEmpty { parts.append(L("autre mot de passe")) }
        if snap.field("username") != item.field("username") { parts.append(L("autre identifiant")) }
        return parts.joined(separator: " · ")
    }
}

// MARK: - Pastilles de couleur

struct Swatches: View {
    @Binding var selection: String
    let presets: [Theme.Preset]
    var fallback: Color = .accentColor
    /// Coche posée sur `fallback` : blanche sur une couleur vive, couleur du texte sur un fond neutre.
    var fallbackMark: Color = .white
    var custom = true

    var body: some View {
        HStack(spacing: 8) {
            ForEach(presets, id: \.self) { p in
                let on = selection.lowercased() == p.hex.lowercased()
                Button { selection = p.hex } label: {
                    Circle()
                        .fill(p.hex.isEmpty ? fallback : Theme.hex(p.hex))
                        .frame(width: 22, height: 22)
                        .overlay(Circle().strokeBorder(Color.primary.opacity(0.15)))
                        .overlay {
                            if on {
                                Image(systemName: "checkmark").font(.system(size: 10, weight: .bold))
                                    .foregroundStyle(p.hex.isEmpty ? fallbackMark : Theme.isDark(p.hex) ? Color.white : Color.black)
                            }
                        }
                        .contentShape(Circle())
                }
                .buttonStyle(.plain)
                .help(p.name)
                .accessibilityLabel(p.name)
                .accessibilityAddTraits(on ? .isSelected : [])
            }
            if custom {
                ColorPicker("", selection: Binding(get: { selection.isEmpty ? fallback : Theme.hex(selection) }, set: { selection = Theme.hexString($0) }),
                            supportsOpacity: false)
                    .labelsHidden()
                    .help(L("Couleur personnalisée"))
                    .accessibilityLabel(L("Couleur personnalisée"))
            }
        }
    }
}

struct LockedPlaceholder: View {
    var body: some View {
        VStack(spacing: 8) {
            Image(systemName: "lock").font(.system(size: 30)).foregroundStyle(.tertiary)
            Text(L("Déverrouille ton coffre pour voir ces réglages.")).foregroundStyle(.secondary)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}

// MARK: - Gestion d'un coffre (nom, couleur, voyage, partage)

struct VaultSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let vaultId: String
    @State private var name = ""
    @State private var color = "#1a6ef5"
    @State private var code = ""
    @State private var role = "editor"
    @State private var room = Theme.sheetHeight(620)
    @State private var pickingIcon = false

    private var ref: Vault.VaultRef? { _ = model.revision; return model.vault?.vaults.first { $0.id == vaultId } }

    var body: some View {
        VStack(spacing: 0) {
            if let v = model.vault, let ref {
                Form {
                    Section(L("Coffre")) {
                        TextField(L("Nom du coffre"), text: $name)
                        LabeledContent(L("Couleur")) { Swatches(selection: $color, presets: Theme.vaultChoices(ref.color), custom: false) }
                        LabeledContent(L("Icône")) { iconChoice(ref) }
                        if !ref.shared || v.canEdit(ref.id) {
                            HStack {
                                Spacer()
                                Button(L("Enregistrer le nom et la couleur")) { _ = model.run(L("Coffre modifié")) { try $0.renameVault(vaultId, name: name, color: color) } }
                                    .disabled(name.trimmingCharacters(in: .whitespaces).isEmpty || (name == ref.name && color.lowercased() == ref.color.lowercased()))
                            }
                        }
                        Toggle(L("Sûr pour le voyage (reste sur ce Mac en Mode voyage)"), isOn: Binding(
                            get: { v.isSafeForTravel(vaultId) },
                            set: { on in _ = model.run { try $0.setSafeForTravel(vaultId, on) } }))
                            .disabled(v.isTravelMode)
                    }
                    if ref.shared { sharedSections(v, ref) } else { personalSections(ref) }
                }
                .formStyle(.grouped)
            } else {
                Text(L("Ce coffre n'existe plus.")).foregroundStyle(.secondary).frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            Divider()
            SheetFooter { Button(L("Fermer")) { dismiss() }.keyboardShortcut(.cancelAction) }
                .padding(.horizontal, Theme.sheetPadding).padding(.vertical, 16)
        }
        .buttonStyle(SoftPillButton())
        .tint(Theme.control)
        .frame(width: Theme.sheetWide, height: room)
        .onAppear { if let ref { name = ref.name; color = ref.color } }
    }

    /// Icône du coffre, avec la couleur choisie au-dessus : la grille l'applique au clic.
    private func iconChoice(_ ref: Vault.VaultRef) -> some View {
        HStack(spacing: 10) {
            VaultPill(name: name, color: color, icon: ref.icon, height: 22)
            Button(L("Choisir…")) { pickingIcon = true }
                .popover(isPresented: $pickingIcon, arrowEdge: .bottom) { VaultIconPicker(vaultId: vaultId, name: name, color: color) }
        }
    }

    @ViewBuilder
    private func personalSections(_ ref: Vault.VaultRef) -> some View {
        Section(L("Partage")) {
            Text(L("Partage ce coffre avec ta famille ou ton équipe : il est chiffré pour chaque membre et enregistré dans un fichier .coffre-partage, dans un dossier synchronisé que tous voient (iCloud Drive, OneDrive, Dropbox…). Aucun serveur n'est utilisé."))
                .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            Button(L("Partager ce coffre…")) { model.shareVault(vaultId, name: ref.name) }
        }
        Section {
            Button(L("Supprimer ce coffre…"), role: .destructive) { if model.deleteVault(vaultId, name: ref.name) { dismiss() } }
        }
    }

    @ViewBuilder
    private func sharedSections(_ v: Vault, _ ref: Vault.VaultRef) -> some View {
        let owner = v.isOwner(vaultId)
        let members = v.members(vaultId)
        Section(L("Partage")) {
            LabeledContent(L("Propriétaire"), value: owner ? L("Toi") : (v.ownerName(vaultId) ?? "—"))
            LabeledContent(L("Ton rôle"), value: Vault.roleLabels[members.first { $0.isMe }?.role ?? ""] ?? "—")
            if let url = v.sharedFileURL(vaultId) {
                LabeledContent(L("Fichier")) {
                    Text(url.path).lineLimit(2).truncationMode(.middle).textSelection(.enabled).font(.caption)
                }
                Button(L("Afficher dans le Finder")) { NSWorkspace.shared.activateFileViewerSelecting([url]) }
            }
            if ref.status == "missing" || ref.status == "invalid" {
                Text(ref.status == "missing" ? L("Fichier partagé introuvable sur ce Mac.") : L("Fichier partagé illisible.")).foregroundStyle(Theme.warn)
                Button(L("Choisir le fichier partagé…")) { model.chooseSharedFile(vaultId) }
            }
        }
        if !members.isEmpty {
            Section(L("Membres (\(members.count))")) {
                ForEach(members) { m in
                    HStack {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(m.name + (m.isMe ? L(" (toi)") : "")).font(.body.weight(.medium))
                            Text(L("Empreinte \(m.fingerprint)")).font(.caption.monospaced()).foregroundStyle(.secondary).textSelection(.enabled)
                        }
                        Spacer()
                        if owner && !m.isMe && m.role != "owner" {
                            Picker("", selection: Binding(get: { m.role }, set: { r in _ = model.run(L("Rôle modifié")) { try $0.setRole(vaultId, memberId: m.id, role: r) } })) {
                                Text(L("Éditeur")).tag("editor"); Text(L("Lecteur")).tag("viewer")
                            }
                            .labelsHidden().frame(width: 110)
                            Button { model.removeMember(vaultId, m) } label: { Image(systemName: "person.badge.minus") }
                                .buttonStyle(.borderless).help(L("Retirer \(m.name)"))
                        } else {
                            Text(Vault.roleLabels[m.role] ?? m.role).foregroundStyle(.secondary)
                        }
                    }
                }
            }
        }
        if owner {
            Section(L("Inviter quelqu'un")) {
                TextField(L("Code de partage (COFFRE1-…)"), text: $code)
                Picker("Rôle", selection: $role) {
                    Text(L("Éditeur : peut ajouter et modifier")).tag("editor")
                    Text(L("Lecteur : peut seulement voir et copier")).tag("viewer")
                }
                HStack {
                    Text(L("La personne t'envoie son code (Réglages › Coffres et partage), puis ouvre ce fichier partagé avec « Rejoindre un coffre partagé »."))
                        .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    Spacer()
                    Button(L("Inviter")) {
                        if model.run(nil, { let p = try $0.invite(vaultId, code: code, role: role); model.show(L("\(p.name) invité · empreinte \(p.fingerprint)")) }) { code = "" }
                    }
                    .disabled(!code.contains("COFFRE1-"))
                }
            }
            Section { Button(L("Arrêter le partage…"), role: .destructive) { model.stopSharing(vaultId, name: ref.name); if model.vault?.vaults.first(where: { $0.id == vaultId })?.shared != true { dismiss() } } }
        } else {
            Section { Button(L("Quitter ce coffre…"), role: .destructive) { model.leaveShared(vaultId, name: ref.name); if model.vault?.vaults.contains(where: { $0.id == vaultId }) == false { dismiss() } } }
        }
    }
}

// MARK: - Réglages › Compte (profil, fichier du coffre)

/// Onglet Compte : qui utilise asukey sur ce Mac, et où se trouve le fichier .vault.
struct AccountTab: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("lockShowPhoto") private var lockShowPhoto = true
    @State private var firstName = ""
    @State private var lastName = ""
    @State private var photo: String?

    var body: some View {
        if model.vault != nil {
            Form {
                Section(L("Profil")) {
                    HStack(spacing: 16) {
                        Avatar(name: displayName, photo: photo, size: 56)
                        VStack(alignment: .leading, spacing: 8) {
                            HStack {
                                Button(L("Choisir une photo…")) { if let p = model.pickPhoto() { photo = p } }
                                if let photo, !photo.isEmpty {
                                    Button(L("Retirer"), role: .destructive) { self.photo = "" }
                                }
                            }
                            Text(L("La photo s'affiche sur l'écran de verrouillage si tu l'actives dans Sécurité."))
                                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                        }
                    }
                    .padding(.vertical, 4)
                    TextField(L("Prénom"), text: $firstName)
                    TextField(L("Nom"), text: $lastName)
                    HStack {
                        Spacer()
                        Button(L("Enregistrer le profil")) { saveProfile() }
                            .disabled(!profileDirty)
                    }
                }
                Section(L("Coffre sur ce Mac")) {
                    LabeledContent(L("Fichier")) {
                        Text(model.vaultPath.isEmpty ? L("Aucun") : model.vaultPath)
                            .lineLimit(2).truncationMode(.middle).textSelection(.enabled)
                    }
                    HStack {
                        Button(L("Afficher dans le Finder")) {
                            if let u = model.vaultURL { NSWorkspace.shared.activateFileViewerSelecting([u]) }
                        }.disabled(model.vaultURL == nil)
                        Button(L("Ouvrir un autre coffre…")) { model.forgetVault() }
                    }
                    Text(L("Place le fichier dans un dossier synchronisé (iCloud Drive, OneDrive, Dropbox…) pour le retrouver sur Windows : les modifications des deux côtés sont fusionnées automatiquement."))
                        .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
                Section(L("Remplissage par défaut")) {
                    Text(L("L'identité et la carte proposées en premier dans les formulaires."))
                        .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    Picker(L("Identité"), selection: defaultIdentityBinding) {
                        Text(L("Aucune")).tag("")
                        ForEach(identities) { it in
                            Text(it.title.isEmpty ? it.subtitle : it.title).tag(it.id)
                        }
                    }
                    Picker(L("Carte bancaire"), selection: defaultCardBinding) {
                        Text(L("Aucune")).tag("")
                        ForEach(cards) { it in
                            Text(it.title.isEmpty ? it.subtitle : it.title).tag(it.id)
                        }
                    }
                    if let id = model.vault?.defaultFill(category: .identity) {
                        Button(L("Copier l'identité par défaut")) { copyIdentity(id) }
                    }
                    if let card = model.vault?.defaultFill(category: .card) {
                        Button(L("Copier la carte par défaut")) { copyCard(card) }
                    }
                }
            }
            .formStyle(.grouped)
            .onAppear(perform: load)
            .onChange(of: model.revision) { _ in if !profileDirty { load() } }
        } else {
            LockedPlaceholder()
        }
    }

    private var identities: [Item] {
        (model.vault?.items ?? []).filter { $0.isActive && $0.category == .identity }
            .sorted { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending }
    }

    private var cards: [Item] {
        (model.vault?.items ?? []).filter { $0.isActive && $0.category == .card }
            .sorted { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending }
    }

    private var defaultIdentityBinding: Binding<String> {
        Binding(
            get: { model.vault?.defaultIdentityId ?? "" },
            set: { id in _ = model.run(nil) { try $0.setDefaultFill(category: .identity, itemId: id.isEmpty ? nil : id) } }
        )
    }

    private var defaultCardBinding: Binding<String> {
        Binding(
            get: { model.vault?.defaultCardId ?? "" },
            set: { id in _ = model.run(nil) { try $0.setDefaultFill(category: .card, itemId: id.isEmpty ? nil : id) } }
        )
    }

    private func copyIdentity(_ it: Item) {
        let parts = [
            "\(it.field("firstName")) \(it.field("lastName"))".trimmingCharacters(in: .whitespaces),
            it.field("email"), it.field("phone"), it.field("address"),
        ].filter { !$0.isEmpty }
        model.copy(parts.joined(separator: "\n"), secret: false, what: L("Identité copiée"))
    }

    private func copyCard(_ it: Item) {
        let parts = [it.field("holder"), it.field("number"), it.field("expiry"), it.field("cvc")].filter { !$0.isEmpty }
        model.copy(parts.joined(separator: "\t"), secret: true, what: L("Carte copiée"))
    }

    private var displayName: String {
        let n = "\(firstName) \(lastName)".trimmingCharacters(in: .whitespaces)
        return n.isEmpty ? "asukey" : n
    }

    private var profileDirty: Bool {
        guard let v = model.vault else { return false }
        let nameChanged = firstName != v.profileFirstName || lastName != v.profileLastName
        let photoChanged: Bool
        if let photo {
            photoChanged = photo != (v.profilePhoto ?? "")
        } else {
            photoChanged = false
        }
        return nameChanged || photoChanged
    }

    private func load() {
        guard let v = model.vault else { return }
        firstName = v.profileFirstName
        lastName = v.profileLastName
        photo = v.profilePhoto
    }

    private func saveProfile() {
        let nextPhoto: String?
        if let photo { nextPhoto = photo }
        else { nextPhoto = nil }
        guard model.run(L("Profil enregistré"), { try $0.updateProfile(firstName: firstName, lastName: lastName, photo: nextPhoto) }) else { return }
        if lockShowPhoto { model.lockPhoto = photo ?? "" }
    }
}

// MARK: - Réglages › Apparence

struct AppearanceTab: View {
    @AppStorage("theme") private var theme = "system"
    @AppStorage("density") private var density = "comfortable"
    @AppStorage("sidebarTags") private var showTags = true
    @SukiMode private var suki
    @AppStorage("sidebarCounts") private var showCounts = false
    @AppStorage("sidebarColor") private var sidebarColor = ""
    @AppStorage("accentColor") private var accent = ""

    var body: some View {
        Form {
            Section {
                // HStack : LabeledContent colle un libellé d'une ligne en haut quand le contrôle est plus haut que lui.
                HStack {
                    Text(L("Thème"))
                    Spacer()
                    PillSegments(label: L("Thème"), selection: $theme, options: [("system", L("Comme macOS")), ("light", L("Clair")), ("dark", L("Sombre"))])
                        .onChange(of: theme) { Theme.applyAppearance($0) }
                }
                LabeledContent {
                    PillSegments(label: L("Densité"), selection: $density, options: [("comfortable", L("Confortable")), ("compact", L("Compact"))])
                } label: {
                    Text(L("Densité"))
                    Text(L("Compact : lignes plus basses dans la liste, la barre latérale et les Réglages."))
                }
                if Suki.available {
                    LabeledContent {
                        PillSegments(label: "Suki", selection: $suki, options: [(Suki.always, L("Toujours")), (Suki.onClick, L("Sur demande")), (Suki.never, L("Jamais"))])
                    } label: {
                        Text("Suki")
                        Text(L("Ses conseils sont calculés sur ce Mac. « Toujours » : elle parle d'elle-même pour une fuite."))
                    }
                }
            }
            Section(L("Barre latérale")) {
                Toggle(L("Afficher les tags"), isOn: $showTags)
                Toggle(L("Afficher le nombre d'éléments"), isOn: $showCounts)
                HStack {
                    Text(L("Couleur"))
                    Spacer()
                    Swatches(selection: $sidebarColor, presets: Theme.sidebarPresets, fallback: Color(nsColor: .windowBackgroundColor), fallbackMark: .primary)
                }
            }
            Section(L("Couleur d'accent")) {
                Swatches(selection: $accent, presets: Theme.accentPresets, fallback: Theme.asukeyBlue)
                Text(L("« Nouvel élément », élément ouvert et liens.")).font(.caption).foregroundStyle(.secondary)
            }
            // Aperçu live des pastilles (wave 3) : mini-liste qui suit accent / barre latérale / densité.
            Section(L("Aperçu")) {
                AppearanceListPreview(accentHex: accent, sidebarHex: sidebarColor, density: density, theme: theme)
                    .listRowInsets(EdgeInsets(top: 8, leading: 8, bottom: 8, trailing: 8))
                Text(L("La sélection et la barre latérale se mettent à jour dès que tu changes une pastille."))
                    .font(.caption).foregroundStyle(.secondary)
            }
        }
        .formStyle(.grouped)
    }
}

/// Mini-liste factice pour prévisualiser accent, couleur de barre latérale et densité (Réglages › Apparence).
struct AppearanceListPreview: View {
    let accentHex: String
    let sidebarHex: String
    let density: String
    let theme: String
    @Environment(\.colorScheme) private var current

    private var accent: Color { accentHex.isEmpty ? Theme.asukeyBlue : Theme.hex(accentHex) }
    private var compact: Bool { density == "compact" }
    private var iconSize: CGFloat { compact ? 22 : 28 }
    private var rowPad: CGFloat { compact ? 4 : 7 }

    private var previewScheme: ColorScheme {
        switch theme {
        case "dark": return .dark
        case "light": return .light
        default: return current
        }
    }

    var body: some View {
        HStack(spacing: 0) {
            VStack(alignment: .leading, spacing: compact ? 6 : 8) {
                Label(L("Tous les éléments"), systemImage: "square.grid.2x2").lineLimit(1)
                    .padding(.horizontal, 6).padding(.vertical, 4)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .background(Capsule().fill(Color.primary.opacity(0.1)))
                Label(L("Favoris"), systemImage: "star").padding(.horizontal, 6)
                Label(L("Sentinelle"), systemImage: "shield").padding(.horizontal, 6)
            }
            .font(.caption)
            .foregroundStyle(.primary)
            .padding(8)
            .frame(width: 150, alignment: .leading)
            .frame(maxHeight: .infinity, alignment: .top)
            .background(sidebarHex.isEmpty ? Theme.dynamic(light: 0xF1F1F3, dark: 0x2A2A2D) : Theme.hex(sidebarHex))
            .environment(\.colorScheme, sidebarHex.isEmpty ? previewScheme : (Theme.isDark(sidebarHex) ? .dark : .light))

            Divider()

            VStack(spacing: 0) {
                previewRow(title: L("Banque en ligne"), subtitle: "camille@exemple.fr", selected: true)
                previewRow(title: L("Messagerie"), subtitle: "camille", selected: false)
                previewRow(title: L("Vidéo à la demande"), subtitle: "camille@exemple.fr", selected: false)
            }
            .padding(6)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .background(Theme.page)
        }
        .frame(height: compact ? 112 : 146)
        .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(Color.primary.opacity(0.08)))
        .tint(accent)
        .environment(\.colorScheme, previewScheme)
        .animation(.easeOut(duration: 0.18), value: accentHex)
        .animation(.easeOut(duration: 0.18), value: sidebarHex)
        .animation(.easeOut(duration: 0.18), value: density)
        .animation(.easeOut(duration: 0.18), value: theme)
        .accessibilityElement(children: .combine)
        .accessibilityLabel(L("Aperçu de la liste avec la couleur d'accent et la barre latérale choisies"))
    }

    private func previewRow(title: String, subtitle: String, selected: Bool) -> some View {
        HStack(spacing: compact ? 8 : 10) {
            RoundedRectangle(cornerRadius: Theme.tileRadius(iconSize), style: .continuous)
                .fill(Theme.tile)
                .frame(width: iconSize, height: iconSize)
                .overlay(Text(title.prefix(1)).font(.system(size: iconSize * 0.38, weight: .semibold)).foregroundStyle(Color.primaryInk))
            VStack(alignment: .leading, spacing: 1) {
                Text(title).font(compact ? .caption.weight(.semibold) : .callout.weight(.semibold)).lineLimit(1)
                Text(subtitle).font(.caption2).opacity(selected ? 0.85 : 0.6).lineLimit(1)
            }
            Spacer(minLength: 0)
        }
        .foregroundStyle(selected ? Color.white : Color.primary)
        .padding(.horizontal, 8)
        .padding(.vertical, rowPad)
        .background(RoundedRectangle(cornerRadius: 7, style: .continuous).fill(selected ? accent : Color.clear))
    }
}

// MARK: - Réglages › Coffres (coffres, mon code de partage, rejoindre)

struct VaultsTab: View {
    @EnvironmentObject var model: AppModel
    @State private var newName = ""
    @State private var code = ""
    @State private var managing: ManagedVault?

    var body: some View {
        if let v = model.vault {
            Form {
                Section(L("Coffres")) {
                    ForEach(v.vaults) { ref in
                        HStack {
                            VaultPill(ref: ref, height: 20)
                            Text(ref.name)
                            if ref.shared {
                                Image(systemName: "person.2").foregroundStyle(.secondary)
                                Text(Vault.roleLabels[v.members(ref.id).first { $0.isMe }?.role ?? ""] ?? "").font(.caption).foregroundStyle(.secondary)
                            }
                            if v.isSafeForTravel(ref.id) { Image(systemName: "airplane").foregroundStyle(.secondary).help(L("Sûr pour le voyage")) }
                            Spacer()
                            Button(L("Gérer…")) { managing = ManagedVault(id: ref.id) }
                        }
                    }
                    HStack {
                        TextField(L("Nouveau coffre"), text: $newName)
                        Button(L("Créer")) {
                            if model.run(L("Coffre créé"), { try $0.addVault(name: newName, color: Vault.distinctColor(from: Theme.vaultPresets.map(\.hex), used: v.vaults.map(\.color))) }) { newName = "" }
                        }
                        .disabled(newName.trimmingCharacters(in: .whitespaces).isEmpty)
                    }
                }
                Section(L("Mon code de partage")) {
                    Text(code.isEmpty ? "…" : code).font(.caption.monospaced()).textSelection(.enabled).lineLimit(4)
                    HStack {
                        Button(L("Copier le code")) { model.copy(code, secret: false, what: L("Code de partage copié")) }.disabled(code.isEmpty)
                        Spacer()
                        if let fp = v.myFingerprint { Text(L("Empreinte \(fp)")).font(.caption.monospaced()).foregroundStyle(.secondary).textSelection(.enabled) }
                    }
                    Text(L("Envoie ce code au propriétaire d'un coffre pour qu'il t'invite. Il ne contient que tes clés publiques : il ne permet pas d'ouvrir ton coffre."))
                        .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
                Section(L("Rejoindre un coffre partagé")) {
                    Text(L("Une fois invité, ouvre le fichier .coffre-partage que le propriétaire a placé dans votre dossier synchronisé commun."))
                        .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    Button(L("Ouvrir un fichier .coffre-partage…")) { model.joinShared() }
                }
            }
            .formStyle(.grouped)
            .onAppear { code = (try? v.myShareCode()) ?? "" }
            .sheet(item: $managing) { m in VaultSheet(vaultId: m.id).environmentObject(model) }
        } else {
            LockedPlaceholder()
        }
    }
}

// MARK: - Réglages › Importer et exporter, Sauvegardes, Mode voyage, Journal

struct ImportTab: View {
    @EnvironmentObject var model: AppModel
    @State private var format: Importers.Format = .csv
    @State private var target = ""

    var body: some View {
        if let v = model.vault {
            Form {
                Section(L("Importer")) {
                    Picker(L("Depuis"), selection: $format) { ForEach(Importers.Format.allCases) { f in Text(f.label).tag(f) } }
                    Picker(L("Dans le coffre"), selection: $target) {
                        ForEach(v.vaults.filter { v.canEdit($0.id) }) { r in Text(r.name).tag(r.id) }
                    }
                    HStack {
                        Text(L("Exporte d'abord tes données depuis l'autre gestionnaire, puis supprime le fichier après l'import.")).font(.caption).foregroundStyle(.secondary)
                        Spacer()
                        Button(L("Choisir le fichier…")) { model.importFile(format, into: target.isEmpty ? v.defaultVaultId : target) }
                    }
                }
                Section(L("Exporter")) {
                    HStack {
                        Text(L("Identifiants et mots de passe au format CSV (lisible par les navigateurs et la plupart des gestionnaires), en clair.")).font(.caption).foregroundStyle(.secondary)
                        Spacer()
                        Button(L("Exporter en CSV…")) { model.exportCSV() }
                    }
                }
            }
            .onAppear { if target.isEmpty { target = v.defaultVaultId } }
        } else {
            LockedPlaceholder()
        }
    }
}

struct BackupsTab: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("autoBackup") private var autoBackup = true

    var body: some View {
        if model.vault != nil {
            let _ = model.revision
            Form {
                Section {
                    Toggle(L("Sauvegarder automatiquement chaque jour (au déverrouillage)"), isOn: $autoBackup)
                    LabeledContent(L("Dossier")) {
                        Text(model.backupURL?.path ?? "—").font(.caption).lineLimit(2).truncationMode(.middle).textSelection(.enabled)
                    }
                    HStack {
                        Button(L("Changer de dossier…")) { model.chooseBackupFolder() }
                        Spacer()
                        Button(L("Sauvegarder maintenant")) { model.backupNow() }
                    }
                    if let folder = model.backupURL {
                        ForEach(Backups.list(folder).prefix(8)) { b in
                            HStack {
                                Text(Theme.date(b.date))
                                Text(ByteCountFormatter.string(fromByteCount: Int64(b.size), countStyle: .file)).foregroundStyle(.secondary)
                                Spacer()
                                Button(L("Restaurer…")) {
                                    if Panels.confirm(L("Restaurer cette sauvegarde ?"), L("Le coffre est verrouillé puis remplacé par la sauvegarde du \(Theme.date(b.date)). Le coffre actuel est gardé à côté (.avant-restauration)."), L("Restaurer"), destructive: true) {
                                        model.restoreBackup(b.url)
                                    }
                                }
                            }
                        }
                    }
                    Text(L("Les sauvegardes sont chiffrées comme le coffre. Choisis de préférence un dossier sur un autre disque ou dans le cloud ; les 30 plus récentes sont gardées."))
                        .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
            }
        } else {
            LockedPlaceholder()
        }
    }
}

struct TravelTab: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        if let v = model.vault {
            let _ = model.revision
            Form {
                Section {
                    if v.isTravelMode {
                        Text(L("Activé. Hors de ce Mac : \(v.travelVaults.joined(separator: ", ")).")).fixedSize(horizontal: false, vertical: true)
                        Button(L("Réintégrer l'archive de voyage…")) { model.endTravel() }
                    } else {
                        Text(L("Avant de passer une frontière, retire de ce Mac les coffres non marqués « sûrs pour le voyage » : ils partent dans une archive chiffrée que tu ranges ailleurs, puis tu la réintègres au retour."))
                            .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    }
                }
                if !v.isTravelMode {
                    Section(L("Coffres sûrs pour le voyage")) {
                        ForEach(v.vaults) { ref in
                            Toggle(ref.name, isOn: Binding(get: { v.isSafeForTravel(ref.id) }, set: { on in _ = model.run { try $0.setSafeForTravel(ref.id, on) } }))
                        }
                        Button(L("Activer le Mode voyage…")) { model.startTravel() }
                    }
                }
            }
        } else {
            LockedPlaceholder()
        }
    }
}

struct JournalTab: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        if let v = model.vault {
            let _ = model.revision
            let log = v.auditLog
            Form {
                Section {
                    LabeledContent {
                        Button(L("Exporter en CSV…")) { model.exportAudit() }
                    } label: {
                        Text(L("\(log.count) événements"))
                        Text(L("Les 40 derniers sont affichés ici."))
                    }
                }
                Section {
                    ForEach(Array(log.suffix(40).reversed())) { a in
                        HStack(alignment: .firstTextBaseline, spacing: 12) {
                            VStack(alignment: .leading, spacing: 2) {
                                Text(a.label + (a.title.isEmpty ? "" : " · " + a.title)).lineLimit(2)
                                Text([Theme.date(a.time), a.device, a.detail].filter { !$0.isEmpty }.joined(separator: " · "))
                                    .font(.callout).foregroundStyle(.secondary).lineLimit(1)
                            }
                            Spacer(minLength: 0)
                        }
                    }
                }
            }
        } else {
            LockedPlaceholder()
        }
    }
}
