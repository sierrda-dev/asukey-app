import CoffreKit
import CoreImage.CIFilterBuiltins
import PhotosUI
import QuickLook
import SwiftUI
import UIKit
import UniformTypeIdentifiers

/// Fiche d'un élément : tuile et titre, ce qui ne va pas dans un bloc noir, les champs dans une carte, puis la sécurité de
/// connexion. Un toucher copie la valeur (ou ouvre le site), un appui long propose le reste. « Modifier », l'étoile et
/// « Options » sont en haut à droite.
struct ItemDetailView: View {
    @EnvironmentObject var model: AppModel
    @AppStorage(Suki.key) private var suki = Suki.always
    let itemId: String
    @State private var preview: URL?
    @State private var opening: String?
    @State private var pickFile = false
    @State private var pickedPhoto: PhotosPickerItem?
    @State private var showPhotoPicker = false
    @State private var wifiQR = false
    @State private var sharing = false

    var body: some View {
        if let item = model.item(itemId) {
            content(item)
                .onAppear { model.viewed(item); model.sukiOpen = nil }
                // Suki ne parle que de la fiche affichée ; plier l'appareil refait l'écran sans quitter la fiche.
                .onDisappear { if model.sukiItem?.id != itemId { model.sukiOpen = nil } }
        } else {
            ContentUnavailableView("Élément introuvable", systemImage: "questionmark.square.dashed",
                                   description: Text("Il a peut-être été supprimé sur un autre appareil."))
        }
    }

