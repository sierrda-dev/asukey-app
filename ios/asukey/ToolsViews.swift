import CoffreKit
import SwiftUI

// MARK: Synchronisation

/// Ligne discrète sous le nom du coffre : « Synchronisé il y a 2 minutes », ou « Hors ligne ».
struct SyncStatus: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        TimelineView(.periodic(from: .now, by: 30)) { _ in
            HStack(spacing: 5) {
                if model.syncing {
                    ProgressView().controlSize(.mini)
                    Text(L("Synchronisation…"))
                } else if model.offline {
                    Image(systemName: "icloud.slash")
                    Text(L("Hors ligne"))
                } else if model.pendingSave {
                    Image(systemName: "exclamationmark.arrow.triangle.2.circlepath")
                    Text(L("Enregistrement en attente"))
                } else if let d = model.lastSync {
                    Image(systemName: "checkmark.icloud")
                    Text(L("Synchronisé \(d.formatted(.relative(presentation: .named)))"))
                }
            }
            .font(.footnote)
            .foregroundStyle(model.offline || model.pendingSave ? AnyShapeStyle(Theme.warn) : AnyShapeStyle(Theme.quiet))
            .lineLimit(1)
        }
    }
}

/// Bandeau hors ligne ou enregistrement en attente, avec « Réessayer ».
struct SyncBanner: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        HStack(alignment: .top, spacing: 12) {
            Image(systemName: model.offline ? "icloud.slash" : "exclamationmark.arrow.triangle.2.circlepath")
                .font(.title3).foregroundStyle(Theme.warn)
                .frame(width: 28)
            VStack(alignment: .leading, spacing: 3) {
                Text(model.offline ? L("Hors ligne · lecture seule") : L("Modification pas encore enregistrée")).font(.subheadline.weight(.semibold))
                Text(detail).font(.footnote).foregroundStyle(Theme.quiet).fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 0)
            Button { Task { await model.sync(quiet: false, fetch: true) } } label: {
                if model.syncing { ProgressView() } else { Text(L("Réessayer")) }
            }
            .buttonStyle(SoftPillButton())
            .disabled(model.syncing)
        }
        .padding(14)
        .background(RoundedRectangle(cornerRadius: 26, style: .continuous).fill(Theme.tile))
        .listRowSeparator(.hidden)
        .listRowBackground(Color.clear)
    }

    private var detail: String {
        if model.offline {
            let when = LocalCache.date.map { " " + L("du \($0.formatted(date: .abbreviated, time: .shortened))") } ?? ""
            return L("Le fichier du coffre est injoignable : tu consultes la copie de cet appareil\(when). asukey se reconnecte tout seul.")
        }
        return L("Le fichier du coffre n'a pas pu être écrit. asukey réessaie toutes les 5 secondes ; ne verrouille pas tout de suite.")
    }
}

// MARK: Sentinelle

/// Alertes de la Sentinelle, dans l'ordre et avec les textes de la version Windows.
enum SentinelKind: String, CaseIterable, Identifiable {
    case breached, reused, weak, insecure, duplicate, passkey, twofa, expiring, old, ignored
    var id: String { rawValue }

    /// Un nouveau mot de passe règle l'alerte tout de suite : c'est la liste « À changer ».
    var urgent: Bool { [.breached, .reused, .weak].contains(self) }
    var changesPassword: Bool { urgent || self == .old }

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

    /// Raison affichée sous le nom d'un élément.
    func reason(_ item: Item, _ r: SentinelReport) -> String {
        switch self {
        case .breached: return L("Trouvé dans une fuite de données")
        case .reused:
            let same = r.reused.filter { $0.id != item.id && $0.field("password") == item.field("password") }
            guard let first = same.first else { return L("Mot de passe utilisé sur plusieurs sites") }
            return same.count == 1 ? L("Même mot de passe que \(first.title)") : N(same.count - 1, "Même mot de passe que \(first.title) et \(same.count - 1) autre", "Même mot de passe que \(first.title) et \(same.count - 1) autres")
        case .weak: return L("Facile à deviner")
        case .insecure: return L("Adresse en http:// : ce que tu y saisis circule en clair")
        case .duplicate: return L("Enregistré plusieurs fois")
        case .passkey: return L("Clé d'accès possible")
        case .twofa: return L("2FA possible sur ce site")
        case .expiring:
            guard let d = Sentinel.expiry(of: item) else { return L("Expire bientôt") }
            return d < Date() ? L("Expiré depuis le \(d.formatted(date: .long, time: .omitted))") : L("Expire le \(d.formatted(date: .long, time: .omitted))")
        case .old: return L("Inchangé depuis plus d'un an")
        case .ignored: return title
        }
    }
}

