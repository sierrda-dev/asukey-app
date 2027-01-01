import AppKit
import CoffreKit
import SwiftUI

/// Écran de verrouillage épuré, comme la version Windows : Suki dort derrière la photo du profil (ou le logo) ; Touch ID en
/// bouton principal, champ du mot de passe ; jamais le nom. Chaque touche lance une vague autour de la photo, qui retombe
/// d'elle-même. Coffre ouvert : Suki se réveille, puis glisse à sa place en bas à droite (`AppModel.waking`).
struct LockView: View {
    @EnvironmentObject var model: AppModel
    @SukiMode private var suki
    @State private var password = ""
    @State private var secretKey = ""
    @State private var busy = false
    @State private var failed = false
    @State private var message: String?
    @State private var shake: CGFloat = 0
    @State private var pose = Pose.asleep
    @State private var pulse = 0
    @State private var window = CGSize.zero
    /// Touch ID a été proposé, ou n'a pas à l'être : le mot de passe peut s'afficher.
    @State private var ready = false
    /// Touch ID s'est déjà lancé de lui-même depuis ce verrouillage.
    @State private var offered = false
    @State private var left = false
    @State private var capsLock = NSEvent.modifierFlags.contains(.capsLock)
    @State private var capsMonitor: Any?
    @State private var recovering = false
    @FocusState private var focused: Bool

    /// Où en est Suki ; `lift` : hauteur de son centre par rapport à celui de la photo.
    private enum Pose {
        case asleep, peeking, watching, drowsy, surprised, happy, home

        var mood: Mood {
            switch self {
            case .asleep: return .asleep
            case .peeking: return .peeking
            case .watching: return .lookingUp
            case .drowsy: return .drowsy
            case .surprised: return .surprised
            case .happy: return .happy
            case .home: return .calm
            }
        }
        var up: Bool { self == .surprised || self == .happy || self == .home }
        var lift: CGFloat { up ? -79 : self == .asleep ? -57 : self == .watching ? -72 : -62 }
        var tilt: Double { up || self == .watching ? 0 : self == .asleep ? -4 : self == .peeking ? -1 : -2 }
        /// Endormie, ses yeux restent au-dessus de la photo.
        var face: CGFloat { self == .home ? 0 : up ? -3 : self == .watching ? -11 : -25 }
    }

    @MainActor private static var spring: Animation? { Motion.reduced ? nil : .spring(response: 0.42, dampingFraction: 0.62) }

    private var photo: NSImage? { model.lockShowPhoto ? Avatar.image(model.lockPhoto) : nil }
    private var gliding: Bool { model.waking == .gliding }
    /// Pendant Touch ID et le réveil, seulement Suki et la photo.
    private var bare: Bool { !ready || model.scanning || model.waking != nil }

    /// Suki, posée derrière la photo. En partant, elle rapetisse jusqu'à la taille et la place de SukiDock.
    private var sleeper: some View {
        let size = Suki.large
        return GeometryReader { g in
            let here = g.frame(in: .named("lock"))
            let dock = CGSize(width: window.width - 24 - 44 - here.midX, height: window.height - Theme.dockBottom - Theme.dockHeight / 2 - here.midY)
            SukiFace(mood: pose.mood, width: Suki.largeFace)
                .offset(y: pose.face)
                .frame(width: size.width, height: size.height)
                .background(Capsule().fill(Theme.pillFill))
                .rotationEffect(.degrees(pose.tilt))
                .scaleEffect(x: gliding ? 88 / size.width : 1, y: gliding ? Theme.dockHeight / size.height : 1)
                .offset(gliding ? dock : CGSize(width: 0, height: pose.lift))
        }
        .frame(width: size.width, height: size.height)
        .accessibilityHidden(true)
    }

