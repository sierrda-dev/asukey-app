import AppKit
import CoffreKit
import SwiftUI

/// Fiche d'un élément : champs avec copie au clic, mots de passe masqués (œil), code 2FA qui défile, notes, tags.
struct ItemDetailView: View {
    @EnvironmentObject var model: AppModel
    let item: Item

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                HStack(spacing: 14) {
                    ItemIcon(item: item, size: 52)
                    VStack(alignment: .leading, spacing: 3) {
                        Text(item.title).font(.title2.weight(.semibold)).textSelection(.enabled)
                        Text(item.category.label).foregroundStyle(.secondary)
                    }
                    Spacer()
                    if item.deletedAt == nil {
                        Button { model.toggleFavorite(item) } label: { Image(systemName: item.fav ? "star.fill" : "star") }
                            .buttonStyle(.borderless).foregroundStyle(item.fav ? Color.yellow : Color.secondary).help(item.fav ? "Retirer des favoris" : "Ajouter aux favoris")
                        if model.vault?.canEdit(item.vaultId) ?? false {
                            Button("Modifier") { model.edit(item) }.keyboardShortcut("e")
                        } else {
                            Label("Lecture seule", systemImage: "lock").foregroundStyle(.secondary).help("Coffre partagé en lecture seule pour toi")
                        }
                    } else {
                        Button("Restaurer") { model.restore(item) }
                    }
                    Menu { ItemMenu(item: item) } label: { Image(systemName: "ellipsis.circle") }
                        .menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize().help("Plus d'actions")
                }

                let fields = item.category.fields.filter { !item.field($0.key).isEmpty }
                if !fields.isEmpty || !item.custom.isEmpty {
                    VStack(spacing: 0) {
                        ForEach(Array(fields.enumerated()), id: \.offset) { i, f in
                            if f.key == "totp" {
                                TotpRow(raw: item.field("totp"))
                            } else {
                                FieldRow(label: f.label, value: item.field(f.key), secret: f.secret, isURL: f.key == "url", strength: f.key == "password")
                            }
                            if i < fields.count - 1 || !item.custom.isEmpty { Divider().padding(.leading, 16) }
                        }
                        ForEach(Array(item.custom.enumerated()), id: \.offset) { i, c in
                            if c.type == "totp" { TotpRow(raw: c.value) }
                            else { FieldRow(label: c.label.lowercased(), value: c.value, secret: c.isSecret, isURL: c.type == "url", strength: false) }
                            if i < item.custom.count - 1 { Divider().padding(.leading, 16) }
                        }
                    }
                    .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(Color(nsColor: .controlBackgroundColor)))
                    .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).strokeBorder(Color.secondary.opacity(0.15)))
                }

                if !item.notes.isEmpty {
                    VStack(alignment: .leading, spacing: 6) {
                        Text("notes").font(.caption).foregroundStyle(Color.accentColor)
                        Text(item.notes).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading)
                    }
                    .padding(16)
                    .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(Color(nsColor: .controlBackgroundColor)))
                }

                if !item.tags.isEmpty {
                    HStack { ForEach(item.tags, id: \.self) { t in Text(t).font(.callout).padding(.horizontal, 10).padding(.vertical, 4).background(Capsule().fill(Color.secondary.opacity(0.12))) } }
                }

                Text("Modifié le \(Date(timeIntervalSince1970: Double(item.updated) / 1000).formatted(date: .long, time: .shortened))")
                    .font(.caption).foregroundStyle(.secondary)
                if item.json["passkeys"]?.array?.isEmpty == false || item.json["attachments"]?.array?.isEmpty == false {
                    Text("Les passkeys et pièces jointes de cet élément sont conservées ; elles s'utilisent depuis la version Windows pour l'instant.")
                        .font(.caption).foregroundStyle(.secondary)
                }
            }
            .padding(24)
            .frame(maxWidth: 720, alignment: .leading)
        }
        .contextMenu { ItemMenu(item: item) }
    }
}

struct FieldRow: View {
    @EnvironmentObject var model: AppModel
    let label: String
    let value: String
    let secret: Bool
    let isURL: Bool
    let strength: Bool
    @State private var revealed = false
    @State private var hover = false

    var body: some View {
        HStack(alignment: .center, spacing: 10) {
            VStack(alignment: .leading, spacing: 3) {
                Text(label).font(.caption).foregroundStyle(Color.accentColor)
                Text(secret && !revealed ? String(repeating: "•", count: min(max(value.count, 8), 16)) : value)
                    .font(secret ? .system(.body, design: .monospaced) : .body)
                    .lineLimit(revealed || !secret ? nil : 1)
                    .textSelection(.enabled)
                if strength && !value.isEmpty {
                    let s = Strength.evaluate(value)
                    Text("\(s.label) · \(s.bits) bits").font(.caption2).foregroundStyle(Theme.strength(s.score))
                }
            }
            Spacer()
            if hover || revealed {
                if secret {
                    Button { revealed.toggle() } label: { Image(systemName: revealed ? "eye.slash" : "eye") }.buttonStyle(.borderless).help(revealed ? "Masquer" : "Afficher")
                }
                if isURL, let u = URL(string: value.contains("://") ? value : "https://" + value) {
                    Button { NSWorkspace.shared.open(u) } label: { Image(systemName: "arrow.up.right.square") }.buttonStyle(.borderless).help("Ouvrir le site")
                }
                Button { model.copy(value, secret: secret, what: "\(label.prefix(1).uppercased() + String(label.dropFirst())) copié") } label: { Image(systemName: "doc.on.doc") }
                    .buttonStyle(.borderless).help("Copier")
            }
        }
        .padding(.horizontal, 16).padding(.vertical, 10)
        .contentShape(Rectangle())
        .onHover { hover = $0 }
        .onTapGesture { model.copy(value, secret: secret, what: "\(label.prefix(1).uppercased() + String(label.dropFirst())) copié") }
    }
}

/// Code 2FA qui se renouvelle, avec le temps restant.
struct TotpRow: View {
    @EnvironmentObject var model: AppModel
    let raw: String

    var body: some View {
        TimelineView(.periodic(from: .now, by: 1)) { ctx in
            let r = try? Totp.code(raw, at: ctx.date)
            HStack {
                VStack(alignment: .leading, spacing: 3) {
                    Text("code 2FA").font(.caption).foregroundStyle(Color.accentColor)
                    if let r {
                        Text(r.code.count == 6 ? String(r.code.prefix(3)) + " " + String(r.code.suffix(3)) : r.code).font(.system(.title3, design: .monospaced).weight(.medium))
                    } else {
                        Text("Clé 2FA illisible").foregroundStyle(.red)
                    }
                }
                Spacer()
                if let r {
                    ZStack {
                        Circle().stroke(Color.secondary.opacity(0.2), lineWidth: 3)
                        Circle().trim(from: 0, to: CGFloat(r.secondsLeft) / 30).stroke(r.secondsLeft <= 5 ? Color.red : Color.accentColor, style: StrokeStyle(lineWidth: 3, lineCap: .round)).rotationEffect(.degrees(-90))
                        Text("\(r.secondsLeft)").font(.caption2.monospacedDigit())
                    }
                    .frame(width: 26, height: 26)
                    Button { model.copy(r.code, secret: true, what: "Code copié") } label: { Image(systemName: "doc.on.doc") }.buttonStyle(.borderless).help("Copier")
                }
            }
            .padding(.horizontal, 16).padding(.vertical, 10)
        }
    }
}
