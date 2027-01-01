import CoffreKit
import SwiftUI

/// Choix de l'icône d'un coffre : toutes les icônes dessinées, par thème. Un clic l'applique aussitôt ; la grille reste ouverte pour
/// en essayer d'autres. L'icône est propre à chaque membre d'un coffre partagé.
struct VaultIconPicker: View {
    @EnvironmentObject var model: AppModel
    let vaultId: String
    let name: String
    let color: String

    private static let tile: CGFloat = 38
    private static let columns = Array(repeating: GridItem(.fixed(tile), spacing: 6), count: 6)
    private var current: String {
        _ = model.revision
        let icon = model.vault?.vaults.first { $0.id == vaultId }?.icon ?? ""
        return Vault.vaultIcons.contains(icon) ? icon : ""
    }

    var body: some View {
        let chosen = current
        ScrollView {
            VStack(alignment: .leading, spacing: 6) {
                Button { choose("") } label: {
                    HStack(spacing: 10) {
                        VaultPill(name: name, color: color, icon: "", height: 20)
                        Text(L("Première lettre du nom")).font(.system(size: 13, weight: .medium))
                        Spacer(minLength: 0)
                        if chosen.isEmpty { Image(systemName: "checkmark").font(.system(size: 12, weight: .semibold)) }
                    }
                    .padding(.horizontal, 10).frame(height: Self.tile)
                    .background(RoundedRectangle(cornerRadius: 11, style: .continuous).fill(Color.primary.opacity(0.06)))
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityAddTraits(chosen.isEmpty ? .isSelected : [])
                ForEach(Vault.vaultIconGroups, id: \.title) { group in
                    Text(group.title).font(.system(size: 12, weight: .medium)).foregroundStyle(.secondary).padding(.top, 8)
                        .accessibilityAddTraits(.isHeader)
                    LazyVGrid(columns: Self.columns, spacing: 6) {
                        ForEach(group.icons) { icon in
                            Tile(icon: icon, on: chosen == icon.key, color: Theme.hex(color)) { choose(icon.key) }
                        }
                    }
                }
            }
            .padding(14)
        }
        .frame(width: 6 * Self.tile + 5 * 6 + 28, height: 430)
    }

    private func choose(_ key: String) {
        guard key != current else { return }
        model.run { try $0.setVaultIcon(vaultId, icon: key) }
    }

    private struct Tile: View {
        let icon: VaultIcon
        let on: Bool
        let color: Color
        let action: () -> Void
        @State private var hover = false

        var body: some View {
            Button(action: action) {
                Image(systemName: icon.symbol).font(.system(size: 15, weight: .medium))
                    .foregroundStyle(on ? Color.white : Color.primary)
                    .frame(width: VaultIconPicker.tile, height: VaultIconPicker.tile)
                    .background(RoundedRectangle(cornerRadius: 11, style: .continuous).fill(on ? color : Color.primary.opacity(hover ? 0.12 : 0.06)))
                    .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .onHover { hover = $0 }
            .help(icon.name)
            .accessibilityLabel(icon.name)
            .accessibilityAddTraits(on ? .isSelected : [])
        }
    }
}
