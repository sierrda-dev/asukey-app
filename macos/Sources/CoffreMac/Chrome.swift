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
    @State private var searching = false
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
            HStack(spacing: 6) {
                Image(systemName: "magnifyingglass").font(.system(size: 13, weight: .medium)).foregroundStyle(.secondary)
                SearchField(text: $model.search, focused: $searching, prompt: prompt)
                if !model.search.isEmpty {
                    Button { model.search = "" } label: { Image(systemName: "xmark.circle.fill").foregroundStyle(.secondary) }
                        .buttonStyle(.plain).help("Effacer la recherche").accessibilityLabel("Effacer la recherche")
                }
            }
                .padding(.leading, 9).padding(.trailing, 8)
                .frame(width: searchWidth, height: 30)
                .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Theme.list))
                .overlay(RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .strokeBorder(searching ? Theme.accent : Color.primary.opacity(0.16), lineWidth: searching ? 2 : 1))
                .padding(.leading, 8)
        }
    }

    private var prompt: String {
        switch model.filter {
        case .all, .sentinel, .trash: return "Rechercher dans tous les coffres"
        default: return "Rechercher dans \(model.filterTitle)"
        }
    }
}

/// Texte de la recherche, sans cadre : TopBar dessine la loupe, le bord et la croix. ⌘F lui donne le focus, Échap l'efface.
/// (NSSearchField sans cadre montre sa propre loupe ou la cache selon le focus.)
struct SearchField: NSViewRepresentable {
    @Binding var text: String
    @Binding var focused: Bool
    let prompt: String

    func makeCoordinator() -> Coordinator { Coordinator(text: $text, focused: $focused) }

    func makeNSView(context: Context) -> NSTextField {
        let f = Field()
        f.onFocus = { [weak c = context.coordinator] in c?.focused.wrappedValue = true }
        f.isBezeled = false
        f.isBordered = false
        f.drawsBackground = false
        f.focusRingType = .none
        f.lineBreakMode = .byTruncatingTail
        f.cell?.isScrollable = true
        f.setAccessibilitySubrole(.searchField)
        f.font = .systemFont(ofSize: 14)
        f.delegate = context.coordinator
        f.setContentHuggingPriority(.defaultLow, for: .horizontal)
        f.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        context.coordinator.observe(f)
        return f
    }

    func updateNSView(_ f: NSTextField, context: Context) {
        context.coordinator.text = $text
        if f.stringValue != text { f.stringValue = text }
        f.placeholderString = prompt
    }

    private final class Field: NSTextField {
        var onFocus: (() -> Void)?

        override func becomeFirstResponder() -> Bool {
            let ok = super.becomeFirstResponder()
            if ok { DispatchQueue.main.async { [weak self] in self?.onFocus?() } }
            return ok
        }
    }

    @MainActor
    final class Coordinator: NSObject, NSTextFieldDelegate {
        var text: Binding<String>
        let focused: Binding<Bool>
        private weak var field: NSTextField?

        init(text: Binding<String>, focused: Binding<Bool>) { self.text = text; self.focused = focused }

        func control(_ control: NSControl, textView: NSTextView, doCommandBy selector: Selector) -> Bool {
            guard selector == #selector(NSResponder.cancelOperation(_:)) else { return false }
            if text.wrappedValue.isEmpty { control.window?.makeFirstResponder(nil) } else { text.wrappedValue = "" }
            return true
        }

        func controlTextDidEndEditing(_ n: Notification) { focused.wrappedValue = false }

        func observe(_ f: NSTextField) {
            field = f
            NotificationCenter.default.addObserver(self, selector: #selector(focus), name: .asukeySearch, object: nil)
        }

        @objc private func focus() { if let field { field.window?.makeFirstResponder(field) } }

        func controlTextDidChange(_ n: Notification) {
            if let f = n.object as? NSTextField { text.wrappedValue = f.stringValue }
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
