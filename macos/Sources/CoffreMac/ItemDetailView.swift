import AppKit
import CoffreKit
import SwiftUI

/// Fiche d'un élément : champs avec copie au clic, mots de passe masqués (œil), code 2FA qui défile, notes, tags.
struct ItemDetailView: View {
    @EnvironmentObject var model: AppModel
    let item: Item

    var body: some View {
        let canEdit = model.vault?.canEdit(item.vaultId) ?? false
        ScrollView {
            VStack(alignment: .leading, spacing: 14) {
                actionBar(canEdit)
                header

                if let sec = SignInSecurity(item) {
                    SignInPath(item: item, security: sec, canEdit: canEdit && item.deletedAt == nil)
                }

                // Chaque champ est sa propre carte : libellé au-dessus de la valeur, comme la fiche de référence.
                let fields = item.category.fields.filter { !item.field($0.key).isEmpty && $0.key != "url" }
                ForEach(Array(fields.enumerated()), id: \.offset) { _, f in
                    Card {
                        if f.key == "totp" {
                            TotpRow(raw: item.field("totp"))
                        } else {
                            FieldRow(label: f.label, value: item.field(f.key), secret: f.secret, isURL: f.key == "url", strength: f.key == "password")
                        }
                    }
                }
                ForEach(Array(item.custom.enumerated()), id: \.offset) { _, c in
                    Card {
                        if c.type == "totp" { TotpRow(raw: c.value) }
                        else { FieldRow(label: c.label.lowercased(), value: c.value, secret: c.isSecret, isURL: c.type == "url", strength: false) }
                    }
                }

                let passkeys = item.passkeys
                ForEach(Array(passkeys.enumerated()), id: \.offset) { _, pk in
                    Card {
                        HStack(alignment: .center, spacing: 12) {
                            VStack(alignment: .leading, spacing: 3) {
                                Text("passkey").font(.caption).foregroundStyle(Theme.fieldLabel)
                                Text(pk.created > 0
                                     ? "créé le \(Date(timeIntervalSince1970: Double(pk.created) / 1000).formatted(date: .abbreviated, time: .omitted))"
                                     : (pk.userName.isEmpty ? pk.rpId : pk.userName))
                                    .lineLimit(1)
                            }
                            Spacer()
                            Image(systemName: "person.badge.key.fill")
                                .font(.system(size: 16, weight: .semibold))
                                .foregroundStyle(Theme.asukeyBlue)
                        }
                        .padding(.horizontal, 16).padding(.vertical, 12)
                        .help(pk.rpId)
                    }
                }

                if !item.field("url").isEmpty {
                    Card {
                        FieldRow(label: item.category.fields.first { $0.key == "url" }?.label ?? "site web", value: item.field("url"), secret: false, isURL: true, strength: false)
                    }
                }

                if !item.notes.isEmpty {
                    Card {
                        VStack(alignment: .leading, spacing: 3) {
                            Text("remarques").font(.caption).foregroundStyle(Theme.fieldLabel)
                            if UserDefaults.standard.object(forKey: "markdownNotes") as? Bool ?? true,
                               let rendered = try? AttributedString(markdown: item.notes, options: .init(interpretedSyntax: .inlineOnlyPreservingWhitespace)) {
                                Text(rendered).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                            } else {
                                Text(item.notes).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                            }
                        }
                        .padding(.horizontal, 16).padding(.vertical, 12)
                    }
                }

                if !item.tags.isEmpty {
                    HStack(spacing: 6) {
                        ForEach(item.tags, id: \.self) { t in
                            Button { model.filter = .tag(t) } label: {
                                Label(t, systemImage: "tag").font(.callout).labelStyle(.titleAndIcon)
                                    .padding(.horizontal, 10).padding(.vertical, 4).background(Capsule().fill(Color.secondary.opacity(0.12)))
                            }
                            .buttonStyle(.plain).help("Voir les éléments avec ce tag")
                        }
                    }
                }

                let attachments = item.attachments
                if !attachments.isEmpty || (canEdit && item.deletedAt == nil) {
                    Section2(title: "Pièces jointes") {
                        Card {
                            ForEach(Array(attachments.enumerated()), id: \.element.id) { i, att in
                                AttachmentRow(item: item, attachment: att, canEdit: canEdit && item.deletedAt == nil)
                                if i < attachments.count - 1 || (canEdit && item.deletedAt == nil) {
                                    Divider().padding(.leading, 16)
                                }
                            }
                            if canEdit && item.deletedAt == nil {
                                Button { model.addAttachment(to: item) } label: {
                                    Label("Ajouter une pièce jointe", systemImage: "paperclip")
                                        .frame(maxWidth: .infinity, alignment: .leading)
                                        .padding(.horizontal, 16).padding(.vertical, 12)
                                }
                                .buttonStyle(.plain)
                                .help("50 Mo au plus, chiffrée comme le reste du coffre")
                            }
                        }
                    }
                }

                ModifiedFooter(item: item)
            }
            .padding(.horizontal, 28).padding(.vertical, 24)
            .frame(maxWidth: 680, alignment: .leading)
            .frame(maxWidth: .infinity)
        }
        .contextMenu { ItemMenu(item: item) }
    }

