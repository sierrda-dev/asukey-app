import CoffreKit
import SwiftUI

// MARK: Coffres

/// Tuile d'un coffre : sa couleur et son icône, comme dans la barre latérale de Windows (0.2.0).
struct VaultIcon: View {
    let ref: Vault.VaultRef
    var size: CGFloat = 30

    var body: some View {
        RoundedRectangle(cornerRadius: Theme.tileRadius(size), style: .continuous)
            .fill(Theme.hex(ref.color).gradient)
            .frame(width: size, height: size)
            .overlay(Image(systemName: Theme.vaultSymbol(ref)).font(.system(size: size * 0.43, weight: .semibold)).foregroundStyle(.white))
            .accessibilityHidden(true)
    }
}

// MARK: Synchronisation

/// Ligne discrète sous le nom du coffre : « Synchronisé il y a 2 minutes », ou « Hors ligne ».
struct SyncStatus: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        TimelineView(.periodic(from: .now, by: 30)) { _ in
            HStack(spacing: 5) {
                if model.syncing {
                    ProgressView().controlSize(.mini)
                    Text("Synchronisation…")
                } else if model.offline {
                    Image(systemName: "icloud.slash")
                    Text("Hors ligne")
                } else if model.pendingSave {
                    Image(systemName: "exclamationmark.arrow.triangle.2.circlepath")
                    Text("Enregistrement en attente")
                } else if let d = model.lastSync {
                    Image(systemName: "checkmark.icloud")
                    Text("Synchronisé \(d.formatted(.relative(presentation: .named)))")
                }
            }
            .font(.caption)
            .foregroundStyle(model.offline || model.pendingSave ? AnyShapeStyle(Color.orange) : AnyShapeStyle(HierarchicalShapeStyle.secondary))
            .lineLimit(1)
        }
    }
}

/// Bandeau hors ligne ou enregistrement en attente, avec « Réessayer ».
struct SyncBanner: View {
    @EnvironmentObject var model: AppModel

    var body: some View {
        HStack(alignment: .top, spacing: 12) {
            Image(systemName: model.offline ? "icloud.slash.fill" : "exclamationmark.arrow.triangle.2.circlepath")
                .font(.title3).foregroundStyle(.orange)
                .frame(width: 28)
            VStack(alignment: .leading, spacing: 3) {
                Text(model.offline ? "Hors ligne · lecture seule" : "Modification pas encore enregistrée").font(.subheadline.weight(.semibold))
                Text(detail).font(.caption).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 0)
            Button { Task { await model.sync(quiet: false, fetch: true) } } label: {
                if model.syncing { ProgressView() } else { Text("Réessayer") }
            }
            .buttonStyle(.glass)
            .disabled(model.syncing)
        }
        .padding(14)
        .glassEffect(.regular.tint(.orange.opacity(0.12)), in: .rect(cornerRadius: 22))
    }

    private var detail: String {
        if model.offline {
            let when = LocalCache.date.map { " du \($0.formatted(date: .abbreviated, time: .shortened))" } ?? ""
            return "Le fichier du coffre est injoignable : tu consultes la copie de cet appareil\(when). asukey se reconnecte tout seul."
        }
        return "Le fichier du coffre n'a pas pu être écrit. asukey réessaie toutes les 5 secondes ; ne verrouille pas tout de suite."
    }
}

// MARK: Sentinelle

/// Sentinelle (Watchtower de 1Password, Sentinelle de Windows) : cadran du score, robustesse globale, puis une carte
/// par type d'alerte. Tout est calculé sur l'iPhone ; seule la vérification des fuites (option) interroge Have I
/// Been Pwned, par k-anonymat.
struct SentinelView: View {
    @EnvironmentObject var model: AppModel