/// Sentinelle : combien de comptes sont en ordre, puis viennent les mots de passe à changer avec la raison de chacun.
/// Les autres points attendent dans « Quand tu auras le temps ». Tout est calculé sur l'appareil ; seule la vérification des
/// fuites (option) interroge Have I Been Pwned, par k-anonymat.
struct SentinelView: View {
    @EnvironmentObject var model: AppModel
    @State private var showAll = false
    @State private var confirmKit = false
    @State private var owner: OwnerRequest?
    @State private var kit: SharedFile?
    @SukiMode private var suki

    /// Au-delà, « Tout afficher » : la page reste lisible avec un coffre fraîchement importé.
    private static let limit = 8

    private struct Alert: Identifiable { let item: Item; let kind: SentinelKind; var id: String { item.id } }

    var body: some View {
        let r = model.sentinel, alerts = Self.alerts(r)
        List {
            Group {
                if r.total == 0 {
                    PillHero(mood: .calm, title: L("Rien à surveiller pour l'instant"), detail: suki == Suki.never ? L("Ajoute ou importe des identifiants : asukey te dira lesquels changer.") : L("Ajoute ou importe des identifiants : je te dirai lesquels changer."))
                } else {
                    header(r, alerts)
                }
            }
            .listRowSeparator(.hidden).listRowBackground(Color.clear)
            .listRowInsets(EdgeInsets(top: 4, leading: 16, bottom: 10, trailing: 16))
            if !alerts.isEmpty {
                Section {
                    ForEach(showAll ? alerts : Array(alerts.prefix(Self.limit))) { a in
                        AlertRow(item: a.item, kind: a.kind, note: a.kind.reason(a.item, r))
                    }
                    if alerts.count > Self.limit && !showAll {
                        Button(L("Tout afficher (\(alerts.count))")) { showAll = true }.buttonStyle(SoftPillButton())
                            .listRowSeparator(.hidden).listRowBackground(Color.clear)
                    }
                } header: { GroupTitle(L("À changer")) }
            }
            later(r)
        }
        .quietList()
        .navigationTitle(L("Sentinelle"))
        .refreshable { await model.checkBreaches() }
        .confirmationDialog(L("Créer un kit d'urgence ?"), isPresented: $confirmKit, titleVisibility: .visible) {
            Button(L("Créer le kit")) { owner = OwnerRequest(reason: L("Créer un kit d'urgence")) { if let u = model.makeEmergencyKit() { kit = SharedFile(url: u) } } }
        } message: { Text(L("asukey crée une clé de récupération et l'inscrit dans un PDF à imprimer. Range-le en lieu sûr.")) }
        .ownerCheck($owner)
        .shareSheet($kit)
    }

    /// Suki dit où en sont les comptes et par lequel commencer, avec un bloc par compte dessous.
    private func header(_ r: SentinelReport, _ alerts: [Alert]) -> some View {
        let ok = max(0, r.total - alerts.count)
        let first = PasswordChangeFlow(report: r) { model.canEdit($0) }.step.flatMap { model.item($0.id) }
        let voice = suki != Suki.never
        let blocked = model.offline ? L("Hors ligne : tu pourras changer ces mots de passe quand le fichier du coffre sera de nouveau là.")
            : L("Le reste est dans des coffres en lecture seule : leur propriétaire peut changer ces mots de passe.")
        let detail = alerts.isEmpty ? (voice ? L("Aucun mot de passe à changer. Je te préviens si ça change.") : L("Aucun mot de passe à changer."))
            : first.map { voice ? L("On commence par \($0.title) ?") : L("Commence par \($0.title).") } ?? blocked
        return VStack(spacing: 18) {
            PillHero(mood: alerts.isEmpty ? .happy : r.breached.isEmpty ? .curious : .worried,
                     title: alerts.isEmpty ? L("Tout est en ordre") : N(ok, "\(ok) compte sur \(r.total) en ordre", "\(ok) comptes sur \(r.total) en ordre"),
                     detail: detail, action: alerts.isEmpty || first == nil ? nil : L("Commencer")) { model.passwordChange = PasswordChangeRequest() }
            AccountBlocks(ok: ok, total: r.total)
        }
        .buttonStyle(.borderless)
    }

