import AppKit
import CoffreKit
import SwiftUI
import UniformTypeIdentifiers

// MARK: - Historique des versions

struct VersionsView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let item: Item

    private struct Row: Identifiable {
        let id: Int
        let json: JSON
    }

    var body: some View {
        let rows = Array((item.json["versions"]?.array ?? []).enumerated().map { Row(id: $0.offset, json: $0.element) }.reversed())
        let canEdit = model.vault?.canEdit(item.vaultId) ?? false
        VStack(alignment: .leading, spacing: 12) {
            Text("Historique de « \(item.title) »").font(.title2.bold())
            Text("asukey garde les 20 dernières versions de chaque élément. Remettre une ancienne version garde la version actuelle dans l'historique.")
                .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            List(rows) { r in
                let snap = Item(json: r.json["item"] ?? .object([:]))
                HStack(alignment: .top) {
                    VStack(alignment: .leading, spacing: 3) {
                        Text(Theme.date(r.json["t"]?.int64 ?? 0)).font(.body.weight(.medium))
                        Text(details(snap)).font(.callout).foregroundStyle(.secondary)
                    }
                    Spacer()
                    if canEdit {
                        Button("Remettre cette version") {
                            if model.run("Version remise", { try $0.restoreVersion(item.id, index: r.id) }) { dismiss() }
                        }
                    }
                }
                .padding(.vertical, 3)
            }
            HStack { Spacer(); Button("Fermer") { dismiss() }.keyboardShortcut(.cancelAction) }
        }
        .padding(20)
        .frame(width: 560, height: 480)
    }

    private func details(_ snap: Item) -> String {
        var parts = ["« \(snap.title) »"]
        if let by = snap.json["by"]?.string, !by.isEmpty { parts.append("par \(by)") }
        if snap.field("password") != item.field("password") && !snap.field("password").isEmpty { parts.append("autre mot de passe") }
        if snap.field("username") != item.field("username") { parts.append("autre identifiant") }
        return parts.joined(separator: " · ")
    }
}

// MARK: - Pastilles de couleur

struct Swatches: View {
    @Binding var selection: String
    let presets: [Theme.Preset]
    var fallback: Color = .accentColor
    var custom = true

    var body: some View {
        HStack(spacing: 8) {
            ForEach(presets, id: \.self) { p in
                Circle()
                    .fill(p.hex.isEmpty ? fallback : Theme.hex(p.hex))
                    .frame(width: 22, height: 22)
                    .overlay(Circle().strokeBorder(Color.primary.opacity(0.15)))
                    .overlay {
                        if selection.lowercased() == p.hex.lowercased() {
                            Image(systemName: "checkmark").font(.system(size: 10, weight: .bold))
                                .foregroundStyle(p.hex.isEmpty || Theme.isDark(p.hex) ? Color.white : Color.black)
                        }
                    }
                    .onTapGesture { selection = p.hex }
                    .help(p.name)
            }
            if custom {
                ColorPicker("", selection: Binding(get: { selection.isEmpty ? fallback : Theme.hex(selection) }, set: { selection = Theme.hexString($0) }),
                            supportsOpacity: false)
                    .labelsHidden()
                    .help("Couleur personnalisée")
            }
        }
    }
}

