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
    @SukiMode private var suki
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
            ContentUnavailableView(L("Élément introuvable"), systemImage: "questionmark.square.dashed",
                                   description: Text(L("Il a peut-être été supprimé sur un autre appareil.")))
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
        .pills([.options]) { _ in options(item, live: live, canEdit: canEdit) }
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
                ToolbarItem(placement: .topBarTrailing) { BarButton(title: L("Modifier"), symbol: "pencil") { model.edit(item) } }
                ToolbarSpacer(.fixed, placement: .topBarTrailing)
            }
            if live && !model.offline {
                ToolbarItem(placement: .topBarTrailing) {
                    Button(item.fav ? L("Retirer des favoris") : L("Ajouter aux favoris"), systemImage: item.fav ? "star.fill" : "star") { model.toggleFavorite(item) }
                }
            }
            ToolbarItem(placement: .topBarTrailing) {
                Button(L("Options"), systemImage: "ellipsis") { model.toggle(.options) }
            }
        }
    }

    /// Partage le titre et le site, jamais le mot de passe.
    private func shareText(_ item: Item) -> String {
        let url = item.field("url")
        return url.isEmpty ? item.title : "\(item.title)\n\(url)"
    }

    private func options(_ item: Item, live: Bool, canEdit: Bool) -> [MenuRow] {
        var out: [MenuRow] = []
        if live && canEdit && !item.field("password").isEmpty && item.category != .wifi && item.pendingPassword == nil {
            out.append(.action(L("Changer le mot de passe"), symbol: "arrow.triangle.2.circlepath") { model.passwordChange = PasswordChangeRequest(itemId: item.id) })
        }
        if item.category == .wifi && !item.field("ssid").isEmpty {
            out.append(.action(L("Partager par code QR"), symbol: "qrcode", disabled: model.hidesSecrets) { wifiQR = true })
        }
        out.append(.action(L("Partager le nom et le site"), symbol: "square.and.arrow.up") { sharing = true })
        if live && canEdit {
            out.append(.action(L("Joindre un fichier…"), symbol: "paperclip") { pickFile = true })
            out.append(.action(L("Joindre une photo…"), symbol: "photo") { showPhotoPicker = true })
            out.append(.action(L("Dupliquer"), symbol: "plus.square.on.square") { model.duplicate(item) })
        }
        if !(item.json["versions"]?.array ?? []).isEmpty && !model.offline {
            out.append(.action(L("Historique des versions…"), symbol: "clock.arrow.circlepath") { model.versionsFor = item })
        }
        if canEdit {
            out.append(.action(item.archived ? L("Sortir des archives") : L("Archiver"), symbol: "archivebox") { model.archive(item, !item.archived) })
            out += [.rule, .action(L("Mettre à la corbeille"), symbol: "trash", danger: true) { model.trash(item) }]
        } else if !live && model.canEdit(item) {
            out += [.rule, .action(L("Restaurer"), symbol: "arrow.uturn.backward") { model.restore(item) },
                    .action(L("Supprimer définitivement"), symbol: "trash.slash", danger: true) { model.purge(item) }]
        }
        return out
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
            Text(L("Dans la corbeille")).font(.subheadline).foregroundStyle(Theme.alert)
        } else if let ref = model.vaultRef(item.vaultId) {
            let dest = model.canEdit(item) ? model.destinations(for: item) : []
            Menu {
                Section(L("Déplacer vers")) { ForEach(dest) { d in Button { model.move(item, to: d.id) } label: { Label { Text(d.name) } icon: { VaultPill.image(d) } } } }
            } label: {
                HStack(spacing: 7) {
                    VaultPill(ref: ref, height: 20)
                    Text(ref.name + (item.archived ? " · " + L("Archivé") : model.offline ? " · " + L("Hors ligne, lecture seule") : model.canEdit(item) ? "" : " · " + L("Lecture seule"))).lineLimit(1)
                    if !dest.isEmpty { Image(systemName: "chevron.down").font(.caption2.weight(.bold)) }
                }
                .font(.subheadline).foregroundStyle(Theme.quiet)
                .frame(minHeight: 30).contentShape(Rectangle())
            }
            .disabled(dest.isEmpty)
            .accessibilityLabel(L("Coffre \(ref.name)"))
            .accessibilityHint(dest.isEmpty ? "" : L("Déplacer vers un autre coffre"))
        }
    }

    // MARK: Ce qui ne va pas

    /// Un seul bloc noir : ce qu'il faut faire, pourquoi, et le bouton. Avec Suki, ses yeux en dépassent. Un changement de mot de passe commencé passe devant.
    @ViewBuilder
    private func notices(_ item: Item) -> some View {
        let r = model.sentinel, editable = model.canEdit(item), kinds = model.troubles(item)
        if model.sukiInBlock(item) {
            // Sa tête est déjà dans la colonne de gauche : un seul visage à la fois.
            let face = suki != Suki.never && !model.sukiInList
            let resume = item.pendingPassword != nil && editable
            let change = kinds.contains(where: \.urgent)
            // Un seul conseil sans urgence se suffit à lui-même ; sinon, les raisons sont dessous.
            let alone = !resume && !change && kinds.count == 1
            let title = resume ? L("Changement commencé, à confirmer") : change ? L("Mot de passe à changer") : alone ? kinds.first?.reason(item, r) ?? "" : L("À corriger dans cette fiche")
            VStack(alignment: .leading, spacing: 14) {
                VStack(alignment: .leading, spacing: 6) {
                    Text(title).font(.title3.weight(.semibold))
                    if resume { Text(L("Cette fiche garde l'ancien mot de passe en attendant.")).font(.subheadline) }
                    else if !alone {
                        ForEach(kinds) { k in
                            HStack(alignment: .firstTextBaseline, spacing: 9) {
                                Circle().fill(Theme.pillInk.opacity(0.7)).frame(width: 5, height: 5).offset(y: -3).accessibilityHidden(true)
                                Text(k.reason(item, r)).font(.subheadline)
                            }
                        }
                    }
                    if !editable { Text(model.readOnlyText).font(.subheadline).opacity(0.8) }
                }
                .fixedSize(horizontal: false, vertical: true)
                .frame(maxWidth: .infinity, minHeight: 40, alignment: .leading)
                .padding(.leading, face ? 86 : 8)
                .accessibilityElement(children: .combine)
                if editable {
                    HStack(spacing: 8) {
                        if resume {
                            Button(L("Reprendre")) { model.passwordChange = PasswordChangeRequest(itemId: item.id) }.buttonStyle(CardButton(main: true))
                        } else {
                            if kinds.contains(where: \.changesPassword) {
                                Button(L("Le changer")) { model.passwordChange = PasswordChangeRequest(itemId: item.id) }.buttonStyle(CardButton(main: true))
                            } else if !kinds.allSatisfy({ $0 == .duplicate }) {
                                Button(L("Corriger")) { model.edit(item) }.buttonStyle(CardButton(main: true))
                            }
                            if let only = kinds.first, kinds.count == 1 {
                                Button(L("Ignorer")) { model.setIgnored(item, kind: only.rawValue, true) }.buttonStyle(CardButton())
                            } else {
                                Menu(L("Ignorer")) { ForEach(kinds) { k in Button(k.reason(item, r)) { model.setIgnored(item, kind: k.rawValue, true) } } }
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
                    TotpRow(item: item, field: "totp", label: L("code 2FA"), raw: item.field("totp"))
                } else {
                    FieldRow(item: item, field: f.key, label: f.label, value: item.field(f.key), secret: f.secret, strength: f.key == "password")
                }
            }
            ForEach(0..<passkeys, id: \.self) { PasskeyRow(item: item, index: $0) }
            if !item.field("url").isEmpty { FieldRow(item: item, field: "url", label: L("site web"), value: item.field("url"), isURL: true) }
            ForEach(custom) { c in
                if c.type == "totp" {
                    TotpRow(item: item, field: c.id, label: c.label.isEmpty ? L("code 2FA") : c.label, raw: c.value)
                } else {
                    FieldRow(item: item, field: c.id, label: c.label.isEmpty ? (c.type == "url" ? L("site web") : L("champ")) : c.label, value: c.value,
                             secret: c.isSecret, isURL: c.type == "url")
                }
            }
            if !item.notes.isEmpty {
                VStack(alignment: .leading, spacing: 4) {
                    Text(L("Notes")).font(.footnote.weight(.medium)).foregroundStyle(Theme.label)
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
                Text(L("Pièces jointes")).font(.subheadline.weight(.semibold)).accessibilityAddTraits(.isHeader)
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
                        if editable { Button(L("Supprimer"), systemImage: "trash", role: .destructive) { model.removeAttachment(item, a) } }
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
                        .accessibilityLabel(L("Tag \(t)"))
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
                    Text(L("Modifié le \(Theme.date(item.updated))"))
                    Image(systemName: "chevron.down").font(.caption2.weight(.bold)).rotationEffect(.degrees(open ? 180 : 0))
                }
                .frame(minHeight: 36).contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            if open {
                Text(L("Créé le \(Theme.date(item.created))"))
                if let by = item.json["by"]?.string, !by.isEmpty { Text(L("Modifié par \(by)")) }
                HStack(spacing: 8) {
                    if old > 0 {
                        NavigationLink { PasswordHistoryView(itemId: item.id) } label: { Text(L("Anciens mots de passe (\(old))")) }
                    }
                    if !(item.json["versions"]?.array ?? []).isEmpty { Button(L("Versions")) { model.versionsFor = item } }
                }
                .buttonStyle(SoftPillButton())
            }
        }
        .font(.footnote).foregroundStyle(Theme.quiet)
    }
}

/// Sécurité de connexion d'un identifiant : une carte claire à trois colonnes, mot de passe, code 2FA, clé d'accès. Une étape en
/// place prend sa couleur ; ce que le site permet d'ajouter est un lien.
struct SignInPath: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    let security: SignInSecurity
    let canEdit: Bool
    @Environment(\.openURL) private var openURL

    private struct Step { let label: String; let symbol: String; let on: Bool; let color: Color; let state: String; let spoken: String }

    var body: some View {
        let offer = canEdit ? security.offer(ignored: item.ignored, passkeyFirst: true) : .nothing
        let steps = [
            Step(label: L("Mot de passe"), symbol: "key.fill", on: security.hasPassword, color: Theme.stepPassword, state: security.hasPassword ? L("En place") : L("Aucun"),
                 spoken: security.hasPassword ? L("Mot de passe : enregistré") : L("Mot de passe : aucun")),
            Step(label: L("Code 2FA"), symbol: "clock.fill", on: security.hasTwoFactor, color: Theme.stepTwoFactor,
                 state: security.hasTwoFactor ? L("En place") : security.twoFactorPossible ? L("Possible ici") : L("Aucun"),
                 spoken: security.hasTwoFactor ? L("2FA : activée") : security.twoFactorPossible ? L("2FA : possible sur ce site") : L("2FA : non configurée")),
            Step(label: L("Clé d'accès"), symbol: "person.badge.key.fill", on: security.hasPasskey, color: Theme.stepPasskey,
                 state: security.hasPasskey ? L("En place") : security.passkeyPossible ? L("Possible ici") : L("Aucune"),
                 spoken: security.hasPasskey ? L("Clé d'accès : enregistrée") : security.passkeyPossible ? L("Clé d'accès : possible sur ce site") : L("Clé d'accès : aucune")),
        ]
        VStack(alignment: .leading, spacing: 16) {
            VStack(alignment: .leading, spacing: 3) {
                Text(security.title).font(.body.weight(.semibold))
                Text(offer == .passkey ? L("Ce site accepte les clés d'accès : rien à retenir, rien à voler.") : security.line).font(.subheadline).foregroundStyle(Theme.quiet)
            }
            .fixedSize(horizontal: false, vertical: true)
            .accessibilityElement(children: .combine)
            HStack(alignment: .top, spacing: 12) {
                step(steps[0], action: false)
                step(steps[1], action: offer == .twoFactor)
                step(steps[2], action: offer == .passkey, passkey: true)
            }
            .dynamicTypeSize(...DynamicTypeSize.xxLarge)
        }
        .padding(18)
        .frame(maxWidth: .infinity, alignment: .leading)
        .card()
        .accessibilityElement(children: .contain)
        .accessibilityLabel(L("Sécurité de connexion : \(security.title)"))
    }

    private func openSite() {
        let raw = item.field("url")
        if ChangePasswordPage.canOpen(raw), let url = URL(string: raw.contains("://") ? raw : "https://" + raw) { openURL(url) }
    }

    /// Barre de couleur, icône, nom et état.
    @ViewBuilder
    private func step(_ s: Step, action: Bool, passkey: Bool = false) -> some View {
        let column = VStack(alignment: .leading, spacing: 10) {
            Capsule().fill(s.on ? s.color : Theme.idleBar).frame(height: 4)
            Image(systemName: s.symbol).font(.system(size: 15, weight: .semibold)).foregroundStyle(s.on ? Theme.stepInk : Theme.quiet)
                .frame(width: 36, height: 36)
                .background(RoundedRectangle(cornerRadius: 11, style: .continuous).fill(s.on ? s.color : Color.primary.opacity(0.07)))
            VStack(alignment: .leading, spacing: 1) {
                Text(s.label).font(.footnote.weight(.semibold)).minimumScaleFactor(0.8)
                Text(action ? L("Ajouter") : s.state).font(.footnote.weight(action ? .semibold : .regular)).foregroundStyle(action ? Theme.accent : Theme.quiet).minimumScaleFactor(0.8)
            }
            .lineLimit(1)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .contentShape(Rectangle())

        if action && passkey {
            Button(action: openSite) { column }
                .buttonStyle(.plain)
                .accessibilityLabel(L("Ajouter une clé d'accès"))
                .accessibilityHint(L("Ouvre le site : la clé d'accès se crée dans ses réglages de sécurité."))
                .contextMenu {
                    Button(L("Ouvrir le site"), systemImage: "arrow.up.right") { openSite() }
                    Button(L("Ne plus proposer"), systemImage: "eye.slash") { model.setIgnored(item, kind: "passkey", true) }
                }
        } else if action {
            Button { model.edit(item) } label: { column }
                .buttonStyle(.plain)
                .accessibilityLabel(L("Activer la 2FA"))
                .accessibilityHint(L("Active la 2FA dans les réglages du site, puis ajoute son code dans cet élément."))
                .contextMenu {
                    Button(L("Ajouter le code 2FA"), systemImage: "plus") { model.edit(item) }
                    Button(L("Ne plus proposer"), systemImage: "eye.slash") { model.setIgnored(item, kind: "twofa", true) }
                }
        } else {
            column.accessibilityElement(children: .ignore).accessibilityLabel(s.spoken)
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
                    Text(copied ? L("Copié") : Theme.capitalized(label)).font(.footnote.weight(.medium)).foregroundStyle(copied ? Theme.good : Theme.label)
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

    private var key: String { model.pinKey(item.id, field) }
    private var url: URL? { isURL ? URL(string: value.contains("://") ? value : "https://" + value) : nil }
    private var hidden: Bool { secret && (!revealed || model.hidesSecrets) }

    var body: some View {
        FieldFrame(label: label, copied: model.copied?.key == key) { text } trailing: {
            if strength && hidden { StrengthBadge(password: value) }   // affiché, le mot de passe a besoin de la place
            if secret && !model.hidesSecrets {
                Button(revealed ? L("Masquer") : L("Afficher"), systemImage: revealed ? "eye.slash" : "eye") { withAnimation(.snappy) { revealed.toggle() } }
                    .labelStyle(.iconOnly).foregroundStyle(Theme.quiet).buttonStyle(.plain)
                    .frame(width: 36, height: 44).contentShape(Rectangle())
            }
            if url == nil { CopyHint(key: key) }
        }
        .onTapGesture(perform: act)
        .contextMenu {
            Button(L("Copier"), systemImage: "doc.on.doc", action: copy)
            if let url { Button(L("Ouvrir le site"), systemImage: "safari") { openURL(url) } }
            if !(secret && model.hidesSecrets) {
                Button(L("Afficher en grand"), systemImage: "textformat.size") {
                    model.largeType = .init(label: "\(Theme.capitalized(label)) · \(item.title)", value: value)
                }
            }
            if item.isActive { PinButton(item: item, field: field) }
        }
        .accessibilityAction(named: isURL ? L("Ouvrir le site") : L("Copier"), act)
    }

    @ViewBuilder private var text: some View {
        if hidden {
            Text(String(repeating: "•", count: 8)).font(.system(.body, design: .monospaced).weight(.bold)).kerning(1.2).lineLimit(1)
                .accessibilityLabel(L("Masqué"))
        } else if secret {
            coloredPassword(value).font(.system(.body, design: .monospaced))
        } else {
            Text(value).foregroundStyle(isURL ? Theme.accent : Color.primary).lineLimit(isURL ? 1 : nil)
        }
    }

    private func act() { if let url { openURL(url) } else { copy() } }

    private func copy() { model.copy(value, secret: secret, what: L("\(Theme.capitalized(label)) copié"), mark: key) }
}

private struct PinButton: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    let field: String

    var body: some View {
        let on = model.isPinned(item.id, field)
        Button(on ? L("Retirer de l'accueil") : L("Épingler à l'accueil"), systemImage: on ? "pin.slash" : "pin") { model.togglePin(item.id, field) }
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
            let value = key.created > 0 ? L("Créée le \(Date(timeIntervalSince1970: Double(key.created) / 1000).formatted(date: .long, time: .omitted))") : key.rpId
            // Le nom du site n'est utile que s'il n'est pas celui de la fiche.
            let other = !item.host.isEmpty && !item.host.lowercased().hasSuffix(key.rpId.lowercased())
            let editable = item.deletedAt == nil && model.canEdit(item)
            FieldFrame(label: L("clé d'accès")) {
                Text(other ? "\(value) · \(key.rpId)" : value)
            } trailing: {
                if editable {
                    Menu {
                        Button(L("Supprimer la clé d'accès…"), systemImage: "trash", role: .destructive) { confirm = true }
                    } label: { Image(systemName: "person.badge.key.fill").foregroundStyle(Theme.passkeyInk).frame(width: 44, height: 44).contentShape(Rectangle()) }
                        .accessibilityLabel(L("Options de la clé d'accès"))
                } else {
                    Image(systemName: "person.badge.key.fill").foregroundStyle(Theme.passkeyInk).frame(width: 40).accessibilityHidden(true)
                }
            }
            .background(Theme.passkeyGlow.padding(.leading, -16).padding(.trailing, -10))
            .confirmationDialog(L("Supprimer la clé d'accès ?"), isPresented: $confirm, titleVisibility: .visible) {
                Button(L("Supprimer"), role: .destructive, action: remove)
            } message: { Text(L("Tu ne pourras plus te connecter à \(key.rpId) avec cette clé. Retire-la aussi dans les réglages du site.")) }
        }
    }

    private func remove() {
        var copy = item
        var list = copy.json["passkeys"]?.array ?? []
        guard list.indices.contains(index) else { return }
        list.remove(at: index)
        copy.json["passkeys"] = .array(list)
        model.perform(L("Clé d'accès supprimée")) { try $0.upsert(copy) }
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
            FieldFrame(label: label, copied: model.copied?.key == key) {
                if let r {
                    Text(model.hidesSecrets ? "••• •••" : Theme.spaced(r.code)).font(.title3.weight(.semibold)).monospacedDigit().tracking(0.6)
                        .modifier(RollingDigits(value: r.code))
                } else {
                    Text(L("Clé 2FA illisible")).foregroundStyle(Theme.alert)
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
                    .frame(width: 30, height: 30)
                    .accessibilityElement(children: .ignore)
                    .accessibilityLabel(L("\(r.secondsLeft) secondes restantes"))
                    CopyHint(key: key)
                }
            }
            .onTapGesture { copy() }
        }
        .contextMenu {
            Button(L("Copier"), systemImage: "doc.on.doc", action: copy)
            if !model.hidesSecrets, let now = try? Totp.code(raw) {
                Button(L("Afficher en grand"), systemImage: "textformat.size") { model.largeType = .init(label: L("Code 2FA") + " · " + item.title, value: now.code) }
            }
            if item.isActive { PinButton(item: item, field: field) }
        }
        .accessibilityAction(named: L("Copier"), copy)
    }

    private var key: String { model.pinKey(item.id, field) }
    private func copy() { if let now = try? Totp.code(raw) { model.copy(now.code, secret: true, what: L("Code copié"), mark: key) } }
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
                    ContentUnavailableView(L("Masqué : ton écran est partagé"), systemImage: "eye.slash")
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
            .toolbar { ToolbarItem(placement: .confirmationAction) { Button(L("OK"), role: .close) { dismiss() } } }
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
                    Button { model.copy(value, secret: true, what: L("Ancien mot de passe copié")) } label: {
                        VStack(alignment: .leading, spacing: 3) {
                            Group {
                                if revealed.contains(i) && !model.hidesSecrets { coloredPassword(value) } else { Text(String(repeating: "•", count: 12)) }
                            }
                            .font(.system(.body, design: .monospaced))
                            .foregroundStyle(.primary)
                            Text(L("Remplacé le \(Theme.date(when))")).font(.caption).foregroundStyle(Theme.quiet)
                        }
                    }
                    .listRowBackground(Theme.tile)
                    .swipeActions {
                        if !model.hidesSecrets {
                            Button(revealed.contains(i) ? L("Masquer") : L("Afficher"), systemImage: revealed.contains(i) ? "eye.slash" : "eye") {
                                if revealed.contains(i) { revealed.remove(i) } else { revealed.insert(i) }
                            }
                            .tint(.gray)
                        }
                    }
                }
            } footer: {
                Text(L("Un toucher copie. Balaie vers la gauche pour afficher. asukey garde les 20 derniers mots de passe de chaque élément."))
            }
        }
        .scrollContentBackground(.hidden)
        .background(Theme.page)
        .navigationTitle(L("Anciens mots de passe"))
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
                        .accessibilityLabel(L("Code QR du réseau \(item.field("ssid"))"))
                }
                Text(item.field("ssid")).font(.title2.weight(.bold))
                Text(L("Vise ce code avec l'appareil photo d'un téléphone pour rejoindre le réseau."))
                    .font(.callout).foregroundStyle(Theme.quiet).multilineTextAlignment(.center)
            }
            .padding(24)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background(Theme.page)
            .navigationTitle(L("Wi-Fi"))
            .navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .confirmationAction) { Button(L("OK"), role: .close) { dismiss() } } }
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
