import CoffreKit
import CoreImage.CIFilterBuiltins
import PhotosUI
import QuickLook
import SwiftUI
import UIKit
import UniformTypeIdentifiers

/// Fiche d'un élément : profil et coffre en haut (le coffre se change d'un toucher), logo et titre,
/// chaque champ dans sa propre carte — libellé coloré au-dessus de la valeur, un toucher copie, ⋯ ouvre les actions
/// (copier, afficher, afficher en grand, épingler à l'accueil) —, sites web, remarques, tags, dernière modification.
/// « Modifier », partager et ⋯ en haut à droite.
struct ItemDetailView: View {
    @EnvironmentObject var model: AppModel
    let itemId: String
    @State private var showDates = false
    @State private var preview: URL?
    @State private var opening: String?
    @State private var pickFile = false
    @State private var pickedPhoto: PhotosPickerItem?
    @State private var showPhotoPicker = false
    @State private var wifiQR = false
    @Environment(\.openURL) private var openURL

    var body: some View {
        if let item = model.item(itemId) {
            content(item)
                .onAppear { model.viewed(item) }
        } else {
            ContentUnavailableView("Élément introuvable", systemImage: "questionmark.square.dashed",
                                   description: Text("Il a peut-être été supprimé sur un autre appareil."))
        }
    }