    /// Mêmes alertes que la Sentinelle de Windows, de la plus urgente à la plus légère.
    enum Kind: String, CaseIterable, Hashable {
        case breached, weak, reused, twofa, insecure, expiring, old, passkey, duplicates
        var title: String {
            switch self {
            case .breached: return "Mots de passe compromis"
            case .weak: return "Mots de passe faibles"
            case .reused: return "Mots de passe réutilisés"
            case .twofa: return "Double authentification disponible"
            case .insecure: return "Sites non sécurisés"
            case .expiring: return "Échéances"
            case .old: return "Mots de passe anciens"
            case .passkey: return "Passkeys disponibles"
            case .duplicates: return "Comptes en double"
            }
        }
        var detail: String {
            switch self {
            case .breached: return "Ces mots de passe apparaissent dans des fuites de données connues. Change-les en priorité."
            case .weak: return "Faciles à deviner : remplace-les par des mots de passe générés par asukey."
            case .reused: return "Un même mot de passe sur plusieurs sites : une seule fuite suffit à tous les exposer."
            case .twofa: return "Ces sites proposent un code de connexion à usage unique. Active-le sur le site, puis ajoute le code 2FA dans asukey."
            case .insecure: return "Adresse en http:// : le mot de passe circule sans chiffrement. Passe à https:// si le site le permet."
            case .expiring: return "Cartes, pièces d'identité, documents ou clés qui expirent dans moins de 60 jours, ou déjà expirés."
            case .old: return "Inchangés depuis plus d'un an. Un renouvellement limite les dégâts d'une fuite passée inaperçue."
            case .passkey: return "Ces sites acceptent les passkeys : plus sûres qu'un mot de passe, impossibles à hameçonner."
            case .duplicates: return "Même site et même identifiant enregistrés plusieurs fois : garde le plus récent."
            }
        }
        var symbol: String {
            switch self {
            case .breached: return "exclamationmark.shield.fill"
            case .weak: return "exclamationmark.triangle.fill"
            case .reused: return "arrow.triangle.2.circlepath"
            case .twofa: return "lock.shield.fill"
            case .insecure: return "lock.open.fill"
            case .expiring: return "calendar.badge.exclamationmark"
            case .old: return "hourglass"
            case .passkey: return "person.badge.key.fill"
            case .duplicates: return "square.on.square"
            }
        }
        var color: Color {
            switch self {
            case .breached: return .red
            case .weak: return .orange
            case .reused: return .yellow
            case .twofa: return .blue
            case .insecure: return .red
            case .expiring: return .orange
            case .old: return .brown
            case .passkey: return .purple
            case .duplicates: return .gray
            }
        }
        /// Gravité, comme les pastilles de Windows (Urgent, À faire, Conseil, Rangement).
        var severity: String {
            switch self {
            case .breached, .insecure: return "Urgent"
            case .weak, .reused, .expiring: return "À faire"
            case .twofa, .old, .passkey: return "Conseil"
            case .duplicates: return "Rangement"
            }
        }
        /// Clé enregistrée dans « ignore » (mêmes valeurs que Windows).
        var ignoreKey: String { self == .duplicates ? "duplicate" : rawValue }
        /// Un nouveau mot de passe règle l'alerte : « Changer le mot de passe » est proposé.
        var needsNewPassword: Bool { [.breached, .weak, .reused, .old].contains(self) }
        func items(_ r: SentinelReport) -> [Item] {
            switch self {
            case .breached: return r.breached
            case .weak: return r.weak
            case .reused: return r.reused
            case .twofa: return r.twoFactor
            case .insecure: return r.insecure
            case .expiring: return r.expiring
            case .old: return r.old
            case .passkey: return r.passkeyAvailable
            case .duplicates: return r.duplicates
            }
        }
    }