    private func content(_ item: Item) -> some View {
        let live = item.deletedAt == nil, canEdit = live && model.canEdit(item)
        return ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                header(item)
                notices(item)
                fields(item)
                if let sec = SignInSecurity(item) { SignInPath(item: item, security: sec, canEdit: canEdit) }
                attachments(item, editable: canEdit)
                tags(item)
                ModifiedFooter(item: item)
            }
            .padding(.horizontal, 20).padding(.top, 6).padding(.bottom, 96)
            .frame(maxWidth: 640)
            .frame(maxWidth: .infinity)
        }
        .background(Theme.page)
        .navigationBarTitleDisplayMode(.inline)
        .pills(.options, options(item, live: live, canEdit: canEdit))
        .quickLookPreview($preview)
        .onChange(of: preview) { old, new in if new == nil { AppModel.eraseTemporary(old) } }
        .fileImporter(isPresented: $pickFile, allowedContentTypes: [.item]) { result in
            if case .success(let url) = result { model.addAttachment(item, file: url) }
        }
        .photosPicker(isPresented: $showPhotoPicker, selection: $pickedPhoto, matching: .any(of: [.images, .screenshots]))
        .onChange(of: pickedPhoto) { _, p in
            guard let p else { return }
            Task {
                if let data = try? await p.loadTransferable(type: Data.self) {
                    let type = p.supportedContentTypes.first
                    let ext = type?.preferredFilenameExtension ?? "jpg"
                    model.addAttachment(item, name: "Photo \(Date().formatted(.iso8601.year().month().day())).\(ext)", data: data,
                                        mime: type?.preferredMIMEType ?? "image/jpeg")
                }
                pickedPhoto = nil
            }
        }
        .sheet(isPresented: $wifiQR) { WifiQRSheet(item: item) }
        .sheet(isPresented: $sharing) { ActivitySheet(text: shareText(item)).presentationDetents([.medium, .large]) }
        .toolbar {
            if canEdit {
                ToolbarItem(placement: .topBarTrailing) { BarButton(title: "Modifier", symbol: "pencil") { model.edit(item) } }
                ToolbarSpacer(.fixed, placement: .topBarTrailing)
            }
            if live && !model.offline {
                ToolbarItem(placement: .topBarTrailing) {
                    Button(item.fav ? "Retirer des favoris" : "Ajouter aux favoris", systemImage: item.fav ? "star.fill" : "star") { model.toggleFavorite(item) }
                }
            }
            ToolbarItem(placement: .topBarTrailing) {
                Button("Options", systemImage: "ellipsis") { withAnimation(Motion.pop) { model.openPill = model.openPill == .options ? nil : .options } }
            }
        }
    }

    /// Partage le titre et le site, jamais le mot de passe.
    private func shareText(_ item: Item) -> String {
        let url = item.field("url")
        return url.isEmpty ? item.title : "\(item.title)\n\(url)"
    }

    private func options(_ item: Item, live: Bool, canEdit: Bool) -> [[PillAction]] {
        var out = [PillAction(label: "Partager", symbol: "square.and.arrow.up", spoken: "Partager le nom et le site") { sharing = true }]
        if live && canEdit {
            out.append(PillAction(label: "Dupliquer", symbol: "plus.square.on.square") { model.duplicate(item) })
            out.append(PillAction(label: "Fichier", symbol: "paperclip", spoken: "Joindre un fichier") { pickFile = true })
            out.append(PillAction(label: "Photo", symbol: "photo", spoken: "Joindre une photo") { showPhotoPicker = true })
            if !item.field("password").isEmpty && item.category != .wifi {
                out.append(PillAction(label: "Changer", symbol: "key", spoken: "Changer le mot de passe") { model.passwordChange = PasswordChangeRequest(itemId: item.id) })
            }
        }
        if item.category == .wifi && !item.field("ssid").isEmpty {
            out.append(PillAction(label: "Code QR", symbol: "qrcode", spoken: "Partager le Wi-Fi par code QR", disabled: model.hidesSecrets) { wifiQR = true })
        }
        if canEdit {
            out.append(PillAction(label: item.archived ? "Sortir" : "Archiver", symbol: "archivebox", spoken: item.archived ? "Sortir des archives" : "Archiver") { model.archive(item, !item.archived) })
            out.append(PillAction(label: "Corbeille", symbol: "trash", spoken: "Mettre à la corbeille", danger: true) { model.trash(item) })
        } else if !live && model.canEdit(item) {
            out.append(PillAction(label: "Restaurer", symbol: "arrow.uturn.backward") { model.restore(item) })
            out.append(PillAction(label: "Supprimer", symbol: "trash.slash", spoken: "Supprimer définitivement", danger: true) { model.purge(item) })
        }
        return out.rows(of: 4)
    }

    // MARK: En-tête

    private func header(_ item: Item) -> some View {
        HStack(spacing: 16) {
            ItemIcon(item: item, size: 64)
            VStack(alignment: .leading, spacing: 3) {
                Text(item.title).font(.title.weight(.bold)).textSelection(.enabled).lineLimit(3).accessibilityAddTraits(.isHeader)
                place(item)
            }
        }
    }

    /// Coffre de l'élément (un toucher le change), ou l'état qui le remplace.
    @ViewBuilder
    private func place(_ item: Item) -> some View {
        if item.deletedAt != nil {
            Text("Dans la corbeille").font(.subheadline).foregroundStyle(Theme.alert)
        } else if let ref = model.vaultRef(item.vaultId) {
            let dest = model.canEdit(item) ? model.destinations(for: item) : []
            Menu {
                Section("Déplacer vers") { ForEach(dest) { d in Button { model.move(item, to: d.id) } label: { Label { Text(d.name) } icon: { VaultPill.image(d) } } } }
            } label: {
                HStack(spacing: 7) {
                    VaultPill(ref: ref, height: 20)
                    Text(ref.name + (item.archived ? " · Archivé" : model.offline ? " · Hors ligne, lecture seule" : model.canEdit(item) ? "" : " · Lecture seule")).lineLimit(1)
                    if !dest.isEmpty { Image(systemName: "chevron.down").font(.caption2.weight(.bold)) }
                }
                .font(.subheadline).foregroundStyle(Theme.quiet)
                .frame(minHeight: 30).contentShape(Rectangle())
            }
            .disabled(dest.isEmpty)
            .accessibilityLabel("Coffre \(ref.name)")
            .accessibilityHint(dest.isEmpty ? "" : "Déplacer vers un autre coffre")
        }
    }

    // MARK: Ce qui ne va pas

    /// Un seul bloc noir, d'où dépassent les yeux de Suki : le problème le plus grave d'abord, les autres en dessous, et ce qu'on
    /// peut y faire. Un changement de mot de passe commencé passe devant.
    @ViewBuilder
    private func notices(_ item: Item) -> some View {
        let r = model.sentinel, editable = model.canEdit(item), kinds = model.troubles(item)
        if model.sukiInBlock(item) {
            // Sa tête est déjà dans la colonne de gauche : un seul visage à la fois.
            let face = suki != Suki.never && !model.sukiInList
            let resume = item.pendingPassword != nil && editable
            let title = resume ? "Changement de mot de passe commencé" : kinds.first?.reason(item, r) ?? ""
            let details = resume ? ["Cette fiche garde l'ancien jusqu'à ta confirmation."] : kinds.dropFirst().map { $0.reason(item, r) }
            VStack(alignment: .leading, spacing: 14) {
                VStack(alignment: .leading, spacing: 4) {
                    Text(title).font(.body.weight(.semibold))
                    ForEach(details, id: \.self) { Text($0).font(.subheadline).opacity(0.8) }
                }
                .fixedSize(horizontal: false, vertical: true)
                .frame(maxWidth: .infinity, minHeight: 40, alignment: .leading)
                .padding(.leading, face ? 86 : 8)
                .accessibilityElement(children: .combine)
                if editable {
                    HStack(spacing: 8) {
                        if resume {
                            Button("Reprendre") { model.passwordChange = PasswordChangeRequest(itemId: item.id) }.buttonStyle(CardButton(main: true))
                        } else {
                            if kinds.contains(where: \.changesPassword) {
                                Button("Changer") { model.passwordChange = PasswordChangeRequest(itemId: item.id) }.buttonStyle(CardButton(main: true))
                            }
                            if let only = kinds.first, kinds.count == 1 {
                                Button("Ignorer") { model.setIgnored(item, kind: only.rawValue, true) }.buttonStyle(CardButton())
                            } else {
                                Menu("Ignorer") { ForEach(kinds) { k in Button(k.reason(item, r)) { model.setIgnored(item, kind: k.rawValue, true) } } }
                                    .menuStyle(.button).buttonStyle(CardButton())
                            }
                        }
                    }
                }
            }
            .foregroundStyle(Theme.pillInk)
            .padding(.horizontal, 14).padding(.top, 14).padding(.bottom, 14)
            .background(RoundedRectangle(cornerRadius: 30, style: .continuous).fill(Theme.pillFill))
            .sukiPeeks(resume ? .focused : kinds.first?.urgent == true ? .worried : .curious, shown: face)
        }
    }

    // MARK: Champs

    @ViewBuilder
    private func fields(_ item: Item) -> some View {
        let main = item.category.fields.filter { !item.field($0.key).isEmpty && $0.key != "url" }
        let custom = item.custom.filter { !$0.value.isEmpty }
        let passkeys = item.json["passkeys"]?.array ?? []
        if !(main.isEmpty && custom.isEmpty && passkeys.isEmpty && item.field("url").isEmpty && item.notes.isEmpty) {
            fieldCard(item, main, custom, passkeys.count)
        }
    }

    private func fieldCard(_ item: Item, _ main: [(key: String, label: String, secret: Bool)], _ custom: [CustomField], _ passkeys: Int) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            ForEach(main, id: \.key) { f in
                if f.key == "totp" {
                    TotpRow(item: item, field: "totp", label: "code 2FA", raw: item.field("totp"))
                } else {
                    FieldRow(item: item, field: f.key, label: f.label, value: item.field(f.key), secret: f.secret, strength: f.key == "password")
                }
            }
            ForEach(0..<passkeys, id: \.self) { PasskeyRow(item: item, index: $0) }
            if !item.field("url").isEmpty { FieldRow(item: item, field: "url", label: "site web", value: item.field("url"), isURL: true) }
            ForEach(custom) { c in
                if c.type == "totp" {
                    TotpRow(item: item, field: c.id, label: c.label.isEmpty ? "code 2FA" : c.label, raw: c.value)
                } else {
                    FieldRow(item: item, field: c.id, label: c.label.isEmpty ? (c.type == "url" ? "site web" : "champ") : c.label, value: c.value,
                             secret: c.isSecret, isURL: c.type == "url")
                }
            }
            if !item.notes.isEmpty {
                VStack(alignment: .leading, spacing: 4) {
                    Text("Notes").font(.footnote.weight(.medium)).foregroundStyle(Theme.label)
                    Text(item.notes).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                }
                .padding(.vertical, 12)
            }
        }
        .padding(.leading, 16).padding(.trailing, 10)
        .padding(.bottom, -1).clipped()   // pas de trait sous le dernier champ
        .card()
    }

    @ViewBuilder
    private func attachments(_ item: Item, editable: Bool) -> some View {
        let list = item.attachments
        if !list.isEmpty {
            VStack(alignment: .leading, spacing: 10) {
                Text("Pièces jointes").font(.subheadline.weight(.semibold)).accessibilityAddTraits(.isHeader)
                ForEach(list) { a in
                    Button {
                        guard opening == nil else { return }
                        opening = a.id
                        Task { preview = await model.openAttachment(item, a); opening = nil }
                    } label: {
                        HStack(spacing: 14) {
                            SoftIcon(symbol: AttachmentIcon.symbol(a.mime, a.name), size: 40)
                            VStack(alignment: .leading, spacing: 2) {
                                Text(a.name).lineLimit(1).truncationMode(.middle)
                                Text(ByteCountFormatter.string(fromByteCount: Int64(a.size), countStyle: .file)).font(.footnote).foregroundStyle(Theme.quiet)
                            }
                            Spacer()
                            if opening == a.id { ProgressView() }
                        }
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .contextMenu {
                        if editable { Button("Supprimer", systemImage: "trash", role: .destructive) { model.removeAttachment(item, a) } }
                    }
                }
            }
            .padding(16)
            .card()
        }
    }

    @ViewBuilder
    private func tags(_ item: Item) -> some View {
        if !item.tags.isEmpty {
            ScrollView(.horizontal) {
                HStack(spacing: 8) {
                    ForEach(item.tags, id: \.self) { t in
                        Button { model.open(filter: .tag(t)) } label: {
                            Text(t).font(.subheadline).padding(.horizontal, 14).frame(minHeight: 34)
                                .background(Capsule().fill(Theme.tile))
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel("Tag \(t)")
                    }
                }
            }
            .scrollIndicators(.hidden)
            .scrollClipDisabled()
        }
    }
}

/// Dernière modification ; un toucher montre la création, l'auteur, les anciens mots de passe et les versions.
private struct ModifiedFooter: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    @State private var open = false

    var body: some View {
        let old = item.json["history"]?.array?.count ?? 0
        VStack(alignment: .leading, spacing: 8) {
            Button { withAnimation(.snappy) { open.toggle() } } label: {
                HStack(spacing: 6) {
                    Text("Modifié le \(Theme.date(item.updated))")
                    Image(systemName: "chevron.down").font(.caption2.weight(.bold)).rotationEffect(.degrees(open ? 180 : 0))
                }
                .frame(minHeight: 36).contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            if open {
                Text("Créé le \(Theme.date(item.created))")
                if let by = item.json["by"]?.string, !by.isEmpty { Text("Modifié par \(by)") }
                HStack(spacing: 8) {
                    if old > 0 {
                        NavigationLink { PasswordHistoryView(itemId: item.id) } label: { Text("Anciens mots de passe (\(old))") }
                    }
                    if !(item.json["versions"]?.array ?? []).isEmpty { Button("Versions") { model.versionsFor = item } }
                }
                .buttonStyle(SoftPillButton())
            }
        }
        .font(.footnote).foregroundStyle(Theme.quiet)
    }
}

/// Sécurité de connexion d'un identifiant, dans une carte : mot de passe, 2FA, clé d'accès. Une étape faite est une pastille
/// violette avec une coche ; ce que le site permet d'ajouter est un « + », et le reste un rond en pointillé.
struct SignInPath: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    let security: SignInSecurity
    let canEdit: Bool
    @State private var detail = false
    @Environment(\.openURL) private var openURL

    private struct Step { let label: String; let on: Bool; let state: String }

    var body: some View {
        let offer = canEdit ? security.offer(ignored: item.ignored, passkeyFirst: true) : .nothing
        let steps = [
            Step(label: "Mot de passe", on: security.hasPassword,
                 state: security.hasPassword ? "Mot de passe enregistré" : "Pas de mot de passe"),
            Step(label: "2FA", on: security.hasTwoFactor,
                 state: security.hasTwoFactor ? "2FA activée" : offer == .twoFactor ? "2FA possible sur ce site" : "2FA non configurée"),
            Step(label: "Clé d'accès", on: security.hasPasskey,
                 state: security.hasPasskey ? "Clé d'accès enregistrée" : offer == .passkey ? "Clé d'accès possible sur ce site" : "Pas de clé d'accès"),
        ]
        VStack(alignment: .leading, spacing: 12) {
            Button { withAnimation(.snappy) { detail.toggle() } } label: {
                VStack(alignment: .leading, spacing: 3) {
                    HStack {
                        Text(security.title).font(.body.weight(.semibold))
                        Spacer(minLength: 8)
                        Image(systemName: "chevron.down").font(.footnote.weight(.bold)).foregroundStyle(Theme.quiet).rotationEffect(.degrees(detail ? 180 : 0))
                    }
                    if detail {
                        Text(offer == .twoFactor ? "Ce site propose un code à usage unique : ajoute-le pour renforcer la connexion."
                             : offer == .passkey ? "Ce site accepte les clés d'accès : crée-la dans ses réglages, rien à retenir ni à voler." : security.line)
                            .font(.subheadline).foregroundStyle(Theme.quiet)
                            .multilineTextAlignment(.leading).fixedSize(horizontal: false, vertical: true)
                    }
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            HStack(alignment: .top, spacing: 6) {
                step(steps[0], action: false)
                step(steps[1], action: offer == .twoFactor)
                step(steps[2], action: offer == .passkey, passkey: true)
            }
            .dynamicTypeSize(...DynamicTypeSize.xxLarge)
        }
        .padding(16)
        .card()
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Sécurité de connexion : \(security.title)")
    }

    private func openSite() {
        let raw = item.field("url")
        if ChangePasswordPage.canOpen(raw), let url = URL(string: raw.contains("://") ? raw : "https://" + raw) { openURL(url) }
    }

    @ViewBuilder
    private func step(_ s: Step, action: Bool, passkey: Bool = false) -> some View {
        let column = VStack(spacing: 7) {
            ZStack {
                if s.on {
                    Circle().fill(Theme.idFill)
                    Image(systemName: "checkmark").font(.system(size: 13, weight: .bold)).foregroundStyle(.white)
                } else {
                    Circle().strokeBorder(action ? Theme.accent : Theme.quiet.opacity(0.7), style: StrokeStyle(lineWidth: 1.8, dash: [4, 3.5]))
                    if action { Image(systemName: "plus").font(.system(size: 13, weight: .bold)).foregroundStyle(Theme.accent) }
                }
            }
            .frame(width: 30, height: 30)
            Text(s.label).font(.footnote.weight(s.on || action ? .medium : .regular))
                .foregroundStyle(s.on ? Color.primary : action ? Theme.accent : Theme.quiet).lineLimit(1).minimumScaleFactor(0.8)
        }
        .frame(maxWidth: .infinity)

        if action && passkey {
            Button(action: openSite) { column.frame(minHeight: 44).contentShape(Rectangle()) }
                .buttonStyle(.plain)
                .accessibilityLabel("Ajouter une clé d'accès")
                .accessibilityHint("Ouvre le site : la clé d'accès se crée dans ses réglages de sécurité.")
                .contextMenu {
                    Button("Ouvrir le site", systemImage: "arrow.up.right") { openSite() }
                    Button("Ne plus proposer", systemImage: "eye.slash") { model.setIgnored(item, kind: "passkey", true) }
                }
        } else if action {
            Button { model.edit(item) } label: { column.frame(minHeight: 44).contentShape(Rectangle()) }
                .buttonStyle(.plain)
                .accessibilityLabel("Activer la 2FA")
                .accessibilityHint("Active la 2FA dans les réglages du site, puis ajoute son code dans cet élément.")
                .contextMenu {
                    Button("Ajouter le code 2FA", systemImage: "plus") { model.edit(item) }
                    Button("Ne plus proposer", systemImage: "eye.slash") { model.setIgnored(item, kind: "twofa", true) }
                }
        } else {
            column.accessibilityElement(children: .ignore).accessibilityLabel(s.state)
        }
    }
}

/// Un champ : libellé violet, valeur dessous, un trait à peine visible entre deux champs.
private struct FieldFrame<Value: View, Trailing: View>: View {
    let label: String
    var copied = false
    @ViewBuilder let value: () -> Value
    @ViewBuilder let trailing: () -> Trailing

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 10) {
                VStack(alignment: .leading, spacing: 3) {
                    Text(copied ? "Copié" : Theme.capitalized(label)).font(.footnote.weight(.medium)).foregroundStyle(copied ? Theme.good : Theme.label)
                        .contentTransition(.opacity)
                    value()
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                trailing()
            }
            .padding(.vertical, 11)
            .frame(minHeight: 62)
            .contentShape(Rectangle())
            Rectangle().fill(Theme.hairline).frame(height: 1)
        }
    }
}

