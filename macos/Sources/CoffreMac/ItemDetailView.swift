import AppKit
import CoffreKit
import SwiftUI

/// Fiche d'un élément, sans encadré : en-tête, champs, notes, sécurité de connexion, puis ce qui existe seulement (pièces
/// jointes, membres d'un coffre partagé) et la dernière modification. Les actions sont dans la barre au-dessus (DetailBar).
struct ItemDetailView: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    @State private var narrow = false

    var body: some View {
        let canEdit = model.vault?.canEdit(item.vaultId) ?? false
        let live = item.deletedAt == nil
        ScrollView {
            VStack(alignment: .leading, spacing: 24) {
                header(canEdit)
                if !live { Text("Cet élément est dans la corbeille.").font(.system(size: 14)).foregroundStyle(.secondary) } else { passwordNotice(canEdit) }
                VStack(alignment: .leading, spacing: 0) {
                    fields
                    if !item.notes.isEmpty { notes }
                }
                if let sec = SignInSecurity(item) {
                    Rectangle().fill(Theme.hairline).frame(height: 1)
                    SignInPath(item: item, security: sec, canEdit: canEdit && live)
                }
                attachments(canEdit && live)
                access
                ModifiedFooter(item: item)
            }
            .padding(.horizontal, narrow ? 24 : 40).padding(.top, 10).padding(.bottom, 92) // 92 : la fin de la fiche passe au-dessus de Suki
            .frame(maxWidth: 580, alignment: .leading)
            .frame(maxWidth: .infinity)
        }
        .background(GeometryReader { g in
            Color.clear.onAppear { narrow = g.size.width < 480 }.onChange(of: g.size.width) { narrow = $0 < 480 }
        })
    }

    // MARK: En-tête

    /// Grande tuile, titre, puis le coffre (cliquable pour déplacer) et les tags.
    private func header(_ canEdit: Bool) -> some View {
        HStack(alignment: .center, spacing: 20) {
            ItemIcon(item: item, size: 68)
            VStack(alignment: .leading, spacing: 6) {
                Text(item.title.isEmpty ? item.category.label : item.title)
                    .font(.system(size: 28, weight: .semibold)).textSelection(.enabled).lineLimit(2)
                FlowLayout(spacing: 12, lineSpacing: 4) {
                    vaultMenu(canEdit)
                    ForEach(item.tags, id: \.self) { t in
                        Button { model.go(.tag(t)) } label: { Text("#\(t)").font(.system(size: 14)).foregroundStyle(.secondary).lineLimit(1) }
                            .buttonStyle(.plain).help("Voir les éléments avec le tag « \(t) »")
                    }
                }
            }
            Spacer(minLength: 0)
        }
    }

    @ViewBuilder
    private func vaultMenu(_ canEdit: Bool) -> some View {
        if let v = model.vault, let ref = v.vaults.first(where: { $0.id == item.vaultId }) {
            let others = v.vaults.filter { v.canEdit($0.id) && $0.id != ref.id }
            let movable = canEdit && item.deletedAt == nil && !others.isEmpty
            Menu {
                Section("Déplacer vers") {
                    ForEach(others) { other in
                        Button(other.name, systemImage: Theme.vaultSymbol(other)) { model.move(item, to: other.id) }
                    }
                }
            } label: {
                HStack(spacing: 7) {
                    VaultPill(ref: ref, height: 16)
                    Text(ref.name).font(.system(size: 14)).foregroundStyle(.secondary).lineLimit(1)
                    if movable { Image(systemName: "chevron.down").font(.system(size: 8, weight: .bold)).foregroundStyle(.secondary) }
                    if !canEdit { Image(systemName: "lock").font(.system(size: 9, weight: .semibold)).foregroundStyle(.secondary) }
                }
                .contentShape(Rectangle())
            }
            .menuStyle(.button).buttonStyle(.plain).menuIndicator(.hidden)
            .fixedSize(horizontal: false, vertical: true)
            .modifier(Capped(220))
            .allowsHitTesting(movable)
            .help(movable ? "Déplacer dans un autre coffre" : canEdit ? "Coffre de l'élément" : "Coffre partagé en lecture seule pour toi")
            .accessibilityLabel("Coffre : \(ref.name)")
        }
    }

    /// Changement commencé, ou raison de l'alerte et l'action. Quand Suki propose déjà « Le changer », le bouton n'est pas répété.
    @ViewBuilder
    private func passwordNotice(_ canEdit: Bool) -> some View {
        let started = item.pendingPassword != nil
        if started || model.alertIds.contains(item.id) {
            HStack(alignment: .firstTextBaseline, spacing: 12) {
                Text(started ? "Changement de mot de passe commencé. Cette fiche garde l'ancien jusqu'à ta confirmation." : reasons)
                    .foregroundStyle(started ? Color.secondary : Theme.alert).fixedSize(horizontal: false, vertical: true)
                Spacer(minLength: 0)
                if canEdit && !model.sukiSpeaks(for: item) {
                    Button(started ? "Reprendre" : "Changer") { model.startPasswordChange(item.id) }.buttonStyle(SoftPillButton(height: 32))
                }
            }
            .font(.system(size: 14))
        }
    }

    private var reasons: String {
        let r = model.report
        func has(_ list: [Item]) -> Bool { list.contains { $0.id == item.id } }
        var out: [String] = []
        if has(r.breached) { out.append("trouvé dans une fuite de données") }
        if has(r.reused) { out.append("mot de passe utilisé sur plusieurs sites") }
        if has(r.weak) { out.append("mot de passe facile à deviner") }
        if has(r.insecure) { out.append("adresse non sécurisée (http)") }
        let text = out.joined(separator: " · ")
        return text.prefix(1).uppercased() + text.dropFirst() + "."
    }

    // MARK: Champs

    private enum Line { case field(String, String, secret: Bool, url: Bool, strength: Bool), totp(String), passkey(Int) }

    private var lines: [Line] {
        var out: [Line] = []
        let all = item.category.fields.filter { !item.field($0.key).isEmpty }
        for f in all where f.key != "url" {
            out.append(f.key == "totp" ? .totp(item.field("totp"))
                       : .field(f.label, item.field(f.key), secret: f.secret, url: false, strength: f.key == "password"))
        }
        out += item.passkeys.indices.map { .passkey($0) }
        for f in all where f.key == "url" { out.append(.field(f.label, item.field("url"), secret: false, url: true, strength: false)) }
        for c in item.custom where !c.value.isEmpty {
            out.append(c.type == "totp" ? .totp(c.value) : .field(c.label.isEmpty ? "champ" : c.label, c.value, secret: c.isSecret, url: c.type == "url", strength: false))
        }
        return out
    }

    @ViewBuilder
    private var fields: some View {
        ForEach(Array(lines.enumerated()), id: \.offset) { _, line in
            switch line {
            case let .field(label, value, secret, url, strength):
                FieldRow(label: label, value: value, secret: secret, isURL: url, strength: strength)
            case let .totp(raw): TotpRow(raw: raw)
            case let .passkey(i): passkeyRow(i)
            }
        }
    }

    /// Clé d'accès : sa date de création, et de quoi la supprimer.
    private func passkeyRow(_ index: Int) -> some View {
        let key = item.passkeys[index]
        let owner = key.userName.isEmpty ? key.rpId : key.userName
        let value = key.created > 0 ? "Créée le \(ModifiedFooter.when(key.created, "d MMMM yyyy"))" : owner
        let other = !item.host.isEmpty && !item.host.lowercased().hasSuffix(key.rpId.lowercased())
        let canEdit = item.deletedAt == nil && (model.vault?.canEdit(item.vaultId) ?? false)
        return HStack(spacing: 6) {
            VStack(alignment: .leading, spacing: 3) {
                FieldLabel("clé d'accès")
                Text(other ? "\(value) · \(key.rpId)" : value).font(.system(size: 16)).fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 8)
            Image(systemName: "key").font(.system(size: 14)).foregroundStyle(Theme.link)
                .padding(.trailing, canEdit ? 2 : 0).accessibilityHidden(true)
            if canEdit {
                IconButton("trash", "Supprimer la clé d'accès") {
                    guard Panels.confirm("Supprimer la clé d'accès ?", "Tu ne pourras plus te connecter à \(key.rpId) avec cette clé. Retire-la aussi dans les réglages du site.",
                                         "Supprimer", destructive: true) else { return }
                    var copy = item
                    var list = copy.json["passkeys"]?.array ?? []
                    guard list.indices.contains(index) else { return }
                    list.remove(at: index)
                    copy.json["passkeys"] = .array(list)
                    model.run("Clé d'accès supprimée") { try $0.upsert(copy) }
                }
                .padding(.trailing, -6)
            }
        }
        .frame(minHeight: 60)
        .help(key.userName.isEmpty ? key.rpId : "Clé d'accès pour \(key.userName) sur \(key.rpId)")
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Clé d'accès : \(value), \(owner)")
    }

    // MARK: Notes, pièces jointes, accès

    private var notes: some View {
        VStack(alignment: .leading, spacing: 4) {
                FieldLabel("notes")
                Group {
                    if UserDefaults.standard.object(forKey: "markdownNotes") as? Bool ?? true,
                       let rendered = try? AttributedString(markdown: item.notes, options: .init(interpretedSyntax: .inlineOnlyPreservingWhitespace)) {
                        Text(rendered)
                    } else {
                        Text(item.notes)
                    }
                }
                .font(.system(size: 16)).lineSpacing(3)
                .textSelection(.enabled)
                .frame(maxWidth: .infinity, alignment: .leading)
        }
        .padding(.vertical, 10)
    }

    @ViewBuilder
    private func attachments(_ canEdit: Bool) -> some View {
        let list = item.attachments
        if !list.isEmpty {
            CardSection(title: "Pièces jointes") {
                ForEach(list, id: \.id) { AttachmentRow(item: item, attachment: $0, canEdit: canEdit) }
            }
        }
    }

    /// Qui peut lire l'élément, seulement dans un coffre partagé.
    @ViewBuilder
    private var access: some View {
        if let v = model.vault, let ref = v.vaults.first(where: { $0.id == item.vaultId }), ref.shared {
            let members = v.members(ref.id)
            CardSection(title: "Qui a accès") {
                if members.isEmpty {
                    person(v.profileName.isEmpty ? "Toi" : v.profileName, v.profilePhoto, "La liste des membres n'est pas disponible sur ce Mac.")
                } else {
                    ForEach(members, id: \.id) { m in
                        person(m.isMe ? "\(m.name) (toi)" : m.name, m.isMe ? v.profilePhoto : nil, Vault.roleLabels[m.role] ?? m.role)
                    }
                }
            }
        }
    }

    private func person(_ name: String, _ photo: String?, _ line: String) -> some View {
        HStack(spacing: 12) {
            Avatar(name: name.replacingOccurrences(of: " (toi)", with: ""), photo: photo, size: 30)
            VStack(alignment: .leading, spacing: 2) {
                Text(name).font(.system(size: 14))
                Text(line).font(.callout).foregroundStyle(.secondary)
            }
            Spacer(minLength: 0)
        }
        .padding(.vertical, 6)
    }
}

