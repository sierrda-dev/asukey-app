import AppKit
import CoffreKit
import SwiftUI

/// Alertes de la Sentinelle, dans l'ordre et avec les textes de la version Windows.
enum SentinelKind: String, Identifiable {
    case breached, reused, weak, insecure, duplicate, passkey, twofa, expiring, old, ignored
    var id: String { rawValue }

    static let tiles: [SentinelKind] = [.breached, .reused, .weak, .insecure, .duplicate, .passkey, .twofa, .expiring, .old]

    var title: String {
        switch self {
        case .breached: return L("Mots de passe compromis")
        case .reused: return L("Mots de passe réutilisés")
        case .weak: return L("Mots de passe faibles")
        case .insecure: return L("Sites non sécurisés")
        case .duplicate: return L("Doublons")
        case .passkey: return L("Clés d'accès possibles")
        case .twofa: return L("2FA disponible")
        case .expiring: return L("Expirent bientôt")
        case .old: return L("Mots de passe anciens")
        case .ignored: return L("Alertes ignorées")
        }
    }

    var line: String {
        switch self {
        case .breached: return L("Apparus dans des fuites de données. Change-les en priorité.")
        case .reused: return L("Utilisés sur plusieurs sites. Remplace-les par des mots de passe uniques.")
        case .weak: return L("Faciles à deviner. Remplace-les par des mots de passe robustes.")
        case .insecure: return L("Sites en http:// : ce que tu y saisis circule en clair.")
        case .duplicate: return L("Éléments identiques. Supprime ceux qui sont en trop.")
        case .passkey: return L("Ces sites acceptent les clés d'accès, plus sûres que les mots de passe.")
        case .twofa: return L("Ces sites proposent la 2FA, pas encore configurée.")
        case .expiring: return L("Cartes, pièces d'identité, documents ou clés expirés ou bientôt expirés.")
        case .old: return L("Inchangés depuis plus d'un an.")
        case .ignored: return L("Problèmes que tu as choisi de ne plus signaler.")
        }
    }

    var symbol: String {
        switch self {
        case .breached: return "exclamationmark.triangle"
        case .reused, .duplicate: return "square.on.square"
        case .weak: return "lock.open"
        case .insecure: return "globe"
        case .passkey: return "person.badge.key"
        case .twofa: return "lock.shield"
        case .expiring: return "calendar"
        case .old: return "clock"
        case .ignored: return "bell.slash"
        }
    }

    func items(_ r: SentinelReport) -> [Item] {
        switch self {
        case .breached: return r.breached
        case .reused: return r.reused
        case .weak: return r.weak
        case .insecure: return r.insecure
        case .duplicate: return r.duplicates
        case .passkey: return r.passkeyAvailable
        case .twofa: return r.twoFactor
        case .expiring: return r.expiring
        case .old: return r.old
        case .ignored: return r.ignored.map { $0.item }
        }
    }
}

/// Sentinelle : Suki dit combien de comptes sont en ordre, puis viennent les mots de passe à changer avec la raison de chacun.
/// Les autres points (2FA possible, sites non sécurisés, anciens…) attendent dans « Quand tu auras le temps » ; ils ouvrent
/// leur liste à la place de la page.
struct SentinelView: View {
    @EnvironmentObject var model: AppModel
    @State private var showAll = false
    @State private var kind: SentinelKind?
    @SukiMode private var suki

    /// Au-delà, « Tout afficher » : la page reste lisible avec un coffre fraîchement importé.
    private static let limit = 8
    private static let urgent: [SentinelKind] = [.breached, .reused, .weak]

    private struct Alert: Identifiable { let item: Item; let kind: SentinelKind; var id: String { item.id } }

