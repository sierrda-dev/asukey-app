import SwiftUI
import UIKit

// Style pilule (1.0.0, mêmes règles que Windows et le Mac) : les formes sont des capsules. Le noir et le blanc sont à Suki et
// aux actions d'une sélection, le violet au compte, le bleu à « Nouvel élément », à la réponse
// conseillée et aux liens. Une action = un seul endroit. Le verre d'iOS reste à la navigation (barres, onglets).

/// Animations courtes, absentes quand iOS demande de réduire les animations.
@MainActor
enum Motion {
    #if CAPTURES
    /// Captures : animations toujours actives, et ralenties `pace` fois pour les photographier en route.
    static var reduced: Bool { false }
    static var pace = 1.0
    #else
    static var reduced: Bool { UIAccessibility.isReduceMotionEnabled }
    static let pace = 1.0
    #endif

    /// Attente entre deux temps d'une animation, en secondes.
    static func wait(_ seconds: Double) async { try? await Task.sleep(nanoseconds: UInt64(seconds * pace * 1_000_000_000)) }
    static var pop: Animation? { reduced ? nil : .spring(response: 0.32, dampingFraction: 0.86) }

    /// Une ligne qui change de place : tri, filtre, suppression, rangement.
    static var move: Animation? { reduced ? nil : .timingCurve(0.1, 0.9, 0.2, 1, duration: 0.28 * pace) }

    /// Suki revient des Réglages : elle dépasse un peu sa place, puis s'y pose.
    static var comeBack: Animation? { reduced ? nil : .spring(response: 0.45 * pace, dampingFraction: 0.62) }

    static func popping(from anchor: UnitPoint) -> AnyTransition {
        reduced ? .opacity : .scale(scale: 0.72, anchor: anchor).combined(with: .opacity)
    }
}

/// Bouton d'écran, en capsule sur toute la largeur : bleu pour la réponse conseillée, de la couleur des cartes sinon.
struct AnswerButton: ButtonStyle {
    var main = false
    /// Noir en clair, blanc en sombre : l'autre façon d'entrer.
    var dark = false
    var wide = true
    @Environment(\.isEnabled) private var enabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.body.weight(main || dark ? .semibold : .medium))
            .foregroundStyle(main ? Color.white : dark ? Theme.pillInk : configuration.role == .destructive ? Theme.alert : Color.primary)
            .multilineTextAlignment(.center)
            .padding(.horizontal, 22).padding(.vertical, 8)
            .frame(maxWidth: wide ? .infinity : nil, minHeight: 52)
            .background(Capsule().fill(main ? Theme.accentFill : dark ? Theme.pillFill : Theme.tile))
            .opacity(!enabled ? 0.45 : configuration.isPressed ? (main ? 0.8 : 0.6) : 1)
            .contentShape(Capsule())
    }
}

/// Bouton secondaire dans une page : petite capsule grise, texte à la couleur des liens (rouge pour une suppression).
struct SoftPillButton: ButtonStyle {
    @Environment(\.isEnabled) private var enabled

    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.subheadline.weight(.medium))
            .foregroundStyle(configuration.role == .destructive ? Theme.alert : Theme.accent)
            .padding(.horizontal, 15).frame(minHeight: 36)
            .background(Capsule().fill(Color.primary.opacity(configuration.isPressed ? 0.13 : 0.07)))
            .opacity(enabled ? 1 : 0.4)
            .frame(minHeight: 44)
            .contentShape(Capsule())
    }
}

/// Champ de saisie en capsule : contour toujours visible, plus marqué pendant la saisie.
struct PillField: ViewModifier {
    var on = false
    var failed = false

    func body(content: Content) -> some View {
        content.padding(.horizontal, 20).frame(minHeight: 52)
            .background(Capsule().fill(Theme.tile))
            .overlay(Capsule().strokeBorder(failed ? Theme.alert : Color.primary.opacity(on ? 0.9 : 0.14), lineWidth: on || failed ? 1.5 : 1))
            .contentShape(Capsule())
    }
}

/// Formulaire sur le fond de la page, avec des cartes blanches (réglages, éditeur).
struct SoftForm<Content: View>: View {
    @ViewBuilder let content: () -> Content

    var body: some View {
        Form { Group { content() }.listRowBackground(Theme.tile).environment(\.onCard, true) }
            .scrollContentBackground(.hidden)
            .background(Theme.page)
    }
}

/// Liste sans carte ni trait, sur le fond de la page. La marge du bas laisse la place à Suki.
extension View {
    func quietList() -> some View {
        listStyle(.plain)
            .listSectionSpacing(6)
            .scrollContentBackground(.hidden)
            .background(Theme.page)
            .contentMargins(.bottom, 72, for: .scrollContent)
    }
}

/// Titre d'un groupe : petit, gris, sans fond.
struct GroupTitle: View {
    let text: String
    init(_ text: String) { self.text = text }

    var body: some View {
        Text(text).font(.subheadline.weight(.semibold)).foregroundStyle(Theme.quiet).textCase(nil)
            .frame(maxWidth: .infinity, alignment: .leading)
            .accessibilityAddTraits(.isHeader)
    }
}
