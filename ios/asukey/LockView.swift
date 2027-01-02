import CoffreKit
import SwiftUI
import UIKit

/// Écran de verrouillage épuré : la photo du profil (ou le logo), et rien d'autre. Suki n'y est pas : juste au-dessus, iOS anime
/// déjà Face ID. Le mot de passe et le bouton ne viennent qu'en cas d'échec. Jamais le nom. Chaque touche lance une vague autour
/// de la photo, qui retombe d'elle-même.
struct LockView: View {
    @EnvironmentObject var model: AppModel
    @State private var password = ""
    @State private var secretKey = ""
    @State private var busy = false
    @State private var failed = false
    @State private var message: String?
    @State private var shake: CGFloat = 0
    @State private var pulse = 0
    @State private var confirmForget = false
    @State private var recovering = false
    @State private var needsSecretKey = false
    /// Face ID a été proposé, ou n'a pas à l'être : le mot de passe peut s'afficher.
    @State private var ready = false
    @FocusState private var focused: Bool

    /// Côté de la photo.
    private static let side: CGFloat = 96

    private var photo: UIImage? { Avatar.image(model.lockPhoto) }
    /// Pendant Face ID et une fois le coffre ouvert, seulement la photo et le titre.
    private var bare: Bool { !ready || model.scanning || model.phase == .unlocked }

    var body: some View {
        FoldAware { GeometryReader { geo in
            let short = geo.size.height < 380   // iPhone Duo fermé, clavier ouvert
            ScrollView {
                VStack(spacing: 0) {
                    Spacer(minLength: short ? 0 : 16)
                    portrait
                    VStack(spacing: 6) {
                        Text(L("asukey est verrouillé")).font(.title.weight(.bold))
                        Text(L("Déverrouille pour accéder à tes éléments")).foregroundStyle(Theme.quiet).opacity(bare ? 0 : 1).accessibilityHidden(bare)
                    }
                    .multilineTextAlignment(.center)
                    .padding(.top, short ? 0 : 14)
                    panel.padding(.top, short ? 14 : 30).opacity(bare ? 0 : 1).accessibilityHidden(bare)
                    Spacer(minLength: short ? 0 : 16)
                    Spacer(minLength: 0)
                }
                .padding(.horizontal, 24)
                .frame(maxWidth: 440)
                .frame(maxWidth: .infinity)
                .frame(minHeight: geo.size.height)
            }
            .scrollBounceBehavior(.basedOnSize)
            .scrollClipDisabled()
            .overlay(alignment: .topTrailing) { menu.opacity(bare ? 0 : 1).disabled(bare) }
        } }
        .sheet(isPresented: $recovering) { RecoverySheet().environmentObject(model) }
        .background(Theme.page.ignoresSafeArea())
        .allowsHitTesting(model.phase == .locked)
        .confirmationDialog(L("Ouvrir un autre coffre ?"), isPresented: $confirmForget, titleVisibility: .visible) {
            Button(L("Choisir un autre fichier"), role: .destructive) { model.forgetVault() }
        } message: {
            Text(L("asukey oublie ce coffre sur cet appareil (le fichier n'est pas supprimé) et te propose d'en choisir un autre."))
        }
        .task {
            needsSecretKey = model.needsSecretKey()
            guard model.phase == .locked else { return }
            let scan = model.canUseBiometry
            if scan && !model.lockedByHand { await model.unlockWithBiometry() }
            withAnimation(Motion.pop) { ready = true }
            if !scan { focused = true }
        }
        #if CAPTURES
        .onReceive(NotificationCenter.default.publisher(for: Captures.typing)) { _ in password += "•" }
        #endif
        .onChange(of: password) { _, value in
            if !value.isEmpty { pulse += 1 }
        }
    }

    // MARK: Photo ou logo, vague pendant la saisie