/// Titre de section de la fiche.
struct CardSection<Content: View>: View {
    let title: String
    @ViewBuilder let content: Content

    var body: some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title).font(.system(size: 14, weight: .semibold)).accessibilityAddTraits(.isHeader)
            content
        }
    }
}

/// Libellé d'un champ : première lettre en majuscule, gris.
struct FieldLabel: View {
    let text: String
    init(_ text: String) { self.text = text }
    var body: some View {
        Text(text.prefix(1).uppercased() + text.dropFirst()).font(.system(size: 12)).foregroundStyle(.secondary)
    }
}

/// Pied de fiche : « Modifié le … » ; un clic déplie l'heure exacte, la date de création et l'historique.
struct ModifiedFooter: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    @State private var open = false

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Button { withAnimation(.easeOut(duration: 0.18)) { open.toggle() } } label: {
                HStack(spacing: 5) {
                    Text("Modifié le \(Self.when(item.updated, "d MMMM yyyy"))")
                    Image(systemName: "chevron.right").font(.system(size: 9, weight: .semibold)).rotationEffect(.degrees(open ? 90 : 0))
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityValue(open ? "déplié" : "replié")
            .help("Date exacte, création et historique")
            if open {
                VStack(alignment: .leading, spacing: 6) {
                    Text("Dernière modification \(Self.when(item.updated))")
                    if item.created > 0 { Text("Créé \(Self.when(item.created))") }
                    if !(item.json["versions"]?.array ?? []).isEmpty {
                        Button("Historique des versions…") { model.versionsFor = item }.buttonStyle(.link)
                    }
                }
            }
        }
        .font(.system(size: 12)).foregroundStyle(.secondary)
    }

    /// « vendredi 18 décembre 2026 à 11:30 ».
    static func when(_ ms: Int64, _ format: String = "EEEE d MMMM yyyy 'à' HH:mm") -> String {
        let f = DateFormatter()
        f.locale = Locale(identifier: "fr_FR")
        f.dateFormat = format
        return f.string(from: Date(timeIntervalSince1970: Double(ms) / 1000))
    }
}