/// Champ d'un élément. Un toucher copie (ou ouvre le site) ; l'œil affiche un secret ; appui long pour le reste.
struct FieldRow: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.openURL) private var openURL
    let item: Item
    let field: String
    let label: String
    let value: String
    var secret = false
    var isURL = false
    var strength = false
    @State private var revealed = false
    /// « Copié » à la place du libellé pendant 1,5 s.
    @State private var copied = false

    private var url: URL? { isURL ? URL(string: value.contains("://") ? value : "https://" + value) : nil }
    private var hidden: Bool { secret && (!revealed || model.hidesSecrets) }

    var body: some View {
        FieldFrame(label: label, copied: copied) { text } trailing: {
            if strength && hidden { StrengthBadge(password: value) }   // affiché, le mot de passe a besoin de la place
            if secret && !model.hidesSecrets {
                Button(revealed ? "Masquer" : "Afficher", systemImage: revealed ? "eye.slash" : "eye") { withAnimation(.snappy) { revealed.toggle() } }
                    .labelStyle(.iconOnly).foregroundStyle(Theme.quiet).buttonStyle(.plain)
                    .frame(width: 36, height: 44).contentShape(Rectangle())
            }
            if url == nil { Image(systemName: "square.on.square").foregroundStyle(Theme.accent).frame(width: 32, height: 44).accessibilityHidden(true) }
        }
        .onTapGesture(perform: act)
        .contextMenu {
            Button("Copier", systemImage: "doc.on.doc", action: copy)
            if let url { Button("Ouvrir le site", systemImage: "safari") { openURL(url) } }
            if !(secret && model.hidesSecrets) {
                Button("Afficher en grand", systemImage: "textformat.size") {
                    model.largeType = .init(label: "\(Theme.capitalized(label)) · \(item.title)", value: value)
                }
            }
            if item.isActive { PinButton(item: item, field: field) }
        }
        .accessibilityAction(named: isURL ? "Ouvrir le site" : "Copier", act)
    }

    @ViewBuilder private var text: some View {
        if hidden {
            Text(String(repeating: "•", count: 10)).font(.system(.body, design: .monospaced).weight(.bold)).kerning(1.2).lineLimit(1)
                .accessibilityLabel("Masqué")
        } else if secret {
            coloredPassword(value).font(.system(.body, design: .monospaced))
        } else {
            Text(value).foregroundStyle(isURL ? Theme.accent : Color.primary).lineLimit(isURL ? 1 : nil)
        }
    }

    private func act() { if let url { openURL(url) } else { copy() } }

    private func copy() {
        model.copy(value, secret: secret, what: "\(Theme.capitalized(label)) copié")
        withAnimation(.snappy) { copied = true }
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) { withAnimation(.snappy) { copied = false } }
    }
}