    var body: some View {
        let r = model.report
        ScrollView {
            Group {
                if let kind {
                    VStack(alignment: .leading, spacing: 18) {
                        Button { self.kind = nil } label: { Label(L("Sentinelle"), systemImage: "chevron.left").foregroundStyle(Theme.link) }
                            .buttonStyle(.plain).help(L("Retour à la Sentinelle"))
                        SentinelList(kind: kind)
                    }
                } else {
                    overview(r)
                }
            }
            .padding(.horizontal, 32).padding(.top, 40).padding(.bottom, 48)
            .frame(maxWidth: 740)
            .frame(maxWidth: .infinity)
        }
        .background(Theme.page)
        .task(id: model.items.count) { if model.breachCheck { await model.checkBreaches() } }
        // La liste ouverte se ferme d'elle-même quand son dernier élément est réglé.
        .onChange(of: model.reportRevision) { _ in if !model.reportPending, let k = kind, k.items(model.report).isEmpty { kind = nil } }
    }

    @ViewBuilder
    private func overview(_ r: SentinelReport) -> some View {
        if r.total == 0 && model.reportPending {
            PillHero(mood: .focused, title: L("Analyse en cours"), detail: suki == Suki.never ? L("asukey regarde tes mots de passe, sur ce Mac.") : L("Je regarde tes mots de passe, sur ce Mac."))
        } else if r.total == 0 {
            PillHero(mood: .calm, title: L("Rien à surveiller pour l'instant"),
                     detail: suki == Suki.never ? L("Ajoute ou importe des identifiants : la Sentinelle te dira lesquels changer.") : L("Ajoute ou importe des identifiants : je te dirai lesquels changer."),
                     action: L("Ajouter un identifiant")) { model.newItem(.login) }
        } else {
            let alerts = Self.alerts(r)
            VStack(alignment: .leading, spacing: 40) {
                header(r, alerts)
                if !alerts.isEmpty { toChange(r, alerts) }
                later(r)
                footer(r)
            }
        }
    }

    /// Suki dit où en sont les comptes et par lequel commencer, avec un bloc par compte dessous.
    private func header(_ r: SentinelReport, _ alerts: [Alert]) -> some View {
        let ok = max(0, r.total - alerts.count)
        let first = PasswordChangeFlow(report: r) { model.vault?.canEdit($0.vaultId) ?? false }.step.flatMap { s in model.items.first { $0.id == s.id } }
        let voice = suki != Suki.never
        let detail = alerts.isEmpty ? (voice ? L("Aucun mot de passe à changer. Je te préviens si ça change.") : L("Aucun mot de passe à changer."))
            : first.map { voice ? L("On commence par \($0.title) ?") : L("Commence par \($0.title).") } ?? L("Le reste est dans des coffres en lecture seule : leur propriétaire peut changer ces mots de passe.")
        return VStack(spacing: 18) {
            PillHero(mood: alerts.isEmpty ? .happy : r.breached.isEmpty ? .curious : .worried,
                     title: alerts.isEmpty ? L("Tout est en ordre") : N(ok, "\(ok) compte sur \(r.total) en ordre", "\(ok) comptes sur \(r.total) en ordre"),
                     detail: detail, action: alerts.isEmpty || first == nil ? nil : L("Commencer")) { model.startPasswordChange() }
            AccountBlocks(ok: ok, total: r.total)
        }
    }