    private func content(_ item: Item) -> some View {
        let main = item.category.fields.filter { !item.field($0.key).isEmpty && $0.key != "url" }
        let custom = item.custom.filter { !$0.value.isEmpty }
        let urls = custom.filter { $0.type == "url" }
        let otherCustom = custom.filter { $0.type != "url" }
        let passkeys = item.json["passkeys"]?.array ?? []
        return List {
            Section {
                VStack(alignment: .leading, spacing: 18) {
                    ownerRow(item)
                    HStack(spacing: 18) {
                        ItemIcon(item: item, size: 64)
                        VStack(alignment: .leading, spacing: 4) {
                            Text(item.title).font(.title2.weight(.bold)).textSelection(.enabled).lineLimit(3)
                            status(item)
                        }
                    }
                }
                .listRowBackground(Color.clear)
                .listRowInsets(EdgeInsets(top: 0, leading: 6, bottom: 4, trailing: 6))
            }

            if !main.isEmpty || !passkeys.isEmpty {
                ForEach(Array(main.enumerated()), id: \.offset) { _, f in
                    Section {
                        if f.key == "totp" {
                            TotpRow(item: item, field: "totp", label: "code 2FA", raw: item.field("totp"))
                        } else {
                            FieldRow(item: item, field: f.key, label: f.label, value: item.field(f.key), secret: f.secret,
                                     isURL: false, strength: f.key == "password")
                        }
                    }
                    if f.key == "username" || (f.key == "email" && item.field("username").isEmpty) {
                        ForEach(Array(passkeys.enumerated()), id: \.offset) { _, pk in
                            Section { PasskeyRow(passkey: pk) }
                        }
                    }
                }
                if item.field("username").isEmpty && item.field("email").isEmpty {
                    ForEach(Array(passkeys.enumerated()), id: \.offset) { _, pk in
                        Section { PasskeyRow(passkey: pk) }
                    }
                }
            }

            if !item.field("url").isEmpty || !urls.isEmpty {
                if !item.field("url").isEmpty {
                    Section {
                        FieldRow(item: item, field: "url", label: "site web", value: item.field("url"), secret: false, isURL: true, strength: false)
                    }
                }
                ForEach(urls) { c in
                    Section {
                        FieldRow(item: item, field: c.id, label: c.label.isEmpty ? "site web" : c.label, value: c.value, secret: false, isURL: true, strength: false)
                    }
                }
            }

            if !otherCustom.isEmpty {
                ForEach(otherCustom) { c in
                    Section {
                        if c.type == "totp" {
                            TotpRow(item: item, field: c.id, label: c.label.isEmpty ? "code 2FA" : c.label, raw: c.value)
                        } else {
                            FieldRow(item: item, field: c.id, label: c.label.isEmpty ? "champ" : c.label, value: c.value,
                                     secret: c.isSecret, isURL: false, strength: false)
                        }
                    }
                }
            }

            if !item.notes.isEmpty {
                Section {
                    VStack(alignment: .leading, spacing: 4) {
                        Text("remarques").font(.subheadline).foregroundStyle(Theme.label)
                        Text(item.notes).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                    }
                    .padding(.vertical, 4)
                }
            }

            // Sécurité de connexion (« Parcours », Windows 0.4.1) : mot de passe, 2FA, clé d'accès.
            if let sec = SignInSecurity(item) {
                Section {
                    SignInPath(item: item, security: sec, canEdit: model.canEdit(item) && item.deletedAt == nil)
                }
            }

            alertsSection(item)

            if item.category == .wifi && !item.field("ssid").isEmpty {
                Section {
                    Button { wifiQR = true } label: { Label("Partager le Wi-Fi par code QR", systemImage: "qrcode") }
                        .disabled(model.hidesSecrets)
                } footer: {
                    if model.hidesSecrets { Text("Masqué en mode présentation : le code contient le mot de passe.") }
                }
            }

            attachmentsSection(item)

            if !(item.json["history"]?.array ?? []).isEmpty {
                Section {
                    NavigationLink {
                        PasswordHistoryView(itemId: item.id)
                    } label: {
                        Label("Anciens mots de passe (\(item.json["history"]?.array?.count ?? 0))", systemImage: "clock.arrow.circlepath")
                    }
                }
            }

            if !item.tags.isEmpty {
                Section {
                    ScrollView(.horizontal, showsIndicators: false) {
                        HStack(spacing: 8) {
                            ForEach(item.tags, id: \.self) { t in
                                NavigationLink(value: Route.filter(.tag(t))) {
                                    Label(t, systemImage: "tag.fill")
                                        .font(.subheadline)
                                        .padding(.horizontal, 10)
                                        .padding(.vertical, 6)
                                        .background(Theme.pastel(t).opacity(0.22), in: .capsule)
                                }
                                .buttonStyle(.plain)
                            }
                        }
                        .padding(.vertical, 2)
                    }
                    .listRowBackground(Color.clear)
                    .listRowInsets(EdgeInsets(top: 4, leading: 6, bottom: 4, trailing: 6))
                }
            }

            Section {
                VStack(alignment: .leading, spacing: 8) {
                    Button { withAnimation(.snappy) { showDates.toggle() } } label: {
                        HStack(alignment: .top, spacing: 8) {
                            Image(systemName: showDates ? "chevron.down" : "chevron.right")
                                .font(.footnote.weight(.semibold))
                                .foregroundStyle(.secondary)
                                .padding(.top, 3)
                            Text("Dernière modification \(Theme.longDate(item.updated))")
                                .font(.subheadline)
                                .foregroundStyle(.primary)
                                .multilineTextAlignment(.leading)
                                .fixedSize(horizontal: false, vertical: true)
                            Spacer(minLength: 0)
                        }
                    }
                    .buttonStyle(.plain)
                    if showDates {
                        VStack(alignment: .leading, spacing: 6) {
                            Text("Créé le \(Theme.longDate(item.created))")
                            if let by = item.json["by"]?.string, !by.isEmpty { Text("Modifié par \(by)") }
                            if !(item.json["versions"]?.array ?? []).isEmpty {
                                Button("Historique des versions…") { model.versionsFor = item }
                                    .foregroundStyle(Theme.accent)
                            }
                        }
                        .font(.subheadline).foregroundStyle(.secondary)
                        .padding(.leading, 22)
                    }
                }
                .listRowBackground(Color.clear)
            }
        }
        .listSectionSpacing(10)
        .navigationBarTitleDisplayMode(.inline)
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
        .toolbar {
            if item.deletedAt == nil && model.canEdit(item) {
                ToolbarItem(placement: .topBarTrailing) {
                    Button("Modifier", systemImage: "pencil") { model.edit(item) }
                        .accessibilityLabel("Modifier")
                }
                ToolbarSpacer(.fixed, placement: .topBarTrailing)
            }
            ToolbarItem(placement: .topBarTrailing) {
                ShareLink(item: shareText(item)) { Image(systemName: "square.and.arrow.up") }
                    .accessibilityLabel("Partager")
            }
            ToolbarSpacer(.fixed, placement: .topBarTrailing)
            ToolbarItem(placement: .topBarTrailing) {
                Menu("Plus d'actions", systemImage: "ellipsis") { ItemMenu(item: item) }
            }
        }
    }