    var body: some View {
        let r = model.sentinel
        let buckets = model.strengthBuckets
        ScrollView {
            VStack(spacing: 22) {
                ScoreGauge(score: r.score, empty: r.total == 0)
                    .frame(maxWidth: 320)
                    .frame(height: 230)
                    .frame(maxWidth: .infinity)
                    .padding(.top, 8)

                ShareLink(item: "Mon score de sécurité asukey : \(r.score)/100 (\(Theme.verdict(r.score)))") {
                    Label("Partager mon score", systemImage: "square.and.arrow.up").padding(.horizontal, 6)
                }
                .buttonStyle(.glass)
                .disabled(r.total == 0)

                Text("Reçois des alertes pour chaque problème de sécurité. Ton score donne une idée générale du niveau de protection de tes mots de passe : corrige les éléments signalés pour l'améliorer.")
                    .font(.callout).foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .leading)

                if r.total > 0 {
                    NavigationLink(value: Route.sentinelList("strength")) {
                        VStack(alignment: .leading, spacing: 14) {
                            HStack {
                                Text("Robustesse globale des mots de passe").font(.headline).foregroundStyle(.primary)
                                Spacer()
                                Image(systemName: "chevron.right").font(.footnote.weight(.semibold)).foregroundStyle(.tertiary)
                            }
                            StrengthBuckets(buckets: buckets)
                        }
                        .padding(18)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .card()
                    }
                    .buttonStyle(.plain)
                }

                let toChange = Set((r.breached + r.reused + r.weak).filter { model.canEdit($0) }.map(\.id)).count
                if toChange > 0 {
                    Button { model.passwordChange = PasswordChangeRequest() } label: {
                        Label(toChange == 1 ? "Changer 1 mot de passe" : "Changer \(toChange) mots de passe", systemImage: "key.viewfinder").frame(maxWidth: .infinity)
                    }
                    .buttonStyle(.glassProminent).controlSize(.large)
                }

                let kinds = Kind.allCases.filter { !$0.items(r).isEmpty }
                if kinds.isEmpty && r.total > 0 {
                    HStack(spacing: 14) {
                        PastelIcon(symbol: "checkmark.shield.fill", color: .green, size: 44, circle: true)
                        VStack(alignment: .leading, spacing: 2) {
                            Text("Aucune alerte").font(.headline)
                            Text("Tes mots de passe sont solides et uniques.").font(.subheadline).foregroundStyle(.secondary)
                        }
                        Spacer()
                    }
                    .padding(18)
                    .card()
                }
                ForEach(kinds, id: \.self) { k in alertCard(k, count: k.items(r).count) }
                if !r.ignored.isEmpty {
                    NavigationLink(value: Route.sentinelList("ignored")) {
                        HStack {
                            Label("\(r.ignored.count) alerte\(r.ignored.count > 1 ? "s" : "") ignorée\(r.ignored.count > 1 ? "s" : "")", systemImage: "eye.slash")
                                .foregroundStyle(.secondary)
                            Spacer()
                            Image(systemName: "chevron.right").font(.footnote.weight(.semibold)).foregroundStyle(.tertiary)
                        }
                        .padding(16)
                        .card()
                    }
                    .buttonStyle(.plain)
                }

                if !model.breachCheck {
                    VStack(alignment: .leading, spacing: 12) {
                        HStack(spacing: 12) {
                            PastelIcon(symbol: "exclamationmark.shield", color: Theme.accent, size: 40, circle: true)
                            Text("Mots de passe compromis").font(.headline)
                        }
                        Text("Vérifie si tes mots de passe apparaissent dans des fuites de données connues (Have I Been Pwned). Seuls les 5 premiers caractères d'une empreinte de chaque mot de passe sont envoyés, jamais le mot de passe.")
                            .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                        Button("Activer la vérification") { model.breachCheck = true }
                            .buttonStyle(.glassProminent)
                    }
                    .padding(18)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .card()
                } else if let status = model.breachStatus {
                    Label(status, systemImage: "network").font(.callout).foregroundStyle(.secondary)
                }
            }
            .padding(.horizontal, 18)
            .padding(.bottom, 36)
            .frame(maxWidth: 640)
            .frame(maxWidth: .infinity)
        }
        .background(Color(.systemGroupedBackground))
        .contentMargins(.bottom, 12, for: .scrollContent)
        .navigationTitle("Sentinelle")
        .refreshable { await model.checkBreaches() }
    }

    private func alertCard(_ k: Kind, count: Int) -> some View {
        NavigationLink(value: Route.sentinelList(k.rawValue)) {
            VStack(alignment: .leading, spacing: 8) {
                HStack(alignment: .top) {
                    Text("\(count)").font(.largeTitle.weight(.bold)).fontDesign(.rounded).foregroundStyle(.primary)
                    Spacer()
                    Image(systemName: k.symbol).font(.system(size: 34)).foregroundStyle(k.color.opacity(0.45))
                }
                HStack(spacing: 8) {
                    Text(k.title).font(.title3.weight(.bold)).foregroundStyle(.primary)
                    Text(k.severity).font(.caption.weight(.semibold)).foregroundStyle(k.color)
                        .padding(.horizontal, 8).padding(.vertical, 3)
                        .background(k.color.opacity(0.14), in: .capsule)
                }
                Text(k.detail).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                Divider().padding(.vertical, 4)
                HStack {
                    Text("Voir les éléments").foregroundStyle(Theme.accent)
                    Spacer()
                    Image(systemName: "chevron.right").font(.footnote.weight(.semibold)).foregroundStyle(.tertiary)
                }
            }
            .padding(18)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(k.color.opacity(0.10), in: .rect(cornerRadius: 22))
            .background(Color(.secondarySystemGroupedBackground), in: .rect(cornerRadius: 22))
        }
        .buttonStyle(.plain)
    }

    static func color(_ s: Int) -> Color { s >= 75 ? .green : s >= 55 ? .orange : .red }
}

