import CoffreKit
import SwiftUI
import UIKit

/// Fiche d'un élément : champs dans une carte en verre, copie d'un toucher, mots de passe masqués (œil),
/// code 2FA qui défile, notes, tags, date de modification (comme la fiche de la version Windows).
struct ItemDetailView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let itemId: String

    var body: some View {
        Group {
            if let item = model.item(itemId) {
                content(item)
            } else {
                ContentUnavailableView("Élément introuvable", systemImage: "questionmark.square.dashed",
                                       description: Text("Il a peut-être été supprimé sur un autre appareil."))
            }
        }
        .background(AmbientBackground())
    }

    private func content(_ item: Item) -> some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                header(item)

                let fields = item.category.fields.filter { !item.field($0.key).isEmpty }
                if !fields.isEmpty || !item.custom.isEmpty {
                    VStack(spacing: 0) {
                        ForEach(Array(fields.enumerated()), id: \.offset) { i, f in
                            if f.key == "totp" {
                                TotpRow(raw: item.field("totp"))
                            } else {
                                FieldRow(label: f.label, value: item.field(f.key), secret: f.secret, isURL: f.key == "url", strength: f.key == "password")
                            }
                            if i < fields.count - 1 || !item.custom.isEmpty { Divider().padding(.leading, 18) }
                        }
                        ForEach(Array(item.custom.enumerated()), id: \.offset) { i, c in
                            if c.type == "totp" { TotpRow(raw: c.value) }
                            else { FieldRow(label: c.label.lowercased(), value: c.value, secret: c.isSecret, isURL: c.type == "url", strength: false) }
                            if i < item.custom.count - 1 { Divider().padding(.leading, 18) }
                        }
                    }
                    .glassCard()
                }

                if !item.notes.isEmpty {
                    VStack(alignment: .leading, spacing: 6) {
                        Text("notes").font(.caption).foregroundStyle(Theme.accent)
                        Text(item.notes).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                    }
                    .padding(18)
                    .glassCard()
                }

                if !item.tags.isEmpty {
                    ScrollView(.horizontal, showsIndicators: false) {
                        HStack {
                            ForEach(item.tags, id: \.self) { t in
                                NavigationLink(value: Route.filter(.tag(t))) {
                                    Label(t, systemImage: "tag").font(.callout)
                                }
                                .buttonStyle(.glass)
                            }
                        }
                    }
                }

                VStack(alignment: .leading, spacing: 4) {
                    Text("Modifié le \(Theme.date(item.updated))")
                    if let by = item.json["by"]?.string, !by.isEmpty { Text("par \(by)") }
                    if item.json["passkeys"]?.array?.isEmpty == false || item.json["attachments"]?.array?.isEmpty == false {
                        Text("Les passkeys et pièces jointes de cet élément sont conservées ; elles s'utilisent depuis la version Windows pour l'instant.")
                    }
                }
                .font(.caption).foregroundStyle(.secondary)
                .padding(.horizontal, 4)
            }
            .padding(.horizontal, 18).padding(.vertical, 12)
        }
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            if item.deletedAt == nil {
                ToolbarItem(placement: .topBarTrailing) {
                    Button(item.fav ? "Retirer des favoris" : "Ajouter aux favoris", systemImage: item.fav ? "star.fill" : "star") { model.toggleFavorite(item) }
                        .tint(item.fav ? .yellow : nil)
                }
            }
            ToolbarItem(placement: .topBarTrailing) {
                Menu("Plus d'actions", systemImage: "ellipsis") { ItemMenu(item: item) }
            }
            if item.deletedAt == nil && model.canEdit(item) {
                ToolbarSpacer(.fixed, placement: .topBarTrailing)
                ToolbarItem(placement: .topBarTrailing) {
                    Button("Modifier") { model.edit(item) }.buttonStyle(.glassProminent)
                }
            }
        }
    }

    private func header(_ item: Item) -> some View {
        HStack(spacing: 16) {
            ItemIcon(item: item, size: 64)
            VStack(alignment: .leading, spacing: 4) {
                Text(item.title).font(.title2.weight(.bold)).textSelection(.enabled).lineLimit(3)
                HStack(spacing: 6) {
                    Text(item.category.label)
                    if let ref = model.vaultRef(item.vaultId), (model.vault?.vaults.count ?? 0) > 1 || ref.shared {
                        Text("·")
                        Circle().fill(Theme.hex(ref.color)).frame(width: 8, height: 8)
                        Text(ref.name)
                    }
                }
                .font(.subheadline).foregroundStyle(.secondary)
                if item.deletedAt != nil {
                    Label("Dans la corbeille", systemImage: "trash").font(.caption.weight(.medium)).foregroundStyle(.red)
                } else if item.archived {
                    Label("Archivé", systemImage: "archivebox").font(.caption.weight(.medium)).foregroundStyle(.secondary)
                } else if !model.canEdit(item) {
                    Label("Lecture seule", systemImage: "lock").font(.caption.weight(.medium)).foregroundStyle(.secondary)
                }
            }
            Spacer(minLength: 0)
        }
        .padding(.vertical, 6)
    }
}