    /// Barre d'actions : profil, coffre, puis Envoi sécurisé, Modifier et ⋯.
    @ViewBuilder
    private func actionBar(_ canEdit: Bool) -> some View {
        HStack(spacing: 12) {
            if let v = model.vault {
                HStack(spacing: 6) {
                    Avatar(name: v.profileName, photo: v.profilePhoto, size: 22, round: true)
                    Text(v.profileName.isEmpty ? "Moi" : v.profileName).lineLimit(1)
                }
                .font(.callout)
                .foregroundStyle(.secondary)
                if let ref = v.vaults.first(where: { $0.id == item.vaultId }) {
                    Menu {
                        ForEach(v.vaults.filter { v.canEdit($0.id) || $0.id == item.vaultId }) { other in
                            Button(other.name) { model.move(item, to: other.id) }
                                .disabled(!canEdit || other.id == item.vaultId)
                        }
                    } label: {
                        HStack(spacing: 6) {
                            SidebarGlyph(symbol: ref.shared ? "person.2.fill" : "lock.fill", color: Theme.hex(ref.color))
                            Text(ref.name).lineLimit(1)
                        }
                    }
                    .menuStyle(.borderlessButton)
                    .fixedSize()
                    .help("Coffre de l'élément")
                }
            }
            Spacer(minLength: 8)
            if item.deletedAt == nil {
                Button { model.toggleFavorite(item) } label: { Image(systemName: item.fav ? "star.fill" : "star") }
                    .buttonStyle(.borderless).foregroundStyle(item.fav ? Color.orange : Color.secondary)
                    .help(item.fav ? "Retirer des favoris (⌘D)" : "Ajouter aux favoris (⌘D)")
                Button { model.secureSendItem = item } label: { Label("Envoi sécurisé", systemImage: "square.and.arrow.up").labelStyle(.titleAndIcon) }
                    .buttonStyle(.borderless)
                    .help("Créer une page chiffrée, ouvrable avec un code envoyé à part")
                if canEdit {
                    Button { model.edit(item) } label: { Label("Modifier", systemImage: "pencil").labelStyle(.titleAndIcon) }
                        .buttonStyle(.borderless).foregroundStyle(.primary)
                        .help("Modifier (⌘E)")
                } else {
                    Label("Lecture seule", systemImage: "lock").labelStyle(.iconOnly).foregroundStyle(.secondary).help("Coffre partagé en lecture seule pour toi")
                }
            } else {
                Button("Restaurer") { model.restore(item) }.buttonStyle(.borderedProminent)
            }
            Menu { ItemMenu(item: item) } label: { Image(systemName: "ellipsis") }
                .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize().help("Plus d'actions")
        }
    }

