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
                                VaultDot(ref: ref, size: 13).frame(width: 30, height: 30)
                                Text(ref.shared ? "\(ref.name) (partagé)" : ref.name).foregroundStyle(.primary)
                            }
                        }
                    }
                    .listRowBackground(Theme.tile)
                } footer: {
                    Text("« \(item.title) » quitte « \(model.vaultRef(item.vaultId)?.name ?? "son coffre") ».")
                }
            }
            .listStyle(.insetGrouped)
            .scrollContentBackground(.hidden)
            .background(Theme.page)
            .navigationTitle("Déplacer vers")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar { ToolbarItem(placement: .cancellationAction) { Button("Annuler", role: .cancel) { dismiss() } } }
        }
        .presentationDetents([.medium])
    }
}