struct LockedPlaceholder: View {
    var body: some View {
        VStack(spacing: 8) {
            Image(systemName: "lock").font(.system(size: 30)).foregroundStyle(.tertiary)
            Text("Déverrouille ton coffre pour voir ces réglages.").foregroundStyle(.secondary)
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

    private var ref: Vault.VaultRef? { _ = model.revision; return model.vault?.vaults.first { $0.id == vaultId } }

    var body: some View {
        VStack(spacing: 0) {
            if let v = model.vault, let ref {
                Form {
                    Section("Coffre") {
                        TextField("Nom", text: $name)
                        LabeledContent("Couleur") { Swatches(selection: $color, presets: Theme.vaultPresets, custom: false) }
                        if !ref.shared || v.canEdit(ref.id) {
                            HStack {
                                Spacer()
                                Button("Enregistrer le nom et la couleur") { _ = model.run("Coffre modifié") { try $0.renameVault(vaultId, name: name, color: color) } }
                                    .disabled(name.trimmingCharacters(in: .whitespaces).isEmpty || (name == ref.name && color.lowercased() == ref.color.lowercased()))
                            }
                        }
                        Toggle("Sûr pour le voyage (reste sur ce Mac en Mode voyage)", isOn: Binding(
                            get: { v.isSafeForTravel(vaultId) },
                            set: { on in _ = model.run { try $0.setSafeForTravel(vaultId, on) } }))
                            .disabled(v.isTravelMode)
                    }
                    if ref.shared { sharedSections(v, ref) } else { personalSections(ref) }
                }
                .formStyle(.grouped)
            } else {
                Text("Ce coffre n'existe plus.").foregroundStyle(.secondary).frame(maxWidth: .infinity, maxHeight: .infinity)
            }
            Divider()
            HStack { Spacer(); Button("Fermer") { dismiss() }.keyboardShortcut(.cancelAction) }.padding(12)
        }
        .frame(width: 560, height: 620)
        .onAppear { if let ref { name = ref.name; color = ref.color } }
    }

    @ViewBuilder
    private func personalSections(_ ref: Vault.VaultRef) -> some View {
        Section("Partage") {
            Text("Partage ce coffre avec ta famille ou ton équipe : il est chiffré pour chaque membre et enregistré dans un fichier .coffre-partage, dans un dossier synchronisé que tous voient (iCloud Drive, OneDrive, Dropbox…). Aucun serveur n'est utilisé.")
                .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            Button("Partager ce coffre…") { model.shareVault(vaultId, name: ref.name) }
        }
        Section {
            Button("Supprimer ce coffre…", role: .destructive) { if model.deleteVault(vaultId, name: ref.name) { dismiss() } }
        }
    }

    @ViewBuilder
    private func sharedSections(_ v: Vault, _ ref: Vault.VaultRef) -> some View {
        let owner = v.isOwner(vaultId)
        let members = v.members(vaultId)
        Section("Partage") {
            LabeledContent("Propriétaire", value: owner ? "Toi" : (v.ownerName(vaultId) ?? "—"))
            LabeledContent("Ton rôle", value: Vault.roleLabels[members.first { $0.isMe }?.role ?? ""] ?? "—")
            if let url = v.sharedFileURL(vaultId) {
                LabeledContent("Fichier") {
                    Text(url.path).lineLimit(2).truncationMode(.middle).textSelection(.enabled).font(.caption)
                }
                Button("Afficher dans le Finder") { NSWorkspace.shared.activateFileViewerSelecting([url]) }
            }
            if ref.status == "missing" || ref.status == "invalid" {
                Text(ref.status == "missing" ? "Fichier partagé introuvable sur ce Mac." : "Fichier partagé illisible.").foregroundStyle(.orange)
                Button("Choisir le fichier partagé…") { model.chooseSharedFile(vaultId) }
            }
        }
        if !members.isEmpty {
            Section("Membres (\(members.count))") {
                ForEach(members) { m in
                    HStack {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(m.name + (m.isMe ? " (toi)" : "")).font(.body.weight(.medium))
                            Text("Empreinte \(m.fingerprint)").font(.caption.monospaced()).foregroundStyle(.secondary).textSelection(.enabled)
                        }
                        Spacer()
                        if owner && !m.isMe && m.role != "owner" {
                            Picker("", selection: Binding(get: { m.role }, set: { r in _ = model.run("Rôle modifié") { try $0.setRole(vaultId, memberId: m.id, role: r) } })) {
                                Text("Éditeur").tag("editor"); Text("Lecteur").tag("viewer")
                            }
                            .labelsHidden().frame(width: 110)
                            Button { model.removeMember(vaultId, m) } label: { Image(systemName: "person.badge.minus") }
                                .buttonStyle(.borderless).help("Retirer \(m.name)")
                        } else {
                            Text(Vault.roleLabels[m.role] ?? m.role).foregroundStyle(.secondary)
                        }
                    }
                }
            }
        }
        if owner {
            Section("Inviter quelqu'un") {
                TextField("Code de partage (COFFRE1-…)", text: $code)
                Picker("Rôle", selection: $role) {
                    Text("Éditeur : peut ajouter et modifier").tag("editor")
                    Text("Lecteur : peut seulement voir et copier").tag("viewer")
                }
                HStack {
                    Text("La personne t'envoie son code (Réglages › Coffres d'asukey), puis ouvre ce fichier partagé avec « Rejoindre un coffre partagé ».")
                        .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    Spacer()
                    Button("Inviter") {
                        if model.run(nil, { let p = try $0.invite(vaultId, code: code, role: role); model.show("\(p.name) invité · empreinte \(p.fingerprint)") }) { code = "" }
                    }
                    .disabled(!code.contains("COFFRE1-"))
                }
            }
            Section { Button("Arrêter le partage…", role: .destructive) { model.stopSharing(vaultId, name: ref.name); if model.vault?.vaults.first(where: { $0.id == vaultId })?.shared != true { dismiss() } } }
        } else {
            Section { Button("Quitter ce coffre…", role: .destructive) { model.leaveShared(vaultId, name: ref.name); if model.vault?.vaults.contains(where: { $0.id == vaultId }) == false { dismiss() } } }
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
                Section("Profil") {
                    HStack(spacing: 16) {
                        Avatar(name: displayName, photo: photo, size: 56)
                        VStack(alignment: .leading, spacing: 8) {
                            HStack {
                                Button("Choisir une photo…") { pickPhoto() }
                                if let photo, !photo.isEmpty {
                                    Button("Retirer", role: .destructive) { self.photo = "" }
                                }
                            }
                            Text("La photo s'affiche sur l'écran de verrouillage si tu l'actives dans Sécurité.")
                                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                        }
                    }
                    .padding(.vertical, 4)
                    TextField("Prénom", text: $firstName)
                    TextField("Nom", text: $lastName)
                    HStack {
                        Spacer()
                        Button("Enregistrer le profil") { saveProfile() }
                            .disabled(!profileDirty)
                    }
                }
                Section("Coffre sur ce Mac") {
                    LabeledContent("Fichier") {
                        Text(model.vaultPath.isEmpty ? "Aucun" : model.vaultPath)
                            .lineLimit(2).truncationMode(.middle).textSelection(.enabled)
                    }
                    HStack {
                        Button("Afficher dans le Finder") {
                            if let u = model.vaultURL { NSWorkspace.shared.activateFileViewerSelecting([u]) }
                        }.disabled(model.vaultURL == nil)
                        Button("Ouvrir un autre coffre…") { model.forgetVault() }
                    }
                    Text("Place le fichier dans un dossier synchronisé (iCloud Drive, OneDrive, Dropbox…) pour le retrouver sur Windows : les modifications des deux côtés sont fusionnées automatiquement.")
                        .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
                Section("Remplissage par défaut") {
                    Text("Choisis l'identité et la carte proposées en premier pour les formulaires (comme sous Windows). Sur Mac, elles s'utilisent aussi pour copier rapidement les champs ; le remplissage navigateur système des cartes et adresses arrivera avec l'extension Credential Provider signée.")
                        .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    Picker("Identité", selection: defaultIdentityBinding) {
                        Text("Aucune").tag("")
                        ForEach(identities) { it in
                            Text(it.title.isEmpty ? it.subtitle : it.title).tag(it.id)
                        }
                    }
                    Picker("Carte bancaire", selection: defaultCardBinding) {
                        Text("Aucune").tag("")
                        ForEach(cards) { it in
                            Text(it.title.isEmpty ? it.subtitle : it.title).tag(it.id)
                        }
                    }
                    if let id = model.vault?.defaultFill(category: .identity) {
                        Button("Copier l'identité par défaut") { copyIdentity(id) }
                    }
                    if let card = model.vault?.defaultFill(category: .card) {
                        Button("Copier la carte par défaut") { copyCard(card) }
                    }
                }
                Section("Écran de verrouillage") {
                    Toggle("Afficher ma photo de profil", isOn: $lockShowPhoto)
                        .onChange(of: lockShowPhoto) { on in model.lockPhoto = on ? (photo ?? model.vault?.profilePhoto ?? "") : "" }
                }
                Section("Remplissage système (Safari / apps)") {
                    Text("Le code du Credential Provider est prêt dans ce dépôt. Pour l'activer sur ton Mac, il faut un compte Apple Developer payant, un App Group et un projet Xcode qui emballe l'appex — détails dans docs/MAC-AUTOFILL.md.")
                        .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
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
        model.copy(parts.joined(separator: "\n"), secret: false, what: "Identité copiée")
    }

    private func copyCard(_ it: Item) {
        let parts = [it.field("holder"), it.field("number"), it.field("expiry"), it.field("cvc")].filter { !$0.isEmpty }
        model.copy(parts.joined(separator: "\t"), secret: true, what: "Carte copiée")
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
        guard model.run("Profil enregistré", { try $0.updateProfile(firstName: firstName, lastName: lastName, photo: nextPhoto) }) else { return }
        if lockShowPhoto { model.lockPhoto = photo ?? "" }
    }

    private func pickPhoto() {
        let panel = NSOpenPanel()
        panel.title = "Photo de profil"
        panel.message = "Choisis une image (PNG ou JPEG, moins de 400 Ko)."
        panel.allowedContentTypes = [.png, .jpeg, .webP]
        panel.allowsMultipleSelection = false
        guard panel.runModal() == .OK, let url = panel.url, let data = try? Data(contentsOf: url) else { return }
        guard data.count <= 400_000 else {
            model.error = "Cette image est trop lourde (maximum 400 Ko). Choisis une photo plus petite."
            return
        }
        let mime: String
        switch url.pathExtension.lowercased() {
        case "png": mime = "image/png"
        case "webp": mime = "image/webp"
        default: mime = "image/jpeg"
        }
        photo = "data:\(mime);base64,\(data.base64EncodedString())"
    }
}

// MARK: - Réglages › Apparence

struct AppearanceTab: View {
    @AppStorage("theme") private var theme = "system"
    @AppStorage("density") private var density = "comfortable"
    @AppStorage("sidebarCategories") private var showCategories = true
    @AppStorage("sidebarTags") private var showTags = true
    @AppStorage("sidebarCounts") private var showCounts = true
    @AppStorage("sidebarColor") private var sidebarColor = ""
    @AppStorage("accentColor") private var accent = ""

    var body: some View {
        Form {
            Section("Thème") {
                Picker("Thème", selection: $theme) {
                    Text("Comme macOS").tag("system"); Text("Clair").tag("light"); Text("Sombre").tag("dark")
                }
                .pickerStyle(.segmented)
                .onChange(of: theme) { Theme.applyAppearance($0) }
            }
            Section("Densité") {
                Picker("Densité", selection: $density) {
                    Text("Confortable").tag("comfortable"); Text("Compact").tag("compact")
                }
                .pickerStyle(.segmented)
                Text("Compact : lignes plus basses dans la liste, pour voir plus d'éléments à la fois.").font(.caption).foregroundStyle(.secondary)
            }
            Section("Barre latérale") {
                Toggle("Afficher les catégories", isOn: $showCategories)
                Toggle("Afficher les tags", isOn: $showTags)
                Toggle("Afficher le nombre d'éléments", isOn: $showCounts)
                LabeledContent("Couleur") { Swatches(selection: $sidebarColor, presets: Theme.sidebarPresets, fallback: Color(nsColor: .windowBackgroundColor)) }
            }
            Section("Couleur d'accent") {
                Swatches(selection: $accent, presets: Theme.accentPresets, fallback: Color(red: 0.04, green: 0.42, blue: 0.95))
                Text("Boutons, sélection et liens.").font(.caption).foregroundStyle(.secondary)
            }
            // Aperçu live des pastilles (wave 3) : mini-liste qui suit accent / barre latérale / densité.
            Section("Aperçu") {
                AppearanceListPreview(accentHex: accent, sidebarHex: sidebarColor, density: density, theme: theme)
                    .listRowInsets(EdgeInsets(top: 8, leading: 8, bottom: 8, trailing: 8))
                Text("La sélection et la barre latérale se mettent à jour dès que tu changes une pastille.")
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

    private var accent: Color { accentHex.isEmpty ? Theme.asukeyBlue : Theme.hex(accentHex) }
    private var compact: Bool { density == "compact" }
    private var iconSize: CGFloat { compact ? 22 : 28 }
    private var rowPad: CGFloat { compact ? 4 : 7 }

    private var previewScheme: ColorScheme? {
        switch theme {
        case "dark": return .dark
        case "light": return .light
        default: return nil
        }
    }

    var body: some View {
        HStack(spacing: 0) {
            VStack(alignment: .leading, spacing: compact ? 6 : 8) {
                Label("Tous les éléments", systemImage: "tray.full")
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(accent)
                Label("Identifiants", systemImage: "key.fill").font(.caption2).foregroundStyle(.secondary)
                Label("Notes", systemImage: "note.text").font(.caption2).foregroundStyle(.secondary)
            }
            .padding(.horizontal, 10)
            .padding(.vertical, 12)
            .frame(width: 118, alignment: .leading)
            .frame(maxHeight: .infinity, alignment: .top)
            .background(sidebarHex.isEmpty ? Color(nsColor: .controlBackgroundColor) : Theme.hex(sidebarHex))
            .environment(\.colorScheme, sidebarHex.isEmpty ? (previewScheme ?? .light) : (Theme.isDark(sidebarHex) ? .dark : .light))

            Divider()

            VStack(spacing: 0) {
                previewRow(title: "Banque en ligne", subtitle: "identifiant · perso", selected: true)
                Divider().padding(.leading, iconSize + 14)
                previewRow(title: "Messagerie", subtitle: "identifiant", selected: false)
                Divider().padding(.leading, iconSize + 14)
                previewRow(title: "Note personnelle", subtitle: "note", selected: false)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(Color(nsColor: .textBackgroundColor))
        }
        .frame(height: compact ? 118 : 138)
        .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(Color.primary.opacity(0.08)))
        .tint(accent)
        .environment(\.colorScheme, previewScheme ?? .light)
        .animation(.easeOut(duration: 0.18), value: accentHex)
        .animation(.easeOut(duration: 0.18), value: sidebarHex)
        .animation(.easeOut(duration: 0.18), value: density)
        .animation(.easeOut(duration: 0.18), value: theme)
        .accessibilityElement(children: .combine)
        .accessibilityLabel("Aperçu de la liste avec la couleur d'accent et la barre latérale choisies")
    }

    private func previewRow(title: String, subtitle: String, selected: Bool) -> some View {
        HStack(spacing: compact ? 8 : 10) {
            RoundedRectangle(cornerRadius: Theme.tileRadius(iconSize), style: .continuous)
                .fill(accent.gradient)
                .frame(width: iconSize, height: iconSize)
                .overlay(
                    Text(String(title.prefix(1))).font(.system(size: iconSize * 0.42, weight: .semibold, design: .rounded)).foregroundStyle(.white)
                )
            VStack(alignment: .leading, spacing: 1) {
                Text(title).font(compact ? .caption.weight(.semibold) : .callout.weight(.semibold)).lineLimit(1)
                Text(subtitle).font(.caption2).foregroundStyle(.secondary).lineLimit(1)
            }
            Spacer(minLength: 0)
        }
        .padding(.horizontal, 10)
        .padding(.vertical, rowPad)
        .background(selected ? accent.opacity(0.16) : Color.clear)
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
                Section("Coffres") {
                    ForEach(v.vaults) { ref in
                        HStack {
                            RoundedRectangle(cornerRadius: 4, style: .continuous).fill(Theme.hex(ref.color)).frame(width: 14, height: 14)
                            Text(ref.name)
                            if ref.shared {
                                Image(systemName: "person.2").foregroundStyle(.secondary)
                                Text(Vault.roleLabels[v.members(ref.id).first { $0.isMe }?.role ?? ""] ?? "").font(.caption).foregroundStyle(.secondary)
                            }
                            if v.isSafeForTravel(ref.id) { Image(systemName: "airplane").foregroundStyle(.secondary).help("Sûr pour le voyage") }
                            Spacer()
                            Button("Gérer…") { managing = ManagedVault(id: ref.id) }
                        }
                    }
                    HStack {
                        TextField("Nouveau coffre", text: $newName)
                        Button("Créer") {
                            if model.run("Coffre créé", { try $0.addVault(name: newName, color: Theme.vaultPresets.randomElement()?.hex ?? "#1a6ef5") }) { newName = "" }
                        }
                        .disabled(newName.trimmingCharacters(in: .whitespaces).isEmpty)
                    }
                }
                Section("Mon code de partage") {
                    Text(code.isEmpty ? "…" : code).font(.caption.monospaced()).textSelection(.enabled).lineLimit(4)
                    HStack {
                        Button("Copier le code") { model.copy(code, secret: false, what: "Code de partage copié") }.disabled(code.isEmpty)
                        Spacer()
                        if let fp = v.myFingerprint { Text("Empreinte \(fp)").font(.caption.monospaced()).foregroundStyle(.secondary).textSelection(.enabled) }
                    }
                    Text("Envoie ce code au propriétaire d'un coffre pour qu'il t'invite. Il ne contient que tes clés publiques : il ne permet pas d'ouvrir ton coffre.")
                        .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
                Section("Rejoindre un coffre partagé") {
                    Text("Une fois invité, ouvre le fichier .coffre-partage que le propriétaire a placé dans votre dossier synchronisé commun.")
                        .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    Button("Ouvrir un fichier .coffre-partage…") { model.joinShared() }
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

// MARK: - Réglages › Outils (import, export, sauvegardes, Mode voyage, journal)

struct ToolsTab: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("autoBackup") private var autoBackup = true
    @State private var format: Importers.Format = .csv
    @State private var target = ""

    var body: some View {
        if let v = model.vault {
            let _ = model.revision
            Form {
                Section("Importer") {
                    Picker("Depuis", selection: $format) { ForEach(Importers.Format.allCases) { f in Text(f.label).tag(f) } }
                    Picker("Dans le coffre", selection: $target) {
                        ForEach(v.vaults.filter { v.canEdit($0.id) }) { r in Text(r.name).tag(r.id) }
                    }
                    HStack {
                        Text("Exporte d'abord tes données depuis l'autre gestionnaire, puis supprime le fichier après l'import.").font(.caption).foregroundStyle(.secondary)
                        Spacer()
                        Button("Choisir le fichier…") { model.importFile(format, into: target.isEmpty ? v.defaultVaultId : target) }
                    }
                }
                Section("Exporter") {
                    HStack {
                        Text("Identifiants et mots de passe au format CSV (lisible par les navigateurs et la plupart des gestionnaires), en clair.").font(.caption).foregroundStyle(.secondary)
                        Spacer()
                        Button("Exporter en CSV…") { model.exportCSV() }
                    }
                }
                backups
                travel(v)
                journal(v)
            }
            .formStyle(.grouped)
            .onAppear { if target.isEmpty { target = v.defaultVaultId } }
        } else {
            LockedPlaceholder()
        }
    }

    @ViewBuilder
    private var backups: some View {
        Section("Sauvegardes") {
            Toggle("Sauvegarder automatiquement chaque jour (au déverrouillage)", isOn: $autoBackup)
            LabeledContent("Dossier") {
                Text(model.backupURL?.path ?? "—").font(.caption).lineLimit(2).truncationMode(.middle).textSelection(.enabled)
            }
            HStack {
                Button("Changer de dossier…") { model.chooseBackupFolder() }
                Spacer()
                Button("Sauvegarder maintenant") { model.backupNow() }
            }
            if let folder = model.backupURL {
                ForEach(Backups.list(folder).prefix(8)) { b in
                    HStack {
                        Text(b.date.formatted(date: .abbreviated, time: .shortened))
                        Text(ByteCountFormatter.string(fromByteCount: Int64(b.size), countStyle: .file)).foregroundStyle(.secondary)
                        Spacer()
                        Button("Restaurer…") {
                            if Panels.confirm("Restaurer cette sauvegarde ?", "Le coffre est verrouillé puis remplacé par la sauvegarde du \(b.date.formatted(date: .long, time: .shortened)). Le coffre actuel est gardé à côté (.avant-restauration).", "Restaurer", destructive: true) {
                                model.restoreBackup(b.url)
                            }
                        }
                    }
                }
            }
            Text("Les sauvegardes sont chiffrées comme le coffre. Choisis de préférence un dossier sur un autre disque ou dans le cloud ; les 30 plus récentes sont gardées.")
                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
        }
    }

    @ViewBuilder
    private func travel(_ v: Vault) -> some View {
        Section("Mode voyage") {
            if v.isTravelMode {
                Text("Activé : \(v.travelVaults.joined(separator: ", ")) retiré(s) de ce Mac.").fixedSize(horizontal: false, vertical: true)
                Button("Réintégrer l'archive de voyage…") { model.endTravel() }
            } else {
                Text("Avant de passer une frontière, retire de ce Mac les coffres non marqués « sûrs pour le voyage » : ils partent dans une archive chiffrée que tu ranges ailleurs, puis tu la réintègres au retour.")
                    .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                ForEach(v.vaults) { ref in
                    Toggle("\(ref.name) : sûr pour le voyage", isOn: Binding(get: { v.isSafeForTravel(ref.id) }, set: { on in _ = model.run { try $0.setSafeForTravel(ref.id, on) } }))
                }
                Button("Activer le Mode voyage…") { model.startTravel() }
            }
        }
    }

    @ViewBuilder
    private func journal(_ v: Vault) -> some View {
        let log = v.auditLog
        Section("Journal d'activité (\(log.count) événements)") {
            ForEach(Array(log.suffix(40).reversed())) { a in
                HStack(alignment: .firstTextBaseline) {
                    Text(Theme.date(a.time)).font(.caption.monospacedDigit()).foregroundStyle(.secondary).frame(width: 130, alignment: .leading)
                    Text(a.label + (a.title.isEmpty ? "" : " · " + a.title) + (a.detail.isEmpty ? "" : " · " + a.detail)).lineLimit(2)
                    Spacer()
                    Text(a.device).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                }
            }
            Button("Exporter le journal complet (CSV)…") { model.exportAudit() }
        }
    }
}
