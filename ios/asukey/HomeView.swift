import CoffreKit
import SwiftUI

/// Rubriques de l'accueil, à afficher, masquer et réordonner (bouton « réglages » en haut, comme 1Password).
enum HomeSection: String, CaseIterable, Identifiable {
    case sentinel, pinned, favorites, created, frequent, recent
    var id: String { rawValue }

    var title: String {
        switch self {
        case .pinned: return "Champs épinglés"
        case .favorites: return "Favoris"
        case .recent: return "Consultés récemment"
        case .created: return "Récemment créé"
        case .frequent: return "Fréquemment utilisé"
        case .sentinel: return "Alertes de la Sentinelle"
        }
    }

    var symbol: String {
        switch self {
        case .pinned: return "pin.fill"
        case .favorites: return "star.fill"
        case .recent: return "clock.fill"
        case .created: return "clock.badge.plus"
        case .frequent: return "chevron.forward.2"
        case .sentinel: return "exclamationmark.shield.fill"
        }
    }

    var color: Color {
        switch self {
        case .pinned: return .purple
        case .favorites: return .orange
        case .recent: return .teal
        case .created: return Theme.accent
        case .frequent: return .green
        case .sentinel: return .red
        }
    }
}

/// Ordre, rubriques masquées et rubriques repliées de l'accueil, gardés sur cet iPhone.
struct HomeLayout: DynamicProperty {
    @AppStorage("homeOrder2") private var orderRaw = "sentinel,pinned,favorites,created,frequent,recent"
    @AppStorage("homeHidden2") private var hiddenRaw = "recent"
    @AppStorage("homeCollapsed") private var collapsedRaw = ""

    var order: [HomeSection] {
        get {
            var list = orderRaw.split(separator: ",").compactMap { HomeSection(rawValue: String($0)) }
            for s in HomeSection.allCases where !list.contains(s) { list.append(s) }   // rubrique ajoutée plus tard
            return list
        }
        nonmutating set { orderRaw = newValue.map(\.rawValue).joined(separator: ",") }
    }

    var hidden: Set<HomeSection> {
        get { Set(hiddenRaw.split(separator: ",").compactMap { HomeSection(rawValue: String($0)) }) }
        nonmutating set { hiddenRaw = newValue.map(\.rawValue).sorted().joined(separator: ",") }
    }

    var visible: [HomeSection] { order.filter { !hidden.contains($0) } }

    func expanded(_ s: HomeSection) -> Binding<Bool> {
        Binding(
            get: { !collapsedRaw.split(separator: ",").contains(Substring(s.rawValue)) },
            set: { open in
                var set = Set(collapsedRaw.split(separator: ",").map(String.init))
                if open { set.remove(s.rawValue) } else { set.insert(s.rawValue) }
                collapsedRaw = set.sorted().joined(separator: ",")
            })
    }
}

// MARK: Accueil

/// Accueil façon 1Password : carte du profil, puis des cartes repliables (alertes, champs épinglés, favoris,
/// récemment créé, fréquemment utilisé…) à personnaliser avec le bouton en haut à droite.
struct HomeView: View {
    @EnvironmentObject var model: AppModel
    @State private var customizing = false
    private var layout = HomeLayout()

