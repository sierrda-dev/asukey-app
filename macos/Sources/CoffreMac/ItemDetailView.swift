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
                if !live { Text(L("Cet élément est dans la corbeille.")).font(.system(size: 14)).foregroundStyle(.secondary) } else {
                    if let conflict = item.conflicts.last { ConflictBlock(item: item, conflict: conflict, canEdit: canEdit) }
                    passwordNotice(canEdit)
                }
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
            .padding(.horizontal, narrow ? 24 : 40).padding(.top, 10).padding(.bottom, 92) // 92 : la fin de la fiche passe au-dessus des messages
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
                            .buttonStyle(.plain).help(L("Voir les éléments avec le tag « \(t) »"))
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
                Section(L("Déplacer vers")) {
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
            .help(movable ? L("Déplacer dans un autre coffre") : canEdit ? L("Coffre de l'élément") : L("Coffre partagé en lecture seule pour toi"))
            .accessibilityLabel(L("Coffre : \(ref.name)"))
        }
    }

    /// Changement commencé, ou ce qui ne va pas, avec quoi faire.
    @ViewBuilder
    private func passwordNotice(_ canEdit: Bool) -> some View {
        if !model.sukiSpeaks(for: item), let alert = ItemAlert(item, model.report) { AlertBlock(item: item, alert: alert, canEdit: canEdit) }
    }

    // MARK: Champs

    /// `key` : clé du champ, ou identifiant d'un champ personnalisé, pour l'épingler sur l'accueil.
    private enum Line { case field(key: String, String, String, secret: Bool, url: Bool), totp(key: String, String), passkey(Int) }

    private var lines: [Line] {
        var out: [Line] = []
        let all = item.category.fields.filter { !item.field($0.key).isEmpty }
        for f in all where f.key != "url" {
            out.append(f.key == "totp" ? .totp(key: f.key, item.field("totp")) : .field(key: f.key, f.label, item.field(f.key), secret: f.secret, url: false))
        }
        out += item.passkeys.indices.map { .passkey($0) }
        for f in all where f.key == "url" { out.append(.field(key: f.key, f.label, item.field("url"), secret: false, url: true)) }
        for c in item.custom where !c.value.isEmpty {
            out.append(c.type == "totp" ? .totp(key: c.id, c.value) : .field(key: c.id, c.label.isEmpty ? "champ" : c.label, c.value, secret: c.isSecret, url: c.type == "url"))
        }
        return out
    }

    @ViewBuilder
    private var fields: some View {
        ForEach(Array(lines.enumerated()), id: \.offset) { _, line in
            switch line {
            case let .field(key, label, value, secret, url):
                FieldRow(label: label, value: value, secret: secret, isURL: url, strength: key == "password", pin: HomeLayout.pin(item.id, key), canPin: item.isActive,
                         always: ["username", "email", "password"].contains(key))
            case let .totp(key, raw): TotpRow(raw: raw, pin: HomeLayout.pin(item.id, key), canPin: item.isActive)
            case let .passkey(i): passkeyRow(i)
            }
        }
    }

    /// Clé d'accès : sa date de création, et de quoi la supprimer.
    private func passkeyRow(_ index: Int) -> some View {
        let key = item.passkeys[index]
        let owner = key.userName.isEmpty ? key.rpId : key.userName
        let value = key.created > 0 ? L("Créée le \(ModifiedFooter.when(key.created, L("d MMMM yyyy")))") : owner
        let other = !item.host.isEmpty && !item.host.lowercased().hasSuffix(key.rpId.lowercased())
        let canEdit = item.deletedAt == nil && (model.vault?.canEdit(item.vaultId) ?? false)
        return HStack(spacing: 6) {
            VStack(alignment: .leading, spacing: 3) {
                FieldLabel(L("clé d'accès"))
                Text(other ? L("\(value) · \(key.rpId)") : value).font(.system(size: 16)).fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 8)
            Image(systemName: "person.badge.key.fill").font(.system(size: 16)).foregroundStyle(Theme.passkeyInk)
                .padding(.trailing, canEdit ? 2 : 0).accessibilityHidden(true)
            if canEdit {
                IconButton("trash", L("Supprimer la clé d'accès")) {
                    guard Panels.confirm(L("Supprimer la clé d'accès ?"), L("Tu ne pourras plus te connecter à \(key.rpId) avec cette clé. Retire-la aussi dans les réglages du site."),
                                         L("Supprimer"), destructive: true) else { return }
                    var copy = item
                    var list = copy.json["passkeys"]?.array ?? []
                    guard list.indices.contains(index) else { return }
                    list.remove(at: index)
                    copy.json["passkeys"] = .array(list)
                    model.run(L("Clé d'accès supprimée")) { try $0.upsert(copy) }
                }
                .padding(.trailing, -6)
            }
        }
        .padding(.leading, 14).padding(.trailing, 14)
        .frame(minHeight: 60)
        .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(Theme.passkeyGlow))
        .padding(.leading, -14).padding(.trailing, -8)
        .help(key.userName.isEmpty ? key.rpId : L("Clé d'accès pour \(key.userName) sur \(key.rpId)"))
        .accessibilityElement(children: .contain)
        .accessibilityLabel(L("Clé d'accès : \(value), \(owner)"))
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
            CardSection(title: L("Pièces jointes")) {
                ForEach(list, id: \.id) { AttachmentRow(item: item, attachment: $0, canEdit: canEdit) }
            }
        }
    }

    /// Qui peut lire l'élément, seulement dans un coffre partagé.
    @ViewBuilder
    private var access: some View {
        if let v = model.vault, let ref = v.vaults.first(where: { $0.id == item.vaultId }), ref.shared {
            let members = v.members(ref.id)
            CardSection(title: L("Qui a accès")) {
                if members.isEmpty {
                    person(v.profileName.isEmpty ? L("Toi") : v.profileName, v.profilePhoto, L("La liste des membres n'est pas disponible sur ce Mac."))
                } else {
                    ForEach(members, id: \.id) { m in
                        person(m.isMe ? L("\(m.name) (toi)") : m.name, m.isMe ? v.profilePhoto : nil, Vault.roleLabels[m.role] ?? m.role)
                    }
                }
            }
        }
    }

    private func person(_ name: String, _ photo: String?, _ line: String) -> some View {
        HStack(spacing: 12) {
            Avatar(name: name.replacingOccurrences(of: L(" (toi)"), with: ""), photo: photo, size: 30)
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
                    Text(L("Modifié le \(Self.when(item.updated, L("d MMMM yyyy")))"))
                    Image(systemName: "chevron.right").font(.system(size: 9, weight: .semibold)).rotationEffect(.degrees(open ? 90 : 0))
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityValue(open ? L("déplié") : L("replié"))
            .help(L("Date exacte, création et historique"))
            if open {
                VStack(alignment: .leading, spacing: 6) {
                    Text(L("Dernière modification \(Self.when(item.updated))"))
                    if item.created > 0 { Text(L("Créé \(Self.when(item.created))")) }
                    if !(item.json["versions"]?.array ?? []).isEmpty {
                        Button(L("Historique des versions…")) { model.versionsFor = item }.buttonStyle(.link)
                    }
                }
            }
        }
        .font(.system(size: 12)).foregroundStyle(.secondary)
    }

    /// « vendredi 18 décembre 2026 à 11:30 ».
    static func when(_ ms: Int64, _ format: String = L("EEEE d MMMM yyyy 'à' HH:mm")) -> String {
        let f = DateFormatter()
        f.locale = Lang.locale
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
            IconButton("eye", L("Ouvrir")) { model.openAttachment(item, attachment) }
            IconButton("square.and.arrow.down", L("Enregistrer…")) { model.exportAttachment(item, attachment) }
            if canEdit { IconButton("trash", L("Retirer")) { model.removeAttachment(item, attachment) } }
        }
        .padding(.vertical, 6)
    }

    private func byteLabel(_ n: Int) -> String {
        if n < 1024 { return "\(n) o" }
        if n < 1024 * 1024 { return String(format: L("%.0f Ko"), Double(n) / 1024) }
        return String(format: L("%.1f Mo"), Double(n) / (1024 * 1024))
    }
}