/// Cadran du score (arc dégradé à graduations, repère triangulaire), comme le Watchtower de 1Password.
struct ScoreGauge: View {
    let score: Int
    var empty = false
    private let start: Double = 150, sweep: Double = 240
    @ScaledMetric(relativeTo: .largeTitle) private var scoreSize: CGFloat = 76
    @Environment(\.dynamicTypeSize) private var typeSize

    var body: some View {
        GeometryReader { geo in
            let side = min(geo.size.width, geo.size.height * 1.15)
            let radius = side / 2 - 22
            let center = CGPoint(x: geo.size.width / 2, y: side / 2)
            ZStack {
                Circle()
                    .trim(from: 0, to: sweep / 360)
                    .stroke(AngularGradient(colors: [.teal, Color(red: 0.45, green: 0.75, blue: 0.98), Theme.blue, Theme.purple, Color(red: 0.4, green: 0.25, blue: 0.55)],
                                            center: .center, startAngle: .degrees(0), endAngle: .degrees(sweep)),
                            style: StrokeStyle(lineWidth: 40, lineCap: .round))
                    .rotationEffect(.degrees(start))
                    .frame(width: radius * 2, height: radius * 2)
                    .position(center)
                    .opacity(empty ? 0.3 : 1)
                ForEach(0...24, id: \.self) { i in
                    let a = Angle.degrees(start + sweep * Double(i) / 24)
                    let long = i % 4 == 0
                    Capsule()
                        .fill(Color.primary.opacity(0.35))
                        .frame(width: long ? 16 : 9, height: 2)
                        .offset(x: radius - (long ? 8 : 4.5))
                        .rotationEffect(a)
                        .position(center)
                }
                if !empty {
                    let a = Angle.degrees(start + sweep * Double(min(max(score, 0), 100)) / 100)
                    Image(systemName: "triangle.fill")
                        .font(.system(size: 18))
                        .foregroundStyle(Theme.blue)
                        .rotationEffect(.degrees(90))   // pointe vers l'arc une fois tourné de a
                        .offset(x: radius - 44)
                        .rotationEffect(a)
                        .position(center)
                        .animation(.smooth, value: score)
                }
                VStack(spacing: 2) {
                    Text(empty ? "—" : "\(score)")
                        .font(.system(size: min(scoreSize, typeSize.isAccessibilitySize ? 56 : 84), weight: .heavy, design: .rounded))
                        .monospacedDigit()
                        .minimumScaleFactor(0.6)
                        .contentTransition(.numericText())
                    Text(empty ? "AUCUN MOT DE PASSE" : Theme.verdict(score).uppercased())
                        .font(.headline).foregroundStyle(.secondary).kerning(0.5)
                        .minimumScaleFactor(0.7)
                        .lineLimit(1)
                }
                .position(x: center.x, y: center.y + 6)
            }
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(empty ? "Aucun mot de passe à analyser" : "Score de sécurité \(score) sur 100, \(Theme.verdict(score))")
    }
}

/// Barre de répartition de la robustesse (Fantastique … Très faible), comme Windows et 1Password.
struct StrengthBuckets: View {
    let buckets: [Int]
    var body: some View {
        let total = max(buckets.reduce(0, +), 1)
        GeometryReader { geo in
            HStack(spacing: 3) {
                ForEach(0..<5, id: \.self) { i in
                    if buckets[i] > 0 {
                        Capsule().fill(Theme.bucketColors[i])
                            .frame(width: max(14, (geo.size.width - 12) * CGFloat(buckets[i]) / CGFloat(total)))
                    }
                }
            }
        }
        .frame(height: 22)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel((0..<5).filter { buckets[$0] > 0 }.map { "\(buckets[$0]) \(Theme.bucketLabels[$0].lowercased())" }.joined(separator: ", "))
    }
}

/// Liste d'une alerte de la Sentinelle, ou de la robustesse par palier.
struct SentinelListView: View {
    @EnvironmentObject var model: AppModel
    let kind: String

