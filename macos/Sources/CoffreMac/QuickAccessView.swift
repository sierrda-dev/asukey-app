import AppKit
import CoffreKit
import SwiftUI

/// Accès rapide dans la barre de menus (équivalent Windows) : chercher un élément et copier sans ouvrir la fenêtre.
struct QuickAccessView: View {
    @EnvironmentObject var model: AppModel
    @State private var query = ""
    @State private var highlight = 0
    @State private var notice: String?
    @FocusState private var searchFocused: Bool
    private static let row: CGFloat = 40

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
                                    ? "Aucun élément dans ce coffre."
                                    : "Aucun résultat.")
                    } else {
                        ScrollViewReader { proxy in
                            ScrollView {
                                VStack(spacing: 0) {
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
                                            .padding(.horizontal, 8)
                                            .frame(height: Self.row)
                                            .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color.primary.opacity(i == highlight ? 0.1 : 0)))
                                            .contentShape(Rectangle())
                                        }
                                        .buttonStyle(.plain)
                                        .id(item.id)
                                        .accessibilityLabel("\(item.title), \(subtitle(item))")
                                        .accessibilityAddTraits(i == highlight ? .isSelected : [])
                                    }
                                }
                                .padding(.horizontal, 8).padding(.bottom, 8)
                            }
                            .onChange(of: highlight) { i in
                                notice = nil
                                if results.indices.contains(i) { proxy.scrollTo(results[i].id) }
                            }
                        }
                        // Une liste n'a pas de hauteur à elle dans un panneau : on la donne d'après le nombre de lignes.
                        .frame(height: CGFloat(min(results.count, 8)) * Self.row + 8)
                    }
                }
            }
            .frame(maxHeight: Self.row * 8 + 8)
            Divider()
            Text(notice ?? hint)
                .font(.caption2)
                .foregroundStyle(notice == nil ? Color.secondary : Theme.warn)
                .lineLimit(1)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(.horizontal, 14).padding(.vertical, 8)
        }
        .frame(width: 360)
        .background { shortcuts }
        .onAppear {
            query = ""
            highlight = 0
            notice = nil
            searchFocused = true
        }
        .onDisappear { notice = nil }
        .onChange(of: query) { _ in highlight = 0; notice = nil }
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
            return "↩ copier   ⌥↩ identifiant   ⌃↩ code 2FA   ⌘O site"
        default:
            return "Accès rapide d'asukey"
        }
    }

    private enum Act { case password, username, totp, open }

    private func activate(_ kind: Act) {
        guard model.phase == .unlocked, results.indices.contains(highlight) else { return }
        let item = results[highlight]
        let user = item.field("username").isEmpty ? item.field("email") : item.field("username")
        let value: String, secret: Bool, what: String
        switch kind {
        case .password:
            switch item.category {
            case .card: (value, secret, what) = (item.field("number"), true, "Numéro de carte copié")
            case .bank: (value, secret, what) = (item.field("iban"), true, "IBAN copié")
            case .apikey: (value, secret, what) = (item.field("credential"), true, "Clé copiée")
            case .sshkey: (value, secret, what) = (item.field("publicKey"), false, "Clé publique copiée")
            case .note: (value, secret, what) = (item.notes, true, "Note copiée")
            default:
                if item.field("password").isEmpty { (value, secret, what) = (user, false, "Nom d'utilisateur copié") }
                else { (value, secret, what) = (item.field("password"), true, "Mot de passe copié") }
            }
        case .username:
            (value, secret, what) = (user, false, "Nom d'utilisateur copié")
        case .totp:
            let raw = item.field("totp").isEmpty ? (item.custom.first { $0.type == "totp" }?.value ?? "") : item.field("totp")
            (value, secret, what) = ((try? Totp.code(raw).code) ?? "", true, "Code copié")
        case .open:
            guard let u = CoffreMacApp.siteURL(item) else { notice = "Aucun site pour « \(item.title) »."; return }
            NSWorkspace.shared.open(u)
            close()
            return
        }
        guard !value.isEmpty else { notice = "Ce champ est vide pour « \(item.title) »."; return }
        model.copy(value, secret: secret, what: what)
        close()
    }

    /// Referme le panneau de la barre de menus, jamais une fenêtre de l'app.
    private func close() {
        if let panel = NSApp.keyWindow, panel is NSPanel || !panel.canBecomeMain { panel.close() }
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
