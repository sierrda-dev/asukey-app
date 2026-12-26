import CoffreKit
import SwiftUI

// MARK: Changer un mot de passe pas à pas

/// Demande de changement : un élément précis, ou tous ceux de la Sentinelle.
struct PasswordChangeRequest: Identifiable {
    let id = UUID()
    var itemId: String?
}

/// Une étape à la fois, comme sous Windows : copier le nouveau mot de passe, le changer sur le site, confirmer.
/// L'ancien reste dans la fiche jusqu'à la confirmation : passer dans Safari, verrouiller ou fermer ne perd rien.
struct PasswordChangeView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let request: PasswordChangeRequest
    @State private var flow: PasswordChangeFlow?

    var body: some View {
        NavigationStack {
            ScrollView {
                VStack(alignment: .leading, spacing: 18) {
                    if let flow {
                        if let step = flow.step, let item = model.item(step.id) { change(flow, step, item) } else { done(flow) }
                    }
                }
                .padding(.horizontal, 18).padding(.vertical, 12)
                .frame(maxWidth: 560)
                .frame(maxWidth: .infinity)
            }
            .background(Theme.page)
            .navigationTitle(title)
            .navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .cancellationAction) { Button("Fermer", role: .close) { dismiss() } } }
        }
        .onAppear {
            guard flow == nil else { return }
            update(PasswordChangeFlow(report: model.sentinel, startingWith: request.itemId.flatMap { model.item($0) }) { model.canEdit($0) })
        }
        // Coffre mis à jour depuis un autre appareil : l'élément en cours est peut-être déjà réglé.
        .onChange(of: model.revision) { _, _ in if let flow { update(flow) } }
    }

    private var title: String {
        guard let flow, flow.step != nil else { return "" }
        return flow.left == 1 ? "Le dernier" : "Encore \(flow.left)"
    }

    private func update(_ value: PasswordChangeFlow) {
        var next = value
        next.settle(report: model.sentinel, items: model.items) { Generator.generate(model.generator) }
        withAnimation(.snappy) { flow = next }
    }

    @ViewBuilder
    private func change(_ flow: PasswordChangeFlow, _ step: PasswordChangeFlow.Step, _ item: Item) -> some View {
        let hasSite = ChangePasswordPage.canOpen(item.field("url"))
        let stage = flow.stage(item, hasSite: hasSite)
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 14) {
                ItemIcon(item: item, size: 48)
                VStack(alignment: .leading, spacing: 2) {
                    Text(item.title).font(.title2.weight(.semibold)).lineLimit(1).accessibilityAddTraits(.isHeader)
                    Text(item.subtitle).font(.subheadline).foregroundStyle(Theme.quiet).lineLimit(1)
                }
            }
            Text(PasswordChangeFlow.why(item, kind: step.kind, items: model.items)).fixedSize(horizontal: false, vertical: true)
        }
        hero(flow, item, stage, hasSite)
        HStack(spacing: 10) {
            Text(Self.colored(flow.proposed)).font(.system(.body, design: .monospaced)).textSelection(.enabled)
                .fixedSize(horizontal: false, vertical: true)
                .frame(maxWidth: .infinity, alignment: .leading)
                .accessibilityLabel("Nouveau mot de passe").accessibilityValue(flow.proposed)
            if stage != .copy {
                Button("Copier à nouveau", systemImage: "doc.on.doc") { if keep(flow, item) { update(flow) } }
                    .labelStyle(.iconOnly).foregroundStyle(Theme.quiet).buttonStyle(.plain)
                    .frame(width: 44, height: 44).contentShape(Rectangle())
            }
        }
        .padding(.leading, 20).padding(.trailing, stage == .copy ? 20 : 8).padding(.vertical, 6).frame(minHeight: 56)
        .background(RoundedRectangle(cornerRadius: 28, style: .continuous).fill(Theme.tile))
        VStack(alignment: .leading, spacing: 0) {
            if stage == .copy {
                Button("En proposer un autre") {
                    var f = flow
                    f.propose(Generator.generate(model.generator))
                    update(f)
                }
            } else {
                Button("Copier l'ancien") { model.copy(item.field("password"), secret: true, what: "Ancien mot de passe copié") }
                if stage == .site { Button("C'est déjà fait") { var f = flow; f.siteOpened = true; update(f) } }
                if stage == .confirm && hasSite { Button("Rouvrir le site") { openSite(flow, item) } }
            }
            if item.pendingPassword != nil { Button("Je ne l'ai pas changé") { abandon(flow, item) } }
        }
        .buttonStyle(SoftPillButton())
        Text("Tant que tu n'as pas confirmé, ta fiche garde l'ancien mot de passe : tu ne peux pas te retrouver bloqué dehors.")
            .font(.footnote).foregroundStyle(Theme.quiet).fixedSize(horizontal: false, vertical: true)
        Rectangle().fill(Theme.hairline).frame(height: 1)
        HStack(spacing: 8) {
            Button("Plus tard") { var f = flow; f.next(); update(f) }
            if !step.kind.isEmpty { Button("Ignorer cette alerte") { ignore(flow, item, step.kind) } }
        }
        .buttonStyle(SoftPillButton())
        .padding(.bottom, 20)
    }

    /// L'étape en cours : ce qu'il faut faire, et le bouton.
    @ViewBuilder
    private func hero(_ flow: PasswordChangeFlow, _ item: Item, _ stage: PasswordChangeFlow.Stage, _ hasSite: Bool) -> some View {
        switch stage {
        case .copy:
            PillHero(mood: .focused, title: "Copie le nouveau mot de passe",
                     detail: "asukey le garde de côté dans la fiche. Tu le colleras ensuite \(hasSite ? "sur le site" : "là où il sert").",
                     step: 1, action: "Copier") { if keep(flow, item) { update(flow) } }
        case .site:
            PillHero(mood: .focused, title: "Change-le sur le site",
                     detail: "asukey ouvre la page de changement. Le site te demandera sans doute l'ancien.",
                     step: 2, action: "Ouvrir le site") { openSite(flow, item) }
        case .confirm:
            PillHero(mood: .curious, title: hasSite ? "C'est changé sur le site ?" : "Change-le là où il sert, puis confirme",
                     detail: hasSite ? "Confirme seulement quand le site a accepté le nouveau mot de passe."
                        : "Dans l'application ou sur l'appareil concerné : cette fiche n'a pas d'adresse de site.",
                     step: 3, action: hasSite ? "Oui, c'est changé" : "C'est changé") { confirm(flow, item) }
        }
    }

    private func done(_ flow: PasswordChangeFlow) -> some View {
        let clear = model.alertIds.isEmpty
        return PillHero(mood: clear || flow.changed > 0 ? .happy : .calm, title: clear ? "Tout est en ordre" : "C'est tout pour cette fois",
                        detail: PasswordChangeFlow.changedText(flow.changed) + " " + PasswordChangeFlow.inOrder(model.sentinel),
                        action: "Terminé") { dismiss() }
            .padding(.top, 30)
    }

    /// Chiffres en bleu, symboles en rouge : plus facile à relire.
    private static func colored(_ password: String) -> AttributedString {
        var out = AttributedString()
        for ch in password {
            var part = AttributedString(String(ch))
            if ch.isNumber { part.foregroundColor = Theme.accent } else if !ch.isLetter { part.foregroundColor = Theme.alert }
            out += part
        }
        return out
    }

    // MARK: Actions

    /// Garde le nouveau mot de passe à côté de l'ancien, puis le copie : jamais un mot de passe copié et perdu.
    private func keep(_ flow: PasswordChangeFlow, _ item: Item) -> Bool {
        guard model.setPendingPassword(item, flow.proposed) else { return false }
        model.copy(flow.proposed, secret: true, what: "Nouveau mot de passe copié")
        return true
    }

    private func openSite(_ flow: PasswordChangeFlow, _ item: Item) {
        if item.pendingPassword != flow.proposed && !keep(flow, item) { return }
        var f = flow
        f.siteOpened = true
        update(f)
        model.openChangePassword(item)
    }

    private func confirm(_ flow: PasswordChangeFlow, _ item: Item) {
        guard model.confirmPendingPassword(item) else { return }
        var f = flow
        f.confirmed()
        update(f)
    }

    private func abandon(_ flow: PasswordChangeFlow, _ item: Item) {
        guard model.setPendingPassword(item, nil) else { return }
        var f = flow
        f.abandoned()
        update(f)
    }

    private func ignore(_ flow: PasswordChangeFlow, _ item: Item, _ kind: String) {
        model.setIgnored(item, kind: kind, true)
        var f = flow
        f.next()
        update(f)
    }
}
