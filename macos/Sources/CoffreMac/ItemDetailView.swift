import AppKit
import CoffreKit
import SwiftUI

/// Fiche d'un élément, dans l'ordre de la version Windows : en-tête, sécurité de connexion, champs dans une seule carte,
/// notes, pièces jointes, accès, dernière modification. Les actions sont dans la barre au-dessus (DetailBar).
struct ItemDetailView: View {
    @EnvironmentObject var model: AppModel
    let item: Item

    var body: some View {
        let canEdit = model.vault?.canEdit(item.vaultId) ?? false
        let live = item.deletedAt == nil
        ScrollView {
            VStack(alignment: .leading, spacing: 20) {
                header(canEdit)
                if !live { trashBanner(canEdit) }
                if let sec = SignInSecurity(item) {
                    SignInPath(item: item, security: sec, canEdit: canEdit && live)
                }
                fields
                if !item.notes.isEmpty { notes }
                attachments(canEdit && live)
                access
                ModifiedFooter(item: item)
            }
            .padding(.horizontal, 32).padding(.top, 6).padding(.bottom, 36)
            .frame(maxWidth: 720, alignment: .leading)
            .frame(maxWidth: .infinity)
        }
    }

    // MARK: En-tête

    /// Grande tuile, titre, puis le coffre (cliquable pour déplacer) et les tags.
    private func header(_ canEdit: Bool) -> some View {
        HStack(alignment: .center, spacing: 18) {
            ItemIcon(item: item, size: 64)
            VStack(alignment: .leading, spacing: 7) {
                Text(item.title.isEmpty ? item.category.label : item.title)
                    .font(.system(size: 26, weight: .bold)).textSelection(.enabled).lineLimit(2)
                HStack(spacing: 6) {
                    vaultMenu(canEdit)
                    ForEach(item.tags, id: \.self) { t in
                        Button { model.filter = .tag(t) } label: { Chip(text: t, tint: Theme.good) }
                            .buttonStyle(.plain).help("Voir les éléments avec le tag « \(t) »")
                    }
                }
            }
            Spacer(minLength: 0)
        }
        .padding(.bottom, 2)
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
                HStack(spacing: 6) {
                    VaultTile(ref: ref, size: 16)
                    Text(ref.name).font(.callout.weight(.medium)).lineLimit(1)
                    if movable { Image(systemName: "chevron.down").font(.system(size: 8, weight: .bold)).foregroundStyle(.secondary) }
                    if !canEdit { Image(systemName: "lock").font(.system(size: 9, weight: .semibold)).foregroundStyle(.secondary) }
                }
                .padding(.leading, 5).padding(.trailing, 9).padding(.vertical, 3)
                .background(Capsule().fill(Color.primary.opacity(0.06)))
                .contentShape(Capsule())
            }
            .menuStyle(.button).buttonStyle(.plain).menuIndicator(.hidden)
            .fixedSize()
            .allowsHitTesting(movable)
            .help(movable ? "Déplacer dans un autre coffre" : canEdit ? "Coffre de l'élément" : "Coffre partagé en lecture seule pour toi")
            .accessibilityLabel("Coffre : \(ref.name)")
        }
    }

    private func trashBanner(_ canEdit: Bool) -> some View {
        Card {
            HStack(spacing: 12) {
                Image(systemName: "trash").foregroundStyle(.secondary)
                Text("Cet élément est dans la corbeille.")
                Spacer()
                Button("Restaurer") { model.restore(item) }.buttonStyle(.borderedProminent).disabled(!canEdit)
            }
            .padding(.horizontal, 16).padding(.vertical, 12)
        }
    }

    // MARK: Champs

    private enum Line { case field(String, String, secret: Bool, url: Bool, strength: Bool), totp(String), passkey(rpId: String, userName: String, created: Int64) }

    private var lines: [Line] {
        var out: [Line] = []
        let all = item.category.fields.filter { !item.field($0.key).isEmpty }
        for f in all where f.key != "url" {
            out.append(f.key == "totp" ? .totp(item.field("totp"))
                       : .field(f.label, item.field(f.key), secret: f.secret, url: false, strength: f.key == "password"))
        }
        out += item.passkeys.map { .passkey(rpId: $0.rpId, userName: $0.userName, created: $0.created) }
        for f in all where f.key == "url" { out.append(.field(f.label, item.field("url"), secret: false, url: true, strength: false)) }
        for c in item.custom where !c.value.isEmpty {
            out.append(c.type == "totp" ? .totp(c.value) : .field(c.label.isEmpty ? "champ" : c.label, c.value, secret: c.isSecret, url: c.type == "url", strength: false))
        }
        return out
    }

    @ViewBuilder
    private var fields: some View {
        let all = lines
        if !all.isEmpty {
            Card {
                ForEach(Array(all.enumerated()), id: \.offset) { i, line in
                    if i > 0 { CardDivider() }
                    switch line {
                    case let .field(label, value, secret, url, strength):
                        FieldRow(label: label, value: value, secret: secret, isURL: url, strength: strength)
                    case let .totp(raw): TotpRow(raw: raw)
                    case let .passkey(rpId, userName, created): passkeyRow(rpId: rpId, userName: userName, created: created)
                    }
                }
            }
        }
    }

    private func passkeyRow(rpId: String, userName: String, created: Int64) -> some View {
        HStack(spacing: 12) {
            VStack(alignment: .leading, spacing: 3) {
                FieldLabel("clé d'accès")
                Text(userName.isEmpty ? rpId : userName).font(.system(size: 14)).lineLimit(1)
            }
            Spacer()
            if created > 0 {
                Text("Créée le \(Date(timeIntervalSince1970: Double(created) / 1000).formatted(date: .abbreviated, time: .omitted))")
                    .font(.callout).foregroundStyle(.secondary)
            }
            Image(systemName: "person.badge.key.fill").font(.system(size: 15)).foregroundStyle(Theme.stepPasskey)
        }
        .padding(.horizontal, 16).padding(.vertical, 11)
        .help(rpId)
    }

    // MARK: Notes, pièces jointes, accès

    private var notes: some View {
        CardSection(title: "Notes") {
            Card {
                Group {
                    if UserDefaults.standard.object(forKey: "markdownNotes") as? Bool ?? true,
                       let rendered = try? AttributedString(markdown: item.notes, options: .init(interpretedSyntax: .inlineOnlyPreservingWhitespace)) {
                        Text(rendered)
                    } else {
                        Text(item.notes)
                    }
                }
                .font(.system(size: 14)).lineSpacing(3)
                .textSelection(.enabled)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(16)
            }
        }
    }

    @ViewBuilder
    private func attachments(_ canEdit: Bool) -> some View {
        let list = item.attachments
        if !list.isEmpty {
            CardSection(title: "Pièces jointes") {
                Card {
                    ForEach(Array(list.enumerated()), id: \.element.id) { i, att in
                        if i > 0 { CardDivider(inset: 56) }
                        AttachmentRow(item: item, attachment: att, canEdit: canEdit)
                    }
                }
            }
        }
        if canEdit {
            Button { model.addAttachment(to: item) } label: { Label("Ajouter une pièce jointe…", systemImage: "paperclip") }
                .buttonStyle(.link)
                .padding(.leading, 4)
                .help("50 Mo au plus, chiffrée comme le reste du coffre")
        }
    }

    /// Qui peut lire l'élément : les membres d'un coffre partagé, ou toi seul.
    @ViewBuilder
    private var access: some View {
        if let v = model.vault, let ref = v.vaults.first(where: { $0.id == item.vaultId }) {
            let members = ref.shared ? v.members(ref.id) : []
            CardSection(title: "Qui a accès") {
                Card {
                    if members.isEmpty {
                        person(v.profileName.isEmpty ? "Toi" : v.profileName, v.profilePhoto,
                               ref.shared ? "La liste des membres n'est pas disponible sur ce Mac." : "Toi seul : ce coffre n'est pas partagé.")
                    } else {
                        ForEach(Array(members.enumerated()), id: \.element.id) { i, m in
                            if i > 0 { CardDivider(inset: 58) }
                            person(m.isMe ? "\(m.name) (toi)" : m.name, m.isMe ? v.profilePhoto : nil, Vault.roleLabels[m.role] ?? m.role)
                        }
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
        .padding(.horizontal, 16).padding(.vertical, 11)
    }
}

/// Titre de section au-dessus d'une carte.
struct CardSection<Content: View>: View {
    let title: String
    @ViewBuilder let content: Content

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(title).font(.headline).padding(.leading, 4).accessibilityAddTraits(.isHeader)
            content
        }
    }
}

/// Libellé d'un champ : première lettre en majuscule, gris.
struct FieldLabel: View {
    let text: String
    init(_ text: String) { self.text = text }
    var body: some View {
        Text(text.prefix(1).uppercased() + text.dropFirst()).font(.system(size: 11.5)).foregroundStyle(.secondary)
    }
}

/// Pied de fiche repliable : « Dernière modification … », et une fois déplié la date de création et l'historique.
struct ModifiedFooter: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    @State private var open = false

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Button { withAnimation(.easeOut(duration: 0.18)) { open.toggle() } } label: {
                HStack(spacing: 8) {
                    Image(systemName: "chevron.right").font(.system(size: 10, weight: .semibold))
                        .rotationEffect(.degrees(open ? 90 : 0))
                    Text("Dernière modification \(Self.when(item.updated))")
                }
                .foregroundStyle(.secondary)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            if open {
                VStack(alignment: .leading, spacing: 6) {
                    if item.created > 0 { Text("Créé \(Self.when(item.created))") }
                    if !(item.json["versions"]?.array ?? []).isEmpty {
                        Button("Historique des versions…") { model.versionsFor = item }.buttonStyle(.link)
                    }
                }
                .font(.callout).foregroundStyle(.secondary)
                .padding(.leading, 18)
            }
        }
        .font(.callout)
        .padding(.leading, 4)
    }

    /// « vendredi 18 décembre 2026 à 11:30 ».
    static func when(_ ms: Int64) -> String {
        let f = DateFormatter()
        f.locale = Locale(identifier: "fr_FR")
        f.dateFormat = "EEEE d MMMM yyyy 'à' HH:mm"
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
                .foregroundStyle(Theme.accent)
                .frame(width: 28, height: 28)
                .background(RoundedRectangle(cornerRadius: 7, style: .continuous).fill(Theme.accent.opacity(0.12)))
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
        .padding(.horizontal, 16).padding(.vertical, 10)
    }

    private func byteLabel(_ n: Int) -> String {
        if n < 1024 { return "\(n) o" }
        if n < 1024 * 1024 { return String(format: "%.0f Ko", Double(n) / 1024) }
        return String(format: "%.1f Mo", Double(n) / (1024 * 1024))
    }
}

