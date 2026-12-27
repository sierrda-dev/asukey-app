import CoffreKit
import SwiftUI
import UIKit

/// Écran de verrouillage épuré, comme sous Windows et sur Mac : Suki dort derrière la photo du profil (ou le logo). Pendant
/// Face ID, elle ouvre un œil puis regarde vers le haut, et rien ne double la demande d'iOS ; le bouton et le mot de passe ne
/// viennent qu'en cas d'échec. Jamais le nom. Chaque touche lance une vague autour de la photo, qui retombe
/// d'elle-même. Coffre ouvert : Suki se réveille, puis se pose dans la pilule de l'accueil (`AppModel.waking`).
struct LockView: View {
    @EnvironmentObject var model: AppModel
    @AppStorage(Suki.key) private var suki = Suki.always
    @State private var password = ""
    @State private var secretKey = ""
    @State private var busy = false
    @State private var failed = false
    @State private var message: String?
    @State private var shake: CGFloat = 0
    @State private var pose = Pose.asleep
    @State private var pulse = 0
    @State private var confirmForget = false
    @State private var recovering = false
    @State private var needsSecretKey = false
    /// Face ID a été proposé, ou n'a pas à l'être : le mot de passe peut s'afficher.
    @State private var ready = false
    @FocusState private var focused: Bool

    /// Où en est Suki ; `lift` : hauteur de son centre par rapport à celui de la photo.
    private enum Pose {
        case asleep, peeking, watching, drowsy, surprised, happy, home

        var mood: Mood {
            switch self {
            case .asleep: return .asleep
            case .peeking: return .peeking
            case .watching: return LockView.touch ? .focused : .lookingUp
            case .drowsy: return .drowsy
            case .surprised: return .surprised
            case .happy: return .happy
            case .home: return .calm
            }
        }
        var up: Bool { self == .surprised || self == .happy || self == .home }
        var lift: CGFloat { up ? -65 : self == .asleep ? -48 : self == .watching ? -59 : -52 }
        var tilt: Double { up || self == .watching ? 0 : self == .asleep ? -4 : self == .peeking ? -1 : -2 }
        /// Endormie, ses yeux restent au-dessus de la photo.
        var face: CGFloat { self == .home ? 0 : up ? -2 : self == .watching ? (LockView.touch ? -14 : -9) : -19 }
    }

    /// Touch ID (iPhone Duo, certains iPad) : rien à regarder en haut de l'écran, Suki suit le doigt des yeux.
    fileprivate static let touch = Keychain.biometrySymbol == "touchid"

    /// Côté de la photo ; Suki dépasse autour (`Suki.large`).
    private static let side: CGFloat = 80
    private static var spring: Animation? { Motion.reduced ? nil : .spring(response: 0.42, dampingFraction: 0.62) }

    private var photo: UIImage? { Avatar.image(model.lockPhoto) }
    private var gliding: Bool { model.waking == .gliding }
    /// Pendant Face ID et le réveil, seulement Suki et la photo.
    private var bare: Bool { !ready || model.scanning || model.waking != nil }