    /// Partage le titre et le site, jamais le mot de passe.
    private func shareText(_ item: Item) -> String {
        let url = item.field("url")
        return url.isEmpty ? item.title : "\(item.title)\n\(url)"
    }

    /// « Profil | Coffre ⌄ » : le coffre se change d'un toucher.
    private func ownerRow(_ item: Item) -> some View {
        HStack(spacing: 10) {
            Avatar(name: model.vault?.profileName ?? "", photo: model.vault?.profilePhoto, size: 24)
            Text((model.vault?.profileName).flatMap { $0.isEmpty ? nil : $0 } ?? "Moi").lineLimit(1)
            Divider().frame(height: 22)
            if let ref = model.vaultRef(item.vaultId) {
                let dest = model.canEdit(item) && item.deletedAt == nil ? model.destinations(for: item) : []
                Menu {
                    Section("Déplacer vers") {
                        ForEach(dest) { d in
                            Button(d.name, systemImage: Theme.vaultSymbol(d)) { model.move(item, to: d.id) }
                        }
                    }
                } label: {
                    HStack(spacing: 8) {
                        VaultIcon(ref: ref, size: 24)
                        Text(ref.name).foregroundStyle(.primary).lineLimit(1)
                        if !dest.isEmpty { Image(systemName: "chevron.down").font(.caption.weight(.bold)).foregroundStyle(.secondary) }
                    }
                }
                .disabled(dest.isEmpty)
            }
        }
        .font(.body)
    }

    @ViewBuilder
    private func status(_ item: Item) -> some View {
        if item.deletedAt != nil {
            Label("Dans la corbeille", systemImage: "trash").font(.caption.weight(.medium)).foregroundStyle(.red)
        } else if item.archived {
            Label("Archivé", systemImage: "archivebox").font(.caption.weight(.medium)).foregroundStyle(.secondary)
        } else if model.offline {
            Label("Hors ligne · lecture seule", systemImage: "icloud.slash").font(.caption.weight(.medium)).foregroundStyle(.orange)
        } else if !model.canEdit(item) {
            Label("Lecture seule", systemImage: "lock").font(.caption.weight(.medium)).foregroundStyle(.secondary)
        } else if item.fav {
            Label("Favori", systemImage: "star.fill").font(.caption.weight(.medium)).foregroundStyle(.orange)
        }
    }
}

