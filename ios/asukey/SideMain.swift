import CoffreKit
import SwiftUI
import UIKit

// iPad en grand : trois colonnes, comme l'app Mac. À gauche les rubriques, les coffres dans leur couleur, les tags, puis les archives,
// la corbeille et le compte ; au milieu la liste ; à droite la fiche. L'accueil prend la place des deux dernières. Fenêtre étroite, iPhone et iPhone Duo gardent leurs onglets.
// L'état reste dans `AppModel.tab` et `AppModel.paths` : changer la taille de la fenêtre ne perd ni la rubrique ni la fiche.

extension AppModel {
    /// Barre latérale à la place des onglets.
    var sidebar: Bool { split && UIDevice.current.userInterfaceIdiom == .pad }

    /// Rubrique affichée par l'onglet Éléments quand la barre latérale remplace sa première page.
    var itemsFilter: Filter {
        if case .filter(let f)? = paths[.items]?.first { return f }
        return .all
    }

    func go(_ f: Filter) {
        openPill = nil
        paths[.items] = [.filter(f)]
        tab = .items
    }

    func go(_ t: TabID) {
        openPill = nil
        if tab == t { paths[t] = [] }
        tab = t
    }

    /// Coffre partagé qui ne s'ouvre pas : le toucher de l'avertissement mène au choix du fichier.
    func fault(_ ref: Vault.VaultRef) -> String? {
        #if CAPTURES
        if Captures.brokenVault && ref.id != vault?.vaults.first?.id { return L("Fichier partagé illisible") }
        #endif
        guard ref.shared else { return nil }
        switch ref.status {
        case "missing": return L("Fichier partagé introuvable")
        case "invalid": return L("Fichier partagé illisible")
        default: return nil
        }
    }
}

struct SideMain: View {
    @EnvironmentObject var model: AppModel
    @State private var columns = NavigationSplitViewVisibility.all
    /// À côté de l'accueil, la barre latérale est là ou cachée : pas de colonne du milieu.
    @State private var homeColumns = NavigationSplitViewVisibility.all
    /// Assez large pour les trois colonnes ; sinon la barre latérale s'ouvre par-dessus et se referme au choix.
    @State private var wide = true

    var body: some View {
        Group { if model.tab == .home { home } else { three } }
            .navigationSplitViewStyle(.balanced)
            .onGeometryChange(for: Bool.self) { $0.size.width > 1000 } action: { wide = $0; show($0) }
            #if CAPTURES
            .onReceive(NotificationCenter.default.publisher(for: Captures.menu)) { show($0.object as? Bool == true) }
            #endif
    }

    private func show(_ side: Bool) {
        columns = side ? .all : .doubleColumn
        homeColumns = side ? .all : .detailOnly
    }

    private var side: some View {
        Sidebar { if !wide { withAnimation { show(false) } } }
            .navigationSplitViewColumnWidth(min: 230, ideal: 270, max: 320)
    }

    private var home: some View {
        NavigationSplitView(columnVisibility: $homeColumns) { side } detail: {
            NavigationStack(path: Binding { model.paths[.home] ?? [] } set: { model.paths[.home] = $0 }) {
                HomeView().mainToolbar().itemDestinations(in: .single)
            }
        }
    }

    private var three: some View {
        NavigationSplitView(columnVisibility: $columns) { side } content: {
            ListColumn(tab: model.tab)
                .navigationSplitViewColumnWidth(min: 370, ideal: 380, max: 420)   // « Tous les éléments » en entier
        } detail: {
            DetailColumn(tab: model.tab)
        }
    }
}

/// La colonne du milieu : une rubrique, la Sentinelle ou la recherche.
private struct ListColumn: View {
    @EnvironmentObject var model: AppModel
    let tab: AppModel.TabID

    var body: some View {
        switch tab {
        case .home: EmptyView()   // à part : `SideMain.home`
        case .sentinel: stack { SentinelView().mainToolbar() }
        case .search: stack { SearchView() }
        case .items:
            let f = model.itemsFilter
            // La rubrique est la première page : pas de bouton Retour vers la liste des rubriques, déjà à gauche.
            NavigationStack(path: Binding { rest(model.paths[.items] ?? []) } set: {
                guard model.itemsFilter == f else { return }   // une autre rubrique vient de s'ouvrir
                model.paths[.items] = [.filter(f)] + $0 + ColumnPath.detail(model.paths[.items] ?? [])
            }) { ItemListView(filter: f).itemDestinations(in: .list) }
                .id(f)
        }
    }

    private func rest(_ path: [Route]) -> [Route] { Array(ColumnPath.list(path).dropFirst()) }