    var body: some View {
        List {
            if kind == "strength" {
                let groups = Dictionary(grouping: model.items.filter { $0.isActive && !$0.field("password").isEmpty }) {
                    Theme.bucket(Strength.evaluate($0.field("password")).bits)
                }
                ForEach(0..<5, id: \.self) { b in
                    if let items = groups[b], !items.isEmpty {
                        Section {
                            ForEach(items.sorted { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending }) { row($0) }
                        } header: {
                            HStack(spacing: 8) {
                                Circle().fill(Theme.bucketColors[b]).frame(width: 10, height: 10)
                                Text("\(Theme.bucketLabels[b]) (\(items.count))")
                            }
                        }
                    }
                }
            } else if kind == "ignored" {
                let ignored = model.sentinel.ignored
                Section {
                    ForEach(Array(ignored.enumerated()), id: \.offset) { _, x in
                        row(x.item)
                            .swipeActions {
                                if model.canEdit(x.item) {
                                    Button("Signaler de nouveau", systemImage: "eye") { model.setIgnored(x.item, kind: x.kind, false) }.tint(.blue)
                                }
                            }
                    }
                } footer: { Text("Ces alertes ne sont plus signalées pour ces éléments. Balaie vers la gauche pour les signaler de nouveau.") }
            } else if let k = SentinelView.Kind(rawValue: kind) {
                let items = k.items(model.sentinel)
                if k == .duplicates {
                    ForEach(duplicateGroups(items)) { group in
                        Section(group.title) {
                            ForEach(group.items) { item in alertRow(item, k) }
                        }
                    }
                    Section {
                    } footer: {
                        Text(k.detail + " Balaie un élément vers la gauche pour ignorer l'alerte.")
                    }
                } else {
                    Section {
                        ForEach(items) { item in alertRow(item, k) }
                    } footer: {
                        Text(k.detail + (k.needsNewPassword ? " Balaie un élément vers la gauche pour changer son mot de passe pas à pas, ou pour ignorer l'alerte." : " Balaie un élément vers la gauche pour ignorer l'alerte."))
                    }
                }
            }
        }
        .listStyle(.insetGrouped)
        .navigationTitle(kind == "strength" ? "Robustesse" : kind == "ignored" ? "Alertes ignorées" : SentinelView.Kind(rawValue: kind)?.title ?? "Sentinelle")
    }