private struct PinButton: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    let field: String

    var body: some View {
        let on = model.isPinned(item.id, field)
        Button(on ? "Retirer de l'accueil" : "Épingler à l'accueil", systemImage: on ? "pin.slash" : "pin") { model.togglePin(item.id, field) }
    }
}

/// Clé d'accès enregistrée pour cet identifiant (utilisée par le remplissage).
struct PasskeyRow: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    let index: Int
    @State private var confirm = false

    var body: some View {
        let all = item.passkeyRecords
        if all.indices.contains(index) {
            let key = all[index]
            let value = key.created > 0 ? "Créée le \(Date(timeIntervalSince1970: Double(key.created) / 1000).formatted(date: .long, time: .omitted))" : key.rpId
            // Le nom du site n'est utile que s'il n'est pas celui de la fiche.
            let other = !item.host.isEmpty && !item.host.lowercased().hasSuffix(key.rpId.lowercased())
            let editable = item.deletedAt == nil && model.canEdit(item)
            FieldFrame(label: "clé d'accès") {
                Text(other ? "\(value) · \(key.rpId)" : value)
            } trailing: {
                if editable {
                    Menu {
                        Button("Supprimer la clé d'accès…", systemImage: "trash", role: .destructive) { confirm = true }
                    } label: { Image(systemName: "person.badge.key").foregroundStyle(Theme.quiet).frame(width: 44, height: 44).contentShape(Rectangle()) }
                        .accessibilityLabel("Options de la clé d'accès")
                } else {
                    Image(systemName: "person.badge.key").foregroundStyle(Theme.quiet).frame(width: 40).accessibilityHidden(true)
                }
            }
            .confirmationDialog("Supprimer la clé d'accès ?", isPresented: $confirm, titleVisibility: .visible) {
                Button("Supprimer", role: .destructive, action: remove)
            } message: { Text("Tu ne pourras plus te connecter à \(key.rpId) avec cette clé. Retire-la aussi dans les réglages du site.") }
        }
    }

    private func remove() {
        var copy = item
        var list = copy.json["passkeys"]?.array ?? []
        guard list.indices.contains(index) else { return }
        list.remove(at: index)
        copy.json["passkeys"] = .array(list)
        model.perform("Clé d'accès supprimée") { try $0.upsert(copy) }
    }
}

