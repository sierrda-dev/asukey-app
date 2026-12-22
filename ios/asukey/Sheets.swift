import CoffreKit
import SwiftUI

/// « + » : choix de la catégorie du nouvel élément (les plus courantes d'abord), avec recherche, comme 1Password.
struct NewItemSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let onChoose: (Category) -> Void
    @State private var query = ""

    private static let common: [Category] = [.login, .password, .card, .note, .identity]

    var body: some View {
        let q = query.trimmingCharacters(in: .whitespaces)
        let match: (Category) -> Bool = { q.isEmpty || $0.label.localizedCaseInsensitiveContains(q) || Theme.plural($0).localizedCaseInsensitiveContains(q) }
        let common = Self.common.filter(match)
        let others = Category.allCases.filter { !Self.common.contains($0) && match($0) }
        NavigationStack {
            List {
                if !common.isEmpty {
                    Section("Les plus utilisés") { ForEach(common) { row($0) } }
                }
                if !others.isEmpty {
                    Section("Autres catégories") { ForEach(others) { row($0) } }
                }
            }
            .overlay { if common.isEmpty && others.isEmpty { ContentUnavailableView.search(text: q) } }
            .listStyle(.insetGrouped)
            .searchable(text: $query, placement: .navigationBarDrawer(displayMode: .always), prompt: "Rechercher une catégorie")
            .navigationTitle("Nouvel élément")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .cancellationAction) { Button("Annuler", role: .cancel) { dismiss() } } }
        }
        .presentationDetents([.medium, .large])
    }

    private func row(_ c: Category) -> some View {
        Button { onChoose(c) } label: {
            HStack(spacing: 14) {
                CategoryIcon(category: c, size: 34)
                Text(c.label).foregroundStyle(.primary)
                Spacer()
                Image(systemName: "chevron.right").font(.footnote.weight(.semibold)).foregroundStyle(.tertiary)
            }
        }
    }
}

/// « Déplacer… » : choix du coffre de destination.
struct MoveItemSheet: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let item: Item

    var body: some View {
        NavigationStack {
            List {
                Section {
                    ForEach(model.destinations(for: item)) { ref in
                        Button {
                            model.move(item, to: ref.id)
                            dismiss()
                        } label: {
                            HStack(spacing: 12) {
                                VaultIcon(ref: ref)
                                Text(ref.shared ? "\(ref.name) (partagé)" : ref.name).foregroundStyle(.primary)
                            }
                        }
                    }
                } footer: {
                    Text("« \(item.title) » quitte « \(model.vaultRef(item.vaultId)?.name ?? "son coffre") ».")
                }
            }
            .listStyle(.insetGrouped)
            .navigationTitle("Déplacer vers")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .cancellationAction) { Button("Annuler", role: .cancel) { dismiss() } } }
        }
        .presentationDetents([.medium])
    }
}