/// Ligne de pièce jointe : ouvrir, enregistrer, retirer.
struct AttachmentRow: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    let attachment: AttachmentRef
    let canEdit: Bool

    var body: some View {
        HStack(spacing: 12) {
            Image(systemName: "paperclip")
                .font(.system(size: 14))
                .frame(width: 30, height: 30)
                .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Theme.tile))
            VStack(alignment: .leading, spacing: 2) {
                Text(attachment.name).lineLimit(1)
                Text(byteLabel(attachment.size))
                    .font(.caption).foregroundStyle(.secondary)
            }
            Spacer()
            IconButton("eye", "Ouvrir") { model.openAttachment(item, attachment) }
            IconButton("square.and.arrow.down", "Enregistrer…") { model.exportAttachment(item, attachment) }
            if canEdit { IconButton("trash", "Retirer") { model.removeAttachment(item, attachment) } }
        }
        .padding(.vertical, 6)
    }

    private func byteLabel(_ n: Int) -> String {
        if n < 1024 { return "\(n) o" }
        if n < 1024 * 1024 { return String(format: "%.0f Ko", Double(n) / 1024) }
        return String(format: "%.1f Mo", Double(n) / (1024 * 1024))
    }
}

/// Sécurité de connexion (« Parcours », Windows 0.4.1) : le niveau, puis trois étapes reliées (mot de passe, 2FA, clé
/// d'accès). Une étape configurée prend sa couleur avec une coche ; une étape absente reste un cercle en pointillé gris.
/// L'étape à ajouter, s'il y en a une, porte un « + ». Les étapes sont dans une pilule de la couleur du compte. Un clic sur
/// le titre donne le détail.
struct SignInPath: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    let security: SignInSecurity
    let canEdit: Bool
    @State private var detail = false

    private struct Step { let label: String; let on: Bool; let color: Color; let state: String }

    var body: some View {
        let site = CoffreMacApp.siteURL(item)
        let offer = canEdit ? security.offer(ignored: item.ignored, passkeyFirst: site != nil) : .nothing
        let steps = [
            Step(label: "Mot de passe", on: security.hasPassword, color: Theme.stepPassword, state: security.hasPassword ? "Mot de passe : enregistré" : "Mot de passe : aucun"),
            Step(label: "2FA", on: security.hasTwoFactor, color: Theme.stepTwoFactor, state: tfaState(offer)),
            Step(label: "Clé d'accès", on: security.hasPasskey, color: Theme.stepPasskey, state: security.hasPasskey ? "Clé d'accès : enregistrée" : security.passkeyPossible ? "Clé d'accès : possible sur ce site" : "Clé d'accès : aucune"),
        ]
        let text = [security.line, "", tfaState(offer), steps[2].state].joined(separator: "\n")
        VStack(alignment: .leading, spacing: 10) {
            Button { detail.toggle() } label: {
                Text(security.title).font(.system(size: 14, weight: .semibold)).contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .help(text)
            .popover(isPresented: $detail, arrowEdge: .bottom) {
                Text(text).fixedSize(horizontal: false, vertical: true).frame(width: 300, alignment: .leading).padding(14)
            }
            let actions: [SignInSecurity.Offer] = [.nothing, offer == .twoFactor ? .twoFactor : .nothing, offer == .passkey ? .passkey : .nothing]
            ViewThatFits(in: .horizontal) {
                HStack(spacing: 6) {
                    stepView(steps[0], action: actions[0])
                    link
                    stepView(steps[1], action: actions[1])
                    link
                    stepView(steps[2], action: actions[2])
                }
                .padding(.leading, 15).padding(.trailing, 20)
                .frame(height: Theme.dockHeight)
                .background(Capsule().fill(Theme.idFill))
                VStack(alignment: .leading, spacing: 10) {
                    ForEach(steps.indices, id: \.self) { stepView(steps[$0], action: actions[$0]) }
                }
                .padding(.horizontal, 16).padding(.vertical, 14)
                .frame(maxWidth: .infinity, alignment: .leading)
                .background(RoundedRectangle(cornerRadius: 24, style: .continuous).fill(Theme.idFill))
            }
            .foregroundStyle(Theme.idInk)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Sécurité de connexion : \(security.title). \(security.line). \(steps.map(\.state).joined(separator: ". "))")
        .accessibilityHint("Appuie pour le détail des étapes")
    }

    /// Trait entre deux étapes ; il s'efface quand la fiche est étroite.
    private var link: some View { Capsule().fill(Color.white.opacity(0.4)).frame(minWidth: 0, maxWidth: .infinity).frame(height: 2) }

    private func tfaState(_ offer: SignInSecurity.Offer) -> String {
        security.hasTwoFactor ? "2FA : activée" : offer == .twoFactor ? "2FA : possible sur ce site" : "2FA : non configurée"
    }

    /// Un cercle et son libellé.
    @ViewBuilder
    private func stepView(_ s: Step, action kind: SignInSecurity.Offer) -> some View {
        let action = kind != .nothing
        let column = HStack(spacing: 6) {
            ZStack {
                if s.on {
                    Circle().fill(s.color)
                    Image(systemName: "checkmark").font(.system(size: 10, weight: .bold)).foregroundStyle(Theme.stepInk)
                } else {
                    Circle().strokeBorder(action ? Theme.idInk : Theme.idMuted, style: StrokeStyle(lineWidth: 1.5, dash: [2.5, 2.5]))
                    if action { Image(systemName: "plus").font(.system(size: 10, weight: .bold)) }
                }
            }
            .frame(width: 22, height: 22)
            Text(s.label).font(.system(size: 13, weight: s.on || action ? .semibold : .regular))
                .foregroundStyle(s.on || action ? Theme.idInk : Theme.idMuted).lineLimit(1).fixedSize()
        }

        if kind == .passkey {
            Button { if let u = CoffreMacApp.siteURL(item) { NSWorkspace.shared.open(u) } } label: { column.contentShape(Rectangle()) }
                .buttonStyle(.plain)
                .help("Ouvre le site et crée la clé d'accès dans ses réglages de sécurité.")
                .accessibilityLabel("Ajouter une clé d'accès")
                .contextMenu { Button("Ne plus proposer") { model.ignoreSuggestion(item, "passkey") } }
        } else if action {
            Button { model.edit(item) } label: { column.contentShape(Rectangle()) }
                .buttonStyle(.plain)
                .help("Active la 2FA dans les réglages du site, puis ajoute son code dans cet élément.")
                .accessibilityLabel("Activer la 2FA")
                .contextMenu { Button("Ne plus proposer") { model.ignoreSuggestion(item, "twofa") } }
        } else {
            column.help(s.state).accessibilityElement(children: .ignore).accessibilityLabel(s.state)
        }
    }
}

/// Champ de la fiche : un clic n'importe où sur la ligne copie. Au survol, la ligne se teinte et les actions apparaissent
/// à droite (ouvrir, « Copier ») ; après la copie, « Copié » reste affiché en vert 1,5 s. L'œil des secrets est toujours là.
struct FieldRow: View {
    @EnvironmentObject var model: AppModel
    let label: String
    let value: String
    let secret: Bool
    let isURL: Bool
    let strength: Bool
    @State private var revealed = false
    @State private var hover = false
    @State private var copied = false
    @State private var narrow = false

    var body: some View {
        // Un mot de passe solide n'a pas besoin de le dire : la pastille ne paraît que s'il faut le changer.
        let weak = strength && Strength.evaluate(value).score <= 2
        HStack(alignment: .center, spacing: 6) {
            VStack(alignment: .leading, spacing: 3) {
                FieldLabel(label)
                // Pas de sélection du texte : elle garderait le clic sur la valeur, qui doit copier comme le reste de la ligne.
                content.lineLimit(revealed || !secret ? nil : 1)
                if weak && narrow { StrengthBadge(password: value).padding(.vertical, 4) }
            }
            Spacer(minLength: 8)
            if !narrow || hover || copied {
                HStack(spacing: 2) {
                    if isURL, let u = URL(string: value.contains("://") ? value : "https://" + value) {
                        IconButton("arrow.up.right", "Ouvrir le site") { NSWorkspace.shared.open(u) }
                    }
                    CopyLabel(copied: copied)
                }
                .opacity(hover || copied ? 1 : 0)
            }
            if weak && !narrow { StrengthBadge(password: value).padding(.leading, 4) }
            if secret {
                // Le dessin de l'œil finit sur le bord droit de la colonne.
                IconButton(revealed ? "eye.slash" : "eye", revealed ? "Masquer" : "Afficher") { revealed.toggle() }.padding(.trailing, -6)
            }
        }
        .background(GeometryReader { g in
            Color.clear.onAppear { narrow = g.size.width < 380 }.onChange(of: g.size.width) { narrow = $0 < 380 }
        })
        .modifier(RowSurface(hover: $hover, tap: copyNow))
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("\(label) : \(secret && !revealed ? "masqué" : value)")
        .accessibilityHint("Appuie pour copier")
        .accessibilityAddTraits(.isButton)
        .accessibilityAction(named: "Copier") { copyNow() }
        .modifier(SecretRevealAction(secret: secret, revealed: $revealed))
    }

    private var content: Text {
        if secret && !revealed {
            return Text(String(repeating: "•", count: min(max(value.count, 8), 16))).font(.system(size: 16, weight: .bold)).tracking(1.5)
        }
        if secret { return Self.colored(value).font(.system(size: 16, design: .monospaced)) }
        guard isURL, let r = value.range(of: "://") else {
            return Text(value).font(.system(size: 16)).foregroundColor(isURL ? Theme.link : nil)
        }
        // « https:// » va de soi ; « http:// » et les autres restent visibles, la Sentinelle les signale.
        let site = Text(value[r.upperBound...]).font(.system(size: 16)).foregroundColor(Theme.link)
        if value.lowercased().hasPrefix("https://") { return site }
        return Text(value[..<r.upperBound]).font(.system(size: 16)).foregroundColor(.secondary) + site
    }

    /// Secret affiché : chiffres en bleu, symboles en rouge, pour ne pas confondre 0 et O.
    static func colored(_ s: String) -> Text {
        var out = AttributedString()
        for ch in s {
            var part = AttributedString(String(ch))
            if ch.isASCII && ch.isNumber { part.swiftUI.foregroundColor = Theme.link } else if !ch.isLetter && !ch.isNumber { part.swiftUI.foregroundColor = Theme.alert }
            out += part
        }
        return Text(out)
    }

    private func copyNow() {
        model.copy(value, secret: secret, what: "\(label.prefix(1).uppercased() + String(label.dropFirst())) copié")
        withAnimation(.easeOut(duration: 0.15)) { copied = true }
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) { withAnimation(.easeOut(duration: 0.2)) { copied = false } }
    }
}