/// Code 2FA qui se renouvelle, avec le temps restant (anneau). Un toucher copie.
struct TotpRow: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    let field: String
    let label: String
    let raw: String

    var body: some View {
        TimelineView(.periodic(from: .now, by: 1)) { ctx in
            let r = try? Totp.code(raw, at: ctx.date)
            let period = (try? Totp.parse(raw).period) ?? 30
            FieldFrame(label: label) {
                if let r {
                    Text(model.hidesSecrets ? "••• •••" : Theme.spaced(r.code)).font(.system(.title3, design: .monospaced).weight(.semibold))
                } else {
                    Text("Clé 2FA illisible").foregroundStyle(Theme.alert)
                }
            } trailing: {
                if let r {
                    ZStack {
                        Circle().stroke(Color.primary.opacity(0.12), lineWidth: 3)
                        Circle().trim(from: 0, to: CGFloat(r.secondsLeft) / CGFloat(period))
                            .stroke(r.secondsLeft <= 5 ? Theme.alert : Color.primary, style: StrokeStyle(lineWidth: 3, lineCap: .round))
                            .rotationEffect(.degrees(-90))
                        Text("\(r.secondsLeft)").font(.caption2.monospacedDigit())
                    }
                    .frame(width: 30, height: 30).padding(.trailing, 5)
                    .accessibilityElement(children: .ignore)
                    .accessibilityLabel("\(r.secondsLeft) secondes restantes")
                }
            }
            .onTapGesture { copy() }
        }
        .contextMenu {
            Button("Copier", systemImage: "doc.on.doc", action: copy)
            if !model.hidesSecrets, let now = try? Totp.code(raw) {
                Button("Afficher en grand", systemImage: "textformat.size") { model.largeType = .init(label: "Code 2FA · \(item.title)", value: now.code) }
            }
            if item.isActive { PinButton(item: item, field: field) }
        }
        .accessibilityAction(named: "Copier", copy)
    }

    private func copy() { if let now = try? Totp.code(raw) { model.copy(now.code, secret: true, what: "Code copié") } }
}

