import AppKit
import CoffreKit
import SwiftUI

/// Accès rapide dans la barre de menus (équivalent Windows) : chercher un élément et copier sans ouvrir la fenêtre.
struct QuickAccessView: View {
    @EnvironmentObject var model: AppModel
    @State private var query = ""
    @State private var highlight = 0
    @FocusState private var searchFocused: Bool

    var body: some View {
        let results = self.results
        VStack(spacing: 0) {
            HStack(spacing: 10) {
                Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                TextField("Rechercher un élément", text: $query)
                    .textFieldStyle(.plain)
                    .focused($searchFocused)
                    .onSubmit { activate(.password) }
                if model.phase == .unlocked {
                    Text("\(results.count)").font(.caption.monospacedDigit()).foregroundStyle(.tertiary)
                }
            }
            .padding(.horizontal, 14).frame(height: 36)
            .background(Capsule().fill(Color.primary.opacity(0.05)))
            .overlay(Capsule().strokeBorder(Color.primary.opacity(0.28)))
            .padding(10)
            Group {
                switch model.phase {
                case .welcome:
                    placeholder("Ouvre un coffre dans asukey pour utiliser l'accès rapide.")
                case .locked:
                    placeholder("Déverrouille asukey pour chercher et copier.")
                case .unlocked:
                    if results.isEmpty {
                        placeholder(query.trimmingCharacters(in: .whitespaces).isEmpty
                                    ? "Aucun favori récent."
                                    : "Aucun résultat.")
                    } else {
                        List(selection: Binding(
                            get: { results.indices.contains(highlight) ? results[highlight].id : nil },
                            set: { id in if let i = results.firstIndex(where: { $0.id == id }) { highlight = i } }
                        )) {
                            ForEach(Array(results.enumerated()), id: \.element.id) { i, item in
                                Button {
                                    highlight = i
                                    activate(.password)
                                } label: {
                                    HStack(spacing: 10) {
                                        ItemIcon(item: item, size: 28)
                                        VStack(alignment: .leading, spacing: 1) {
                                            Text(item.title.isEmpty ? item.category.label : item.title)
                                                .font(.body.weight(.semibold)).lineLimit(1)
                                            Text(subtitle(item)).font(.caption).foregroundStyle(.secondary).lineLimit(1)
                                        }
                                        Spacer(minLength: 0)
                                    }
                                    .contentShape(Rectangle())
                                }
                                .buttonStyle(.plain)
                                .tag(item.id)
                                .listRowSeparator(.hidden)
                                .accessibilityLabel("\(item.title), \(subtitle(item))")
                            }
                        }
                        .listStyle(.inset)
                        .scrollContentBackground(.hidden)
                        // Une liste n'a pas de hauteur à elle dans un panneau : on la donne d'après le nombre de lignes.
                        .frame(height: min(320, CGFloat(results.count) * 44 + 12))
                    }
                }
            }
            .frame(maxHeight: 320)
            Divider()
            Text(hint)
                .font(.caption2)
                .foregroundStyle(.secondary)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(.horizontal, 14).padding(.vertical, 8)
        }
        .frame(width: 360)
        .background { shortcuts }
        .onAppear {
            query = ""
            highlight = 0
            searchFocused = true
        }
        .onChange(of: query) { _ in highlight = 0 }
        .onChange(of: model.phase) { if $0 != .unlocked { query = "" } }
        .onExitCommand { NSApp.keyWindow?.close() }
    }

    private var results: [Item] {
        guard model.phase == .unlocked else { return [] }
        let q = query.trimmingCharacters(in: .whitespaces)
        if q.isEmpty {
            let favs = model.items.filter { $0.isActive && $0.fav }
            let rest = model.items.filter { $0.isActive && !$0.fav }
            return Array((favs + rest).prefix(8))
        }
        return model.quickResults(q)
    }

    /// Raccourcis annoncés en bas du panneau (Entrée seule passe par le champ de recherche).
    private var shortcuts: some View {
        Group {
            Button("Copier l'identifiant") { activate(.username) }.keyboardShortcut(.return, modifiers: .option)
            Button("Copier le code 2FA") { activate(.totp) }.keyboardShortcut(.return, modifiers: .control)
            Button("Ouvrir le site") { activate(.open) }.keyboardShortcut("o")
            Button("Suivant") { highlight = min(highlight + 1, max(results.count - 1, 0)) }.keyboardShortcut(.downArrow, modifiers: [])
            Button("Précédent") { highlight = max(highlight - 1, 0) }.keyboardShortcut(.upArrow, modifiers: [])
        }
        .opacity(0)
        .accessibilityHidden(true)
    }

    private var hint: String {
        switch model.phase {
        case .unlocked:
            return "↩ mot de passe   ⌥↩ identifiant   ⌃↩ code 2FA   ⌘O site"
        default:
            return "Accès rapide d'asukey"
        }
    }

    private enum Act { case password, username, totp, open }

    private func activate(_ kind: Act) {
        guard model.phase == .unlocked, results.indices.contains(highlight) else { return }
        let item = results[highlight]
        switch kind {
        case .password:
            if !item.field("password").isEmpty {
                model.copy(item.field("password"), secret: true, what: "Mot de passe copié")
            } else if !item.field("username").isEmpty {
                model.copy(item.field("username"), secret: false, what: "Nom d'utilisateur copié")
            }
        case .username:
            let v = item.field("username").isEmpty ? item.field("email") : item.field("username")
            if !v.isEmpty { model.copy(v, secret: false, what: "Nom d'utilisateur copié") }
        case .totp:
            let raw = item.field("totp").isEmpty ? (item.custom.first { $0.type == "totp" }?.value ?? "") : item.field("totp")
            if let code = try? Totp.code(raw).code { model.copy(code, secret: true, what: "Code copié") }
        case .open:
            if let u = CoffreMacApp.siteURL(item) { NSWorkspace.shared.open(u) }
        }
    }

    private func subtitle(_ item: Item) -> String {
        let user = item.field("username").isEmpty ? item.field("email") : item.field("username")
        if !user.isEmpty { return user }
        if !item.host.isEmpty { return item.host }
        return item.category.label
    }

    private func placeholder(_ text: String) -> some View {
        Text(text)
            .font(.callout)
            .foregroundStyle(.secondary)
            .multilineTextAlignment(.center)
            .padding(24)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
    }
}