/// Ce qui ne va pas dans une fiche, le plus grave d'abord (bloc noir en tête, comme sous Windows 1.0.1).
struct ItemAlert {
    struct Problem { let kind: String; let text: String }
    /// Un changement de mot de passe est commencé.
    let started: Bool
    let problems: [Problem]

    init?(_ item: Item, _ r: SentinelReport) {
        started = item.pendingPassword != nil
        func has(_ list: [Item]) -> Bool { list.contains { $0.id == item.id } }
        var out: [Problem] = []
        if item.isActive && !started {
            if has(r.breached) { out.append(Problem(kind: "breached", text: L("Trouvé dans une fuite de données"))) }
            if has(r.reused) { out.append(Problem(kind: "reused", text: L("Utilisé sur plusieurs sites"))) }
            if has(r.weak) { out.append(Problem(kind: "weak", text: L("Mot de passe facile à deviner"))) }
            if has(r.insecure) { out.append(Problem(kind: "insecure", text: L("Adresse non sécurisée (http)"))) }
        }
        problems = out
        if !started && out.isEmpty { return nil }
    }

    var password: Bool { problems.contains { $0.kind != "insecure" } }
    var title: String {
        if started { return L("Changement commencé, à confirmer") }
        if problems.count > 1 || password { return password ? L("Mot de passe à changer") : L("À corriger dans cette fiche") }
        return L("Adresse à corriger")
    }
}