    @ViewBuilder
    private func later(_ r: SentinelReport) -> some View {
        let others = SentinelKind.tiles.filter { !$0.urgent && !$0.items(r).isEmpty }
        let noKit = model.vault?.hasRecovery == false && !model.offline
        if noKit || !others.isEmpty || !model.breachCheck || !r.ignored.isEmpty {
            Section {
                Group {
                    if noKit {
                        Button { confirmKit = true } label: {
                            line("cross.case", L("Créer ton kit d'urgence"), L("Pour retrouver ton coffre si tu oublies le mot de passe maître"), nil)
                        }
                    }
                    if !model.breachCheck {
                        Button { model.breachCheck = true } label: {
                            line("magnifyingglass", L("Chercher tes mots de passe dans les fuites connues"),
                                 L("Have I Been Pwned ne reçoit que les 5 premiers caractères d'une empreinte, jamais le mot de passe."), nil)
                        }
                    }
                    ForEach(others) { k in NavigationLink(value: Route.sentinelList(k)) { line(k.symbol, k.title, k.line, k.items(r).count) } }
                    if !r.ignored.isEmpty {
                        NavigationLink(value: Route.sentinelList(.ignored)) { line(SentinelKind.ignored.symbol, SentinelKind.ignored.title, SentinelKind.ignored.line, r.ignored.count) }
                    }
                }
                .buttonStyle(.plain)
                .listRowSeparator(.hidden).listRowBackground(Color.clear)
            } header: { GroupTitle(L("Quand tu auras le temps")) } footer: {
                Text(model.breachStatus ?? L("L'analyse est faite sur cet appareil.")).font(.footnote).foregroundStyle(Theme.quiet)
            }
        }
    }

    private func line(_ symbol: String, _ title: String, _ detail: String, _ count: Int?) -> some View {
        HStack(spacing: 14) {
            SoftIcon(symbol: symbol, size: 40)
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(.body.weight(.medium))
                Text(detail).font(.subheadline).foregroundStyle(Theme.quiet)
            }
            .fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 4)
            if let count { Text("\(count)").font(.subheadline.weight(.medium)).monospacedDigit().foregroundStyle(Theme.quiet) }
        }
        .padding(.vertical, 5)
        .contentShape(Rectangle())
    }

    /// Un élément n'apparaît qu'une fois, pour sa raison la plus grave.
    private static func alerts(_ r: SentinelReport) -> [Alert] {
        var seen = Set<String>()
        return SentinelKind.tiles.filter(\.urgent).flatMap { k in k.items(r).filter { seen.insert($0.id).inserted }.map { Alert(item: $0, kind: k) } }
    }
}

/// Élément signalé : la ligne ouvre la fiche, « Changer » lance le changement pas à pas, balayer propose d'ignorer.
private struct AlertRow: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    let kind: SentinelKind
    let note: String

    var body: some View {
        let editable = model.canEdit(item)
        HStack(spacing: 10) {
            ItemRow(item: item, note: item.pendingPassword == nil ? note : L("Changement commencé, à confirmer")).frame(maxWidth: .infinity, alignment: .leading)
            if kind.changesPassword && editable {
                Button(item.pendingPassword == nil ? L("Changer") : L("Reprendre")) { model.passwordChange = PasswordChangeRequest(itemId: item.id) }
                    .buttonStyle(SoftPillButton())
                    .fixedSize()
            }
        }
        .modifier(OpensItem(id: item.id))
        .listRowSeparator(.hidden).listRowBackground(OpenRowTint(id: item.id))
        .contextMenu { ItemMenu(item: item) }
        .swipeActions {
            if editable { Button(L("Ignorer"), systemImage: "bell.slash") { model.setIgnored(item, kind: kind.rawValue, true) }.tint(Theme.control) }
        }
        .accessibilityAction(named: L("Ignorer cette alerte")) { if editable { model.setIgnored(item, kind: kind.rawValue, true) } }
    }
}