    /// En-tête : grande tuile et titre en gras, sans sous-titre (le site est plus bas, le coffre dans la barre).
    private var header: some View {
        HStack(alignment: .center, spacing: 16) {
            ItemIcon(item: item, size: 64)
            Text(item.title).font(.system(size: 26, weight: .bold)).textSelection(.enabled).lineLimit(2)
        }
        .padding(.top, 4)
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
        .padding(.top, 6)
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
                .foregroundStyle(Theme.asukeyBlue)
                .frame(width: 28, height: 28)
                .background(Circle().fill(Theme.asukeyBlue.opacity(0.12)))
            VStack(alignment: .leading, spacing: 2) {
                Text(attachment.name).lineLimit(1)
                Text(byteLabel(attachment.size))
                    .font(.caption).foregroundStyle(.secondary)
            }
            Spacer()
            Button("Ouvrir") { model.openAttachment(item, attachment) }
                .buttonStyle(.borderless)
            Button("Enregistrer…") { model.exportAttachment(item, attachment) }
                .buttonStyle(.borderless)
            if canEdit {
                Button(role: .destructive) { model.removeAttachment(item, attachment) } label: {
                    Image(systemName: "trash")
                }
                .buttonStyle(.borderless)
                .help("Retirer")
            }
        }
        .padding(.horizontal, 16).padding(.vertical, 10)
    }

    private func byteLabel(_ n: Int) -> String {
        if n < 1024 { return "\(n) o" }
        if n < 1024 * 1024 { return String(format: "%.0f Ko", Double(n) / 1024) }
        return String(format: "%.1f Mo", Double(n) / (1024 * 1024))
    }
}

/// Carte blanche aux coins arrondis, liseré fin (fiche).
struct Card<Content: View>: View {
    @ViewBuilder let content: Content

    var body: some View {
        VStack(alignment: .leading, spacing: 0) { content }
            .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color(nsColor: .controlBackgroundColor)))
            .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(Color.primary.opacity(0.08)))
    }
}

/// Titre de section discret au-dessus d'une carte.
struct Section2<Content: View>: View {
    let title: String
    @ViewBuilder let content: Content

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(title).font(.subheadline.weight(.semibold)).foregroundStyle(.secondary).padding(.leading, 4)
            content
        }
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
                    Text(security.title).font(.body.weight(.semibold)).foregroundStyle(.primary)
                    Text(security.line).font(.callout).foregroundStyle(.secondary).lineLimit(1)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .help(text)
            .popover(isPresented: $detail, arrowEdge: .bottom) {
                Text(text).fixedSize(horizontal: false, vertical: true).frame(width: 300, alignment: .leading).padding(14)
            }
            HStack(alignment: .top, spacing: 0) {
                stepView(steps[0], action: false)
                link(steps, 1)
                stepView(steps[1], action: offer == .twoFactor)
                link(steps, 2)
                stepView(steps[2], action: false)
            }
        }
        .padding(16)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color(nsColor: .controlBackgroundColor)))
        .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(Color.primary.opacity(0.08)))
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
                    Circle().strokeBorder(action ? Color.accentColor : Color.secondary.opacity(0.4), style: StrokeStyle(lineWidth: 1.5, dash: [2, 2]))
                    if action { Image(systemName: "plus").font(.system(size: 12, weight: .bold)).foregroundStyle(Color.accentColor) }
                }
            }
            .frame(width: 28, height: 28)
            Text(s.label).font(.caption.weight(s.on || action ? .semibold : .regular))
                .foregroundStyle(s.on ? Color.primary : action ? Color.accentColor : Color.secondary)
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
        return Capsule().fill(fill).frame(height: 2).frame(maxWidth: 170).padding(.top, 13).padding(.horizontal, -26)
    }
}