    var body: some View {
        List {
            if model.offline || model.pendingSave {
                Section {
                    SyncBanner().listRowBackground(Color.clear).listRowInsets(EdgeInsets())
                }
            }
            Section {
                Button { model.showSettings = true } label: {
                    HStack(spacing: 14) {
                        PastelIcon(symbol: "person.fill", color: Theme.accent, size: 44, circle: true)
                        VStack(alignment: .leading, spacing: 2) {
                            Text("Profil").font(.title3).foregroundStyle(.primary)
                            Text(profileLine).font(.subheadline).foregroundStyle(.secondary).lineLimit(1)
                        }
                        Spacer()
                        Image(systemName: "chevron.right").font(.footnote.weight(.semibold)).foregroundStyle(.tertiary)
                    }
                    .padding(.vertical, 4)
                }
            }
            if model.count(.all) == 0 && model.count(.archive) == 0 {
                Section {
                    ContentUnavailableView {
                        Label("Ton coffre est vide", systemImage: "lock.rectangle.stack")
                    } description: {
                        Text("Ajoute un identifiant, une carte bancaire, une note sécurisée…")
                    } actions: {
                        Button("Nouvel élément") { model.showNewItem = true }
                            .buttonStyle(.glassProminent)
                            .disabled(!model.canCreate)
                    }
                    .listRowBackground(Color.clear)
                }
            } else {
                ForEach(layout.visible) { section($0) }
            }
        }
        .listSectionSpacing(18)
        .navigationTitle("Accueil")
        .refreshable { await model.sync(quiet: false, fetch: true) }
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                Button("Personnaliser l'accueil", systemImage: "slider.horizontal.3") { customizing = true }
            }
        }
        .sheet(isPresented: $customizing) { CustomizeHomeView().environmentObject(model) }
    }

    private var profileLine: String {
        let name = model.vault?.profileName ?? ""
        return [name.isEmpty ? nil : name, model.vaultName].compactMap { $0 }.joined(separator: ", ")
    }

    /// Carte d'une rubrique : en-tête repliable, puis ses lignes.
    @ViewBuilder
    private func card<Content: View>(_ s: HomeSection, @ViewBuilder _ content: () -> Content) -> some View {
        let open = layout.expanded(s)
        Section {
            CollapsibleHeader(title: s.title, symbol: s.symbol, color: s.color, expanded: open)
                .padding(.vertical, 4)
            if open.wrappedValue { content() }
        }
    }

    @ViewBuilder
    private func section(_ s: HomeSection) -> some View {
        switch s {
        case .pinned:
            let fields = model.pinnedFields
            card(s) {
                if fields.isEmpty {
                    Text("Sur une fiche, touche ⋯ à côté d'un champ, puis « Épingler à l'accueil » pour le copier d'ici en un geste.")
                        .font(.callout).foregroundStyle(.secondary)
                } else {
                    ForEach(fields) { f in PinnedFieldRow(item: f.item, field: f.field, label: f.label, secret: f.secret) }
                }
            }
        case .favorites:
            let favs = model.list(for: .favorites)
            if !favs.isEmpty {
                card(s) {
                    ForEach(favs.prefix(8)) { itemLink($0) }
                    if favs.count > 8 {
                        NavigationLink(value: Route.filter(.favorites)) { Text("Tous les favoris (\(favs.count))").foregroundStyle(Theme.accent) }
                    }
                }
            }
        case .recent:
            let recent = Array(model.recentItems.prefix(6))
            if !recent.isEmpty { card(s) { ForEach(recent) { itemLink($0) } } }
        case .created:
            let created = Array(model.list(for: .all).sorted { $0.created > $1.created }.prefix(6))
            if !created.isEmpty { card(s) { ForEach(created) { itemLink($0) } } }
        case .frequent:
            let frequent = Array(model.frequentItems.prefix(6))
            if !frequent.isEmpty { card(s) { ForEach(frequent) { itemLink($0) } } }
        case .sentinel:
            let r = model.sentinel
            let problems = r.breached.count + r.weak.count + r.reused.count
            let soon = r.expiring.count
            if problems + soon > 0 {
                card(s) {
                    NavigationLink(value: Route.sentinel) {
                        VStack(alignment: .leading, spacing: 2) {
                            Text(problems > 0 ? "\(problems) mot\(problems > 1 ? "s" : "") de passe à revoir" : "\(soon) échéance\(soon > 1 ? "s" : "") proche\(soon > 1 ? "s" : "")")
                                .font(.body.weight(.semibold))
                            Text(summary(r)).font(.subheadline).foregroundStyle(.secondary).lineLimit(2)
                        }
                        .padding(.vertical, 2)
                    }
                }
            }
        }
    }

    private func summary(_ r: SentinelReport) -> String {
        var parts: [String] = []
        if !r.breached.isEmpty { parts.append("\(r.breached.count) compromis") }
        if !r.weak.isEmpty { parts.append("\(r.weak.count) faible\(r.weak.count > 1 ? "s" : "")") }
        if !r.reused.isEmpty { parts.append("\(r.reused.count) réutilisé\(r.reused.count > 1 ? "s" : "")") }
        if !r.expiring.isEmpty { parts.append("\(r.expiring.count) échéance\(r.expiring.count > 1 ? "s" : "")") }
        if !r.twoFactor.isEmpty { parts.append("\(r.twoFactor.count) 2FA à activer") }
        return parts.joined(separator: " · ")
    }

    private func itemLink(_ item: Item) -> some View {
        NavigationLink(value: Route.item(item.id)) { ItemRow(item: item) }
            .contextMenu { ItemMenu(item: item) }
            .swipeActions(edge: .leading) {
                if !item.field("password").isEmpty {
                    Button { model.copy(item.field("password"), secret: true, what: "Mot de passe copié") } label: {
                        Label("Copier le mot de passe", systemImage: "key.fill")
                    }
                    .tint(Theme.accent)
                }
            }
    }
}

