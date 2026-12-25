import CoffreKit
import SwiftUI

// MARK: Changer un mot de passe pas à pas

/// Demande de changement : un élément précis, ou tous ceux de la Sentinelle.
struct PasswordChangeRequest: Identifiable {
    let id = UUID()
    var itemId: String?
}

/// Trois étapes, comme sur les autres plateformes : copier le nouveau mot de passe, le changer sur le site, confirmer.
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
            .background(Color(.systemGroupedBackground))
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
            ItemRow(item: item).accessibilityAddTraits(.isHeader)
            Text(PasswordChangeFlow.why(item, kind: step.kind, items: model.items)).fixedSize(horizontal: false, vertical: true)
        }
        stepCard(1, stage, "Copie le nouveau mot de passe") {
            Text(Self.colored(flow.proposed)).font(.system(.title3, design: .monospaced)).textSelection(.enabled)
                .fixedSize(horizontal: false, vertical: true)
                .padding(14).frame(maxWidth: .infinity, alignment: .leading)
                .background(Color(.tertiarySystemFill), in: .rect(cornerRadius: 14))
                .accessibilityLabel("Nouveau mot de passe").accessibilityValue(flow.proposed)
            main(stage == .copy ? "Copier" : "Copier à nouveau", "doc.on.doc", stage == .copy) { if keep(flow, item) { update(flow) } }
            if stage != .confirm {
                quiet("En proposer un autre") {
                    var f = flow
                    f.propose(Generator.generate(model.generator))
                    update(f)
                }
            }
        }
        stepCard(2, stage, hasSite ? "Change-le sur le site" : "Change-le là où il sert") {
            explain(hasSite ? "asukey ouvre la page de changement. Le site te demandera sans doute l'ancien."
                    : "Dans l'application ou sur l'appareil concerné : cette fiche n'a pas d'adresse de site.")
            if hasSite { main("Ouvrir le site", "safari", stage == .site) { openSite(flow, item) } }
            quiet("Copier l'ancien") { model.copy(item.field("password"), secret: true, what: "Ancien mot de passe copié") }
        }
        stepCard(3, stage, "Confirme ici") {
            explain("Jusque-là, ta fiche garde l'ancien mot de passe : tu ne peux pas te retrouver bloqué dehors.")
            main(hasSite ? "C'est changé sur le site" : "C'est changé", "checkmark", stage == .confirm) { confirm(flow, item) }
                .disabled(stage == .copy)
            if item.pendingPassword != nil { quiet("Je ne l'ai pas changé") { abandon(flow, item) } }
        }
        HStack {
            Button("Plus tard") { var f = flow; f.next(); update(f) }
            Spacer()
            if !step.kind.isEmpty { Button("Ignorer cette alerte") { ignore(flow, item, step.kind) }.foregroundStyle(.secondary) }
        }
        .padding(.horizontal, 6).padding(.bottom, 20)
    }

    @ViewBuilder
    private func done(_ flow: PasswordChangeFlow) -> some View {
        let r = model.sentinel
        VStack(spacing: 14) {
            PastelIcon(symbol: "checkmark", color: .green, size: 64, circle: true)
            Text(r.breached.isEmpty && r.reused.isEmpty && r.weak.isEmpty ? "Tout est en ordre" : "C'est tout pour cette fois")
                .font(.title2.weight(.bold)).accessibilityAddTraits(.isHeader)
            Text(PasswordChangeFlow.changedText(flow.changed) + " " + PasswordChangeFlow.inOrder(r))
                .foregroundStyle(.secondary).multilineTextAlignment(.center)
            main("Terminé", "checkmark", true) { dismiss() }.padding(.top, 10)
        }
        .frame(maxWidth: .infinity)
        .padding(.top, 48)
    }

    // MARK: Éléments d'interface

    /// Une étape : pastille numérotée (bleue en cours, coche verte une fois faite), titre, contenu.
    private func stepCard<Content: View>(_ n: Int, _ stage: PasswordChangeFlow.Stage, _ title: String, @ViewBuilder _ content: () -> Content) -> some View {
        let done = n < stage.rawValue, now = n == stage.rawValue
        return VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 12) {
                ZStack {
                    Circle().fill(now ? Theme.accent : done ? Color.green.opacity(0.18) : Color(.tertiarySystemFill))
                    if done { Image(systemName: "checkmark").font(.footnote.weight(.bold)).foregroundStyle(.green) } else {
                        Text("\(n)").font(.subheadline.weight(.semibold)).foregroundStyle(now ? Color.white : Color.secondary)
                    }
                }
                .frame(width: 30, height: 30)
                Text(title).font(.headline)
            }
            .accessibilityElement(children: .ignore)
            .accessibilityLabel("Étape \(n) sur 3\(done ? ", faite" : now ? ", en cours" : "") : \(title)")
            .accessibilityAddTraits(.isHeader)
            content()
        }
        .padding(18)
        .frame(maxWidth: .infinity, alignment: .leading)
        .card()
    }

    private func explain(_ text: String) -> some View {
        Text(text).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
    }

    /// Bouton pleine largeur : plein pour l'étape en cours, en verre sinon.
    @ViewBuilder
    private func main(_ title: String, _ symbol: String, _ on: Bool, _ action: @escaping () -> Void) -> some View {
        let label = Label(title, systemImage: symbol).frame(maxWidth: .infinity)
        if on { Button(action: action) { label }.buttonStyle(.glassProminent).controlSize(.large) } else {
            Button(action: action) { label }.buttonStyle(.glass).controlSize(.large)
        }
    }

    private func quiet(_ title: String, _ action: @escaping () -> Void) -> some View {
        Button(title, action: action).font(.subheadline.weight(.medium)).frame(maxWidth: .infinity, minHeight: 32)
    }

    /// Chiffres en bleu, symboles en rouge : plus facile à relire.
    private static func colored(_ password: String) -> AttributedString {
        var out = AttributedString()
        for ch in password {
            var part = AttributedString(String(ch))
            if ch.isNumber { part.foregroundColor = Theme.accent } else if !ch.isLetter { part.foregroundColor = .red }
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