/// Sécurité de connexion d'un identifiant (« Parcours », Windows 0.4.1, comme sur Mac) : le niveau et sa phrase,
/// puis trois étapes reliées (mot de passe, 2FA, clé d'accès). Une étape configurée prend sa couleur (mot de passe
/// orange, 2FA jaune, clé d'accès vert) avec une coche ; une étape absente reste un cercle en pointillé gris.
/// L'étape à ajouter, s'il y en a une, est un cercle en pointillé bleu avec un « + » : un toucher ouvre l'éditeur,
/// un appui long propose « Ne plus proposer ». Rien à faire au niveau maximal.
struct SignInPath: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    let security: SignInSecurity
    let canEdit: Bool

    private struct Step { let label: String; let on: Bool; let color: Color; let state: String }

    var body: some View {
        let offer = canEdit ? security.offer(ignored: item.ignored) : .nothing
        let steps = [
            Step(label: "Mot de passe", on: security.hasPassword, color: Theme.stepPassword,
                 state: security.hasPassword ? "Mot de passe enregistré" : "Pas de mot de passe"),
            Step(label: "2FA", on: security.hasTwoFactor, color: Theme.stepTwoFactor,
                 state: security.hasTwoFactor ? "2FA activée" : offer == .twoFactor ? "2FA possible sur ce site" : "2FA non configurée"),
            Step(label: "Clé d'accès", on: security.hasPasskey, color: Theme.stepPasskey,
                 state: security.hasPasskey ? "Clé d'accès enregistrée" : "Pas de clé d'accès"),
        ]
        VStack(alignment: .leading, spacing: 14) {
            VStack(alignment: .leading, spacing: 2) {
                Text(security.title).font(.headline)
                Text(offer == .twoFactor ? "Ce site propose un code à usage unique : ajoute-le pour renforcer la connexion." : security.line)
                    .font(.subheadline).foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            }
            .accessibilityElement(children: .combine)
            HStack(alignment: .top, spacing: 0) {
                stepView(steps[0], action: false)
                link(steps, 1)
                stepView(steps[1], action: offer == .twoFactor)
                link(steps, 2)
                stepView(steps[2], action: false)
            }
        }
        .padding(.vertical, 6)
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Sécurité de connexion : \(security.title)")
    }

    @ViewBuilder
    private func stepView(_ s: Step, action: Bool) -> some View {
        let column = VStack(spacing: 6) {
            ZStack {
                if s.on {
                    Circle().fill(s.color.opacity(0.16))
                    Image(systemName: "checkmark").font(.system(size: 14, weight: .bold)).foregroundStyle(s.color)
                } else {
                    Circle().strokeBorder(action ? Theme.accent : Color.secondary.opacity(0.45), style: StrokeStyle(lineWidth: 1.5, dash: [3, 3]))
                    if action { Image(systemName: "plus").font(.system(size: 14, weight: .bold)).foregroundStyle(Theme.accent) }
                }
            }
            .frame(width: 34, height: 34)
            Text(s.label).font(.caption.weight(s.on || action ? .semibold : .regular))
                .foregroundStyle(s.on ? Color.primary : action ? Theme.accent : Color.secondary)
                .lineLimit(1).minimumScaleFactor(0.8)
        }
        .frame(width: 84)

        if action {
            Button { model.edit(item) } label: { column.contentShape(Rectangle()) }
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

    /// Trait entre deux étapes : coloré quand l'étape de droite est configurée, en dégradé si celle de gauche l'est aussi.
    private func link(_ steps: [Step], _ right: Int) -> some View {
        let r = steps[right], l = steps[right - 1]
        let fill: AnyShapeStyle = r.on
            ? AnyShapeStyle(LinearGradient(colors: [l.on ? l.color : r.color, r.color], startPoint: .leading, endPoint: .trailing))
            : AnyShapeStyle(Color.secondary.opacity(0.25))
        return Capsule().fill(fill).frame(height: 2).frame(maxWidth: .infinity).padding(.top, 16).padding(.horizontal, -22)
            .accessibilityHidden(true)
    }
}

/// Bouton ⋯ d'un champ : icône système, cible d'au moins 44 pt, sans fond qui concurrence le verre.
struct FieldMenuLabel: View {
    var body: some View {
        Image(systemName: "ellipsis")
            .font(.body.weight(.semibold))
            .foregroundStyle(.secondary)
            .frame(width: 44, height: 44)
            .contentShape(Rectangle())
    }
}

/// Ligne d'un champ : libellé coloré au-dessus de la valeur. Un toucher sur la valeur copie ; ⋯ ouvre les actions.
struct FieldRow: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.openURL) private var openURL
    let item: Item
    let field: String
    let label: String
    let value: String
    let secret: Bool
    let isURL: Bool
    let strength: Bool
    @State private var revealed = false
    /// « Copié » à la place du libellé pendant 1,5 s, comme la fiche Windows 0.3.0.
    @State private var copied = false

    private var url: URL? { isURL ? URL(string: value.contains("://") ? value : "https://" + value) : nil }

    var body: some View {
        HStack(alignment: .center, spacing: 10) {
            HStack {
                VStack(alignment: .leading, spacing: 3) {
                    Group {
                        if copied { Label("Copié", systemImage: "checkmark").foregroundStyle(.green) }
                        else { Text(label).foregroundStyle(Theme.label) }
                    }
                    .font(.subheadline)
                    .contentTransition(.opacity)
                    valueView
                }
                Spacer(minLength: 4)
            }
            .contentShape(Rectangle())
            .onTapGesture { if isURL, let url { openURL(url) } else { copy() } }

            if strength && !value.isEmpty {
                let bits = Strength.evaluate(value).bits
                let bucket = Theme.bucket(bits)
                let tint = Theme.bucketTint(bucket)
                Text(Theme.bucketLabels[bucket])
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(tint)
                Circle().fill(tint).frame(width: 11, height: 11)
                    .accessibilityLabel("Robustesse : \(Theme.bucketLabels[bucket]), \(bits) bits")
                Divider().frame(height: 28)
            }
            Menu {
                Button("Copier", systemImage: "doc.on.doc") { copy() }
                if secret && !model.hidesSecrets {
                    Button(revealed ? "Masquer" : "Afficher", systemImage: revealed ? "eye.slash" : "eye") { withAnimation(.snappy) { revealed.toggle() } }
                }
                if !(secret && model.hidesSecrets) {
                    Button("Afficher en grand", systemImage: "textformat.size") {
                        model.largeType = .init(label: "\(Theme.capitalized(label)) · \(item.title)", value: value)
                    }
                }
                if let url { Button("Ouvrir le site", systemImage: "safari") { openURL(url) } }
                if item.isActive {
                    Divider()
                    Button(model.isPinned(item.id, field) ? "Retirer de l'accueil" : "Épingler à l'accueil",
                           systemImage: model.isPinned(item.id, field) ? "pin.slash" : "pin") { model.togglePin(item.id, field) }
                }
            } label: { FieldMenuLabel() }
            .accessibilityLabel("Actions pour \(label)")
        }
        .padding(.vertical, 4)
        .accessibilityAction(named: isURL ? "Ouvrir le site" : "Copier") { if isURL, let url { openURL(url) } else { copy() } }
    }

    @ViewBuilder private var valueView: some View {
        if secret && (!revealed || model.hidesSecrets) {
            Text(String(repeating: "•", count: min(max(value.count, 8), 12)))
                .font(.system(.body, design: .monospaced).weight(.bold))
                .kerning(1.2)
                .lineLimit(1)
                .minimumScaleFactor(0.6)
        } else if secret {
            coloredPassword(value).font(.system(.body, design: .monospaced)).textSelection(.enabled)
        } else if isURL {
            urlText(value).lineLimit(1).truncationMode(.tail)
        } else {
            Text(value).font(.body).textSelection(.enabled)
        }
    }

    /// Adresse avec le nom du site en bleu, le reste en gris.
    private func urlText(_ s: String) -> Text {
        let full = s.contains("://") ? s : "https://" + s
        guard let comps = URLComponents(string: full), let host = comps.host, let r = full.range(of: host) else { return Text(s) }
        let before = String(full[..<r.lowerBound]), after = String(full[r.upperBound...])
        return Text("\(Text(before).foregroundStyle(.secondary))\(Text(host).foregroundStyle(Theme.accent))\(Text(after).foregroundStyle(.secondary))")
    }

    private func copy() {
        model.copy(value, secret: secret, what: "\(Theme.capitalized(label)) copié")
        withAnimation(.snappy) { copied = true }
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) { withAnimation(.snappy) { copied = false } }
    }
}