    private var portrait: some View {
        ZStack {
            if suki != Suki.never { sleeper }
            Group {
                let corner: CGFloat = photo == nil ? 96 * 14 / 64 : 48
                RoundedRectangle(cornerRadius: corner + 5, style: photo == nil ? .continuous : .circular).fill(Theme.page).frame(width: 106, height: 106)
                WaveRing(pulse: pulse, hold: busy, tint: failed ? [Theme.hex("#C42B1C"), Theme.hex("#E0604F")] : [Theme.hex("#2A8BFF"), Theme.idFill], circle: photo != nil)
                    .opacity(model.waking == nil && (busy || failed || !password.isEmpty) ? 1 : 0)
                    .scaleEffect(pose.up ? 1.3 : 1)
                    .animation(Motion.reduced ? nil : .easeOut(duration: 0.3), value: password.isEmpty)
                if let photo {
                    Image(nsImage: photo).resizable().scaledToFill().frame(width: 96, height: 96)
                        .clipShape(Circle())
                        .accessibilityLabel(L("Photo du profil"))
                } else {
                    LogoTile(size: 96).accessibilityLabel("asukey")
                }
            }
            .opacity(gliding ? 0 : 1)
        }
        .offset(y: suki == Suki.never ? 0 : 34)
        .frame(width: 200, height: suki == Suki.never ? 120 : 204)
    }