    var body: some View {
        FoldAware { GeometryReader { geo in
            let short = geo.size.height < 380   // iPhone Duo fermé, clavier ouvert
            ScrollView {
                VStack(spacing: 0) {
                    Spacer(minLength: short ? 0 : 16)
                    portrait
                    Group {
                        VStack(spacing: 5) {
                            Text(pose.up ? "asukey déverrouillé" : "asukey est verrouillé").font(.title2.weight(.semibold))
                            Text("Déverrouille pour accéder à tes éléments").foregroundStyle(Theme.quiet).opacity(bare ? 0 : 1).accessibilityHidden(bare)
                        }
                        .multilineTextAlignment(.center)
                        .padding(.top, 10)
                        panel.padding(.top, short ? 14 : 34).opacity(bare ? 0 : 1).accessibilityHidden(bare)
                    }
                    .opacity(gliding ? 0 : 1)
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
        .background(Theme.page.opacity(gliding ? 0 : 1).ignoresSafeArea())
        .allowsHitTesting(!gliding)
        .confirmationDialog("Ouvrir un autre coffre ?", isPresented: $confirmForget, titleVisibility: .visible) {
            Button("Choisir un autre fichier", role: .destructive) { model.forgetVault() }
        } message: {
            Text("asukey oublie ce coffre sur cet appareil (le fichier n'est pas supprimé) et te propose d'en choisir un autre.")
        }
        .task {
            needsSecretKey = model.needsSecretKey()
            guard model.phase == .locked else { return }
            let scan = model.canUseBiometry
            if scan && !model.lockedByHand { await model.unlockWithBiometry() }
            withAnimation(Motion.pop) { ready = true }
            if !scan { focused = true }
        }
        .task(id: model.scanning) { await watch() }
        .task(id: model.waking) { await wake() }
        #if CAPTURES
        .onReceive(NotificationCenter.default.publisher(for: Captures.typing)) { _ in password += "•" }
        #endif
        .onChange(of: password) { _, value in
            if !value.isEmpty { pulse += 1; if pose == .peeking { withAnimation(Self.spring) { pose = .asleep } } }
        }
    }

    // MARK: Photo ou logo, Suki endormie derrière, vague pendant la saisie

    private var portrait: some View {
        ZStack {
            if suki != Suki.never { sleeper }
            Group {
                RoundedRectangle(cornerRadius: Theme.tileRadius(Self.side) + 5, style: .continuous).fill(Theme.page).frame(width: Self.side + 10, height: Self.side + 10)
                WaveRing(pulse: pulse, hold: busy, tint: failed ? [Theme.hex("#C42B1C"), Theme.hex("#E0604F")] : [Theme.blue, Theme.idFill])
                    .opacity(model.waking == nil && (busy || failed || !password.isEmpty) ? 1 : 0)
                    .scaleEffect(Self.side / 96 * (pose.up ? 1.3 : 1))   // la vague est tracée pour une photo de 96
                    .animation(Motion.reduced ? nil : .easeOut(duration: 0.3), value: password.isEmpty)
                if let photo {
                    Image(uiImage: photo).resizable().scaledToFill().frame(width: Self.side, height: Self.side)
                        .clipShape(RoundedRectangle(cornerRadius: Theme.tileRadius(Self.side), style: .continuous))
                        .accessibilityLabel("Photo du profil")
                } else {
                    LogoMark(size: Self.side)
                }
            }
            .opacity(gliding ? 0 : 1)
        }
        .offset(y: suki == Suki.never ? 0 : 28)
        .frame(width: 170, height: suki == Suki.never ? 120 : 170)
    }

    /// Suki, posée derrière la photo. En partant, elle rapetisse jusqu'à son visage sur l'accueil, noire comme elle.
    /// Sans pilule à l'écran (coffre vide, autre onglet), elle s'efface.
    private var sleeper: some View {
        let size = Suki.large, landing = gliding ? model.sukiLanding : nil
        let scale = gliding ? Suki.cardFace / Suki.largeFace : 1
        return GeometryReader { g in
            let here = g.frame(in: .global)
            let away = landing.map { CGSize(width: $0.midX - here.midX, height: $0.midY - here.midY) } ?? CGSize(width: 0, height: pose.lift)
            SukiFace(mood: pose.mood, width: Suki.largeFace)
                .offset(y: pose.face)
                .frame(width: size.width, height: size.height)
                .background(Capsule().fill(Theme.pillFill))
                .rotationEffect(.degrees(pose.tilt))
                .scaleEffect(scale)
                .opacity(gliding && landing == nil ? 0 : 1)
                .offset(gliding ? away : CGSize(width: 0, height: pose.lift))
        }
        .frame(width: size.width, height: size.height)
        .accessibilityHidden(true)
    }

    /// Pendant Face ID : un œil, puis les deux vers le haut de l'écran, où iOS montre le scan. Refusé, elle se rendort.
    private func watch() async {
        guard model.phase == .locked, model.waking == nil else { return }
        if model.scanning {
            withAnimation(Self.spring) { pose = .peeking }
            await Motion.wait(0.25)
            guard !Task.isCancelled, model.scanning else { return }
            withAnimation(Self.spring) { pose = .watching }
        } else if pose == .peeking || pose == .watching {
            withAnimation(Self.spring) { pose = .asleep }
        }
    }

    /// Le réveil : les yeux à moitié, puis grands ouverts, un sourire, et son visage de tous les jours en arrivant à sa place.
    private func wake() async {
        func then(_ seconds: Double, _ next: Pose, _ animation: Animation?) async {
            await Motion.wait(seconds)
            guard !Task.isCancelled else { return }
            withAnimation(animation) { pose = next }
        }
        switch model.waking {
        case .rising:
            focused = false
            withAnimation(Self.spring) { pose = .drowsy }
            await then(0.17, .surprised, Self.spring)
            await then(0.39, .happy, Self.spring)
        case .gliding: await then(0.25, .home, .easeOut(duration: 0.3))
        case nil: if model.phase == .locked { pose = .asleep }
        }
    }

    // MARK: Face ID et mot de passe

    private var menu: some View {
        Menu {
            Button("Ouvrir un autre coffre…", systemImage: "folder") { confirmForget = true }
        } label: {
            Image(systemName: "ellipsis").font(.body.weight(.medium)).foregroundStyle(Theme.quiet).frame(width: 44, height: 44).contentShape(Rectangle())
        }
        .padding(.trailing, 12).padding(.top, 4)
        .accessibilityLabel("Plus d'options")
    }

    private var panel: some View {
        VStack(spacing: 14) {
            if model.canUseBiometry {
                Button { Task { await model.unlockWithBiometry() } } label: {
                    Label("Déverrouiller avec \(Keychain.biometryName)", systemImage: Keychain.biometrySymbol)
                }
                .buttonStyle(AnswerButton(main: true))
                HStack { line; Text("ou").font(.footnote).foregroundStyle(Theme.quiet); line }.accessibilityHidden(true)
            }
            HStack(spacing: 0) {
                SecureField("Mot de passe maître", text: $password)
                    .textContentType(.password)
                    .submitLabel(.go)
                    .focused($focused)
                    .onSubmit { Task { await unlock() } }
                Button { Task { await unlock() } } label: {
                    if busy { ProgressView() } else { Image(systemName: "arrow.right").font(.body.weight(.semibold)) }
                }
                .frame(width: 44, height: 44)
                .foregroundStyle(password.isEmpty ? Theme.quiet : Theme.accent)
                .disabled(password.isEmpty)
                .padding(.trailing, -12)
                .accessibilityLabel("Déverrouiller")
            }
            .modifier(PillField(on: focused, failed: failed))
            .offset(x: shake)
            if needsSecretKey {
                TextField("Clé secrète, depuis ton kit d'urgence", text: $secretKey)
                    .font(.system(.body, design: .monospaced))
                    .textInputAutocapitalization(.characters)
                    .autocorrectionDisabled()
                    .modifier(PillField())
            }
            if let message {
                Text(message).font(.callout).foregroundStyle(Theme.alert).multilineTextAlignment(.center)
                    .opacity(model.waking == nil ? 1 : 0)   // ouvert ensuite par Face ID : l'erreur n'a plus lieu d'être
            }
            Button { recovering = true } label: { Text("Mot de passe oublié ?").foregroundStyle(Theme.accent).frame(minHeight: 44).contentShape(Rectangle()) }
                .buttonStyle(.plain)
        }
        .disabled(busy || bare)
    }

    private var line: some View { Rectangle().fill(Theme.hairline).frame(height: 1) }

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
            withAnimation(Self.spring) { pose = .peeking }
            if !Motion.reduced {
                for x in [10.0, -8, 6, -4, 0] {
                    withAnimation(.spring(duration: 0.08)) { shake = x }
                    try? await Task.sleep(nanoseconds: 70_000_000)
                }
            }
            focused = true
            try? await Task.sleep(nanoseconds: 1_600_000_000)
            failed = false
            if pose == .peeking { withAnimation(Self.spring) { pose = .asleep } }   // elle se rendort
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