/// Éléments d'une alerte secondaire, ou alertes ignorées.
struct SentinelListView: View {
    @EnvironmentObject var model: AppModel
    let kind: SentinelKind

    var body: some View {
        let r = model.sentinel
        List {
            Text(kind.line).font(.subheadline).foregroundStyle(Theme.quiet)
                .listRowSeparator(.hidden).listRowBackground(Color.clear)
            if kind == .ignored {
                ForEach(Array(r.ignored.enumerated()), id: \.offset) { _, x in
                    ItemLink(item: x.item, note: SentinelKind(rawValue: x.kind)?.title ?? x.kind)
                        .swipeActions {
                            if model.canEdit(x.item) {
                                Button(L("Signaler de nouveau"), systemImage: "bell") { model.setIgnored(x.item, kind: x.kind, false) }.tint(Theme.control)
                            }
                        }
                }
            } else {
                ForEach(kind.items(r)) { AlertRow(item: $0, kind: kind, note: [.expiring, .duplicate].contains(kind) ? kind.reason($0, r) : $0.subtitle) }
            }
        }
        .quietList()
        .overlay { if kind.items(r).isEmpty { ContentUnavailableView(L("Plus rien ici"), systemImage: "checkmark") } }
        .navigationTitle(kind.title)
        .navigationBarTitleDisplayMode(.inline)
    }
}

// MARK: Historique des versions

/// Les 20 dernières versions d'un élément ; « Remettre » garde la version actuelle dans l'historique.
struct VersionsView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let itemId: String
    @State private var confirm: Int?

    private struct Row: Identifiable {
        let id: Int
        let json: JSON
    }

    var body: some View {
        NavigationStack {
            Group {
                if let item = model.item(itemId) {
                    let rows = Array((item.json["versions"]?.array ?? []).enumerated().map { Row(id: $0.offset, json: $0.element) }.reversed())
                    List {
                        Section {
                            ForEach(rows) { r in
                                let snap = Item(json: r.json["item"] ?? .object([:]))
                                HStack(spacing: 12) {
                                    VStack(alignment: .leading, spacing: 3) {
                                        Text(Theme.date(r.json["t"]?.int64 ?? 0)).font(.body.weight(.medium))
                                        Text(details(snap, current: item)).font(.caption).foregroundStyle(Theme.quiet)
                                    }
                                    Spacer()
                                    if model.canEdit(item) {
                                        Button(L("Remettre")) { confirm = r.id }.buttonStyle(SoftPillButton())
                                    }
                                }
                                .padding(.vertical, 2)
                            }
                        } footer: {
                            Text(L("asukey garde les 20 dernières versions de chaque élément. Remettre une ancienne version garde la version actuelle dans l'historique."))
                        }
                    }
                    .overlay { if rows.isEmpty { ContentUnavailableView(L("Aucune version précédente"), systemImage: "clock") } }
                    .confirmationDialog(L("Remettre cette version ?"), isPresented: Binding(get: { confirm != nil }, set: { if !$0 { confirm = nil } }), titleVisibility: .visible) {
                        Button(L("Remettre cette version")) {
                            if let i = confirm, model.restoreVersion(item, index: i) { dismiss() }
                        }
                    }
                } else {
                    ContentUnavailableView(L("Élément introuvable"), systemImage: "questionmark.square.dashed")
                }
            }
            .navigationTitle(L("Historique"))
            .navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .confirmationAction) { Button(L("OK"), role: .close) { dismiss() } } }
        }
        .presentationDetents([.medium, .large])
    }

    private func details(_ snap: Item, current: Item) -> String {
        var parts = ["« \(snap.title) »"]
        if let by = snap.json["by"]?.string, !by.isEmpty { parts.append(L("par \(by)")) }
        if snap.field("password") != current.field("password") && !snap.field("password").isEmpty { parts.append(L("autre mot de passe")) }
        if snap.field("username") != current.field("username") { parts.append(L("autre identifiant")) }
        return parts.joined(separator: " · ")
    }
}
