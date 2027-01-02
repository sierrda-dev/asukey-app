import CoffreKit
import SwiftUI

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
                                VaultPill(ref: ref).frame(height: 30)
                                Text(ref.shared ? L("\(ref.name) (partagé)") : ref.name).foregroundStyle(.primary)
                            }
                        }
                    }
                    .listRowBackground(Theme.tile)
                } footer: {
                    Text(L("« \(item.title) » quitte « \(model.vaultRef(item.vaultId)?.name ?? L("son coffre")) »."))
                }
            }
            .listStyle(.insetGrouped)
            .scrollContentBackground(.hidden)
            .background(Theme.page)
            .navigationTitle(L("Déplacer vers"))
            .navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .cancellationAction) { Button(L("Annuler"), role: .cancel) { dismiss() } } }
        }
        .presentationDetents([.medium])
    }
}
