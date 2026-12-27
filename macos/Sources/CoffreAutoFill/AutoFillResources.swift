import CoffreKit
import SwiftUI

/// Couleurs et formes de l'extension : le style pilule de l'app, en plus petit.
enum Look {
    static let blue = Color(red: 0x05 / 255, green: 0x70 / 255, blue: 0xEB / 255)
    static let alert = Color(red: 0xD1 / 255, green: 0x28 / 255, blue: 0x1C / 255)
    static let soft = Color.primary.opacity(0.07)
}

/// Bouton pilule : plein pour l'action principale.
struct PillButton: ButtonStyle {
    var main = false
    @Environment(\.isEnabled) private var enabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.system(size: 14, weight: main ? .semibold : .medium))
            .foregroundStyle(main ? Color.white : Color.primary)
            .lineLimit(1)
            .padding(.horizontal, 20).frame(height: 40)
            .background(Capsule().fill(main ? Look.blue : Look.soft))
            .opacity(!enabled ? 0.45 : configuration.isPressed ? 0.75 : 1)
            .contentShape(Capsule())
    }
}

/// Champ de saisie pilule.
struct PillInput: ViewModifier {
    var focused: Bool

    func body(content: Content) -> some View {
        content.textFieldStyle(.plain).font(.system(size: 14))
            .padding(.horizontal, 16).frame(height: 40)
            // Deux pilules pleines plutôt qu'un contour : sur macOS 26, le trait débordait aux deux bouts.
            .background {
                Capsule().fill(Color.primary.opacity(focused ? 0.8 : 0.22))
                Capsule().inset(by: focused ? 1.5 : 1).fill(Color(nsColor: .textBackgroundColor))
            }
    }
}