    var body: some View {
        VStack(spacing: 16) {
            portrait
            Group {
            VStack(spacing: 4) {
                Text(pose.up ? L("asukey déverrouillé") : L("asukey est verrouillé")).font(.title2.weight(.semibold))
                Text(L("Déverrouille pour accéder à tes éléments")).foregroundStyle(.secondary).opacity(bare ? 0 : 1).accessibilityHidden(bare)
            }
            .padding(.bottom, 6)

            VStack(spacing: 10) {
                if model.canUseTouchID {
                    Button { Task { await touch() } } label: {
                        Label(L("Déverrouiller avec Touch ID"), systemImage: "touchid")
                    }
                    .buttonStyle(PillButton(height: 42))
                    HStack { line; Text(L("ou")).font(.caption).foregroundStyle(.secondary); line }
                }
                HStack(spacing: 0) {
                    SecureField(L("Mot de passe maître"), text: $password)
                        .textFieldStyle(.plain).withoutFocusRing().padding(.leading, 18).padding(.trailing, 12)
                        .focused($focused)
                        .onSubmit { Task { if password.isEmpty && model.canUseTouchID { await touch() } else { await unlock() } } }
                    Divider().frame(height: 22)
                    Button { Task { await unlock() } } label: {
                        Group {
                            if busy { ProgressView().controlSize(.small) } else { Image(systemName: "arrow.right").fontWeight(.semibold) }
                        }
                        .frame(width: 48, height: 42).contentShape(Rectangle())
                    }
                    .buttonStyle(.plain).foregroundStyle(Theme.link).accessibilityLabel(L("Déverrouiller"))
                    .disabled(busy || password.isEmpty)
                    .help(L("Déverrouiller (Entrée)"))
                }
                .frame(height: 42)
                .background(Capsule().fill(Color(nsColor: .textBackgroundColor)))
                .overlay(Capsule().strokeBorder(failed ? Theme.alert : Color.primary.opacity(focused ? 0.9 : 0.25), lineWidth: focused || failed ? 1.5 : 1))
                .offset(x: shake)

                if model.needsSecretKey() {
                    TextField(L("Clé secrète (C7-…), depuis ton kit d'urgence"), text: $secretKey)
                        .modifier(PillField(height: 42)).font(.system(.body, design: .monospaced))
                }
                // L'erreur ou Verr. Maj, juste sous le champ : elle pousse le lien vers le bas, le bloc ne bouge pas (hauteur fixe).
                VStack(spacing: 10) {
                    Group {
                        if let message {
                            Text(message).foregroundStyle(Theme.alert)
                        } else if capsLock && focused {
                            Text(L("Verr. Maj est activée")).foregroundStyle(Theme.warn)
                        }
                    }
                    .font(.callout).multilineTextAlignment(.center).lineLimit(2)
                    Button(L("Mot de passe oublié ?")) { recovering = true }
                        .buttonStyle(.plain).foregroundStyle(Theme.link)
                }
                .fixedSize(horizontal: false, vertical: true)
                .frame(height: 18, alignment: .top)
                .padding(.top, 2)
            }
            .frame(width: 320)
            .disabled(busy || bare)
            .opacity(bare ? 0 : 1).accessibilityHidden(bare)
            }
            .opacity(gliding ? 0 : 1)
        }
        .padding(40)
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .background(Theme.page.opacity(gliding ? 0 : 1).ignoresSafeArea())
        .background(GeometryReader { g in Color.clear.onAppear { window = g.size }.onChange(of: g.size) { window = $0 } })
        .coordinateSpace(name: "lock")
        .toolbarBackground(.hidden, for: .windowToolbar)
        .navigationTitle("")
        .overlay(alignment: .bottom) {
            Text(model.autoLockMinutes > 0 ? L("Verrouillé automatiquement après \(model.autoLockMinutes) min d'inactivité · ⌘Q pour quitter") : L("⌘Q pour quitter"))
                .font(.caption).foregroundStyle(.secondary).padding(.bottom, 14).opacity(gliding ? 0 : 1)
        }
        // Dans la barre d'outils : la fenêtre en a une partout, ses trois boutons ne sautent plus à l'ouverture du coffre.
        // Pendant le départ de Suki, celle du coffre est déjà là.
        .toolbar {
            if !gliding {
                // Pousse le menu à droite : sans titre ni autre élément, la barre d'outils le collerait aux boutons de la fenêtre.
                if #available(macOS 26, *) { ToolbarSpacer(.flexible) } else { ToolbarItem { Spacer() } }
                ToolbarItem(placement: .primaryAction) {
                    Menu {
                        Button(L("Mot de passe oublié…"), systemImage: "key") { recovering = true }.disabled(busy)
                        Button(L("Ouvrir un autre coffre…"), systemImage: "folder") { model.forgetVault() }
                        Button(L("Rechercher une mise à jour…"), systemImage: "arrow.down.circle") { Task { await model.checkForUpdates(manual: true) } }
                    } label: { Image(systemName: "ellipsis").font(.system(size: 14, weight: .medium)) }
                    .menuStyle(.borderlessButton).tint(.secondary).menuIndicator(.hidden).fixedSize().padding(.trailing, 6)
                    .accessibilityLabel(L("Menu"))
                    .opacity(bare ? 0 : 1).disabled(bare)
                }
                .plain()
            }
        }
        .allowsHitTesting(!gliding)
        .sheet(isPresented: $recovering, onDismiss: { if model.phase == .locked { show() } }) {
            RecoverySheet(secretKey: secretKey).environmentObject(model).modifier(AccentTint())
        }
        .onAppear {
            capsLock = NSEvent.modifierFlags.contains(.capsLock)
            guard capsMonitor == nil else { return }
            capsMonitor = NSEvent.addLocalMonitorForEvents(matching: .flagsChanged) { event in
                capsLock = event.modifierFlags.contains(.capsLock)
                return event
            }
        }
        .onDisappear {
            if let capsMonitor { NSEvent.removeMonitor(capsMonitor) }
            capsMonitor = nil
        }
        .onChange(of: focused) { _ in capsLock = NSEvent.modifierFlags.contains(.capsLock) }
        .onChange(of: password) { if !$0.isEmpty { pulse += 1; if pose == .peeking { pose = .asleep } } }
        .task(id: model.waking) { await wake() }
        .task(id: model.scanning) { await watch() }
        .task {
            left = !NSApp.isActive
            // Coffre qu'on vient de verrouiller : Touch ID attend Entrée, son bouton, ou un retour dans asukey.
            if model.canUseTouchID && !model.justLocked { await touch() } else { show() }
        }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didResignActiveNotification)) { _ in left = true }
        .onReceive(NotificationCenter.default.publisher(for: NSApplication.didBecomeActiveNotification)) { _ in
            capsLock = NSEvent.modifierFlags.contains(.capsLock)
            if left { returned() }
        }
        .onReceive(NSWorkspace.shared.notificationCenter.publisher(for: NSWorkspace.screensDidWakeNotification)) { _ in if NSApp.isActive { returned() } }
    }

    private var line: some View { Rectangle().fill(Color.secondary.opacity(0.3)).frame(height: 1) }

    /// Le mot de passe s'affiche, curseur dedans. Un champ caché ou désactivé ne prend pas le focus : on le donne juste après.
    private func show() {
        withAnimation(Motion.pop) { ready = true }
        Task { await Motion.wait(0.05); focused = true }
    }

    private func touch() async {
        guard !busy, !model.scanning else { return }
        offered = true
        await model.unlockWithTouchID()
        if model.phase == .locked { show() }
    }

    /// Retour dans asukey après l'avoir quitté verrouillé (ou réveil de l'écran) : Touch ID se lance, une seule fois.
    private func returned() {
        guard !offered, !recovering, model.phase == .locked, model.canUseTouchID, password.isEmpty else { return }
        Task { await touch() }
    }

    /// Pendant Touch ID : elle ouvre un œil, puis les deux. Refusé ou annulé, elle se rendort.
    private func watch() async {
        guard model.phase == .locked, model.waking == nil else { return }
        if model.scanning {
            withAnimation(Self.spring) { pose = .peeking }
            await Motion.wait(0.25)
            guard !Task.isCancelled, model.scanning else { return }
            withAnimation(Self.spring) { pose = .watching }
        } else if pose == .peeking || pose == .watching {
            withAnimation(Self.spring) { pose = .asleep }
            show()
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
            withAnimation(Self.spring) { pose = .drowsy }
            await then(0.17, .surprised, Self.spring)
            await then(0.39, .happy, Self.spring)
        case .gliding: await then(0.25, .home, .easeOut(duration: 0.3))
        case nil: pose = .asleep
        }
    }

    private func unlock() async {
        guard !password.isEmpty, !busy else { return }
        busy = true; failed = false; message = nil
        defer { busy = false }
        do {
            try await model.unlock(password: password, secretKey: secretKey.isEmpty ? nil : secretKey)
            password = ""
        } catch {
            failed = true
            busy = false
            message = (error as? LocalizedError)?.errorDescription ?? error.localizedDescription
            password = ""
            #if CAPTURES
            Captures.lockFailures += 1
            #endif
            show()
            withAnimation(Self.spring) { pose = .peeking }
            if !Motion.reduced {
                withAnimation(.default) { shake = 8 }
                for x in [-8.0, 6, -4, 0] {
                    try? await Task.sleep(nanoseconds: 60_000_000)
                    withAnimation(.default) { shake = x }
                }
            }
            try? await Task.sleep(nanoseconds: 1_600_000_000)
            failed = false
            if pose == .peeking { withAnimation(Self.spring) { pose = .asleep } } // elle se rendort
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
    var circle = false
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
            let outline = circle ? WaveRing.round : WaveRing.outline
            Canvas { context, size in
                let gradient = GraphicsContext.Shading.linearGradient(Gradient(colors: tint), startPoint: CGPoint(x: size.width * 0.27, y: size.height * 0.27),
                                                                      endPoint: CGPoint(x: size.width * 0.73, y: size.height * 0.73))
                context.translateBy(x: size.width / 2, y: size.height / 2)
                var behind = context
                behind.opacity = 0.4
                behind.stroke(Self.wave(outline, height, .pi - phase), with: gradient, style: StrokeStyle(lineWidth: 2, lineJoin: .round))
                context.stroke(Self.wave(outline, height, phase), with: gradient, style: StrokeStyle(lineWidth: 3.5, lineJoin: .round))
            }
        }
        .frame(width: 132, height: 132)
        .allowsHitTesting(false)
        .accessibilityHidden(true)
        .onChange(of: pulse) { _ in push() }
        .onChange(of: hold) { _ in push() }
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

    /// Contour (demi-côté 57) : 240 points avec leur normale. Carré arrondi autour du logo, cercle autour de la photo.
    nonisolated private static let outline = shape(30)
    nonisolated private static let round = shape(57)
    nonisolated private static func shape(_ radius: Double) -> [(point: CGPoint, normal: CGVector)] {
        let half = 57.0, flat = half - radius, arc = radius * .pi / 2, side = 2 * flat + arc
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
    }

    nonisolated private static func wave(_ outline: [(point: CGPoint, normal: CGVector)], _ height: Double, _ phase: Double) -> Path {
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

/// Champ de saisie en capsule, pour les écrans sans formulaire.
struct PillField: ViewModifier {
    var height: CGFloat = 38
    @FocusState private var focused: Bool

    func body(content: Content) -> some View {
        content.textFieldStyle(.plain).withoutFocusRing().focused($focused)
            .padding(.horizontal, 18).frame(height: height)
            .background(Capsule().fill(Color(nsColor: .textBackgroundColor)))
            .overlay(Capsule().strokeBorder(Color.primary.opacity(focused ? 0.9 : 0.25), lineWidth: focused ? 1.5 : 1))
    }
}