/// Bloc noir en tête d'une fiche à problème : la liste des raisons, « Le changer » et « Ignorer ».
private struct AlertBlock: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    let alert: ItemAlert
    let canEdit: Bool

    var body: some View {
        ViewThatFits(in: .horizontal) {
            HStack(alignment: .center, spacing: 16) { text; Spacer(minLength: 0); buttons }.frame(minWidth: 440)
            VStack(alignment: .leading, spacing: 12) { text; HStack(spacing: 6) { buttons } }.frame(maxWidth: .infinity, alignment: .leading)
        }
        .foregroundStyle(Theme.pillInk)
        .padding(.leading, 24).padding(.trailing, 18).padding(.vertical, 18)
        .background(RoundedRectangle(cornerRadius: 30, style: .continuous).fill(Theme.pillFill))
        .accessibilityElement(children: .contain)
    }

    private var text: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(alert.title).font(.system(size: 17, weight: .semibold)).accessibilityAddTraits(.isHeader)
            if alert.started { Text(L("Cette fiche garde l'ancien mot de passe en attendant.")).font(.system(size: 13.5)) }
            ForEach(alert.problems, id: \.kind) { p in
                HStack(alignment: .firstTextBaseline, spacing: 8) {
                    Circle().fill(Theme.pillInk.opacity(0.7)).frame(width: 5, height: 5).offset(y: -3).accessibilityHidden(true)
                    Text(p.text).font(.system(size: 13.5))
                }
            }
            if !canEdit { Text(L("Coffre en lecture seule : son propriétaire peut corriger.")).font(.system(size: 13.5)) }
        }
        .fixedSize(horizontal: false, vertical: true)
    }

    @ViewBuilder
    private var buttons: some View {
        if canEdit {
            if alert.problems.count > 1 {
                Menu {
                    ForEach(alert.problems, id: \.kind) { p in Button(p.text) { model.ignoreSuggestion(item, p.kind) } }
                } label: { ignoring }
                    .menuStyle(.button).buttonStyle(.plain).menuIndicator(.hidden).fixedSize()
                    .help(L("Choisir l'alerte à ne plus signaler"))
            } else if let only = alert.problems.first {
                Button { model.ignoreSuggestion(item, only.kind) } label: { ignoring }.buttonStyle(.plain).help(L("Ne plus signaler ce problème pour cet élément"))
            }
            if alert.started || alert.password {
                Button(alert.started ? L("Reprendre") : L("Le changer")) { model.startPasswordChange(item.id) }.buttonStyle(PillButton(height: 36, inverted: true))
            } else {
                Button(L("Corriger")) { model.edit(item) }.buttonStyle(PillButton(height: 36, inverted: true))
            }
        }
    }

    private var ignoring: some View {
        Text(L("Ignorer")).font(.system(size: 13, weight: .medium)).foregroundStyle(Theme.pillInk).padding(.horizontal, 12).frame(height: 36).contentShape(Rectangle())
    }
}