/// Passkey enregistrée pour cet identifiant (utilisée par le remplissage, version payante).
struct PasskeyRow: View {
    let passkey: JSON
    var body: some View {
        HStack {
            VStack(alignment: .leading, spacing: 3) {
                Text("passkey").font(.subheadline).foregroundStyle(Theme.label)
                let created = passkey["created"]?.int64 ?? 0
                Text(created > 0 ? "créée le \(Date(timeIntervalSince1970: Double(created) / 1000).formatted(date: .abbreviated, time: .omitted))" : (passkey["rpId"]?.string ?? ""))
                    .foregroundStyle(.secondary)
            }
            Spacer()
            Image(systemName: "person.badge.key.fill").font(.title3).foregroundStyle(Theme.label)
        }
        .padding(.vertical, 4)
        .listRowBackground(LinearGradient(colors: [Color(.secondarySystemGroupedBackground), Theme.purple.opacity(0.14)], startPoint: .leading, endPoint: .trailing))
        .accessibilityElement(children: .combine)
    }
}

/// Code 2FA qui se renouvelle, avec le temps restant (anneau).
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
            HStack(spacing: 10) {
                HStack {
                    VStack(alignment: .leading, spacing: 3) {
                        Text(label).font(.subheadline).foregroundStyle(Theme.label)
                        if let r {
                            Text(model.hidesSecrets ? "••• •••" : Theme.spaced(r.code)).font(.system(.title3, design: .monospaced).weight(.semibold))
                                .contentTransition(.numericText())
                        } else {
                            Text("Clé 2FA illisible").foregroundStyle(.red)
                        }
                    }
                    Spacer()
                    if let r {
                        ZStack {
                            Circle().stroke(Color.secondary.opacity(0.2), lineWidth: 3)
                            Circle().trim(from: 0, to: CGFloat(r.secondsLeft) / CGFloat(period))
                                .stroke(r.secondsLeft <= 5 ? Color.red : Theme.accent, style: StrokeStyle(lineWidth: 3, lineCap: .round))
                                .rotationEffect(.degrees(-90))
                                .animation(.linear(duration: 1), value: r.secondsLeft)
                            Text("\(r.secondsLeft)").font(.caption2.monospacedDigit())
                        }
                        .frame(width: 30, height: 30)
                        .accessibilityLabel("\(r.secondsLeft) secondes restantes")
                    }
                }
                .contentShape(Rectangle())
                .onTapGesture { if let r { model.copy(r.code, secret: true, what: "Code copié") } }
                Menu {
                    if let r {
                        Button("Copier", systemImage: "doc.on.doc") { model.copy(r.code, secret: true, what: "Code copié") }
                        if !model.hidesSecrets {
                            Button("Afficher en grand", systemImage: "textformat.size") {
                                model.largeType = .init(label: "Code 2FA · \(item.title)", value: r.code)
                            }
                        }
                    }
                    if item.isActive {
                        Button(model.isPinned(item.id, field) ? "Retirer de l'accueil" : "Épingler à l'accueil",
                               systemImage: model.isPinned(item.id, field) ? "pin.slash" : "pin") { model.togglePin(item.id, field) }
                    }
                } label: { FieldMenuLabel() }
                .accessibilityLabel("Actions pour \(label)")
            }
            .padding(.vertical, 4)
        }
    }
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
                    ContentUnavailableView("Masqué en mode présentation", systemImage: "eye.slash")
                        .padding(.top, 80)
                }
                LazyVGrid(columns: [GridItem(.adaptive(minimum: 52), spacing: 8)], spacing: 10) {
                    ForEach(Array(chars.enumerated()), id: \.offset) { i, ch in
                        VStack(spacing: 4) {
                            Text(String(ch))
                                .font(.system(size: 34, weight: .semibold, design: .monospaced))
                                .foregroundStyle(color(ch))
                                .frame(maxWidth: .infinity, minHeight: 44)
                            Text("\(i + 1)").font(.caption2.monospacedDigit()).foregroundStyle(.secondary)
                        }
                        .padding(.vertical, 6)
                        .background(Color(.secondarySystemGroupedBackground), in: .rect(cornerRadius: 12))
                        .accessibilityElement(children: .combine)
                    }
                }
                .padding(18)
            }
            .background(Color(.systemGroupedBackground))
            .navigationTitle(value.label)
            .navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .confirmationAction) { Button("OK", role: .close) { dismiss() } } }
        }
        .onDisappear { model.largeType = nil }
    }

    private func color(_ ch: Character) -> Color {
        if ch.isASCII && ch.isNumber { return Theme.accent }
        if !ch.isLetter && !ch.isNumber { return .red }
        return .primary
    }
}


