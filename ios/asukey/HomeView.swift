import CoffreKit
import SwiftUI

/// Rubriques de l'accueil, à afficher, masquer et réordonner. Un élément n'y apparaît qu'une fois.
enum HomeSection: String, CaseIterable, Identifiable {
    case pinned, handy, created, frequent
    var id: String { rawValue }

    var title: String {
        switch self {
        case .pinned: return "Champs épinglés"
        case .handy: return "À portée de main"
        case .created: return "Créés récemment"
        case .frequent: return "Souvent utilisés"
        }
    }

    var symbol: String {
        switch self {
        case .pinned: return "pin"
        case .handy: return "star"
        case .created: return "plus.circle"
        case .frequent: return "repeat"
        }
    }
}

/// Ordre et rubriques masquées de l'accueil, gardés sur cet iPhone.
struct HomeLayout: DynamicProperty {
    @AppStorage("homeOrder4") private var orderRaw = "pinned,handy,created,frequent"
    @AppStorage("homeHidden4") private var hiddenRaw = "created,frequent"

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

/// Accueil : la recherche, la carte de Suki, puis les favoris et les derniers éléments ouverts dans une seule liste.
struct HomeView: View {
    @EnvironmentObject var model: AppModel
    private var layout = HomeLayout()
    @State private var customize = false

    private struct Shelf: Identifiable { let section: HomeSection; let items: [Item]; var id: String { section.id } }

    var body: some View {
        let empty = model.count(.all) == 0 && model.count(.archive) == 0
        let shelves = self.shelves
        let first = model.vault?.profileFirstName ?? ""
        List {
            if model.offline || model.pendingSave { SyncBanner() }
            if !empty {
                Group {
                    searchField
                    HomeCard()
                }
                .listRowSeparator(.hidden).listRowBackground(Color.clear)
                .listRowInsets(EdgeInsets(top: 4, leading: 16, bottom: 8, trailing: 16))
                ForEach(shelves) { shelf in
                    Section {
                        if shelf.section == .pinned {
                            ForEach(model.pinnedFields) { PinnedFieldRow(item: $0.item, field: $0.field, label: $0.label, secret: $0.secret) }
                                .listRowSeparator(.hidden).listRowBackground(Color.clear)
                        } else {
                            ForEach(shelf.items) { ItemLink(item: $0) }
                        }
                    } header: { GroupTitle(shelf.section.title) }
                }
                if shelves.isEmpty {
                    VStack(alignment: .leading, spacing: 12) {
                        Text("Tes favoris et les éléments que tu ouvres apparaîtront ici.").font(.subheadline).foregroundStyle(Theme.quiet)
                        Button("Personnaliser l'accueil") { customize = true }.buttonStyle(SoftPillButton())
                    }
                    .padding(.top, 8)
                    .listRowSeparator(.hidden).listRowBackground(Color.clear)
                }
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
            }
        }
        .navigationTitle(first.isEmpty ? "Bonjour" : "Bonjour \(first)")
        .refreshable { await model.sync(quiet: false, fetch: true) }
        .sheet(isPresented: $customize) { CustomizeHomeView().environmentObject(model) }
    }

    /// Ouvre la recherche, clavier prêt.
    private var searchField: some View {
        Button { model.tab = .search } label: {
            HStack(spacing: 10) {
                Image(systemName: "magnifyingglass").font(.body.weight(.medium))
                Text("Rechercher un élément")
                Spacer(minLength: 0)
            }
            .foregroundStyle(Theme.quiet)
            .padding(.horizontal, 16).frame(minHeight: 48)
            .background(Capsule().fill(Theme.tile))
            .contentShape(Capsule())
        }
        .buttonStyle(.plain)
    }

    /// Rubriques affichées qui ont quelque chose à montrer ; un élément reste dans la première où il apparaît.
    private var shelves: [Shelf] {
        var seen = Set<String>()
        func fresh(_ list: [Item], _ limit: Int) -> [Item] { Array(list.filter { !seen.contains($0.id) }.prefix(limit)) }
        return layout.visible.compactMap { section in
            var items: [Item] = []
            switch section {
            case .pinned: return model.pinnedFields.isEmpty ? nil : Shelf(section: section, items: [])
            case .handy:
                items = fresh(model.list(for: .favorites), 6)
                let favorites = Set(items.map(\.id))
                items += fresh(model.recentItems.filter { !favorites.contains($0.id) }, 4)
            case .created: items = fresh(model.list(for: .all).sorted { $0.created > $1.created }, 6)
            case .frequent: items = fresh(model.frequentItems, 6)
            }
            seen.formUnion(items.map(\.id))
            return items.isEmpty ? nil : Shelf(section: section, items: items)
        }
    }
}

/// La carte de Suki : ce qu'il y a à faire, et les comptes en ordre. Elle s'y pose après le réveil (`AppModel.sukiLanding`).
private struct HomeCard: View {
    @EnvironmentObject var model: AppModel
    @AppStorage(Suki.key) private var suki = Suki.always

    var body: some View {
        let advice = model.vaultAdvice(), total = model.sentinel.total
        let ok = max(0, total - model.alertIds.count)
        VStack(alignment: .leading, spacing: 14) {
            HStack(spacing: 12) {
                if suki != Suki.never {
                    SukiFace(mood: advice.mood, width: Suki.cardFace)
                        .opacity(model.waking == nil ? 1 : 0)   // elle arrive de l'écran verrouillé, exactement à cette place
                        .onGeometryChange(for: CGRect.self) { $0.frame(in: .global) } action: { model.sukiLanding = $0 }
                        .onDisappear { model.sukiLanding = nil }
                }
                VStack(alignment: .leading, spacing: 4) {
                    Text(advice.title).font(.title3.weight(.semibold)).accessibilityAddTraits(.isHeader)
                    if let detail = advice.detail { Text(detail).font(.subheadline) }
                }
                .fixedSize(horizontal: false, vertical: true)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            if total > 0 { AccountBlocks(ok: ok, total: total, onPill: true).accessibilityHidden(true) }
            if total > 0 || advice.action != nil {
                HStack {
                    if total > 0 { Text("\(ok) compte\(ok > 1 ? "s" : "") sur \(total) en ordre").font(.subheadline).padding(.leading, 6) }
                    Spacer(minLength: 8)
                    if let action = advice.action { Button(action) { advice.go?() }.buttonStyle(OnPillButton()) }
                }
            }
        }
        .foregroundStyle(Theme.pillInk)
        .padding(.leading, suki == Suki.never ? 24 : 14).padding(.trailing, 18)
        .padding(.top, 18).padding(.bottom, advice.action == nil ? 20 : 12)
        .background(RoundedRectangle(cornerRadius: 36, style: .continuous).fill(Theme.pillFill))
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
                        Text("\(Theme.capitalized(label)) · \(item.title)").font(.footnote).foregroundStyle(Theme.quiet).lineLimit(1)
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
                    Image(systemName: "doc.on.doc").foregroundStyle(Theme.quiet).accessibilityHidden(true)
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
                                    .foregroundStyle(hidden.contains(s) ? Theme.quiet : Color.primary)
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
