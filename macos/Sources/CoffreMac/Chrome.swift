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

/// Panneau du contenu : fond plein, posé dans la fenêtre avec une marge et quatre coins arrondis.
struct ContentPanel: ViewModifier {
    /// Vrai quand la barre latérale est rangée : la marge passe aussi à gauche.
    let alone: Bool

    func body(content: Content) -> some View {
        let shape = RoundedRectangle(cornerRadius: 14, style: .continuous)
        content
            .background(Theme.page)
            .clipShape(shape)
            .overlay(shape.strokeBorder(Color.primary.opacity(0.07), lineWidth: 0.5).allowsHitTesting(false))
            .padding(.leading, alone ? 8 : 0).padding([.trailing, .bottom], 8)
    }
}

/// Barre du haut : le bouton de la barre latérale et la recherche, alignée sur le titre et les icônes de la liste. Page précédente et suivante restent
/// dans le menu Présentation (⌘[ et ⌘]).
struct TopBar: View {
    @EnvironmentObject var model: AppModel
    @Binding var sidebarShown: Bool
    @State private var searching = false
    let sidebarWidth: CGFloat
    let windowWidth: CGFloat

    /// Place prise par les pastilles de fenêtre et le bouton de la barre latérale, puis par « Nouvel élément ».
    private func lead(_ shown: Bool) -> CGFloat { shown ? max(sidebarWidth - 112, 4) : 4 }
    private func searchWidth(_ shown: Bool) -> CGFloat { min(max(windowWidth - lead(shown) - 124 - 226, 150), 460) }
    /// Même largeur, barre latérale ouverte ou rangée : la barre d'outils ne se replace pas pendant que la recherche glisse.
    private var room: CGFloat { max(lead(true) + searchWidth(true), lead(false) + searchWidth(false)) }

    var body: some View {
        HStack(spacing: 2) {
            IconButton("sidebar.left", sidebarShown ? L("Masquer la barre latérale") : L("Afficher la barre latérale")) {
                sidebarShown.toggle()
            }
            HStack(spacing: 8) {
                Image(systemName: "magnifyingglass").font(.system(size: 13, weight: .medium)).foregroundStyle(.secondary)
                SearchField(text: $model.search, focused: $searching, prompt: L("Rechercher")) { model.openFirstResult() }
                if !model.search.isEmpty {
                    Button { model.search = "" } label: { Image(systemName: "xmark.circle.fill").foregroundStyle(.secondary) }
                        .buttonStyle(.plain).help(L("Effacer la recherche")).accessibilityLabel(L("Effacer la recherche"))
                }
            }
                .padding(.leading, 12).padding(.trailing, 10)
                .frame(width: searchWidth(sidebarShown), height: 32)
                .background(Capsule().fill(Color.primary.opacity(0.05)))
                .overlay(Capsule().strokeBorder(searching || !model.search.isEmpty ? Theme.link : Color.primary.opacity(0.28), lineWidth: searching ? 1.5 : 1))
                .padding(.leading, lead(sidebarShown) + 2)
                .frame(width: room + 2, alignment: .leading)
                .animation(Motion.slide, value: sidebarShown)
        }
    }
}

/// Texte de la recherche, sans cadre : TopBar dessine la loupe, le bord et la croix. ⌘F lui donne le focus, Échap l'efface.
/// (NSSearchField sans cadre montre sa propre loupe ou la cache selon le focus.)
struct SearchField: NSViewRepresentable {
    @Binding var text: String
    @Binding var focused: Bool
    let prompt: String
    /// Entrée : ouvre le premier résultat.
    let submit: @MainActor () -> Void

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
        context.coordinator.submit = submit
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
        var submit: @MainActor () -> Void = {}
        private weak var field: NSTextField?

        init(text: Binding<String>, focused: Binding<Bool>) { self.text = text; self.focused = focused }

        func control(_ control: NSControl, textView: NSTextView, doCommandBy selector: Selector) -> Bool {
            if selector == #selector(NSResponder.insertNewline(_:)) { submit(); return true }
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