/// Sécurité de connexion : une carte claire à trois colonnes (mot de passe, 2FA, clé d'accès). Chacune a sa barre de couleur,
/// grise tant qu'elle manque. Une seule action est proposée, la plus utile. Un clic sur le titre donne le détail.
struct SignInPath: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    let security: SignInSecurity
    let canEdit: Bool
    @State private var detail = false

    private struct Step { let label: String; let symbol: String; let on: Bool; let color: Color; let state: String; let spoken: String; let action: SignInSecurity.Offer }

    var body: some View {
        let site = CoffreMacApp.siteURL(item)
        let offer = canEdit ? security.offer(ignored: item.ignored, passkeyFirst: site != nil) : .nothing
        let steps = [
            Step(label: L("Mot de passe"), symbol: "key.fill", on: security.hasPassword, color: Theme.stepPassword, state: security.hasPassword ? L("En place") : L("Aucun"),
                 spoken: security.hasPassword ? L("Mot de passe : enregistré") : L("Mot de passe : aucun"), action: .nothing),
            Step(label: L("Code 2FA"), symbol: "clock.fill", on: security.hasTwoFactor, color: Theme.stepTwoFactor,
                 state: security.hasTwoFactor ? L("En place") : security.twoFactorPossible ? L("Possible ici") : L("Aucun"), spoken: tfaState(offer), action: offer == .twoFactor ? .twoFactor : .nothing),
            Step(label: L("Clé d'accès"), symbol: "person.badge.key.fill", on: security.hasPasskey, color: Theme.stepPasskey,
                 state: security.hasPasskey ? L("En place") : security.passkeyPossible ? L("Possible ici") : L("Aucune"),
                 spoken: security.hasPasskey ? L("Clé d'accès : enregistrée") : security.passkeyPossible ? L("Clé d'accès : possible sur ce site") : L("Clé d'accès : aucune"),
                 action: offer == .passkey ? .passkey : .nothing),
        ]
        let text = [security.line, "", steps[1].spoken, steps[2].spoken].joined(separator: "\n")
        let shape = RoundedRectangle(cornerRadius: 20, style: .continuous)
        VStack(alignment: .leading, spacing: 16) {
            VStack(alignment: .leading, spacing: 3) {
                Button { detail.toggle() } label: {
                    Text(security.title).font(.system(size: 15, weight: .semibold)).contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .help(text)
                .popover(isPresented: $detail, arrowEdge: .bottom) {
                    Text(text).fixedSize(horizontal: false, vertical: true).frame(width: 300, alignment: .leading).padding(14)
                }
                Text(security.line).font(.system(size: 13)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
            // Fiche étroite : l'icône passe au-dessus du nom, qui reste entier.
            ViewThatFits(in: .horizontal) {
                HStack(alignment: .top, spacing: 14) {
                    ForEach(steps.indices, id: \.self) { column(steps[$0], stacked: false).frame(minWidth: 134, maxWidth: .infinity, alignment: .leading) }
                }
                HStack(alignment: .top, spacing: 10) {
                    ForEach(steps.indices, id: \.self) { column(steps[$0], stacked: true).frame(maxWidth: .infinity, alignment: .leading) }
                }
            }
        }
        .padding(18)
        .frame(maxWidth: .infinity, alignment: .leading)
        .background(shape.fill(Theme.card))
        .overlay(shape.strokeBorder(Color.primary.opacity(0.12), lineWidth: 1).allowsHitTesting(false))
        .accessibilityElement(children: .contain)
        .accessibilityLabel(L("Sécurité de connexion : \(security.title). \(security.line). \(steps.map(\.spoken).joined(separator: ". "))"))
        .accessibilityHint(L("Appuie pour le détail des étapes"))
    }

    private func tfaState(_ offer: SignInSecurity.Offer) -> String {
        security.hasTwoFactor ? L("2FA : activée") : offer == .twoFactor ? L("2FA : possible sur ce site") : L("2FA : non configurée")
    }

    /// Barre de couleur, icône, nom et état.
    @ViewBuilder
    private func column(_ s: Step, stacked: Bool) -> some View {
        let place = stacked ? AnyLayout(VStackLayout(alignment: .leading, spacing: 8)) : AnyLayout(HStackLayout(spacing: 10))
        let body = VStack(alignment: .leading, spacing: 10) {
            Capsule().fill(s.on ? s.color : Theme.idleBar).frame(height: 4)
            place {
                Image(systemName: s.symbol).font(.system(size: 13, weight: .semibold)).foregroundStyle(s.on ? Theme.stepInk : .secondary)
                    .frame(width: 32, height: 32)
                    .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(s.on ? s.color : Color.primary.opacity(0.07)))
                VStack(alignment: .leading, spacing: 1) {
                    Text(s.label).font(.system(size: 13, weight: .semibold)).lineLimit(1).minimumScaleFactor(0.85)
                    if s.action != .nothing { Text(L("Ajouter")).font(.system(size: 12.5, weight: .semibold)).foregroundStyle(Theme.link) }
                    else { Text(s.state).font(.system(size: 12.5)).foregroundStyle(.secondary).lineLimit(1).minimumScaleFactor(0.85) }
                }
            }
        }
        switch s.action {
        case .passkey:
            Button { if let u = CoffreMacApp.siteURL(item) { NSWorkspace.shared.open(u) } } label: { body.contentShape(Rectangle()) }
                .buttonStyle(.plain)
                .help(L("Ouvre le site et crée la clé d'accès dans ses réglages de sécurité."))
                .accessibilityLabel(L("Ajouter une clé d'accès"))
                .contextMenu { Button(L("Ne plus proposer")) { model.ignoreSuggestion(item, "passkey") } }
        case .twoFactor:
            Button { model.edit(item) } label: { body.contentShape(Rectangle()) }
                .buttonStyle(.plain)
                .help(L("Active la 2FA dans les réglages du site, puis ajoute son code dans cet élément."))
                .accessibilityLabel(L("Activer la 2FA"))
                .contextMenu { Button(L("Ne plus proposer")) { model.ignoreSuggestion(item, "twofa") } }
        case .nothing:
            body.help(s.spoken).accessibilityElement(children: .ignore).accessibilityLabel(s.spoken)
        }
    }
}

/// Champ de la fiche : un clic n'importe où sur la ligne copie. Au survol, la ligne se teinte et les actions apparaissent
/// à droite (ouvrir, épingler). « Copier » reste visible pour le nom d'utilisateur et le mot de passe, l'œil des secrets aussi.
struct FieldRow: View {
    @EnvironmentObject var model: AppModel
    let label: String
    let value: String
    let secret: Bool
    let isURL: Bool
    let strength: Bool
    let pin: String
    let canPin: Bool
    /// « Copier » reste visible sans survol.
    let always: Bool
    @State private var revealed = false
    @State private var hover = false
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
            HStack(spacing: 2) {
                if !narrow || hover {
                    Group {
                        if isURL, let u = URL(string: value.contains("://") ? value : "https://" + value) {
                            IconButton("arrow.up.right", L("Ouvrir le site")) { NSWorkspace.shared.open(u) }
                        }
                        if canPin { PinButton(pin: pin) }
                    }
                    .opacity(hover ? 1 : 0)
                }
                CopyLabel(key: pin, shown: hover || always)
            }
            if weak && !narrow { StrengthBadge(password: value).padding(.leading, 4) }
            if secret {
                // Le dessin de l'œil finit sur le bord droit de la colonne.
                IconButton(revealed ? "eye.slash" : "eye", revealed ? L("Masquer") : L("Afficher")) { revealed.toggle() }.padding(.trailing, -6)
            }
        }
        .background(GeometryReader { g in
            Color.clear.onAppear { narrow = g.size.width < 380 }.onChange(of: g.size.width) { narrow = $0 < 380 }
        })
        .modifier(RowSurface(hover: $hover, tap: copyNow))
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("\(label) : \(secret && !revealed ? L("masqué") : value)")
        .accessibilityHint(L("Appuie pour copier"))
        .accessibilityAddTraits(.isButton)
        .accessibilityAction(named: L("Copier")) { copyNow() }
        .modifier(PinAction(pin: pin, on: canPin))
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
        model.copy(value, secret: secret, what: L("\(label.prefix(1).uppercased() + String(label.dropFirst())) copié"), mark: pin)
    }
}