/// Ligne d'un champ : libellé en couleur d'accent, valeur ; toucher copie, œil pour afficher un secret.
struct FieldRow: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.openURL) private var openURL
    let label: String
    let value: String
    let secret: Bool
    let isURL: Bool
    let strength: Bool
    @State private var revealed = false

    var body: some View {
        HStack(alignment: .center, spacing: 10) {
            VStack(alignment: .leading, spacing: 4) {
                Text(label).font(.caption).foregroundStyle(Theme.accent)
                Group {
                    if secret && !revealed {
                        Text(String(repeating: "•", count: min(max(value.count, 8), 16)))
                    } else if secret && strength {
                        coloredPassword(value)
                    } else {
                        Text(value)
                    }
                }
                .font(secret ? .system(.body, design: .monospaced) : .body)
                .lineLimit(revealed || !secret ? nil : 1)
                .textSelection(.enabled)
                if strength && !value.isEmpty { StrengthBar(password: value).padding(.top, 4).frame(maxWidth: 220) }
            }
            Spacer(minLength: 4)
            if secret {
                Button { withAnimation(.snappy) { revealed.toggle() } } label: {
                    Image(systemName: revealed ? "eye.slash" : "eye").frame(width: 22, height: 22)
                }
                .buttonStyle(.glass).buttonBorderShape(.circle)
                .accessibilityLabel(revealed ? "Masquer" : "Afficher")
            }
            if isURL, let u = URL(string: value.contains("://") ? value : "https://" + value) {
                Button { openURL(u) } label: { Image(systemName: "safari").frame(width: 22, height: 22) }
                    .buttonStyle(.glass).buttonBorderShape(.circle)
                    .accessibilityLabel("Ouvrir le site")
            }
            Button { copy() } label: { Image(systemName: "doc.on.doc").frame(width: 22, height: 22) }
                .buttonStyle(.glass).buttonBorderShape(.circle)
                .accessibilityLabel("Copier")
        }
        .padding(.horizontal, 18).padding(.vertical, 12)
        .contentShape(Rectangle())
        .onTapGesture { copy() }
        .contextMenu {
            Button("Copier", systemImage: "doc.on.doc") { copy() }
            if secret { Button(revealed ? "Masquer" : "Afficher", systemImage: revealed ? "eye.slash" : "eye") { revealed.toggle() } }
        }
    }

    private func copy() { model.copy(value, secret: secret, what: "\(Theme.capitalized(label)) copié") }
}

/// Code 2FA qui se renouvelle, avec le temps restant (anneau).
struct TotpRow: View {
    @EnvironmentObject var model: AppModel
    let raw: String

    var body: some View {
        TimelineView(.periodic(from: .now, by: 1)) { ctx in
            let r = try? Totp.code(raw, at: ctx.date)
            let period = (try? Totp.parse(raw).period) ?? 30
            HStack(spacing: 12) {
                VStack(alignment: .leading, spacing: 4) {
                    Text("code 2FA").font(.caption).foregroundStyle(Theme.accent)
                    if let r {
                        Text(Theme.spaced(r.code)).font(.system(.title2, design: .monospaced).weight(.semibold))
                            .contentTransition(.numericText())
                    } else {
                        Text("Clé 2FA illisible").foregroundStyle(.red)
                    }
                }
                Spacer()
                if let r {
                    ZStack {
                        Circle().stroke(Color.secondary.opacity(0.2), lineWidth: 3)
                        Circle().trim(from: 0, to: CGFloat(r.secondsLeft) / CGFloat(period))
                            .stroke(r.secondsLeft <= 5 ? Color.red : Theme.accent, style: StrokeStyle(lineWidth: 3, lineCap: .round))
                            .rotationEffect(.degrees(-90))
                            .animation(.linear(duration: 1), value: r.secondsLeft)
                        Text("\(r.secondsLeft)").font(.caption2.monospacedDigit())
                    }
                    .frame(width: 30, height: 30)
                    Button { model.copy(r.code, secret: true, what: "Code copié") } label: { Image(systemName: "doc.on.doc").frame(width: 22, height: 22) }
                        .buttonStyle(.glass).buttonBorderShape(.circle)
                        .accessibilityLabel("Copier le code")
                }
            }
            .padding(.horizontal, 18).padding(.vertical, 12)
            .contentShape(Rectangle())
            .onTapGesture { if let r { model.copy(r.code, secret: true, what: "Code copié") } }
        }
    }
}
