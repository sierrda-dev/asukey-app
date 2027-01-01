import CoffreKit
import SwiftUI

/// La pilule de Suki au-dessus des autres apps : la demande, le coffre verrouillé, la copie et le changement à côté du site.
struct SukiAnywhereView: View {
    @ObservedObject var suki: SukiAnywhere
    @EnvironmentObject var model: AppModel
    @SukiMode private var mode

    private var face: Bool { mode != Suki.never }
    private static let quiet = Theme.pillInk.opacity(0.74)
    private static let cell = Theme.pillInk.opacity(0.13)

    var body: some View {
        let m = SukiAnywhere.margin
        Group {
            if let page = suki.page {
                content(page)
                    .foregroundStyle(Theme.pillInk)
                    .background(RoundedRectangle(cornerRadius: radius(page), style: .continuous).fill(Theme.pillFill))
                    .clipShape(RoundedRectangle(cornerRadius: radius(page), style: .continuous))
                    .shadow(color: .black.opacity(0.3), radius: 16, y: 10)
                    .fixedSize()
                    .background(GeometryReader { g in
                        Color.clear.onAppear { suki.measured(g.size) }.onChange(of: g.size) { suki.measured($0) }
                    })
                    .scaleEffect(suki.open || Motion.reduced ? 1 : 0.86, anchor: .top)
                    .opacity(suki.open ? 1 : 0)
                    .accessibilityElement(children: .contain)
                    .accessibilityLabel(face ? "Suki" : "asukey")
            }
        }
        .padding(.top, m.top).padding(.leading, m.left).padding(.trailing, m.right)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
    }

    private func radius(_ page: SukiAnywhere.Page) -> CGFloat {
        switch page {
        case .ask: return 32
        case .welcome, .locked: return 46
        case .copied: return 28
        case .mission, .done: return 36
        }
    }

    @ViewBuilder
    private func content(_ page: SukiAnywhere.Page) -> some View {
        switch page {
        case .ask: SukiAskView(suki: suki, face: face)
        case .welcome:
            sleeping(L("Choisis d'abord ton coffre"), L("Ça se passe dans la fenêtre d'asukey."), L("Ouvrir asukey")) { suki.close(); suki.showMain() }
        case .locked:
            let touch = model.canUseTouchID
            sleeping(L("Ton coffre est verrouillé"),
                     suki.notice ?? (touch ? (face ? L("Réveille-moi avec Touch ID.") : L("Ouvre-le avec Touch ID."))
                                        : face ? L("Réveille-moi avec ton mot de passe maître.") : L("Ouvre-le avec ton mot de passe maître.")),
                     touch ? "Touch ID" : L("Ouvrir asukey")) { suki.wake() }
        case .copied(let text):
            HStack(spacing: 6) {
                if face { SukiFace(mood: .away, width: 70) }
                Text(text).font(.system(size: 15, weight: .medium)).lineLimit(1).minimumScaleFactor(0.8)
                Spacer(minLength: 0)
            }
            .padding(.leading, face ? 8 : 24).padding(.trailing, 20)
            .frame(width: 400, height: 56)
        case .mission: if let item = suki.missionItem, let mission = suki.mission { change(item, mission) }
        case .done: done
        }
    }

    // MARK: Verrouillé

