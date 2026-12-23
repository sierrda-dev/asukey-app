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
        case .breached: return "Mots de passe compromis"
        case .reused: return "Mots de passe réutilisés"
        case .weak: return "Mots de passe faibles"
        case .insecure: return "Sites non sécurisés"
        case .duplicate: return "Doublons"
        case .passkey: return "Clés d'accès possibles"
        case .twofa: return "2FA disponible"
        case .expiring: return "Expirent bientôt"
        case .old: return "Mots de passe anciens"
        case .ignored: return "Alertes ignorées"
        }
    }

    var line: String {
        switch self {
        case .breached: return "Apparus dans des fuites de données. Change-les en priorité."
        case .reused: return "Utilisés sur plusieurs sites. Remplace-les par des mots de passe uniques."
        case .weak: return "Faciles à deviner. Remplace-les par des mots de passe robustes."
        case .insecure: return "Sites en http:// : ce que tu y saisis circule en clair."
        case .duplicate: return "Éléments identiques. Supprime ceux qui sont en trop."
        case .passkey: return "Ces sites acceptent les clés d'accès, plus sûres que les mots de passe."
        case .twofa: return "Ces sites proposent la 2FA, pas encore configurée."
        case .expiring: return "Cartes, pièces d'identité, documents ou clés expirés ou bientôt expirés."
        case .old: return "Inchangés depuis plus d'un an."
        case .ignored: return "Problèmes que tu as choisi de ne plus signaler."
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

/// Sentinelle épurée : une phrase, puis les mots de passe à changer avec la raison de chacun. Les autres points (2FA
/// possible, sites non sécurisés, anciens…) suivent en simples lignes, qui ouvrent leur liste à la place de la page.
struct SentinelView: View {
    @EnvironmentObject var model: AppModel
    @State private var repairing = false
    @State private var showAll = false
    @State private var kind: SentinelKind?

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
                        Button { self.kind = nil } label: { Label("Sentinelle", systemImage: "chevron.left").foregroundStyle(Theme.link) }
                            .buttonStyle(.plain).help("Retour à la Sentinelle")
                        SentinelList(kind: kind)
                    }
                } else {
                    overview(r)
                }
            }
            .padding(.horizontal, 40).padding(.top, 52).padding(.bottom, 48)
            .frame(maxWidth: 680)
            .frame(maxWidth: .infinity)
        }
        .background(Theme.page)
        .task(id: model.items.count) { if model.breachCheck { await model.checkBreaches() } }
        .sheet(isPresented: $repairing) { RepairSheet().environmentObject(model) }
        // La liste ouverte se ferme d'elle-même quand son dernier élément est réglé.
        .onChange(of: model.revision) { _ in if let k = kind, k.items(model.report).isEmpty { kind = nil } }
    }

    private func overview(_ r: SentinelReport) -> some View {
        let alerts = Self.alerts(r)
        let others = SentinelKind.tiles.filter { !Self.urgent.contains($0) && !$0.items(r).isEmpty }
        let noKit = model.vault?.hasRecovery == false
        return VStack(alignment: .leading, spacing: 36) {
            VStack(alignment: .leading, spacing: 10) {
                Text(headline(r, alerts.count)).font(.system(size: 32, weight: .semibold)).accessibilityAddTraits(.isHeader)
                Text(line(r, alerts.count)).font(.system(size: 16)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
            if !alerts.isEmpty {
                VStack(alignment: .leading, spacing: 0) {
                    CardDivider(inset: 0)
                    ForEach(showAll ? alerts : Array(alerts.prefix(Self.limit))) { a in
                        SentinelRow(item: a.item, kind: a.kind.rawValue, ignored: false, reason: Self.reason(a.item, a.kind, r))
                        CardDivider(inset: 0)
                    }
                    HStack(spacing: 4) {
                        QuietButton("Changer un par un") { repairing = true }
                            .help("Changer un par un les mots de passe compromis, réutilisés et faibles")
                        if alerts.count > Self.limit && !showAll { QuietButton("Tout afficher (\(alerts.count))") { showAll = true } }
                    }
                    .padding(.top, 14).padding(.leading, -10)
                }
            }
            if noKit || !others.isEmpty || !model.breachCheck {
                VStack(alignment: .leading, spacing: 0) {
                    Text("Pour aller plus loin").font(.system(size: 14, weight: .semibold)).padding(.bottom, 10).accessibilityAddTraits(.isHeader)
                    CardDivider(inset: 0)
                    if noKit {
                        SentinelLink(title: "Créer ton kit d'urgence", line: "Sans lui, un mot de passe maître oublié est irrécupérable.", count: nil) { model.makeEmergencyKit() }
                    }
                    if !model.breachCheck {
                        SentinelLink(title: "Chercher tes mots de passe dans les fuites connues",
                                     line: "Have I Been Pwned ne reçoit que les 5 premiers caractères d'une empreinte, jamais le mot de passe.", count: nil) {
                            model.breachCheck = true
                            Task { await model.checkBreaches() }
                        }
                    }
                    ForEach(others) { k in SentinelLink(title: k.title, line: k.line, count: k.items(r).count) { kind = k } }
                }
            }
            if model.breachCheck || !r.ignored.isEmpty {
                VStack(alignment: .leading, spacing: 6) {
                    HStack(spacing: 4) {
                        if model.breachCheck {
                            QuietButton("Vérifier les fuites") { Task { await model.checkBreaches() } }.disabled(model.breachStatus == "Vérification…")
                        }
                        if !r.ignored.isEmpty { QuietButton("Alertes ignorées (\(r.ignored.count))") { kind = .ignored } }
                    }
                    .padding(.leading, -10)
                    if let status = model.breachStatus { Text(status).font(.system(size: 13)).foregroundStyle(.secondary) }
                }
            }
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }

    /// Un élément n'apparaît qu'une fois, pour sa raison la plus grave.
    private static func alerts(_ r: SentinelReport) -> [Alert] {
        var seen = Set<String>()
        return urgent.flatMap { k in k.items(r).filter { seen.insert($0.id).inserted }.map { Alert(item: $0, kind: k) } }
    }

    private static func reason(_ item: Item, _ kind: SentinelKind, _ r: SentinelReport) -> String {
        switch kind {
        case .breached: return "Ce mot de passe est apparu dans une fuite."
        case .reused:
            let same = r.reused.filter { $0.id != item.id && $0.field("password") == item.field("password") }
            guard let first = same.first else { return "Mot de passe utilisé sur plusieurs sites." }
            return same.count == 1 ? "Même mot de passe que \(first.title)." : "Même mot de passe que \(first.title) et \(same.count - 1) autre\(same.count > 2 ? "s" : "")."
        default: return "Mot de passe facile à deviner."
        }
    }

    private func headline(_ r: SentinelReport, _ n: Int) -> String {
        if r.total == 0 { return "La Sentinelle est prête" }
        if n == 0 { return "Tout est en ordre" }
        let words = ["Un", "Deux", "Trois", "Quatre", "Cinq", "Six", "Sept", "Huit", "Neuf", "Dix"]
        return "\(n <= words.count ? words[n - 1] : "\(n)") mot\(n > 1 ? "s" : "") de passe à changer"
    }

    private func line(_ r: SentinelReport, _ n: Int) -> String {
        if r.total == 0 { return "Ajoute ou importe des identifiants : l'analyse se fait sur ce Mac." }
        if n == 0 { return "Aucun mot de passe à changer parmi les \(r.total) analysés sur ce Mac." }
        return n == 1 ? "Les autres mots de passe de ton coffre sont en ordre." : "Les autres sont en ordre. Commence par le premier, c'est le plus urgent."
    }
}

/// Point secondaire de la Sentinelle : un titre, une explication, le nombre ; toute la ligne se clique.
private struct SentinelLink: View {
    let title: String
    let line: String
    let count: Int?
    let action: () -> Void
    @State private var hover = false

    var body: some View {
        VStack(spacing: 0) {
            Button(action: action) {
                HStack(spacing: 12) {
                    VStack(alignment: .leading, spacing: 2) {
                        Text(title).font(.system(size: 16, weight: .medium))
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

/// Éléments d'une alerte : ouvrir la fiche, changer le mot de passe sur le site, ignorer.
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
                Text(kind.title).font(.system(size: 32, weight: .semibold))
                Text(kind.line).font(.system(size: 16)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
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
    @State private var hover = false

    var body: some View {
        let editable = model.vault?.canEdit(item.vaultId) ?? false
        HStack(spacing: 16) {
            ItemIcon(item: item, size: 38)
            VStack(alignment: .leading, spacing: 2) {
                Text(item.title).font(.system(size: 16, weight: .medium)).lineLimit(1)
                Text(ignored ? (SentinelKind(rawValue: kind)?.title ?? kind) : reason ?? item.subtitle).font(.system(size: 13)).foregroundStyle(.secondary).lineLimit(1)
            }
            Spacer(minLength: 8)
            if ignored {
                Button("Ne plus ignorer") { _ = model.run(nil) { try $0.setAlertIgnored(item.id, kind, false) } }.disabled(!editable)
            } else if hover {
                if editable { QuietButton("Ignorer") { model.ignoreSuggestion(item, kind) }.help("Ne plus signaler ce problème pour cet élément") }
                // De l'alerte à l'action en un clic (0.4.1) : la page du site pour changer le mot de passe.
                if editable && ["breached", "reused", "weak", "old"].contains(kind) && ChangePasswordPage.canOpen(item.field("url")) {
                    QuietButton("Changer sur le site") { model.openChangePassword(item) }
                        .help("Ouvre la page du site où l'on change son mot de passe")
                }
            }
            Button("Voir la fiche", action: open).buttonStyle(SoftCapsuleButton())
        }
        .padding(.vertical, 14)
        .contentShape(Rectangle())
        .onHover { hover = $0 }
        .onTapGesture(perform: open)
        .contextMenu { ItemMenu(item: item) }
        .accessibilityElement(children: .contain)
    }

    private func open() { model.filter = .all; model.listCategory = nil; model.search = ""; model.selection = item.id }
}

/// Bouton en pastille grise, texte à la couleur d'accent.
private struct SoftCapsuleButton: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label.font(.system(size: 14, weight: .medium)).foregroundStyle(Theme.link).fixedSize()
            .padding(.horizontal, 14).frame(height: 32)
            .background(Capsule().fill(Color.primary.opacity(configuration.isPressed ? 0.12 : 0.065)))
            .contentShape(Capsule())
    }
}