/// « Copier » au survol, puis « Copié » en vert : toute la ligne est cliquable, ce texte ne fait que le dire.
private struct CopyLabel: View {
    let copied: Bool
    var body: some View {
        Text(copied ? "Copié" : "Copier").font(.system(size: 13, weight: .medium))
            .foregroundStyle(copied ? Theme.good : .secondary).padding(.horizontal, 4)
    }
}

/// Teinte au survol et clic d'une ligne de la fiche. Un bouton posé dessous la rend accessible au clavier.
private struct RowSurface: ViewModifier {
    @Binding var hover: Bool
    let tap: () -> Void
    func body(content: Content) -> some View {
        content
            .padding(.leading, 14).padding(.trailing, 8)
            .frame(minHeight: 60)
            .background {
                Button(action: tap) {
                    RoundedRectangle(cornerRadius: 12, style: .continuous).fill(Color.primary.opacity(hover ? 0.04 : 0)).contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityHidden(true)
            }
            // La teinte déborde de la colonne : le texte, lui, reste aligné sur le titre.
            .padding(.leading, -14).padding(.trailing, -8)
            .contentShape(Rectangle())
            .onHover { inside in withAnimation(.easeOut(duration: 0.12)) { hover = inside } }
            .onTapGesture(perform: tap)
    }
}

/// Action VoiceOver « Afficher / Masquer » pour les champs secrets.
private struct SecretRevealAction: ViewModifier {
    let secret: Bool
    @Binding var revealed: Bool