    private func sleeping(_ title: String, _ detail: String, _ action: String, run: @escaping () -> Void) -> some View {
        HStack(spacing: 12) {
            if face { SukiFace(mood: model.scanning ? .surprised : .asleep, width: 98) }
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(.system(size: 16, weight: .semibold)).accessibilityAddTraits(.isHeader)
                Text(detail).font(.system(size: 14)).foregroundStyle(Self.quiet)
            }
            .fixedSize(horizontal: false, vertical: true)
            .frame(maxWidth: .infinity, alignment: .leading)
            Button(action, action: run).buttonStyle(PillButton(height: 44, inverted: true)).disabled(model.scanning)
        }
        .padding(.leading, face ? 10 : 28).padding(.trailing, 20).padding(.vertical, 16)
        .frame(width: 540).frame(minHeight: 92)
    }

    // MARK: À côté du site

    private func change(_ item: Item, _ mission: SukiAnywhere.Mission) -> some View {
        let site = ChangePasswordPage.canOpen(item.field("url"))
        let place = site ? L("sur le site") : L("là où il sert")
        let text: String
        switch mission.copied {
        case nil: text = L("Copie l'ancien, puis colle-le \(place).")
        case .old: text = L("Colle-le \(place), puis copie le nouveau.")
        case .new: text = site ? L("Colle-le deux fois, puis enregistre sur le site.") : L("Colle-le, puis enregistre.")
        }
        return VStack(alignment: .leading, spacing: 0) {
            heading(face ? L("On le change ensemble") : L("Changer le mot de passe"), item.title, .curious) {
                if site {
                    Button { suki.missionSite() } label: {
                        Image(systemName: "safari").font(.system(size: 17, weight: .medium)).frame(width: 40, height: 40).contentShape(Circle())
                    }
                    .buttonStyle(.plain).help(L("Rouvrir la page du site")).accessibilityLabel(L("Rouvrir la page du site"))
                }
            }
            Text(suki.notice ?? text).font(.system(size: 14)).fixedSize(horizontal: false, vertical: true)
                .padding(.horizontal, 6).padding(.vertical, 12)
            field(L("Ancien mot de passe"), "••••••••••", copied: mission.copied == .old, main: mission.copied == nil, spoken: L("l'ancien mot de passe")) { suki.missionCopy(.old) }
            field(L("Nouveau mot de passe"), mission.proposed, copied: mission.copied == .new, main: mission.copied == .old, spoken: L("le nouveau mot de passe")) { suki.missionCopy(.new) }
            HStack(spacing: 8) {
                Button(L("Plus tard")) { suki.close() }.buttonStyle(WideButton())
                    .help(L("Le changement reste à finir : tu le retrouveras ici et dans la fiche."))
                Button(L("C'est changé")) { suki.missionDone() }.buttonStyle(WideButton(main: mission.copied == .new))
                    .help(L("Seulement quand le site a accepté le nouveau mot de passe."))
            }
            .padding(.top, 4)
        }
        .padding(.horizontal, 18).padding(.vertical, 16)
        .frame(width: 392)
    }

    private var done: some View {
        VStack(alignment: .leading, spacing: 0) {
            heading(face ? L("C'est fait, bravo !") : L("Mot de passe changé"), suki.missionItem?.title ?? "", .happy) { EmptyView() }
            Text(suki.notice.map { L("Pas encore enregistré. \($0) asukey réessaie tout seul.") }
                 ?? L("Ta fiche a le nouveau mot de passe. L'ancien reste dans son historique."))
                .font(.system(size: 14)).fixedSize(horizontal: false, vertical: true)
                .padding(.horizontal, 6).padding(.vertical, 12)
            Button(L("Terminer")) { suki.close() }.buttonStyle(WideButton(main: true))
        }
        .padding(.horizontal, 18).padding(.vertical, 16)
        .frame(width: 392)
    }

    private func heading(_ title: String, _ name: String, _ mood: Mood, @ViewBuilder trailing: () -> some View) -> some View {
        HStack(spacing: 4) {
            if face { SukiFace(mood: mood, width: 78).padding(.leading, -6) }
            VStack(alignment: .leading, spacing: 1) {
                Text(title).font(.system(size: 17, weight: .semibold)).accessibilityAddTraits(.isHeader)
                Text(name).font(.system(size: 13)).foregroundStyle(Self.quiet).lineLimit(1)
            }
            .padding(.leading, face ? 0 : 6)
            Spacer(minLength: 0)
            trailing()
        }
        .frame(minHeight: 50)
    }

    private func field(_ label: String, _ value: String, copied: Bool, main: Bool, spoken: String, run: @escaping () -> Void) -> some View {
        HStack(spacing: 8) {
            VStack(alignment: .leading, spacing: 1) {
                Text(label).font(.system(size: 12)).foregroundStyle(Self.quiet)
                Text(value).font(.system(size: 15, design: .monospaced)).lineLimit(1).minimumScaleFactor(0.6).truncationMode(.middle)
            }
            .accessibilityElement(children: .combine)
            Spacer(minLength: 0)
            Button(copied ? L("Copié") : L("Copier"), action: run)
                .buttonStyle(WideButton(main: main, wide: false))
                .accessibilityLabel(copied ? L("Copié. Copier à nouveau \(spoken)") : L("Copier \(spoken)"))
        }
        .padding(.leading, 18).padding(.trailing, 6).frame(height: 56)
        .background(Capsule().fill(Self.cell))
        .padding(.bottom, 8)
    }
}

/// Bouton posé sur la pilule : plein pour l'action du moment, discret sinon.
private struct WideButton: ButtonStyle {
    var main = false
    var wide = true

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 14, weight: .semibold)).lineLimit(1)
            .foregroundStyle(main ? Theme.pillFill : Theme.pillInk)
            .padding(.horizontal, 18).frame(maxWidth: wide ? .infinity : nil).frame(height: 44)
            .background(Capsule().fill(main ? Theme.pillInk : Theme.pillInk.opacity(0.13)))
            .opacity(configuration.isPressed ? 0.75 : 1)
            .contentShape(Capsule())
    }
}

/// « Demande à Suki » : un champ, une petite phrase et des propositions. ↑ ↓ choisissent, Entrée agit, Échap referme.
private struct SukiAskView: View {
    @ObservedObject var suki: SukiAnywhere
    @EnvironmentObject var model: AppModel
    let face: Bool
    @FocusState private var typing: Bool
    @Environment(\.colorScheme) private var scheme
    private static let row: CGFloat = 56