    private func toChange(_ r: SentinelReport, _ alerts: [Alert]) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            groupTitle(L("À changer"))
            ForEach(showAll ? alerts : Array(alerts.prefix(Self.limit))) { a in
                SentinelRow(item: a.item, kind: a.kind.rawValue, ignored: false, reason: Self.reason(a.item, a.kind, r))
                CardDivider(inset: 0)
            }
            if alerts.count > Self.limit && !showAll {
                Button(L("Tout afficher (\(alerts.count))")) { showAll = true }.buttonStyle(SoftPillButton()).padding(.top, 14)
            }
        }
    }

    @ViewBuilder
    private func later(_ r: SentinelReport) -> some View {
        let others = SentinelKind.tiles.filter { !Self.urgent.contains($0) && !$0.items(r).isEmpty }
        let noKit = model.vault?.hasRecovery == false
        if noKit || !others.isEmpty || !model.breachCheck {
            VStack(alignment: .leading, spacing: 0) {
                groupTitle(L("Quand tu auras le temps"))
                if noKit {
                    SentinelLink(symbol: "cross.case", title: L("Créer ton kit d'urgence"), line: L("Pour retrouver ton coffre si tu oublies le mot de passe maître"), count: nil) { model.makeEmergencyKit() }
                }
                if !model.breachCheck {
                    SentinelLink(symbol: "magnifyingglass", title: L("Chercher tes mots de passe dans les fuites connues"),
                                 line: L("Have I Been Pwned ne reçoit que les 5 premiers caractères d'une empreinte, jamais le mot de passe."), count: nil) {
                        model.breachCheck = true
                        Task { await model.checkBreaches() }
                    }
                }
                ForEach(others) { k in SentinelLink(symbol: k.symbol, title: k.title, line: k.line, count: k.items(r).count) { kind = k } }
            }
        }
    }

    private func groupTitle(_ text: String) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            Text(text).font(.system(size: 15, weight: .semibold)).accessibilityAddTraits(.isHeader)
            CardDivider(inset: 0)
        }
    }

    private func footer(_ r: SentinelReport) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 8) {
                if model.breachCheck {
                    Button(L("Vérifier les fuites maintenant")) { Task { await model.checkBreaches() } }.disabled(model.breachStatus == L("Vérification…"))
                }
                if !r.ignored.isEmpty { Button(L("Afficher les alertes ignorées (\(r.ignored.count))")) { kind = .ignored } }
            }
            .buttonStyle(SoftPillButton())
            if let status = model.breachStatus { Text(status) }
            Text(L("L'analyse est faite sur ce Mac."))
        }
        .font(.system(size: 12)).foregroundStyle(.secondary)
    }
    /// Un élément n'apparaît qu'une fois, pour sa raison la plus grave.
    private static func alerts(_ r: SentinelReport) -> [Alert] {
        var seen = Set<String>()
        return urgent.flatMap { k in k.items(r).filter { seen.insert($0.id).inserted }.map { Alert(item: $0, kind: k) } }
    }

    private static func reason(_ item: Item, _ kind: SentinelKind, _ r: SentinelReport) -> String {
        switch kind {
        case .breached: return L("Trouvé dans une fuite de données")
        case .reused:
            let same = r.reused.filter { $0.id != item.id && $0.field("password") == item.field("password") }
            guard let first = same.first else { return L("Mot de passe utilisé sur plusieurs sites") }
            return same.count == 1 ? L("Même mot de passe que \(first.title)") : N(same.count - 1, "Même mot de passe que \(first.title) et \(same.count - 1) autre",
                                                                                                  "Même mot de passe que \(first.title) et \(same.count - 1) autres")
        default: return L("Facile à deviner")
        }
    }
}

/// Point secondaire de la Sentinelle : un titre, une explication, le nombre ; toute la ligne se clique.
private struct SentinelLink: View {
    let symbol: String
    let title: String
    let line: String
    let count: Int?
    let action: () -> Void
    @State private var hover = false