/// Champ épinglé : un toucher copie la valeur (code 2FA à jour pour un champ TOTP).
struct PinnedFieldRow: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    let field: String
    let label: String
    let secret: Bool

    var body: some View {
        let raw = model.value(item, field)
        let isTotp = field == "totp" || item.custom.first { $0.id == field }?.type == "totp"
        TimelineView(.periodic(from: .now, by: isTotp ? 1 : 3600)) { ctx in
            let code = isTotp ? (try? Totp.code(raw, at: ctx.date))?.code : nil
            Button { copy(code ?? raw) } label: {
                HStack(spacing: 12) {
                    ItemIcon(item: item, size: 32)
                    VStack(alignment: .leading, spacing: 2) {
                        Text("\(Theme.capitalized(label)) · \(item.title)").font(.caption).foregroundStyle(.secondary).lineLimit(1)
                        Group {
                            if let code { Text(model.hidesSecrets ? "••• •••" : Theme.spaced(code)).contentTransition(.numericText()) }
                            else if secret { Text("••••••••••") }
                            else { Text(raw) }
                        }
                        .font(secret || code != nil ? .system(.body, design: .monospaced) : .body)
                        .foregroundStyle(.primary)
                        .lineLimit(1)
                    }
                    Spacer()
                    Image(systemName: "doc.on.doc").foregroundStyle(Theme.accent).accessibilityHidden(true)
                }
            }
            .accessibilityLabel("Copier \(label) de \(item.title)")
            .contextMenu {
                Button("Copier", systemImage: "doc.on.doc") { copy(code ?? raw) }
                if !model.hidesSecrets || (!secret && code == nil) {
                    Button("Afficher en grand", systemImage: "textformat.size") {
                        model.largeType = .init(label: "\(Theme.capitalized(label)) · \(item.title)", value: code ?? raw)
                    }
                }
                Button("Retirer de l'accueil", systemImage: "pin.slash", role: .destructive) { model.togglePin(item.id, field) }
            }
        }
    }

    private func copy(_ v: String) { model.copy(v, secret: secret, what: "\(Theme.capitalized(label)) copié") }
}

// MARK: Personnaliser l'accueil

struct CustomizeHomeView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    private var layout = HomeLayout()
    @State private var order: [HomeSection] = []
    @State private var hidden: Set<HomeSection> = []

    var body: some View {
        NavigationStack {
            List {
                Section {
                    ForEach(order) { s in
                        Button {
                            if hidden.contains(s) { hidden.remove(s) } else { hidden.insert(s) }
                        } label: {
                            HStack(spacing: 12) {
                                Image(systemName: hidden.contains(s) ? "circle" : "checkmark.circle.fill")
                                    .font(.title3)
                                    .foregroundStyle(hidden.contains(s) ? Color.secondary : Theme.accent)
                                PastelIcon(symbol: s.symbol, color: s.color, size: 30, circle: true)
                                Text(s.title).foregroundStyle(.primary)
                            }
                        }
                    }
                    .onMove { order.move(fromOffsets: $0, toOffset: $1) }
                } header: { Text("Rubriques") } footer: {
                    Text("Touche une rubrique pour l'afficher ou la masquer, fais-la glisser pour changer l'ordre.")
                }
                if !model.pinnedFields.isEmpty {
                    Section {
                        ForEach(model.pinnedFields) { f in
                            HStack(spacing: 12) {
                                ItemIcon(item: f.item, size: 28)
                                Text("\(Theme.capitalized(f.label)) · \(f.item.title)").lineLimit(1)
                            }
                        }
                        .onMove { model.movePinned(from: $0, to: $1) }
                        .onDelete { idx in
                            let fields = model.pinnedFields
                            for i in idx { model.togglePin(fields[i].item.id, fields[i].field) }
                        }
                    } header: { Text("Champs épinglés") }
                }
            }
            .environment(\.editMode, .constant(.active))
            .navigationTitle("Personnaliser l'accueil")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Annuler", role: .cancel) { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    Button("OK", role: .confirm) { layout.order = order; layout.hidden = hidden; dismiss() }
                }
            }
            .onAppear { order = layout.order; hidden = layout.hidden }
        }
    }
}