    var body: some View {
        let (lead, rows) = suki.answer
        let line = suki.notice ?? lead
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 0) {
                if face { SukiFace(mood: .calm, width: 78).padding(.trailing, 2) }
                else { Image(systemName: "magnifyingglass").font(.system(size: 18, weight: .medium)).frame(width: 34).padding(.leading, 12) }
                ZStack(alignment: .leading) {
                    if suki.query.isEmpty {
                        Text(face ? L("Demande à Suki…") : L("Demande quelque chose…")).foregroundStyle(Theme.pillInk.opacity(0.72)).allowsHitTesting(false).accessibilityHidden(true)
                    }
                    TextField("", text: $suki.query)
                        .textFieldStyle(.plain)
                        .focused($typing)
                        .foregroundStyle(Color.primary).tint(Color.primary)
                        // Le champ est posé sur l'inverse du thème : son curseur et sa sélection aussi.
                        .environment(\.colorScheme, scheme == .dark ? .light : .dark)
                        .accessibilityLabel(face ? L("Demander à Suki") : L("Demander quelque chose"))
                }
                .font(.system(size: 19))
                Button { suki.close() } label: {
                    Image(systemName: "xmark").font(.system(size: 14, weight: .semibold)).frame(width: 44, height: 44).contentShape(Circle())
                }
                .buttonStyle(.plain).help(L("Fermer (Échap)")).accessibilityLabel(L("Fermer"))
            }
            .padding(.leading, 10).padding(.trailing, 14).frame(height: 64)
            Text(line).font(.system(size: 13)).foregroundStyle(Theme.pillInk.opacity(0.74)).lineLimit(1)
                .padding(.horizontal, 26).frame(height: 22)
            if rows.count > 6 {
                ScrollViewReader { proxy in
                    ScrollView { list(rows) }
                        .frame(height: Self.row * 6)
                        .onChange(of: suki.pick) { i in if rows.indices.contains(i) { proxy.scrollTo(rows[i].id) } }
                }
                .padding(.top, 4).padding(.bottom, 10)
            } else { list(rows).padding(.top, 4).padding(.bottom, 10) }
        }
        .frame(width: 540)
        .onAppear { DispatchQueue.main.async { typing = true } }
        .onChange(of: line) { suki.say($0) }
        .onChange(of: suki.pick) { i in
            // Le curseur reste dans le champ : VoiceOver lit la ligne choisie.
            if rows.indices.contains(i) { suki.say([rows[i].title, rows[i].detail, rows[i].action].filter { !$0.isEmpty }.joined(separator: ", ")) }
        }
    }

    private func list(_ rows: [SukiRow]) -> some View {
        VStack(spacing: 0) {
            ForEach(Array(rows.enumerated()), id: \.element.id) { i, row in
                Button { suki.pick = i; row.run() } label: { SukiRowView(row: row, picked: i == suki.pick) }
                    .buttonStyle(.plain)
                    .onHover { if $0 { suki.hover(i) } }
                    .contextMenu { if let item = row.item { more(item) } }
                    .accessibilityAddTraits(i == suki.pick ? .isSelected : [])
                    .id(row.id)
            }
        }
        .padding(.horizontal, 12)
    }

    @ViewBuilder
    private func more(_ item: Item) -> some View {
        if !item.field("username").isEmpty || !item.field("email").isEmpty { Button(L("Copier le nom d'utilisateur")) { suki.copyUser(item) } }
        if !SukiAsk.totp(of: item).isEmpty { Button(L("Copier le code 2FA")) { suki.copyCode(item) } }
        if CoffreMacApp.siteURL(item) != nil { Button(L("Ouvrir le site")) { suki.openSite(item) } }
        Button(L("Ouvrir la fiche")) { suki.openItem(item) }
    }
}

private struct SukiRowView: View {
    let row: SukiRow
    let picked: Bool

    var body: some View {
        if let key = row.code {
            TimelineView(.periodic(from: .now, by: 1)) { context in
                let now = try? Totp.code(key, at: context.date)
                line(now.map { TotpRow.spaced($0.code) } ?? row.title,
                     now.map { N($0.secondsLeft, "Code \(row.detail), encore \($0.secondsLeft) seconde", "Code \(row.detail), encore \($0.secondsLeft) secondes") } ?? L("Sa clé 2FA est illisible"), digits: true)
            }
        } else { line(row.title, row.detail, digits: false) }
    }

    private func line(_ title: String, _ detail: String, digits: Bool) -> some View {
        HStack(spacing: 12) {
            switch row.icon {
            case .item(let item): ItemIcon(item: item, size: 36)
            case .symbol(let name):
                Image(systemName: name).font(.system(size: 15, weight: .medium)).frame(width: 36, height: 36)
                    .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Theme.pillInk.opacity(0.13)))
            }
            VStack(alignment: .leading, spacing: 1) {
                Group {
                    if digits { Text(title).monospacedDigit() } else { Text(title) }
                }
                .font(.system(size: 15, weight: .semibold, design: row.mono ? .monospaced : .default))
                if !detail.isEmpty { Text(detail).font(.system(size: 13)).monospacedDigit().foregroundStyle(Theme.pillInk.opacity(0.74)) }
            }
            .lineLimit(1)
            Spacer(minLength: 8)
            if !row.action.isEmpty { Text(row.action).font(.system(size: 13, weight: .medium)).lineLimit(1).fixedSize() }
        }
        .padding(.leading, 10).padding(.trailing, 16).frame(height: 56)
        .background(Capsule().fill(Theme.pillInk.opacity(picked ? 0.14 : 0)))
        .contentShape(Capsule())
    }
}