/// Champ de la fiche (comme Windows 0.3.0) : au survol, la ligne se teinte et « Copier » apparaît à droite ; un clic
/// n'importe où sur la ligne copie, et « Copier » devient « Copié » en vert pendant 1,5 s, sur place.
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
        HStack(alignment: .center, spacing: 10) {
            VStack(alignment: .leading, spacing: 3) {
                Text(label).font(.caption).foregroundStyle(Theme.fieldLabel)
                Text(secret && !revealed ? String(repeating: "•", count: min(max(value.count, 8), 16)) : value)
                    .font(secret ? .system(.body, design: .monospaced) : .body)
                    .foregroundStyle(isURL ? Theme.asukeyBlue : Color.primary)
                    .lineLimit(revealed || !secret ? nil : 1)
                    .textSelection(.enabled)
            }
            Spacer(minLength: 8)
            if strength && !value.isEmpty {
                StrengthMark(password: value)
            }
            if secret && (hover || revealed) {
                Button { revealed.toggle() } label: { Image(systemName: revealed ? "eye.slash" : "eye") }
                    .buttonStyle(.borderless).help(revealed ? "Masquer" : "Afficher")
            }
            if isURL && hover, let u = URL(string: value.contains("://") ? value : "https://" + value) {
                Button { NSWorkspace.shared.open(u) } label: { Image(systemName: "arrow.up.right") }
                    .buttonStyle(.borderless).help("Ouvrir le site")
            }
            if hover || copied {
                Button { copyNow() } label: {
                    Text(copied ? "Copié" : "Copier").font(.callout.weight(.semibold))
                        .foregroundStyle(copied ? Color.green : Color.primary)
                }
                .buttonStyle(.borderless)
            }
        }
        .padding(.horizontal, 16).padding(.vertical, 10)
        .background(hover ? Color.primary.opacity(0.04) : Color.clear)
        .contentShape(Rectangle())
        .onHover { hover = $0 }
        .onTapGesture { copyNow() }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("\(label) : \(secret && !revealed ? "masqué" : value)")
        .accessibilityHint("Appuie pour copier")
        .accessibilityAddTraits(.isButton)
        .accessibilityAction(named: "Copier") { copyNow() }
        .modifier(SecretRevealAction(secret: secret, revealed: $revealed))
    }

    private func copyNow() {
        model.copy(value, secret: secret, what: "\(label.prefix(1).uppercased() + String(label.dropFirst())) copié")
        withAnimation(.easeOut(duration: 0.15)) { copied = true }
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) { withAnimation(.easeOut(duration: 0.2)) { copied = false } }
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

/// Code 2FA qui se renouvelle, avec le temps restant.
struct TotpRow: View {
    @EnvironmentObject var model: AppModel
    let raw: String
    @State private var hover = false
    @State private var copied = false

    var body: some View {
        TimelineView(.periodic(from: .now, by: 1)) { ctx in
            let r = try? Totp.code(raw, at: ctx.date)
            HStack {
                VStack(alignment: .leading, spacing: 3) {
                    Text("code 2FA").font(.caption).foregroundStyle(Theme.fieldLabel)
                    if let r {
                        Text(r.code.count == 6 ? String(r.code.prefix(3)) + " " + String(r.code.suffix(3)) : r.code).font(.system(.title3, design: .monospaced).weight(.medium))
                    } else {
                        Text("Clé 2FA illisible").foregroundStyle(.red)
                    }
                }
                Spacer()
                if let r {
                    ZStack {
                        Circle().stroke(Color.secondary.opacity(0.2), lineWidth: 3)
                        Circle().trim(from: 0, to: CGFloat(r.secondsLeft) / 30).stroke(r.secondsLeft <= 5 ? Color.red : Color.accentColor, style: StrokeStyle(lineWidth: 3, lineCap: .round)).rotationEffect(.degrees(-90))
                        Text("\(r.secondsLeft)").font(.caption2.monospacedDigit())
                    }
                    .frame(width: 26, height: 26)
                    if hover || copied {
                        Button { copy() } label: {
                            Text(copied ? "Copié" : "Copier").font(.callout.weight(.semibold)).foregroundStyle(copied ? Color.green : Color.primary)
                        }
                        .buttonStyle(.borderless)
                    }
                }
            }
            .padding(.horizontal, 16).padding(.vertical, 10)
            .background(hover ? Color.primary.opacity(0.04) : Color.clear)
            .contentShape(Rectangle())
            .onHover { hover = $0 }
            .onTapGesture { copy() }
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(totpAccessibilityLabel(at: ctx.date))
            .accessibilityHint("Appuie pour copier le code")
            .accessibilityAddTraits(.isButton)
            .accessibilityAction(named: "Copier") { copy() }
        }
    }

    private func totpAccessibilityLabel(at date: Date) -> String {
        guard let r = try? Totp.code(raw, at: date) else { return "Code 2FA illisible" }
        return "Code 2FA \(r.code), \(r.secondsLeft) secondes restantes"
    }

    /// Copie le code du moment (pas celui de l'affichage précédent).
    private func copy() {
        guard let code = try? Totp.code(raw).code else { return }
        model.copy(code, secret: true, what: "Code copié")
        withAnimation(.easeOut(duration: 0.15)) { copied = true }
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) { withAnimation(.easeOut(duration: 0.2)) { copied = false } }
    }
}