    var body: some View {
        VStack(spacing: 0) {
            Button(action: action) {
                HStack(spacing: 16) {
                    Image(systemName: symbol).font(.system(size: 15, weight: .medium)).frame(width: 38, height: 38)
                        .background(Circle().fill(Color.primary.opacity(0.06)))
                    VStack(alignment: .leading, spacing: 2) {
                        Text(title).font(.system(size: 15, weight: .medium))
                        Text(line).font(.system(size: 13)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true).multilineTextAlignment(.leading)
                    }
                    Spacer(minLength: 8)
                    if let count { Text("\(count)").font(.system(size: 14, weight: .medium)).monospacedDigit().foregroundStyle(.secondary) }
                    Image(systemName: "chevron.right").font(.system(size: 11, weight: .semibold)).foregroundStyle(.secondary).offset(x: hover ? 2 : 0)
                }
                .padding(.vertical, 13)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .onHover { inside in withAnimation(.easeOut(duration: 0.14)) { hover = inside } }
            CardDivider(inset: 0)
        }
    }
}

/// Éléments d'une alerte : ouvrir la fiche, changer le mot de passe pas à pas, ignorer.
struct SentinelList: View {
    @EnvironmentObject var model: AppModel
    let kind: SentinelKind

    private struct Row: Identifiable { let item: Item; let kind: String; var id: String { item.id + kind } }

    var body: some View {
        let rows = kind == .ignored
            ? model.report.ignored.map { Row(item: $0.item, kind: $0.kind) }
            : kind.items(model.report).map { Row(item: $0, kind: kind.rawValue) }
        VStack(alignment: .leading, spacing: 16) {
            VStack(alignment: .leading, spacing: 5) {
                Text(kind.title).font(.system(size: 26, weight: .semibold)).accessibilityAddTraits(.isHeader)
                Text(kind.line).font(.system(size: 14)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
            LazyVStack(alignment: .leading, spacing: 0) {
                CardDivider(inset: 0)
                ForEach(rows) { row in
                    SentinelRow(item: row.item, kind: row.kind, ignored: kind == .ignored)
                    CardDivider(inset: 0)
                }
            }
        }
    }
}

private struct SentinelRow: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    let kind: String
    let ignored: Bool
    /// Raison affichée sous le nom, à la place de l'identifiant.
    var reason: String?

    var body: some View {
        let editable = model.vault?.canEdit(item.vaultId) ?? false
        HStack(spacing: 8) {
            Button(action: open) {
                HStack(spacing: 16) {
                    ItemIcon(item: item, size: 38)
                    VStack(alignment: .leading, spacing: 2) {
                        Text(item.title).font(.system(size: 16, weight: .medium)).lineLimit(1)
                        Text(ignored ? (SentinelKind(rawValue: kind)?.title ?? kind) : reason ?? item.subtitle).font(.system(size: 13)).foregroundStyle(.secondary).lineLimit(1)
                    }
                    Spacer(minLength: 8)
                }
                .padding(.vertical, 14)
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityHint(L("Ouvre la fiche"))
            if ignored {
                Button(L("Ne plus ignorer")) { _ = model.run(nil) { try $0.setAlertIgnored(item.id, kind, false) } }.disabled(!editable)
            } else if editable {
                Button(L("Ignorer")) { model.ignoreSuggestion(item, kind) }.buttonStyle(BarButton(tint: .secondary))
                    .fixedSize().help(L("Ne plus signaler ce problème pour cet élément")).accessibilityLabel(L("Ignorer pour \(item.title)"))
            }
            // De l'alerte à l'action en un clic : le changement pas à pas. Un clic sur la ligne ouvre la fiche.
            if !ignored && editable && ["breached", "reused", "weak", "old"].contains(kind) {
                Button(item.pendingPassword == nil ? L("Changer") : L("Reprendre")) { model.startPasswordChange(item.id) }
                    .help(L("Changer ce mot de passe pas à pas"))
            } else {
                Button(L("Voir la fiche"), action: open)
            }
        }
        .buttonStyle(SoftPillButton(height: 32))
        .contentShape(Rectangle())
        .contextMenu {
            if !ignored && editable {
                Button(L("Ignorer cette alerte"), systemImage: "eye.slash") { model.ignoreSuggestion(item, kind) }
                Divider()
            }
            ItemMenu(item: item)
        }
        .accessibilityElement(children: .contain)
    }

    private func open() { model.go(.all); model.listCategory = nil; model.search = ""; model.selection = item.id }
}
