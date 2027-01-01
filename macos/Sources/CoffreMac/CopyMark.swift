import CoffreKit
import SwiftUI

/// Coche dans un anneau après une copie (1.0.1, CopyMark.cs) : l'anneau se vide jusqu'à l'effacement du presse-papiers.
/// Sans effacement, ou animations réduites, seulement la coche.
struct CopyMark: View {
    let mark: CopiedMark
    var size: CGFloat = 24
    var tint: Color = Theme.good
    @State private var left: CGFloat = 1

    var body: some View {
        ZStack {
            if mark.seconds > 0 && !Motion.reduced {
                Circle().stroke(tint.opacity(0.18), lineWidth: 2)
                Circle().trim(from: 0, to: left).stroke(tint, style: StrokeStyle(lineWidth: 2, lineCap: .round)).rotationEffect(.degrees(-90))
            }
            Image(systemName: "checkmark").font(.system(size: size * 0.42, weight: .bold)).foregroundStyle(tint)
        }
        .frame(width: size, height: size)
        .padding(1)
        .onAppear {
            guard mark.seconds > 0, !Motion.reduced else { return }
            let gone = Date().timeIntervalSince(mark.at), rest = max(0, Double(mark.seconds) - gone)
            left = CGFloat(rest / Double(mark.seconds))
            DispatchQueue.main.async { withAnimation(.linear(duration: rest)) { left = 0 } }
        }
        .id(mark.id)
        .help(mark.seconds > 0 ? L("Copié, effacé dans \(mark.seconds) secondes") : L("Copié"))
        .accessibilityLabel(L("Copié"))
    }
}

/// Texte dont les chiffres roulent quand ils changent.
struct RollingDigits: ViewModifier {
    let value: String
    func body(content: Content) -> some View {
        content.contentTransition(Motion.reduced ? .identity : .numericText()).animation(Motion.move, value: value)
    }
}
