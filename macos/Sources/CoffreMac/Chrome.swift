import AppKit
import CoffreKit
import SwiftUI

/// Fond d'un seul tenant sous la barre latérale et la barre du haut : matière translucide de macOS, ou la teinte choisie
/// dans Apparence. Le contenu (liste, fiche, Sentinelle) est posé dessus dans un panneau plein.
struct WindowChrome: View {
    let hex: String

    var body: some View {
        if hex.isEmpty { SidebarMaterial() } else { Theme.hex(hex) }
    }
}

private struct SidebarMaterial: NSViewRepresentable {
    func makeNSView(context: Context) -> NSVisualEffectView {
        let v = NSVisualEffectView()
        v.material = .sidebar
        v.blendingMode = .behindWindow
        v.state = .followsWindowActiveState
        return v
    }

    func updateNSView(_ v: NSVisualEffectView, context: Context) {}
}

/// Panneau du contenu : fond plein, coin arrondi du côté de la barre latérale, filet fin.
struct ContentPanel: ViewModifier {
    let rounded: Bool

    func body(content: Content) -> some View {
        let shape = UnevenRoundedRectangle(topLeadingRadius: rounded ? 10 : 0, style: .continuous)
        content
            .background(Theme.page)
            .clipShape(shape)
            .overlay(shape.stroke(Color.primary.opacity(0.12), lineWidth: 1).allowsHitTesting(false))
    }
}

/// Barre du haut : barre latérale, retour, suivant et recherche alignés sur la liste.
struct TopBar: View {
    @EnvironmentObject var model: AppModel
    @Binding var sidebarShown: Bool
    let sidebarWidth: CGFloat
    let windowWidth: CGFloat

    /// Place prise par les pastilles de fenêtre et le bouton de la barre latérale, puis par « Nouvel élément ».
    private var lead: CGFloat { sidebarShown ? max(sidebarWidth - 124, 6) : 6 }
    private var searchWidth: CGFloat { min(max(windowWidth - lead - 124 - 70 - 210, 150), 440) }

    var body: some View {
        HStack(spacing: 2) {
            IconButton("sidebar.left", sidebarShown ? "Masquer la barre latérale" : "Afficher la barre latérale") {
                withAnimation(.easeOut(duration: 0.22)) { sidebarShown.toggle() }
            }
            Color.clear.frame(width: lead, height: 1)
            IconButton("arrow.left", "Page précédente (⌘[)") { model.goBack() }.disabled(!model.canGoBack)
            IconButton("arrow.right", "Page suivante (⌘])") { model.goForward() }.disabled(!model.canGoForward)
            SearchField(text: $model.search, prompt: prompt)
                .frame(width: searchWidth).padding(.leading, 8)
        }
    }

    private var prompt: String {
        switch model.filter {
        case .all, .sentinel, .trash: return "Rechercher dans tous les coffres"
        default: return "Rechercher dans \(model.filterTitle)"
        }
    }
}

/// Champ de recherche de macOS (loupe, croix, Échap), en grande taille. ⌘F lui donne le focus.
struct SearchField: NSViewRepresentable {
    @Binding var text: String
    let prompt: String

    func makeCoordinator() -> Coordinator { Coordinator(text: $text) }

    func makeNSView(context: Context) -> NSSearchField {
        let f = NSSearchField()
        f.controlSize = .large
        f.font = .systemFont(ofSize: 14)
        f.sendsSearchStringImmediately = true
        f.delegate = context.coordinator
        f.setContentHuggingPriority(.defaultLow, for: .horizontal)
        f.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        context.coordinator.observe(f)
        return f
    }

    func updateNSView(_ f: NSSearchField, context: Context) {
        context.coordinator.text = $text
        if f.stringValue != text { f.stringValue = text }
        f.placeholderString = prompt
    }

    @MainActor
    final class Coordinator: NSObject, NSSearchFieldDelegate {
        var text: Binding<String>
        private weak var field: NSSearchField?

        init(text: Binding<String>) { self.text = text }

        func observe(_ f: NSSearchField) {
            field = f
            NotificationCenter.default.addObserver(self, selector: #selector(focus), name: .asukeySearch, object: nil)
        }

        @objc private func focus() { if let field { field.window?.makeFirstResponder(field) } }

        func controlTextDidChange(_ n: Notification) {
            if let f = n.object as? NSSearchField { text.wrappedValue = f.stringValue }
        }
    }
}

extension ToolbarContent {
    /// macOS 26 entoure chaque élément de verre : pas ici, la barre et la barre latérale forment un seul fond.
    @ToolbarContentBuilder
    func plain() -> some ToolbarContent {
        if #available(macOS 26, *) { sharedBackgroundVisibility(.hidden) } else { self }
    }
}
