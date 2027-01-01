import CoffreKit
import SwiftUI

/// Bloc noir en tête d'une fiche modifiée sur deux appareils en même temps (1.0.2) : une autre version attend un choix.
struct ConflictBlock: View {
    @EnvironmentObject var model: AppModel
    let item: Item
    let conflict: ItemConflict
    let canEdit: Bool

    var body: some View {
        ViewThatFits(in: .horizontal) {
            HStack(alignment: .center, spacing: 16) { text; Spacer(minLength: 0); button }.frame(minWidth: 440)
            VStack(alignment: .leading, spacing: 12) { text; button }.frame(maxWidth: .infinity, alignment: .leading)
        }
        .foregroundStyle(Theme.pillInk)
        .padding(.leading, 24).padding(.trailing, 18).padding(.vertical, 18)
        .background(RoundedRectangle(cornerRadius: 30, style: .continuous).fill(Theme.pillFill))
        .accessibilityElement(children: .contain)
    }

    private var text: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(L("Cette fiche a deux versions")).font(.system(size: 17, weight: .semibold)).accessibilityAddTraits(.isHeader)
            Text("\(ConflictView.when(conflict.id, conflict.by)). " + (canEdit ? L("asukey garde les deux jusqu'à ton choix.") : L("Coffre en lecture seule : son propriétaire peut choisir.")))
                .font(.system(size: 13.5))
        }
        .fixedSize(horizontal: false, vertical: true)
    }

    @ViewBuilder
    private var button: some View {
        if canEdit { Button(L("Comparer")) { model.conflictFor = item }.buttonStyle(PillButton(height: 36, inverted: true)) }
    }
}

/// Ce qui change entre les deux versions, côte à côte, et trois choix. « Plus tard » laisse les deux.
struct ConflictView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let item: Item
    let conflict: ItemConflict
    @State private var reveal = false
    @State private var room = Theme.sheetHeight(520)

    /// « Modifiée le 1 janv. 2027 par Camille ».
    static func when(_ t: Int64, _ by: String?) -> String {
        let date = L("Modifiée le \(Theme.date(t))")
        guard let by, !by.isEmpty else { return date }
        return L("\(date) par \(by)")
    }

    var body: some View {
        let rows = item.differences(with: conflict.item)
        SheetLayout(title: L("Deux versions de « \(item.title) »"), detail: detail, width: Theme.sheetWide) {
            VStack(alignment: .leading, spacing: 0) {
                columns {
                    head(L("Version actuelle"), item.updated, item.json["by"]?.string)
                } other: {
                    head(L("Autre version"), conflict.id, conflict.by)
                }
                .padding(.bottom, 10)
                ScrollView {
                    VStack(alignment: .leading, spacing: 0) {
                        ForEach(rows) { r in
                            Rectangle().fill(Theme.hairline).frame(height: 1)
                            VStack(alignment: .leading, spacing: 3) {
                                FieldLabel(r.label)
                                columns { value(r.mine, r.secret) } other: { value(r.other, r.secret) }
                            }
                            .padding(.vertical, 10)
                        }
                    }
                }
                HStack(spacing: 16) {
                    if rows.contains(where: \.secret) {
                        Button(reveal ? L("Masquer les valeurs") : L("Afficher les valeurs masquées")) { reveal.toggle() }
                    }
                    Button(L("Garder les deux fiches")) {
                        settle(L("Les deux fiches sont gardées")) { try $0.keepBothVersions(item.id, conflict: conflict.id, title: L("\(conflict.item.title) (autre version)")) }
                    }
                }
                .buttonStyle(.link).padding(.top, 10)
            }
        } actions: {
            Button(L("Plus tard")) { dismiss() }.keyboardShortcut(.cancelAction)
            Button(L("Prendre l'autre")) { settle(L("L'autre version est en place")) { try $0.useOtherVersion(item.id, conflict: conflict.id) } }
            Button(L("Garder l'actuelle")) { settle(L("Version actuelle gardée")) { try $0.keepCurrentVersion(item.id, conflict: conflict.id) } }
        }
        .frame(height: room)
    }

    private var detail: String {
        let text = L("Cette fiche a été modifiée sur deux appareils avant leur synchronisation. La version que tu ne gardes pas reste dans l'historique.")
        let left = item.conflicts.count - 1
        return left > 0 ? text + " " + N(left, "Il restera \(left) autre version à comparer ensuite.", "Il restera \(left) autres versions à comparer ensuite.") : text
    }

    private func settle(_ done: String, _ action: (Vault) throws -> Void) {
        if model.run(done, action) { dismiss() }
    }

    private func columns<A: View, B: View>(@ViewBuilder _ mine: () -> A, @ViewBuilder other: () -> B) -> some View {
        HStack(alignment: .top, spacing: 24) {
            mine().frame(maxWidth: .infinity, alignment: .leading)
            other().frame(maxWidth: .infinity, alignment: .leading)
        }
    }

    private func head(_ title: String, _ t: Int64, _ by: String?) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(title).font(.system(size: 14, weight: .semibold)).accessibilityAddTraits(.isHeader)
            Text(Self.when(t, by)).font(.system(size: 12)).foregroundStyle(.secondary)
        }
    }

    @ViewBuilder
    private func value(_ text: String, _ secret: Bool) -> some View {
        if text.isEmpty {
            Text(L("vide")).foregroundStyle(.secondary)
        } else if secret && !reveal {
            Text("••••••••").accessibilityLabel(L("masqué"))
        } else {
            Text(text).textSelection(.enabled).lineLimit(8)
        }
    }
}