// MARK: 0.3.0 : alertes, pièces jointes, anciens mots de passe, Wi-Fi

extension ItemDetailView {
    /// Alertes de la Sentinelle pour cet élément, avec « Changer le mot de passe » (pas à pas).
    @ViewBuilder
    func alertsSection(_ item: Item) -> some View {
        let r = model.sentinel
        // La 2FA et la clé d'accès disponibles sont dans le Parcours de connexion : pas de deuxième encadré ici.
        let kinds = SentinelView.Kind.allCases.filter { k in k != .twofa && k != .passkey && k.items(r).contains { $0.id == item.id } }
        // Changement commencé : la fiche garde l'ancien mot de passe, on propose de finir.
        if item.pendingPassword != nil && item.deletedAt == nil && model.canEdit(item) {
            Section {
                VStack(alignment: .leading, spacing: 8) {
                    Text("Changement de mot de passe commencé. Cette fiche garde l'ancien jusqu'à ta confirmation.").font(.subheadline)
                    Button("Reprendre") { model.passwordChange = PasswordChangeRequest(itemId: item.id) }
                        .font(.subheadline.weight(.semibold)).buttonStyle(.borderless)
                }
                .padding(.vertical, 2)
            }
            .listRowBackground(Theme.accent.opacity(0.10))
        }
        if !kinds.isEmpty && item.deletedAt == nil {
            Section {
                ForEach(kinds, id: \.self) { k in
                    HStack(alignment: .top, spacing: 12) {
                        Image(systemName: k.symbol).foregroundStyle(k.color).font(.title3).frame(width: 28)
                        VStack(alignment: .leading, spacing: 3) {
                            Text(k.title).font(.subheadline.weight(.semibold))
                            if k == .expiring, let d = Sentinel.expiry(of: item) {
                                Text(d < Date() ? "Expiré depuis le \(d.formatted(date: .long, time: .omitted))" : "Expire le \(d.formatted(date: .long, time: .omitted))")
                                    .font(.caption).foregroundStyle(.secondary)
                            }
                            HStack(spacing: 16) {
                                if k.needsNewPassword && item.pendingPassword == nil && model.canEdit(item) {
                                    Button("Changer le mot de passe") { model.passwordChange = PasswordChangeRequest(itemId: item.id) }
                                }
                                if model.canEdit(item) {
                                    Button("Ignorer") { model.setIgnored(item, kind: k.ignoreKey, true) }.foregroundStyle(.secondary)
                                }
                            }
                            .font(.caption.weight(.semibold))
                            .buttonStyle(.borderless)
                            .padding(.top, 2)
                        }
                    }
                    .padding(.vertical, 2)
                }
            }
            .listRowBackground(Color.orange.opacity(0.08))
        }
    }