    private func stack<Root: View>(@ViewBuilder _ root: () -> Root) -> some View {
        NavigationStack(path: Binding { ColumnPath.list(model.paths[tab] ?? []) } set: {
            model.paths[tab] = $0 + ColumnPath.detail(model.paths[tab] ?? [])
        }) { root().itemDestinations(in: .list) }
            .id(tab)
    }
}

/// La même barre latérale que sur le Mac : la rubrique ouverte est une capsule grise, chaque icône a sa couleur.
private struct Sidebar: View {
    @EnvironmentObject var model: AppModel
    @AppStorage("sidebarVaultsOpen") private var vaultsOpen = true
    @AppStorage("sidebarTagsOpen") private var tagsOpen = true
    @State private var managing: ManagedVault?
    /// Une rubrique vient d'être choisie.
    let chosen: () -> Void

    var body: some View {
        VStack(spacing: 0) {
            ScrollView {
                VStack(alignment: .leading, spacing: 2) {
                    tab(L("Accueil"), "house", .home, Theme.hueHome)
                    tab(L("Rechercher"), "magnifyingglass", .search, Theme.hueOther)
                    row(L("Tous les éléments"), "square.grid.2x2", .all, Theme.hueAll)
                    row(L("Favoris"), "star", .favorites, Theme.hueFavorites)
                    tab(L("Sentinelle"), "shield", .sentinel, Theme.hueSentinel)
                    section(L("Coffres"), open: $vaultsOpen, add: model.offline ? nil : { managing = ManagedVault(id: "") })
                    if vaultsOpen, let all = model.vault?.vaults {
                        ForEach(all.filter { !$0.shared } + all.filter(\.shared)) { vaultRow($0) }
                    }
                    if !model.tags.isEmpty {
                        section(L("Tags"), open: $tagsOpen)
                        if tagsOpen { ForEach(Array(model.tags.enumerated()), id: \.element) { i, t in row(t, "tag", .tag(t), Theme.cycle(i)) } }
                    }
                    // Dans la partie qui défile : en paysage, elles cacheraient les tags.
                    row(L("Archives"), "archivebox", .archive, Theme.hueArchive).padding(.top, 14)
                    row(L("Corbeille"), "trash", .trash, Theme.hueTrash)
                }
                .padding(.horizontal, 12).padding(.vertical, 8)
            }
            .scrollBounceBehavior(.basedOnSize)
            SideAccount().padding(.horizontal, 12).padding(.top, 6).padding(.bottom, 12)
        }
        .overlay {
            ZStack(alignment: .bottomLeading) {
                if model.openPill != nil {
                    Color.clear.contentShape(Rectangle())
                        .onTapGesture { withAnimation(Motion.pop) { model.openPill = nil } }
                        .accessibilityLabel(L("Fermer")).accessibilityAddTraits(.isButton)
                }
                if model.openPill == .account {
                    ActionList(rows: MenuRow.account(model)) { withAnimation(Motion.pop) { model.openPill = nil } }
                        .transition(Motion.reduced ? AnyTransition.opacity : AnyTransition.opacity.combined(with: .offset(y: 8)))
                        .padding(.horizontal, 12).padding(.bottom, 12 + SideAccount.height + 8)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .bottomLeading)
        }
        .ignoresSafeArea(.keyboard)   // la recherche ne tasse pas les rubriques
        .sheet(item: $managing) { m in VaultEditSheet(vaultId: m.id).environmentObject(model) }
    }

    // MARK: Lignes

    private func tab(_ title: String, _ symbol: String, _ t: AppModel.TabID, _ hue: UInt32) -> some View {
        let alerts = t == .sentinel ? model.alertIds.count : 0
        return line(on: model.tab == t) { model.go(t) } label: {
            Image(systemName: symbol).fontWeight(.medium).foregroundStyle(Theme.glyph(hue)).frame(width: 30)
            Text(title)
            Spacer(minLength: 4)
            if alerts > 0 {
                Text(alerts > 99 ? "99+" : "\(alerts)").font(.footnote.weight(.bold)).monospacedDigit().foregroundStyle(.white)
                    .padding(.horizontal, 7).frame(minWidth: 23, minHeight: 23).background(Capsule().fill(Theme.alert))
            }
        }
        .accessibilityLabel(alerts > 0 ? N(alerts, "Sentinelle, \(alerts) mot de passe à changer", "Sentinelle, \(alerts) mots de passe à changer") : title)
    }

    private func row(_ title: String, _ symbol: String, _ f: Filter, _ hue: UInt32) -> some View {
        line(on: isOpen(f)) { model.go(f) } label: {
            Image(systemName: symbol).fontWeight(.medium).foregroundStyle(Theme.glyph(hue)).frame(width: 30)
            Text(title)
            Spacer(minLength: 4)
        }
    }

    private func vaultRow(_ ref: Vault.VaultRef) -> some View {
        let fault = model.fault(ref)
        return line(on: isOpen(.vault(ref.id))) { model.go(.vault(ref.id)) } label: {
            VaultPill(ref: ref, height: 20).frame(width: 30)
            Text(ref.name)
            if ref.shared && fault == nil { Image(systemName: ref.status == "revoked" ? "person.2.slash" : "person.2").font(.footnote).foregroundStyle(Theme.quiet).accessibilityLabel(L("Coffre partagé")) }
            Spacer(minLength: fault == nil ? 4 : 40)
        }
        .overlay(alignment: .trailing) {
            if let fault {
                Button { managing = ManagedVault(id: ref.id) } label: {
                    Image(systemName: "exclamationmark.triangle.fill").foregroundStyle(Theme.alert).frame(width: 44, height: 44).contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L("Réparer \(ref.name) : \(fault)"))
            }
        }
        .contextMenu { Button(L("Modifier le coffre…"), systemImage: "slider.horizontal.3") { managing = ManagedVault(id: ref.id) } }
    }

    private func isOpen(_ f: Filter) -> Bool { model.tab == .items && model.itemsFilter == f }

    private func line<L: View>(on: Bool, _ run: @escaping () -> Void, @ViewBuilder label: () -> L) -> some View {
        Button { run(); chosen() } label: {
            HStack(spacing: 10) { label() }
                .font(.body.weight(on ? .semibold : .regular)).lineLimit(1)
                .padding(.horizontal, 10)
                .frame(maxWidth: .infinity, minHeight: 42, alignment: .leading)
                .background(Capsule().fill(Color.primary.opacity(on ? 0.1 : 0)))
                .contentShape(Capsule())
        }
        .buttonStyle(.plain)
        .hoverEffect(.highlight)
        .accessibilityAddTraits(on ? .isSelected : [])
    }

    /// Titre d'une section repliable, et son bouton d'ajout.
    private func section(_ title: String, open: Binding<Bool>, add: (() -> Void)? = nil) -> some View {
        HStack(spacing: 0) {
            Button { withAnimation(.easeOut(duration: 0.18)) { open.wrappedValue.toggle() } } label: {
                HStack(spacing: 7) {
                    Text(title).font(.subheadline.weight(.medium))
                    Image(systemName: "chevron.down").font(.caption2.weight(.bold)).rotationEffect(.degrees(open.wrappedValue ? 0 : -90))
                }
                .frame(minHeight: 40).contentShape(Rectangle())
            }
            .accessibilityLabel(title)
            .accessibilityValue(open.wrappedValue ? L("déplié") : L("replié"))
            Spacer(minLength: 0)
            if let add {
                Button(action: add) { Image(systemName: "plus").font(.subheadline.weight(.semibold)).frame(width: 40, height: 40).contentShape(Rectangle()) }
                    .accessibilityLabel(L("Nouveau coffre"))
            }
        }
        .buttonStyle(.plain)
        .foregroundStyle(Theme.quiet)
        .padding(.leading, 14).padding(.trailing, 2).padding(.top, 10)
    }
}

/// Le compte, en bas de la barre latérale : photo, nom et état de la synchronisation. Il ouvre sa liste au-dessus de lui.
private struct SideAccount: View {
    @EnvironmentObject var model: AppModel
    static let height: CGFloat = 54

