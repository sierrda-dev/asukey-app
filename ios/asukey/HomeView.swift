import CoffreKit
import SwiftUI

/// Rubriques de l'accueil, à afficher, masquer et réordonner. Les alertes sont dans la Sentinelle.
enum HomeSection: String, CaseIterable, Identifiable {
    case pinned, favorites, recent, created, frequent
    var id: String { rawValue }

    var title: String {
        switch self {
        case .pinned: return "Champs épinglés"
        case .favorites: return "Favoris"
        case .recent: return "Consultés récemment"
        case .created: return "Créés récemment"
        case .frequent: return "Souvent utilisés"
        }
    }

    var symbol: String {
        switch self {
        case .pinned: return "pin"
        case .favorites: return "star"
        case .recent: return "clock"
        case .created: return "plus.circle"
        case .frequent: return "repeat"
        }
    }
}

/// Ordre et rubriques masquées de l'accueil, gardés sur cet iPhone.
struct HomeLayout: DynamicProperty {
    @AppStorage("homeOrder3") private var orderRaw = "pinned,favorites,recent,created,frequent"
    @AppStorage("homeHidden3") private var hiddenRaw = "created,frequent"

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
}

// MARK: Accueil

/// Accueil : ce que tu ouvres le plus, sans cartes ni compteurs. Six éléments par rubrique.
struct HomeView: View {
    @EnvironmentObject var model: AppModel
    private var layout = HomeLayout()
    @State private var customize = false

    var body: some View {
        let empty = model.count(.all) == 0 && model.count(.archive) == 0
        List {
            if model.offline || model.pendingSave { SyncBanner() }
            if !empty {
                ForEach(layout.visible) { block($0) }
            }
        }
        .quietList()
        .overlay {
            if empty {
                ContentUnavailableView {
                    Label("Ton coffre est vide", systemImage: "tray")
                } description: {
                    Text("Ajoute un identifiant, une carte bancaire, une note… avec le bouton +.")
                }
            } else if !layout.visible.contains(where: filled) {
                ContentUnavailableView {
                    Label("Rien à afficher ici", systemImage: "house")
                } description: {
                    Text("Tes favoris et les éléments que tu ouvres apparaîtront ici.")
                } actions: {
                    Button("Personnaliser l'accueil") { customize = true }.buttonStyle(SoftPillButton())
                }
            }
        }
        .navigationTitle("Accueil")
        .refreshable { await model.sync(quiet: false, fetch: true) }
        .sheet(isPresented: $customize) { CustomizeHomeView().environmentObject(model) }
    }

    private func filled(_ section: HomeSection) -> Bool {
        switch section {
        case .pinned: return !model.pinnedFields.isEmpty
        case .favorites: return !model.list(for: .favorites).isEmpty
        case .recent: return !model.recentItems.isEmpty
        case .created: return model.count(.all) > 0
        case .frequent: return !model.frequentItems.isEmpty
        }
    }

    @ViewBuilder
    private func block(_ section: HomeSection) -> some View {
        switch section {
        case .pinned:
            let fields = model.pinnedFields
            if !fields.isEmpty {
                Section {
                    ForEach(fields) { PinnedFieldRow(item: $0.item, field: $0.field, label: $0.label, secret: $0.secret) }
                        .listRowSeparator(.hidden).listRowBackground(Color.clear)
                } header: { GroupTitle(section.title) }
            }
        case .favorites: list(section, model.list(for: .favorites))
        case .recent: list(section, model.recentItems)
        case .created: list(section, model.list(for: .all).sorted { $0.created > $1.created })
        case .frequent: list(section, model.frequentItems)
        }
    }

    @ViewBuilder
    private func list(_ section: HomeSection, _ items: [Item]) -> some View {
        if !items.isEmpty {
            Section { ForEach(items.prefix(6)) { ItemLink(item: $0) } } header: { GroupTitle(section.title) }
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
                HStack(spacing: 14) {
                    ItemIcon(item: item, size: 40)
                    VStack(alignment: .leading, spacing: 2) {
                        Text("\(Theme.capitalized(label)) · \(item.title)").font(.footnote).foregroundStyle(.secondary).lineLimit(1)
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
                    Image(systemName: "doc.on.doc").foregroundStyle(.secondary).accessibilityHidden(true)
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
                                    .foregroundStyle(hidden.contains(s) ? Color.secondary : Color.primary)
                                SoftIcon(symbol: s.symbol, size: 32)
                                Text(s.title).foregroundStyle(.primary)
                            }
                        }
                        .buttonStyle(.plain)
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
                    Button("OK", role: .confirm) { layout.order = order; layout.hidden = hidden; dismiss() }.buttonStyle(.glassProminent).tint(Theme.accentFill).foregroundStyle(.white)
                }
            }
            .onAppear { order = layout.order; hidden = layout.hidden }
        }
    }
}