    @ViewBuilder
    func attachmentsSection(_ item: Item) -> some View {
        let list = item.attachments
        let editable = item.deletedAt == nil && model.canEdit(item)
        if !list.isEmpty || editable {
            Section {
                ForEach(list) { a in
                    Button {
                        guard opening == nil else { return }
                        opening = a.id
                        Task { preview = await model.openAttachment(item, a); opening = nil }
                    } label: {
                        HStack(spacing: 12) {
                            Image(systemName: AttachmentIcon.symbol(a.mime, a.name)).font(.title3).foregroundStyle(Theme.accent).frame(width: 30)
                            VStack(alignment: .leading, spacing: 2) {
                                Text(a.name).foregroundStyle(.primary).lineLimit(1).truncationMode(.middle)
                                Text(ByteCountFormatter.string(fromByteCount: Int64(a.size), countStyle: .file)).font(.caption).foregroundStyle(.secondary)
                            }
                            Spacer()
                            if opening == a.id { ProgressView() }
                        }
                    }
                    .swipeActions {
                        if editable {
                            Button("Supprimer", systemImage: "trash", role: .destructive) { model.removeAttachment(item, a) }
                        }
                    }
                }
                if editable {
                    Menu {
                        Button("Depuis Fichiers…", systemImage: "folder") { pickFile = true }
                        Button("Depuis Photos…", systemImage: "photo") { showPhotoPicker = true }
                    } label: {
                        Label("Ajouter une pièce jointe", systemImage: "paperclip")
                    }
                }
            } header: {
                if !list.isEmpty { Text("Pièces jointes") }
            } footer: {
                if editable && list.isEmpty { Text("Fichiers chiffrés dans le coffre, 50 Mo au plus : copie de passeport, contrat, facture…") }
            }
        }
    }
}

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
                            Text("Remplacé le \(Theme.date(when))").font(.caption).foregroundStyle(.secondary)
                        }
                    }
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
                    .font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.center)
            }
            .padding(24)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background(Color(.systemGroupedBackground))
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