/// Sécurité de connexion (« Parcours », Windows 0.4.1) : le niveau et sa phrase, puis trois étapes reliées
/// (mot de passe, 2FA, clé d'accès). Une étape configurée prend sa couleur avec une coche ; une étape absente reste
/// un cercle en pointillé gris. L'étape à ajouter, s'il y en a une, est un cercle en pointillé bleu avec un « + ».
struct SignInPath: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    let security: SignInSecurity
    let canEdit: Bool
    /// Faux dans l'éditeur, où la ligne du formulaire est déjà une carte.
    var carded = true
    @State private var detail = false

    private struct Step { let label: String; let on: Bool; let color: Color; let state: String }

    var body: some View {
        let offer = canEdit ? security.offer(ignored: item.ignored) : .nothing
        let steps = [
            Step(label: "Mot de passe", on: security.hasPassword, color: Theme.stepPassword, state: security.hasPassword ? "Mot de passe : enregistré" : "Mot de passe : aucun"),
            Step(label: "2FA", on: security.hasTwoFactor, color: Theme.stepTwoFactor, state: tfaState(offer)),
            Step(label: "Clé d'accès", on: security.hasPasskey, color: Theme.stepPasskey, state: security.hasPasskey ? "Clé d'accès : enregistrée" : "Clé d'accès : aucune"),
        ]
        let text = [security.line, "", tfaState(offer), steps[2].state].joined(separator: "\n")
        VStack(alignment: .leading, spacing: 14) {
            Button { detail.toggle() } label: {
                HStack(spacing: 8) {
                    Text(security.title).font(.headline).foregroundStyle(.primary)
                    Text(security.line).font(.callout).foregroundStyle(.secondary).lineLimit(1)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .help(text)
            .popover(isPresented: $detail, arrowEdge: .bottom) {
                Text(text).fixedSize(horizontal: false, vertical: true).frame(width: 300, alignment: .leading).padding(14)
            }
            // Traits de longueur égale entre les cercles, premier et dernier libellés contre les bords de la carte.
            HStack(alignment: .top, spacing: 0) {
                stepView(steps[0], action: false)
                link(steps, 1)
                stepView(steps[1], action: offer == .twoFactor)
                link(steps, 2)
                stepView(steps[2], action: false)
            }
        }
        .padding(.horizontal, carded ? 16 : 0).padding(.vertical, carded ? 14 : 4)
        .modifier(CardBackground(on: carded))
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Sécurité de connexion : \(security.title). \(security.line). \(steps.map(\.state).joined(separator: ". "))")
        .accessibilityHint("Appuie pour le détail des étapes")
    }

    private func tfaState(_ offer: SignInSecurity.Offer) -> String {
        security.hasTwoFactor ? "2FA : activée" : offer == .twoFactor ? "2FA : possible sur ce site" : "2FA : non configurée"
    }

    @ViewBuilder
    private func stepView(_ s: Step, action: Bool) -> some View {
        let column = VStack(spacing: 5) {
            ZStack {
                if s.on {
                    Circle().fill(s.color.opacity(0.16))
                    Image(systemName: "checkmark").font(.system(size: 12, weight: .bold)).foregroundStyle(s.color)
                } else {
                    Circle().strokeBorder(action ? Theme.accent : Color.secondary.opacity(0.4), style: StrokeStyle(lineWidth: 1.5, dash: [2, 2]))
                    if action { Image(systemName: "plus").font(.system(size: 12, weight: .bold)).foregroundStyle(Theme.accent) }
                }
            }
            .frame(width: 28, height: 28)
            Text(s.label).font(.caption.weight(s.on || action ? .semibold : .regular))
                .foregroundStyle(s.on ? Color.primary : action ? Theme.accent : Color.secondary)
                .lineLimit(1)
        }
        .frame(width: 92)

        if action {
            Button { model.edit(item) } label: { column.contentShape(Rectangle()) }
                .buttonStyle(.plain)
                .help("Active la 2FA dans les réglages du site, puis ajoute son code dans cet élément.")
                .accessibilityLabel("Activer la 2FA")
                .contextMenu { Button("Ne plus proposer") { model.ignoreSuggestion(item, "twofa") } }
        } else {
            column.help(s.state).accessibilityElement(children: .ignore).accessibilityLabel(s.state)
        }
    }

    /// Trait entre deux étapes : coloré quand l'étape de droite est configurée, en dégradé si celle de gauche l'est aussi.
    private func link(_ steps: [Step], _ right: Int) -> some View {
        let r = steps[right], l = steps[right - 1]
        let fill: AnyShapeStyle = r.on
            ? AnyShapeStyle(LinearGradient(colors: [l.on ? l.color : r.color, r.color], startPoint: .leading, endPoint: .trailing))
            : AnyShapeStyle(Color.secondary.opacity(0.25))
        return Capsule().fill(fill).frame(height: 2).frame(maxWidth: .infinity).padding(.top, 13).padding(.horizontal, -24)
    }
}

/// Fond de carte facultatif.
struct CardBackground: ViewModifier {
    let on: Bool
    func body(content: Content) -> some View { if on { Card { content } } else { content.frame(maxWidth: .infinity, alignment: .leading) } }
}

/// Champ de la fiche : un clic n'importe où sur la ligne copie. Au survol, la ligne se teinte et les actions apparaissent
/// à droite (afficher, ouvrir, copier) ; après la copie, l'icône devient une coche verte pendant 1,5 s, sur place.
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

    var body: some View {
        HStack(alignment: .center, spacing: 6) {
            VStack(alignment: .leading, spacing: 3) {
                FieldLabel(label)
                content.lineLimit(revealed || !secret ? nil : 1).textSelection(.enabled)
            }
            Spacer(minLength: 8)
            HStack(spacing: 2) {
                if secret {
                    IconButton(revealed ? "eye.slash" : "eye", revealed ? "Masquer" : "Afficher") { revealed.toggle() }
                }
                if isURL, let u = URL(string: value.contains("://") ? value : "https://" + value) {
                    IconButton("arrow.up.right", "Ouvrir le site") { NSWorkspace.shared.open(u) }
                }
                CopyButton(copied: copied, action: copyNow)
            }
            .opacity(hover || copied || revealed ? 1 : 0)
            if strength && !value.isEmpty { StrengthBadge(password: value).padding(.leading, 4) }
        }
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
            return Text(String(repeating: "•", count: min(max(value.count, 8), 16))).font(.system(size: 15, weight: .bold)).tracking(1.5)
        }
        if secret { return Self.colored(value).font(.system(size: 14, design: .monospaced)) }
        guard isURL, let r = value.range(of: "://") else {
            return Text(value).font(.system(size: 14)).foregroundColor(isURL ? Theme.link : nil)
        }
        // Le domaine compte plus que le protocole ; « http:// » reste visible, il est signalé par la Sentinelle.
        return Text(value[..<r.upperBound]).font(.system(size: 14)).foregroundColor(.secondary)
            + Text(value[r.upperBound...]).font(.system(size: 14)).foregroundColor(Theme.link)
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

/// Copier, puis une coche verte tant que la confirmation dure.
private struct CopyButton: View {
    let copied: Bool
    let action: () -> Void
    var body: some View {
        IconButton(copied ? "checkmark" : "doc.on.doc", copied ? "Copié" : "Copier", tint: copied ? Theme.good : .secondary, action: action)
    }
}

/// Marges, teinte au survol et clic d'une ligne de carte.
private struct RowSurface: ViewModifier {
    @Binding var hover: Bool
    let tap: () -> Void
    func body(content: Content) -> some View {
        content
            .padding(.leading, 16).padding(.trailing, 12)
            .frame(minHeight: 54)
            .padding(.vertical, 2)
            .background(Color.primary.opacity(hover ? 0.035 : 0))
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

/// Code 2FA qui se renouvelle, avec le temps restant dans un petit anneau.
struct TotpRow: View {
    @EnvironmentObject var model: AppModel
    let raw: String
    @State private var hover = false
    @State private var copied = false

    var body: some View {
        let period = max(1, (try? Totp.parse(raw).period) ?? 30)
        TimelineView(.periodic(from: .now, by: 1)) { ctx in
            let r = try? Totp.code(raw, at: ctx.date)
            HStack(spacing: 6) {
                VStack(alignment: .leading, spacing: 3) {
                    FieldLabel("code à usage unique")
                    if let r {
                        HStack(spacing: 12) {
                            Text(Self.spaced(r.code)).font(.system(size: 19, weight: .medium, design: .rounded)).monospacedDigit()
                            ring(r.secondsLeft, period)
                        }
                    } else {
                        Text("Clé 2FA illisible").foregroundStyle(Theme.alert)
                    }
                }
                Spacer(minLength: 8)
                if r != nil { CopyButton(copied: copied, action: copy).opacity(hover || copied ? 1 : 0) }
            }
            .modifier(RowSurface(hover: $hover, tap: copy))
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(r.map { "Code 2FA \($0.code), \($0.secondsLeft) secondes restantes" } ?? "Code 2FA illisible")
            .accessibilityHint("Appuie pour copier le code")
            .accessibilityAddTraits(.isButton)
            .accessibilityAction(named: "Copier") { copy() }
        }
    }

    private func ring(_ left: Int, _ period: Int) -> some View {
        let tint = left <= 5 ? Theme.alert : Theme.accent
        return HStack(spacing: 5) {
            ZStack {
                Circle().stroke(tint.opacity(0.18), lineWidth: 2.5)
                Circle().trim(from: 0, to: CGFloat(left) / CGFloat(period))
                    .stroke(tint, style: StrokeStyle(lineWidth: 2.5, lineCap: .round)).rotationEffect(.degrees(-90))
                    .animation(.linear(duration: 1), value: left)
            }
            .frame(width: 14, height: 14)
            Text("\(left)").font(.callout).monospacedDigit().foregroundStyle(left <= 5 ? Theme.alert : .secondary)
                .frame(minWidth: 16, alignment: .leading)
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