/// « Copier », puis une coche dans un anneau qui se vide : toute la ligne est cliquable, ce texte ne fait que le dire.
private struct CopyLabel: View {
    @EnvironmentObject var model: AppModel
    let key: String
    let shown: Bool
    var body: some View {
        let mark = model.copied.flatMap { $0.key == key ? $0 : nil }
        ZStack(alignment: .trailing) {
            Text(L("Copier")).font(.system(size: 13, weight: .medium)).foregroundStyle(.secondary).opacity(shown && mark == nil ? 1 : 0)
            if let mark { CopyMark(mark: mark).transition(.opacity) }
        }
        .padding(.horizontal, 4)
        .animation(Motion.reduced ? nil : .easeOut(duration: 0.15), value: mark)
    }
}

/// Épingle au survol : met le champ sur l'accueil, ou l'en retire.
private struct PinButton: View {
    @EnvironmentObject var model: AppModel
    let pin: String
    var body: some View {
        let on = model.home.isPinned(pin)
        IconButton(on ? "pin.fill" : "pin", on ? L("Retirer de l'accueil") : L("Épingler sur l'accueil"), tint: on ? Theme.link : .secondary) { model.togglePin(pin) }
    }
}

private struct PinAction: ViewModifier {
    @EnvironmentObject var model: AppModel
    let pin: String
    let on: Bool
    @ViewBuilder
    func body(content: Content) -> some View {
        if on { content.accessibilityAction(named: model.home.isPinned(pin) ? L("Retirer de l'accueil") : L("Épingler sur l'accueil")) { model.togglePin(pin) } } else { content }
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
            content.accessibilityAction(named: revealed ? L("Masquer") : L("Afficher")) { revealed.toggle() }
        } else {
            content
        }
    }
}