    @Environment(\.openURL) private var openURL

    /// Échéance affichée sous l'élément (alerte Échéances).
    private func row(_ item: Item, _ k: SentinelView.Kind) -> some View {
        NavigationLink(value: Route.item(item.id)) {
            HStack {
                ItemRow(item: item)
                if k == .expiring, let d = Sentinel.expiry(of: item) {
                    Spacer()
                    Text(d < Date() ? "Expiré" : d.formatted(date: .abbreviated, time: .omitted))
                        .font(.caption.weight(.semibold)).foregroundStyle(d < Date() ? .red : .orange)
                }
            }
        }
        .contextMenu { ItemMenu(item: item) }
    }

    private func row(_ item: Item) -> some View {
        NavigationLink(value: Route.item(item.id)) { ItemRow(item: item) }
            .contextMenu { ItemMenu(item: item) }
    }

    private func alertRow(_ item: Item, _ k: SentinelView.Kind) -> some View {
        row(item, k)
            .swipeActions {
                if model.canEdit(item) {
                    Button("Ignorer", systemImage: "eye.slash") { model.setIgnored(item, kind: k.ignoreKey, true) }.tint(.gray)
                }
                if k.needsNewPassword && model.canEdit(item) {
                    Button(item.pendingPassword == nil ? "Changer" : "Reprendre", systemImage: "key.viewfinder") { model.passwordChange = PasswordChangeRequest(itemId: item.id) }.tint(Theme.accent)
                }
            }
    }

    private struct DuplicateGroup: Identifiable {
        var id: String { title }
        let title: String
        let items: [Item]
    }

    /// Doublons regroupés par site, comme une liste de comptes à comparer.
    private func duplicateGroups(_ items: [Item]) -> [DuplicateGroup] {
        let grouped = Dictionary(grouping: items) { item -> String in
            let host = item.host
            if !host.isEmpty { return host }
            let title = item.title.trimmingCharacters(in: .whitespaces)
            return title.isEmpty ? "Sans titre" : title
        }
        return grouped.keys.sorted { $0.localizedCaseInsensitiveCompare($1) == .orderedAscending }.map { key in
            DuplicateGroup(title: key, items: grouped[key]!.sorted { $0.title.localizedCaseInsensitiveCompare($1.title) == .orderedAscending })
        }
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
                                        Text(details(snap, current: item)).font(.caption).foregroundStyle(.secondary)
                                    }
                                    Spacer()
                                    if model.canEdit(item) {
                                        Button("Remettre") { confirm = r.id }.buttonStyle(.glass)
                                    }
                                }
                                .padding(.vertical, 2)
                            }
                        } footer: {
                            Text("asukey garde les 20 dernières versions de chaque élément. Remettre une ancienne version garde la version actuelle dans l'historique.")
                        }
                    }
                    .overlay { if rows.isEmpty { ContentUnavailableView("Aucune version précédente", systemImage: "clock") } }
                    .confirmationDialog("Remettre cette version ?", isPresented: Binding(get: { confirm != nil }, set: { if !$0 { confirm = nil } }), titleVisibility: .visible) {
                        Button("Remettre cette version") {
                            if let i = confirm, model.restoreVersion(item, index: i) { dismiss() }
                        }
                    }
                } else {
                    ContentUnavailableView("Élément introuvable", systemImage: "questionmark.square.dashed")
                }
            }
            .navigationTitle("Historique")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .confirmationAction) { Button("OK", role: .close) { dismiss() } } }
        }
        .presentationDetents([.medium, .large])
    }

    private func details(_ snap: Item, current: Item) -> String {
        var parts = ["« \(snap.title) »"]
        if let by = snap.json["by"]?.string, !by.isEmpty { parts.append("par \(by)") }
        if snap.field("password") != current.field("password") && !snap.field("password").isEmpty { parts.append("autre mot de passe") }
        if snap.field("username") != current.field("username") { parts.append("autre identifiant") }
        return parts.joined(separator: " · ")
    }
}