/// Valeur en grand, caractère par caractère numéroté (chiffres en bleu, symboles en rouge), comme « Afficher en
/// grand » sous Windows : pour recopier un mot de passe sur un autre appareil.
struct LargeTypeView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let value: AppModel.LargeTypeValue

    var body: some View {
        NavigationStack {
            ScrollView {
                let chars = model.hidesSecrets ? [] : Array(value.value)
                if model.hidesSecrets {
                    ContentUnavailableView("Masqué : ton écran est partagé", systemImage: "eye.slash")
                        .padding(.top, 80)
                }
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 52), spacing: 8)], spacing: 10) {
                    ForEach(Array(chars.enumerated()), id: \.offset) { i, ch in
                        VStack(spacing: 4) {
                            Text(String(ch))
                                .font(.system(size: 34, weight: .semibold, design: .monospaced))
                                .foregroundStyle(color(ch))
                                .frame(maxWidth: .infinity, minHeight: 44)
                            Text("\(i + 1)").font(.caption2.monospacedDigit()).foregroundStyle(Theme.quiet)
                        }
                        .padding(.vertical, 6)
                        .background(Theme.tile, in: .rect(cornerRadius: 14))
                        .accessibilityElement(children: .combine)
                    }
                }
                .padding(18)
            }
            .background(Theme.page)
            .navigationTitle(value.label)
            .navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .confirmationAction) { Button("OK", role: .close) { dismiss() } } }
        }
        .onDisappear { model.largeType = nil }
    }

    private func color(_ ch: Character) -> Color {
        if ch.isASCII && ch.isNumber { return Theme.accent }
        if !ch.isLetter && !ch.isNumber { return Theme.alert }
        return .primary
    }
}