/// Code 2FA qui se renouvelle, avec les secondes restantes à droite.
struct TotpRow: View {
    @EnvironmentObject var model: AppModel
    let raw: String
    let pin: String
    let canPin: Bool
    @State private var hover = false

    var body: some View {
        TimelineView(.periodic(from: .now, by: 1)) { ctx in
            let r = try? Totp.code(raw, at: ctx.date)
            HStack(spacing: 6) {
                VStack(alignment: .leading, spacing: 3) {
                    FieldLabel(L("code à usage unique"))
                    if let r {
                        Text(Self.spaced(r.code)).font(.system(size: 16)).monospacedDigit().tracking(0.6).modifier(RollingDigits(value: r.code))
                    } else {
                        Text(L("Clé 2FA illisible")).foregroundStyle(Theme.alert)
                    }
                }
                Spacer(minLength: 8)
                if let r {
                    if canPin { PinButton(pin: pin).opacity(hover ? 1 : 0) }
                    CopyLabel(key: pin, shown: true)
                    Text(L("\(r.secondsLeft) s")).font(.system(size: 13)).monospacedDigit()
                        .foregroundStyle(r.secondsLeft <= 5 ? Theme.alert : .secondary)
                        .frame(minWidth: 28, alignment: .trailing)
                }
            }
            .modifier(RowSurface(hover: $hover, tap: copy))
            .accessibilityElement(children: .ignore)
            .accessibilityLabel(r.map { L("Code 2FA \($0.code), \($0.secondsLeft) secondes restantes") } ?? L("Code 2FA illisible"))
            .accessibilityHint(L("Appuie pour copier le code"))
            .accessibilityAddTraits(.isButton)
            .accessibilityAction(named: L("Copier")) { copy() }
            .modifier(PinAction(pin: pin, on: canPin))
        }
    }

    static func spaced(_ code: String) -> String {
        code.count == 6 ? "\(code.prefix(3)) \(code.suffix(3))" : code
    }

    /// Copie le code du moment (pas celui de l'affichage précédent).
    private func copy() {
        guard let code = try? Totp.code(raw).code else { return }
        model.copy(code, secret: true, what: L("Code copié"), mark: pin)
    }
}