    private var portrait: some View {
        ZStack {
            WaveRing(pulse: pulse, hold: busy, tint: failed ? [Theme.hex("#C42B1C"), Theme.hex("#E0604F")] : [Theme.blue, Theme.idFill])
                .opacity(busy || failed || !password.isEmpty ? 1 : 0)
                .scaleEffect(Self.side / 96)   // la vague est tracée pour une photo de 96
                .animation(Motion.reduced ? nil : .easeOut(duration: 0.3), value: password.isEmpty)
            if let photo {
                Image(uiImage: photo).resizable().scaledToFill().frame(width: Self.side, height: Self.side)
                    .clipShape(RoundedRectangle(cornerRadius: Theme.tileRadius(Self.side), style: .continuous))
                    .accessibilityLabel(L("Photo du profil"))
            } else {
                LogoMark(size: Self.side)
            }
        }
        .frame(width: 132, height: 132)
    }

    // MARK: Face ID et mot de passe

    private var menu: some View {
        Menu {
            Button(L("Ouvrir un autre coffre…"), systemImage: "folder") { confirmForget = true }
        } label: {
            Image(systemName: "ellipsis").font(.body.weight(.medium)).foregroundStyle(Theme.quiet).frame(width: 44, height: 44).contentShape(Rectangle())
        }
        .padding(.trailing, 12).padding(.top, 4)
        .accessibilityLabel(L("Plus d'options"))
    }

    private var panel: some View {
        VStack(spacing: 14) {
            HStack(spacing: 0) {
                SecureField(L("Mot de passe maître"), text: $password)
                    .textContentType(.password)
                    .submitLabel(.go)
                    .focused($focused)
                    .onSubmit { Task { await unlock() } }
                Button { Task { await unlock() } } label: {
                    Group { if busy { ProgressView().tint(.white) } else { Image(systemName: "arrow.right").font(.body.weight(.semibold)) } }
                        .foregroundStyle(password.isEmpty ? Theme.quiet : .white)
                        .frame(width: 40, height: 40)
                        .background(Circle().fill(password.isEmpty ? Theme.inset : Theme.accentFill))
                        .frame(width: 44, height: 44).contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .disabled(password.isEmpty)
                .padding(.trailing, -15)
                .accessibilityLabel(L("Déverrouiller"))
            }
            .modifier(PillField(on: focused, failed: failed))
            .offset(x: shake)
            if needsSecretKey {
                TextField(L("Clé secrète, depuis ton kit d'urgence"), text: $secretKey)
                    .font(.system(.body, design: .monospaced))
                    .textInputAutocapitalization(.characters)
                    .autocorrectionDisabled()
                    .modifier(PillField())
            }
            if model.canUseBiometry {
                Button { Task { await model.unlockWithBiometry() } } label: {
                    Label(L("Déverrouiller avec \(Keychain.biometryName)"), systemImage: Keychain.biometrySymbol)
                }
                .buttonStyle(AnswerButton(dark: true))
            }
            if let message {
                Text(message).font(.callout).foregroundStyle(Theme.alert).multilineTextAlignment(.center)
            }
            Button { recovering = true } label: { Text(L("Mot de passe oublié ?")).foregroundStyle(Theme.accent).frame(minHeight: 44).contentShape(Rectangle()) }
                .buttonStyle(.plain)
        }
        .disabled(busy || bare)
    }

    private func unlock() async {
        guard !password.isEmpty, !busy else { return }
        busy = true; failed = false; message = nil
        do {
            try await model.unlock(password: password, secretKey: secretKey.isEmpty ? nil : secretKey)
            busy = false
            password = ""
        } catch {
            busy = false
            failed = true
            message = error.readable
            password = ""
            UINotificationFeedbackGenerator().notificationOccurred(.error)
            if !Motion.reduced {
                for x in [10.0, -8, 6, -4, 0] {
                    withAnimation(.spring(duration: 0.08)) { shake = x }
                    try? await Task.sleep(nanoseconds: 70_000_000)
                }
            }
            focused = true
            try? await Task.sleep(nanoseconds: 1_600_000_000)
            failed = false
        }
    }
}

/// Cerclage en vague autour de la photo : chaque touche le relance, il s'aplatit en deux secondes. La hauteur est toujours la
/// même : elle ne dit rien du mot de passe. Rien ne tourne une fois la vague retombée.
private struct WaveRing: View {
    let pulse: Int
    /// Vérification en cours : la vague tient jusqu'au résultat.
    let hold: Bool
    let tint: [Color]
    @State private var from = 0.0
    @State private var start = Date.distantPast
    @State private var moving = false

