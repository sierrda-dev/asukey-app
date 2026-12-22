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

    var symbol: String {
        switch self {
        case .breached: return "exclamationmark.shield"
        case .reused: return "arrow.triangle.2.circlepath"
        case .weak: return "lock.trianglebadge.exclamationmark"
        case .insecure: return "lock.open"
        case .duplicate: return "square.on.square"
        case .passkey: return "person.badge.key"
        case .twofa: return "lock.shield"
        case .expiring: return "clock"
        case .old: return "calendar"
        case .ignored: return "bell.slash"
        }
    }

    var severity: (label: String, tint: Color) {
        switch self {
        case .breached, .reused, .weak, .insecure: return ("Urgent", Theme.alert)
        case .expiring, .old: return ("À faire", Theme.warn)
        case .passkey, .twofa: return ("Conseil", Theme.dynamic(light: 0x7C4DDB, dark: 0xA98BF5))
        case .duplicate, .ignored: return ("Rangement", .secondary)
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

/// Sentinelle sur toute la largeur, comme sous Windows : titre et cadran, robustesse globale, puis une tuile par problème.
/// Une tuile ouvre sa liste à la place de la page ; la flèche de la barre d'outils revient.
struct SentinelView: View {
    @EnvironmentObject var model: AppModel
    @State private var repairing = false
    @State private var kind: SentinelKind?

    var body: some View {
        let r = model.report
        ScrollView {
            Group {
                if let kind {
                    SentinelList(kind: kind)
                } else {
                    overview(r)
                }
            }
            .padding(.horizontal, 36).padding(.top, 24).padding(.bottom, 40)
            .frame(maxWidth: 1040)
            .frame(maxWidth: .infinity)
        }
        .background(Theme.page)
        .navigationTitle(kind?.title ?? "Sentinelle")
        .navigationSubtitle("")
        .toolbar {
            if kind != nil {
                ToolbarItem(placement: .navigation) {
                    Button { kind = nil } label: { Label("Retour à la Sentinelle", systemImage: "chevron.left") }
                        .help("Retour à la Sentinelle (⌘[)")
                        .keyboardShortcut("[")
                }
            }
            ToolbarItem(placement: .primaryAction) { NewItemMenu() }
        }
        .task(id: model.items.count) { if model.breachCheck { await model.checkBreaches() } }
        .sheet(isPresented: $repairing) { RepairSheet().environmentObject(model) }
        // La liste ouverte se ferme d'elle-même quand son dernier élément est réglé.
        .onChange(of: model.revision) { _ in if let k = kind, k.items(model.report).isEmpty { kind = nil } }
    }

    @ViewBuilder
    private func overview(_ r: SentinelReport) -> some View {
        VStack(alignment: .leading, spacing: 18) {
            HStack(alignment: .center, spacing: 28) {
                VStack(alignment: .leading, spacing: 14) {
                    VStack(alignment: .leading, spacing: 5) {
                        Text(headline(r)).font(.system(size: 26, weight: .bold))
                        Text(r.total == 0
                             ? "Ajoute ou importe des identifiants : l'analyse se fait sur ce Mac, sans rien envoyer en ligne."
                             : "\(r.total) mot\(r.total > 1 ? "s" : "") de passe analysé\(r.total > 1 ? "s" : "") sur ce Mac, sans rien envoyer en ligne.")
                            .font(.system(size: 14)).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                    }
                    HStack(spacing: 10) {
                        if !model.alertIds.isEmpty {
                            Button { repairing = true } label: { Label("Réparer \(model.alertIds.count) alerte\(model.alertIds.count > 1 ? "s" : "")", systemImage: "wrench.and.screwdriver") }
                                .buttonStyle(.borderedProminent).controlSize(.large)
                                .help("Changer un par un les mots de passe compromis, réutilisés et faibles")
                        }
                        if model.breachCheck {
                            Button { Task { await model.checkBreaches() } } label: { Label("Vérifier les fuites", systemImage: "arrow.clockwise") }
                                .controlSize(.large)
                                .disabled(model.breachStatus == "Vérification…")
                        }
                    }
                    if let status = model.breachStatus { Text(status).font(.callout).foregroundStyle(.secondary) }
                }
                Spacer(minLength: 0)
                ScoreGauge(score: r.total == 0 ? nil : r.score)
            }
            .padding(.bottom, 6)

            if r.total > 0 { StrengthBar(items: model.items.filter { $0.isActive }) }
            if !model.breachCheck { breachOffer }

            let tiles = SentinelKind.tiles.filter { !$0.items(r).isEmpty }
            let noKit = model.vault?.hasRecovery == false
            if tiles.isEmpty && !noKit && r.total > 0 {
                Card {
                    Label("Rien à corriger pour l'instant : continue comme ça.", systemImage: "checkmark.seal.fill")
                        .foregroundStyle(Theme.good).padding(16)
                }
            }
            LazyVGrid(columns: [GridItem(.adaptive(minimum: 250), spacing: 14, alignment: .top)], spacing: 14) {
                if noKit {
                    SentinelTile(count: 1, title: "Clé de récupération manquante", line: "Sans elle, un mot de passe maître oublié est irrécupérable. Crée ton kit d'urgence.",
                                 symbol: "key", severity: SentinelKind.breached.severity, link: "Créer le kit") { model.makeEmergencyKit() }
                }
                ForEach(tiles) { k in
                    SentinelTile(count: k.items(r).count, title: k.title, line: k.line, symbol: k.symbol, severity: k.severity, link: "Afficher les éléments") { kind = k }
                }
            }
            if !r.ignored.isEmpty {
                Button("Afficher les alertes ignorées (\(r.ignored.count))") { kind = .ignored }.buttonStyle(.link)
            }
        }
    }

    private var breachOffer: some View {
        Card {
            HStack(spacing: 14) {
                Image(systemName: "exclamationmark.shield").font(.system(size: 20)).foregroundStyle(.secondary).frame(width: 28)
                VStack(alignment: .leading, spacing: 3) {
                    Text("Chercher tes mots de passe dans les fuites connues").fontWeight(.semibold)
                    Text("Have I Been Pwned ne reçoit que les 5 premiers caractères d'une empreinte, jamais le mot de passe.")
                        .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                }
                Spacer(minLength: 8)
                Button("Activer") { model.breachCheck = true; Task { await model.checkBreaches() } }
            }
            .padding(16)
        }
    }

    private func headline(_ r: SentinelReport) -> String {
        if r.total == 0 { return "La Sentinelle est prête" }
        if model.alertIds.isEmpty { return "Tout est en ordre" }
        return model.alertIds.count == 1 ? "1 mot de passe à changer" : "\(model.alertIds.count) mots de passe à changer"
    }
}

/// Cadran du score : arc de 270° en dégradé bleu, le nombre et son appréciation au centre.
struct ScoreGauge: View {
    let score: Int?

    var body: some View {
        let value = CGFloat(score ?? 0) / 100
        ZStack {
            Circle().trim(from: 0, to: 0.75)
                .stroke(Color.primary.opacity(0.08), style: StrokeStyle(lineWidth: 13, lineCap: .round))
                .rotationEffect(.degrees(135))
            if score != nil {
                Circle().trim(from: 0, to: max(0.01, 0.75 * value))
                    .stroke(AngularGradient(colors: [Theme.hex("#7CC4F7"), Theme.asukeyBlue, Theme.hex("#5B3BEF")], center: .center, startAngle: .degrees(0), endAngle: .degrees(270)),
                            style: StrokeStyle(lineWidth: 13, lineCap: .round))
                    .rotationEffect(.degrees(135))
            }
            VStack(spacing: 0) {
                Text(score.map(String.init) ?? "–").font(.system(size: 42, weight: .semibold, design: .rounded)).monospacedDigit()
                Text(verdict).font(.callout.weight(.medium)).foregroundStyle(.secondary)
            }
        }
        .frame(width: 148, height: 148)
        .padding(7)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(score.map { "Score de sécurité : \($0) sur 100, \(verdict)" } ?? "Pas encore de score")
    }

    /// Mêmes seuils que Windows (WatchtowerReport.Verdict).
    private var verdict: String {
        guard let s = score else { return "Pas de score" }
        return s >= 90 ? "Fantastique" : s >= 75 ? "Très bon" : s >= 55 ? "Bon" : s >= 35 ? "Moyen" : "Faible"
    }
}

/// Robustesse globale : une barre en segments proportionnels et sa légende (mêmes seuils que Windows).
struct StrengthBar: View {
    let items: [Item]
    private static let labels = ["Fantastique", "Très bon", "Bon", "Faible", "Très faible"]
    private static let colors = ["#1F9D3A", "#4DBB4A", "#A3CF3B", "#F2C230", "#EF8A17"].map { Theme.hex($0) }

    var body: some View {
        let b = buckets
        let shown = b.indices.filter { b[$0] > 0 }
        let total = CGFloat(max(1, b.reduce(0, +)))
        Card {
            VStack(alignment: .leading, spacing: 12) {
                Text("Robustesse globale des mots de passe").font(.headline)
                GeometryReader { g in
                    let free = g.size.width - CGFloat(max(0, shown.count - 1)) * 3
                    HStack(spacing: 3) {
                        ForEach(shown, id: \.self) { i in
                            Capsule().fill(Self.colors[i]).frame(width: max(8, free * CGFloat(b[i]) / total)).help("\(Self.labels[i]) : \(b[i])")
                        }
                    }
                }
                .frame(height: 12)
                HStack(spacing: 18) {
                    ForEach(shown, id: \.self) { i in
                        HStack(spacing: 6) {
                            Circle().fill(Self.colors[i]).frame(width: 8, height: 8)
                            Text("\(Self.labels[i]) (\(b[i]))").font(.callout).foregroundStyle(.secondary)
                        }
                    }
                }
            }
            .padding(16)
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel("Robustesse globale : " + shown.map { "\(Self.labels[$0]) \(b[$0])" }.joined(separator: ", "))
    }

    private var buckets: [Int] {
        var out = [0, 0, 0, 0, 0]
        for it in items where !it.field("password").isEmpty {
            let bits = Strength.evaluate(it.field("password")).bits
            out[bits >= 100 ? 0 : bits >= 80 ? 1 : bits >= 60 ? 2 : bits >= 40 ? 3 : 4] += 1
        }
        return out
    }
}

/// Tuile d'un problème : le nombre, sa gravité, l'explication ; toute la tuile se clique.
struct SentinelTile: View {
    let count: Int
    let title: String
    let line: String
    let symbol: String
    let severity: (label: String, tint: Color)
    let link: String
    let action: () -> Void
    @State private var hover = false

    var body: some View {
        Button(action: action) {
            Card {
                VStack(alignment: .leading, spacing: 0) {
                    HStack(alignment: .center, spacing: 10) {
                        Text("\(count)").font(.system(size: 34, weight: .semibold, design: .rounded)).monospacedDigit()
                        Chip(text: severity.label, tint: severity.tint)
                        Spacer(minLength: 0)
                        Image(systemName: symbol).font(.system(size: 24, weight: .light)).foregroundStyle(severity.tint)
                    }
                    Text(title).font(.headline).padding(.top, 8)
                    Text(line).font(.callout).foregroundStyle(.secondary).multilineTextAlignment(.leading)
                        .lineLimit(3, reservesSpace: true).padding(.top, 3)
                }
                .padding(16)
                .background(LinearGradient(colors: [severity.tint.opacity(0.08), .clear], startPoint: .topLeading, endPoint: .center))
                CardDivider(inset: 0)
                HStack {
                    Text(link).fontWeight(.medium)
                    Spacer()
                    Image(systemName: "chevron.right").font(.system(size: 11, weight: .semibold)).offset(x: hover ? 2 : 0)
                }
                .foregroundStyle(Theme.accent)
                .padding(.horizontal, 16).padding(.vertical, 10)
                .background(Color.primary.opacity(hover ? 0.035 : 0))
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { inside in withAnimation(.easeOut(duration: 0.14)) { hover = inside } }
        .accessibilityLabel("\(title), \(count), \(severity.label)")
        .accessibilityHint(link)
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
                Text("\(kind.title) (\(rows.count))").font(.system(size: 26, weight: .bold))
                Text(kind.line).font(.system(size: 14)).foregroundStyle(.secondary)
            }
            Card {
                ForEach(Array(rows.enumerated()), id: \.element.id) { i, row in
                    if i > 0 { CardDivider(inset: 62) }
                    SentinelRow(item: row.item, kind: row.kind, ignored: kind == .ignored)
                }
            }
        }
        .frame(maxWidth: 720)
    }
}

private struct SentinelRow: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    let kind: String
    let ignored: Bool
    @State private var hover = false

    var body: some View {
        let editable = model.vault?.canEdit(item.vaultId) ?? false
        HStack(spacing: 12) {
            ItemIcon(item: item, size: 34)
            VStack(alignment: .leading, spacing: 2) {
                Text(item.title).fontWeight(.semibold).lineLimit(1)
                Text(ignored ? (SentinelKind(rawValue: kind)?.title ?? kind) : item.subtitle).font(.callout).foregroundStyle(.secondary).lineLimit(1)
            }
            Spacer(minLength: 8)
            if ignored {
                Button("Ne plus ignorer") { _ = model.run(nil) { try $0.setAlertIgnored(item.id, kind, false) } }.disabled(!editable)
            } else {
                if editable { Button("Ignorer") { model.ignoreSuggestion(item, kind) }.buttonStyle(.borderless).help("Ne plus signaler ce problème pour cet élément") }
                // De l'alerte à l'action en un clic (0.4.1) : la page du site pour changer le mot de passe.
                if editable && ["breached", "reused", "weak", "old"].contains(kind) && ChangePasswordPage.canOpen(item.field("url")) {
                    Button("Changer sur le site") { model.openChangePassword(item) }
                        .help("Ouvre la page du site où l'on change son mot de passe")
                }
            }
            Image(systemName: "chevron.right").font(.system(size: 11, weight: .semibold)).foregroundStyle(.tertiary)
        }
        .padding(.horizontal, 16).padding(.vertical, 11)
        .background(Color.primary.opacity(hover ? 0.035 : 0))
        .contentShape(Rectangle())
        .onHover { hover = $0 }
        .onTapGesture { model.filter = .all; model.listCategory = nil; model.search = ""; model.selection = item.id }
        .contextMenu { ItemMenu(item: item) }
        .accessibilityElement(children: .contain)
    }
}