// MARK: Pièces jointes, anciens mots de passe, Wi-Fi

enum AttachmentIcon {
    static func symbol(_ mime: String, _ name: String) -> String {
        let ext = (name as NSString).pathExtension.lowercased()
        if mime.hasPrefix("image/") { return "photo" }
        if mime == "application/pdf" || ext == "pdf" { return "doc.richtext" }
        if mime.hasPrefix("text/") { return "doc.text" }
        if ["zip", "7z", "rar"].contains(ext) { return "doc.zipper" }
        return "doc"
    }
}

/// Anciens mots de passe (20 au plus), du plus récent au plus ancien : un toucher copie.
struct PasswordHistoryView: View {
    @EnvironmentObject var model: AppModel
    let itemId: String
    @State private var revealed = Set<Int>()

    var body: some View {
        let entries = Array((model.item(itemId)?.json["history"]?.array ?? []).enumerated()).reversed()
        List {
            Section {
                ForEach(Array(entries), id: \.offset) { i, e in
                    let value = e["v"]?.string ?? ""
                    let when = e["t"]?.int64 ?? 0
                    Button { model.copy(value, secret: true, what: "Ancien mot de passe copié") } label: {
                        VStack(alignment: .leading, spacing: 3) {
                            Group {
                                if revealed.contains(i) && !model.hidesSecrets { coloredPassword(value) } else { Text(String(repeating: "•", count: 12)) }
                            }
                            .font(.system(.body, design: .monospaced))
                            .foregroundStyle(.primary)
                            Text("Remplacé le \(Theme.date(when))").font(.caption).foregroundStyle(Theme.quiet)
                        }
                    }
                    .listRowBackground(Theme.tile)
                    .swipeActions {
                        if !model.hidesSecrets {
                            Button(revealed.contains(i) ? "Masquer" : "Afficher", systemImage: revealed.contains(i) ? "eye.slash" : "eye") {
                                if revealed.contains(i) { revealed.remove(i) } else { revealed.insert(i) }
                            }
                            .tint(.gray)
                        }
                    }
                }
            } footer: {
                Text("Un toucher copie. Balaie vers la gauche pour afficher. asukey garde les 20 derniers mots de passe de chaque élément.")
            }
        }
        .scrollContentBackground(.hidden)
        .background(Theme.page)
        .navigationTitle("Anciens mots de passe")
    }
}