    private func level(_ now: Date) -> Double {
        let t = max(0, now.timeIntervalSince(start)) / Motion.pace
        if t < 0.12 { return from + (1 - from) * t / 0.12 }
        return hold ? 1 : exp(-(t - 0.12) / 0.75)
    }

    var body: some View {
        TimelineView(.animation(paused: !moving)) { timeline in
            let height = moving ? 4.2 * level(timeline.date) : 0
            let phase = timeline.date.timeIntervalSinceReferenceDate.truncatingRemainder(dividingBy: 2 * .pi) * 5
            Canvas { context, size in
                let gradient = GraphicsContext.Shading.linearGradient(Gradient(colors: tint), startPoint: CGPoint(x: size.width * 0.27, y: size.height * 0.27),
                                                                      endPoint: CGPoint(x: size.width * 0.73, y: size.height * 0.73))
                context.translateBy(x: size.width / 2, y: size.height / 2)
                var behind = context
                behind.opacity = 0.4
                behind.stroke(Self.wave(height, .pi - phase), with: gradient, style: StrokeStyle(lineWidth: 2, lineJoin: .round))
                context.stroke(Self.wave(height, phase), with: gradient, style: StrokeStyle(lineWidth: 3.5, lineJoin: .round))
            }
        }
        .frame(width: 132, height: 132)
        .allowsHitTesting(false)
        .accessibilityHidden(true)
        .onChange(of: pulse) { _, _ in push() }
        .onChange(of: hold) { _, _ in push() }
        .task(id: start) {
            guard moving else { return }
            while true {
                try? await Task.sleep(nanoseconds: 4_000_000_000)
                if Task.isCancelled { return }
                if !hold { moving = false; return }
            }
        }
    }

    private func push() {
        guard !Motion.reduced else { return }
        let now = Date()
        from = moving ? level(now) : 0
        start = now
        moving = true
    }

    /// Contour d'un carré arrondi (demi-côté 57, rayon 30) : 240 points avec leur normale.
    nonisolated private static let outline: [(point: CGPoint, normal: CGVector)] = {
        let half = 57.0, radius = 30.0, flat = half - radius, arc = radius * .pi / 2, side = 2 * flat + arc
        return (0..<240).map { i in
            var d = Double(i) / 240 * 4 * side
            let quarter = (d / side).rounded(.down)
            d -= quarter * side
            var x = -flat + d, y = -half, angle = -Double.pi / 2
            if d >= 2 * flat {
                angle += (d - 2 * flat) / radius
                x = flat + radius * cos(angle); y = -flat + radius * sin(angle)
            }
            let turn = quarter * .pi / 2
            return (CGPoint(x: x * cos(turn) - y * sin(turn), y: x * sin(turn) + y * cos(turn)), CGVector(dx: cos(angle + turn), dy: sin(angle + turn)))
        }
    }()

    nonisolated private static func wave(_ height: Double, _ phase: Double) -> Path {
        Path { p in
            for (i, o) in outline.enumerated() {
                let h = height * sin(12 * Double(i) / 240 * 2 * .pi + phase)
                let at = CGPoint(x: o.point.x + o.normal.dx * h, y: o.point.y + o.normal.dy * h)
                if i == 0 { p.move(to: at) } else { p.addLine(to: at) }
            }
            p.closeSubpath()
        }
    }
}