    @ViewBuilder
    func body(content: Content) -> some View {
        if secret {
            content.accessibilityAction(named: revealed ? "Masquer" : "Afficher") { revealed.toggle() }
        } else {
            content
        }
    }
}

/// Code 2FA qui se renouvelle, avec les secondes restantes à droite.
struct TotpRow: View {
    @EnvironmentObject var model: AppModel
    let raw: String
    @State private var hover = false
    @State private var copied = false

    var body: some View {
        TimelineView(.periodic(from: .now, by: 1)) { ctx in
            let r = try? Totp.code(raw, at: ctx.date)
            HStack(spacing: 6) {
                VStack(alignment: .leading, spacing: 3) {
                    FieldLabel("code à usage unique")
                    if let r {
                        Text(Self.spaced(r.code)).font(.system(size: 16)).monospacedDigit().tracking(0.6)
                    } else {
                        Text("Clé 2FA illisible").foregroundStyle(Theme.alert)
                    }
                }
                Spacer(minLength: 8)
                if let r {
                    CopyLabel(copied: copied).opacity(hover || copied ? 1 : 0)
                    Text("\(r.secondsLeft) s").font(.system(size: 13)).monospacedDigit()
                        .foregroundStyle(r.secondsLeft <= 5 ? Theme.alert : .secondary)
                        .frame(minWidth: 28, alignment: .trailing)
                }
            }
            .modifier(RowSurface(hover: $hover, tap: copy))
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(r.map { "Code 2FA \($0.code), \($0.secondsLeft) secondes restantes" } ?? "Code 2FA illisible")
            .accessibilityHint("Appuie pour copier le code")
            .accessibilityAddTraits(.isButton)
            .accessibilityAction(named: "Copier") { copy() }
        }
    }

    static func spaced(_ code: String) -> String {
        code.count == 6 ? "\(code.prefix(3)) \(code.suffix(3))" : code
    }

    /// Copie le code du moment (pas celui de l'affichage précédent).
    private func copy() {
        guard let code = try? Totp.code(raw).code else { return }
        model.copy(code, secret: true, what: "Code copié")
        withAnimation(.easeOut(duration: 0.15)) { copied = true }
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) { withAnimation(.easeOut(duration: 0.2)) { copied = false } }
    }
}