/// Code QR du réseau Wi-Fi (format WIFI: reconnu par l'appareil photo d'iOS et d'Android), comme Mots de passe d'Apple.
struct WifiQRSheet: View {
    @Environment(\.dismiss) private var dismiss
    let item: Item

    var body: some View {
        NavigationStack {
            VStack(spacing: 20) {
                if let img = qr {
                    Image(uiImage: img).interpolation(.none).resizable().scaledToFit()
                        .frame(maxWidth: 280)
                        .padding(20)
                        .background(.white, in: .rect(cornerRadius: 24))
                        .accessibilityLabel("Code QR du réseau \(item.field("ssid"))")
                }
                Text(item.field("ssid")).font(.title2.weight(.bold))
                Text("Vise ce code avec l'appareil photo d'un téléphone pour rejoindre le réseau.")
                    .font(.callout).foregroundStyle(Theme.quiet).multilineTextAlignment(.center)
            }
            .padding(24)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background(Theme.page)
            .navigationTitle("Wi-Fi")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .confirmationAction) { Button("OK", role: .close) { dismiss() } } }
        }
        .presentationDetents([.medium, .large])
    }

    private var qr: UIImage? {
        func esc(_ s: String) -> String {
            var out = ""
            for ch in s { if "\\;,:\"".contains(ch) { out.append("\\") }; out.append(ch) }
            return out
        }
        let sec = item.field("security").uppercased()
        let type = item.field("password").isEmpty ? "nopass" : sec.contains("WEP") ? "WEP" : "WPA"
        let text = "WIFI:T:\(type);S:\(esc(item.field("ssid")));P:\(esc(item.field("password")));;"
        let f = CIFilter.qrCodeGenerator()
        f.message = Data(text.utf8)
        f.correctionLevel = "M"
        guard let out = f.outputImage?.transformed(by: CGAffineTransform(scaleX: 10, y: 10)),
              let cg = CIContext().createCGImage(out, from: out.extent) else { return nil }
        return UIImage(cgImage: cg)
    }
}