    var body: some View {
        let name = model.vault?.profileName ?? "", open = model.openPill == .account
        let waits = model.offline || model.pendingSave
        let state = model.offline ? L("Hors ligne") : model.pendingSave ? L("Enregistrement en attente") : model.syncing ? L("Synchronisation…") : L("Synchronisé")
        Button { model.toggle(.account) } label: {
            HStack(spacing: 10) {
                Avatar(name: name, photo: model.vault?.profilePhoto, size: 40)
                VStack(alignment: .leading, spacing: 1) {
                    Text(name.isEmpty ? L("Mon compte") : name).font(.subheadline.weight(.semibold))
                    HStack(spacing: 5) {
                        Circle().fill(waits ? Theme.waiting : Theme.stepPasskey).frame(width: 7, height: 7)
                        Text(state).font(.caption).foregroundStyle(Theme.quiet)
                    }
                }
                .lineLimit(1)
                .frame(maxWidth: .infinity, alignment: .leading)
                Image(systemName: "chevron.up").font(.caption.weight(.bold)).foregroundStyle(Theme.quiet).rotationEffect(.degrees(open ? 180 : 0))
            }
            .padding(.leading, 7).padding(.trailing, 16)
            .frame(height: Self.height)
            .background(RoundedRectangle(cornerRadius: 18, style: .continuous).fill(Color.primary.opacity(open ? 0.1 : 0)))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .dynamicTypeSize(...DynamicTypeSize.xxLarge)
        .accessibilityLabel(L("Compte, générateur et réglages"))
        .accessibilityValue(state)
    }
}
