import AppKit
import Carbon.HIToolbox
import Combine
import CoffreKit
import SwiftUI

/// Suki en dehors de la fenêtre d'asukey : son visage dans la barre des menus, sa pilule au-dessus des autres apps et le raccourci
/// qui l'appelle. La pilule prend le clavier sans activer asukey : l'app d'avant le retrouve dès qu'elle se referme.
@MainActor
final class SukiAnywhere: NSObject, ObservableObject, NSWindowDelegate {
    static let shared = SukiAnywhere()

    enum Page: Equatable {
        case welcome, locked, ask
        /// Message après une copie, puis elle s'en va d'elle-même.
        case copied(String)
        case mission
        case done
    }
    enum Field { case old, new }

    /// Changement de mot de passe suivi à côté du site.
    struct Mission {
        let itemId: String
        let proposed: String
        var copied: Field?
    }

    @Published private(set) var page: Page?
    /// Faux une fraction de seconde : la pilule s'agrandit depuis l'icône.
    @Published private(set) var open = false
    @Published var query = "" { didSet { if query != oldValue { pick = 0; notice = nil; settleMouse() } } }
    @Published var pick = 0
    /// Remplace la petite phrase : ce qui n'a pas marché.
    @Published var notice: String?
    /// Mot de passe neuf proposé pendant cette ouverture.
    @Published var password = ""
    @Published private(set) var mission: Mission?
    @Published private(set) var shortcutRefused = false

    private(set) weak var model: AppModel?
    /// Fenêtre du coffre, et de quoi en rouvrir une.
    weak var mainWindow: NSWindow?
    var openWindow: (() -> Void)?

    private(set) var panel: SukiWindow?
    private var status: NSStatusItem?
    private let hotKey = SukiHotKey()
    private var watching: Set<AnyCancellable> = []
    private var visibility: NSKeyValueObservation?
    private var size = CGSize(width: 540, height: 90)
    /// Milieu de l'icône et haut de la zone utile, à l'ouverture.
    private var anchor = CGPoint.zero
    private var bounds = NSRect.zero
    private var placed = NSRect.zero
    private var lostKeyAt = Date.distantPast
    private var leaving: Task<Void, Never>?
    private var mouse = CGPoint.zero
    private var confirming = false

    /// Place gardée autour de la pilule pour son ombre.
    static let margin = NSEdgeInsets(top: 8, left: 32, bottom: 44, right: 32)

    // MARK: Démarrage

    func attach(_ model: AppModel) {
        guard self.model == nil else { return }
        self.model = model
        Task { self.start(model) } // une fois l'app lancée : il lui faut sa barre des menus
    }

    private func start(_ model: AppModel) {
        registerShortcut()
        showStatus()
        model.$phase.dropFirst().sink { [weak self] in self?.phaseChanged($0) }.store(in: &watching)
        model.$items.dropFirst().sink { [weak self] in self?.itemsChanged($0) }.store(in: &watching)
        NotificationCenter.default.publisher(for: UserDefaults.didChangeNotification)
            .receive(on: DispatchQueue.main)
            .sink { [weak self] _ in self?.showStatus() }.store(in: &watching)
    }

    func registerShortcut() { shortcutRefused = !hotKey.register(SukiShortcut.current) }
    func pauseShortcut() { _ = hotKey.register(nil) }

    // MARK: Barre des menus

    private var wantsStatus: Bool { UserDefaults.standard.object(forKey: "menuBarIcon") as? Bool ?? true }

    private func showStatus() {
        guard wantsStatus else {
            visibility = nil
            if let status { NSStatusBar.system.removeStatusItem(status) }
            status = nil
            return
        }
        if status == nil {
            let item = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
            item.autosaveName = "suki"
            item.behavior = .removalAllowed
            item.isVisible = true
            item.button?.target = self
            item.button?.action = #selector(statusClicked)
            item.button?.sendAction(on: [.leftMouseUp, .rightMouseUp])
            // Glissée hors de la barre des menus avec ⌘ : le réglage suit.
            visibility = item.observe(\.isVisible, options: [.new]) { _, change in
                guard change.newValue == false else { return }
                Task { @MainActor in UserDefaults.standard.set(false, forKey: "menuBarIcon") }
            }
            status = item
        }
        drawStatus(model?.phase == .unlocked)
    }

    private var drawn: String?
    private func drawStatus(_ unlocked: Bool) {
        guard let button = status?.button else { drawn = nil; return }
        let look = "\(Suki.present)-\(unlocked)-\(SukiShortcut.current?.label ?? "")"
        guard look != drawn || button.image == nil else { return }
        drawn = look
        button.image = Self.statusImage(unlocked: unlocked)
        let name = Suki.present ? "Suki" : "asukey"
        button.toolTip = SukiShortcut.current.map { "\(name) (\($0.label))" } ?? name
        button.setAccessibilityLabel(unlocked ? L("\(name), coffre ouvert") : L("\(name), coffre verrouillé"))
    }

    /// Sa pilule et son visage en réserve : macOS la peint en noir ou en blanc selon la barre des menus.
    static func statusImage(unlocked: Bool) -> NSImage {
        guard Suki.present else {
            let lock = NSImage(systemSymbolName: unlocked ? "lock.open.fill" : "lock.fill", accessibilityDescription: nil) ?? NSImage()
            lock.isTemplate = true
            return lock
        }
        let size = NSSize(width: 28, height: 16)
        let image = NSImage(size: size, flipped: true) { rect in
            guard let context = NSGraphicsContext.current?.cgContext else { return false }
            context.addPath(CGPath(roundedRect: rect, cornerWidth: rect.height / 2, cornerHeight: rect.height / 2, transform: nil))
            context.fillPath()
            context.setBlendMode(.clear)
            context.setLineCap(.round)
            context.scaleBy(x: size.width / 96, y: size.width / 96)
            for stroke in (unlocked ? Mood.calm : .asleep).strokes {
                context.setLineWidth(stroke.width * 1.15) // un peu plus épais : elle est toute petite
                context.addPath(stroke.path.cgPath)
                context.strokePath()
            }
            return true
        }
        image.isTemplate = true
        return image
    }

    @objc private func statusClicked() {
        let event = NSApp.currentEvent
        if event?.type == .rightMouseUp || event?.modifierFlags.contains(.control) == true { statusMenu(); return }
        // Le clic sur l'icône vient de la refermer : il ne la rouvre pas.
        if page == nil && Date().timeIntervalSince(lostKeyAt) < 0.3 { return }
        page == nil ? call(fromIcon: true) : close()
    }

    private func statusMenu() {
        let menu = NSMenu()
        func add(_ title: String, _ action: Selector, enabled: Bool = true) {
            let item = NSMenuItem(title: title, action: enabled ? action : nil, keyEquivalent: "")
            item.target = self
            menu.addItem(item)
        }
        add(L("Ouvrir asukey"), #selector(menuOpen))
        add(L("Réglages…"), #selector(menuSettings))
        add(L("Verrouiller"), #selector(menuLock), enabled: model?.phase == .unlocked)
        menu.addItem(.separator())
        add(L("Quitter asukey"), #selector(menuQuit))
        status?.menu = menu
        status?.button?.performClick(nil)
        status?.menu = nil
    }

    @objc private func menuOpen() { close(); showMain() }
    @objc private func menuSettings() {
        close()
        NSApp.activate(ignoringOtherApps: true)
        if ProfileFooter.opener == nil { showMain() }
        DispatchQueue.main.async { ProfileFooter.openSettings() }
    }
    @objc private func menuLock() { model?.lock() }
    @objc private func menuQuit() { NSApp.terminate(nil) }

    // MARK: Fenêtre du coffre

    /// Ramène la fenêtre du coffre devant, ou en rouvre une si elle a été fermée.
    func showMain() {
        NSApp.activate(ignoringOtherApps: true)
        if let mainWindow, mainWindow.isVisible || mainWindow.isMiniaturized {
            mainWindow.deminiaturize(nil)
            mainWindow.makeKeyAndOrderFront(nil)
        } else if let openWindow { openWindow() }
        else { NSWorkspace.shared.openApplication(at: Bundle.main.bundleURL, configuration: NSWorkspace.OpenConfiguration()) }
    }

    // MARK: Appeler, refermer

    func hotKeyPressed() {
        if page == .mission, let panel, !panel.isKeyWindow { show(.mission, keyed: true); return } // le clavier passe au changement en cours
        page == nil ? call() : close()
    }

    func call(fromIcon: Bool = false) {
        guard let model else { return }
        aim(fromIcon: fromIcon)
        password = ""
        notice = nil
        switch model.phase {
        case .welcome: show(.welcome, keyed: true)
        case .locked: show(.locked, keyed: true)
        case .unlocked: ask()
        }
    }

    /// Demande venue de Spotlight, Raccourcis ou Siri. Coffre verrouillé : elle attend le réveil, cinq minutes au plus.
    private var wanted: (text: String, until: Date)?

    func call(asking text: String) {
        wanted = (text, Date().addingTimeInterval(300))
        call()
    }

    private func ask() {
        let text = wanted.flatMap { $0.until > Date() ? $0.text : nil } ?? ""
        wanted = nil
        query = text; pick = 0; notice = nil
        if password.isEmpty, let model { password = Generator.generate(model.generator) }
        settleMouse()
        show(.ask, keyed: true)
    }

    func close() {
        leaving?.cancel()
        page = nil
        open = false
        mission = nil
        query = ""; password = ""; notice = nil // rien n'en reste une fois refermée
        panel?.orderOut(nil)
    }

    private func show(_ next: Page, keyed: Bool) {
        leaving?.cancel()
        let window = panel ?? makePanel()
        let fresh = !window.isVisible
        page = next
        window.takesKey = keyed
        if !keyed && window.isKeyWindow { window.orderOut(nil) } // rend le clavier à l'app d'avant
        if fresh { open = false; placed = .zero }
        place()
        if keyed { window.makeKeyAndOrderFront(nil) } else { window.orderFrontRegardless() }
        DispatchQueue.main.async { withAnimation(Motion.pop) { self.open = true } }
    }

    private func makePanel() -> SukiWindow {
        let window = SukiWindow(contentRect: NSRect(origin: .zero, size: size), styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: true)
        window.level = .statusBar
        window.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
        window.isFloatingPanel = true
        window.hidesOnDeactivate = false
        window.isReleasedWhenClosed = false
        window.isMovableByWindowBackground = true
        window.isOpaque = false
        window.backgroundColor = .clear
        window.hasShadow = false // dessinée autour de la pilule
        window.animationBehavior = .none
        window.title = Suki.present ? "Suki" : "asukey"
        window.delegate = self
        window.pressed = { [weak self] in self?.key($0) ?? false }
        if let model {
            let host = SukiHost(rootView: AnyView(SukiAnywhereView(suki: self).environmentObject(model).modifier(AccentTint())))
            host.sizingOptions = []
            window.contentView = host
        }
        panel = window
        CapturePrivacy.apply()
        return window
    }

    func windowDidResignKey(_ notification: Notification) {
        guard model?.scanning != true else { return } // la feuille de Touch ID
        guard page == .ask || page == .locked || page == .welcome || page == .done else { return }
        lostKeyAt = Date()
        close()
    }

    // MARK: Place à l'écran

    private func aim(fromIcon: Bool) {
        let point = NSEvent.mouseLocation
        let icon = status?.button?.window?.frame
        let screen = (fromIcon ? NSScreen.screens.first { NSMouseInRect(point, $0.frame, false) } : nil) ?? NSScreen.main ?? NSScreen.screens.first
        guard let screen else { return }
        bounds = screen.visibleFrame
        let near = icon.flatMap { screen.frame.intersects($0) ? $0.midX : nil }
        anchor = CGPoint(x: near ?? (fromIcon ? point.x : bounds.maxX), y: bounds.maxY)
    }

    /// Taille mesurée de la pilule.
    func measured(_ now: CGSize) {
        guard now.width > 1, now.height > 1, now != size else { return }
        size = now
        DispatchQueue.main.async { if self.page != nil { self.place() } }
    }

    /// Sous l'icône, sans sortir de l'écran ; là où la personne l'a posée si elle l'a déplacée.
    private func place() {
        guard let panel else { return }
        let m = Self.margin
        let whole = CGSize(width: size.width + m.left + m.right, height: size.height + m.top + m.bottom)
        let frame: NSRect
        if placed != .zero && panel.frame.origin != placed.origin {
            frame = NSRect(x: panel.frame.maxX - whole.width, y: panel.frame.maxY - whole.height, width: whole.width, height: whole.height)
            panel.setFrame(frame, display: true)
            return
        }
        let x = min(max(anchor.x - size.width / 2, bounds.minX + 10), bounds.maxX - 10 - size.width)
        frame = NSRect(x: (x - m.left).rounded(), y: (anchor.y - 8 + m.top - whole.height).rounded(), width: whole.width, height: whole.height)
        panel.setFrame(frame, display: true)
        placed = panel.frame
    }

    // MARK: Souris

    /// Une ligne qui arrive sous une souris immobile n'est pas choisie : seule une souris qui bouge choisit.
    private func settleMouse() { mouse = NSEvent.mouseLocation }

    func hover(_ row: Int) {
        guard NSEvent.mouseLocation != mouse else { return }
        settleMouse()
        pick = row
    }

    // MARK: Clavier

    private func key(_ event: NSEvent) -> Bool {
        // Une saisie en cours de composition (accents, japonais…) garde ses touches.
        if (panel?.firstResponder as? NSTextView)?.hasMarkedText() == true { return false }
        let flags = event.modifierFlags.intersection([.command, .option, .control, .shift])
        let code = Int(event.keyCode), enter = code == kVK_Return || code == kVK_ANSI_KeypadEnter
        if code == kVK_Escape { close(); return true }
        // ⌘W et ⌘Q la referment, elle : jamais asukey sans le vouloir.
        if flags == .command, let letter = event.charactersIgnoringModifiers?.lowercased(), letter == "w" || letter == "q" { close(); return true }
        switch page {
        case .welcome where enter: close(); showMain(); return true
        case .locked where enter: wake(); return true
        case .done where enter: close(); return true
        case .ask:
            let rows = answer.rows
            if code == kVK_DownArrow, flags.isEmpty { move(1, rows.count); return true }
            if code == kVK_UpArrow, flags.isEmpty { move(-1, rows.count); return true }
            guard rows.indices.contains(pick) else { return enter }
            let row = rows[pick]
            if enter, flags.isEmpty { row.run(); return true }
            guard let item = row.item else { return enter }
            if enter {
                switch flags {
                case .option: copyUser(item)
                case .control: copyCode(item)
                case .command: openItem(item)
                default: return false
                }
                return true
            }
            if flags == .command, event.charactersIgnoringModifiers?.lowercased() == "o" { openSite(item); return true }
            return false
        default: return false
        }
    }

    private func move(_ by: Int, _ count: Int) {
        guard count > 0 else { return }
        notice = nil
        settleMouse()
        pick = (min(pick, count - 1) + by + count) % count
    }

    // MARK: Verrouillage

    private func phaseChanged(_ phase: AppModel.Phase) {
        drawStatus(phase == .unlocked)
        guard phase != .unlocked else {
            // Ouvert avec le mot de passe maître, dans la fenêtre : la demande en attente reprend ici.
            if let wanted, wanted.until > Date(), page == nil { DispatchQueue.main.async { if self.page == nil { self.call() } } }
            return
        }
        // La demande, la mission et le mot de passe proposé partent avec le coffre.
        let wasAsking = page == .ask && panel?.isKeyWindow == true
        mission = nil; query = ""; password = ""; notice = nil
        switch page {
        case .ask, .mission, .done:
            if phase == .locked && wasAsking { page = .locked } else { close() }
        default: break
        }
    }

    /// Touch ID, ou la fenêtre d'asukey pour le mot de passe maître.
    func wake() {
        guard let model, page == .locked, !model.scanning else { return }
        guard model.canUseTouchID else { close(); showMain(); return }
        notice = nil
        Task {
            await model.unlockWithTouchID()
            guard page == .locked else { return }
            if model.phase == .unlocked { ask(); return }
            if let why = model.error { notice = why; model.error = nil }
            panel?.makeKeyAndOrderFront(nil)
        }
    }

    // MARK: Copier, ouvrir

    /// Copie, le dit les yeux ailleurs, puis s'en va ; le clavier est déjà revenu à l'app d'avant.
    func copy(_ value: String, secret: Bool, what: String) {
        guard let model, !value.isEmpty else { return }
        model.copy(value, secret: secret, what: what, announced: true)
        let text = secret && model.clipboardSeconds > 0 ? L("\(what), effacé dans \(model.clipboardSeconds) s") : what
        query = ""; password = ""
        show(.copied(text), keyed: false)
        say(text)
        leaving = Task {
            try? await Task.sleep(nanoseconds: 2_600_000_000)
            if !Task.isCancelled { close() }
        }
    }

    func copyUser(_ item: Item) {
        let user = item.field("username").isEmpty ? item.field("email") : item.field("username")
        guard !user.isEmpty else { notice = L("Pas de nom d'utilisateur pour « \(item.title) »."); return }
        copy(user, secret: false, what: L("Nom d'utilisateur copié"))
    }

    func copyCode(_ item: Item) {
        let key = SukiAsk.totp(of: item)
        guard !key.isEmpty else { notice = L("Pas de code 2FA pour « \(item.title) »."); return }
        guard let code = try? Totp.code(key).code else { notice = L("La clé 2FA de « \(item.title) » est illisible."); return }
        copy(code, secret: true, what: L("Code copié"))
    }

    func openSite(_ item: Item) {
        guard let url = CoffreMacApp.siteURL(item) else { notice = L("Aucun site pour « \(item.title) »."); return }
        close()
        NSWorkspace.shared.open(url)
    }

    func openItem(_ item: Item) {
        inMain { $0.go(.all); $0.selection = item.id }
    }

    /// La suite se passe dans la fenêtre du coffre.
    func inMain(_ action: @escaping @MainActor (AppModel) -> Void) {
        close()
        showMain()
        DispatchQueue.main.async { if let model = self.model, model.phase == .unlocked { action(model) } }
    }

    // MARK: Changer un mot de passe à côté du site

    /// Depuis la pilule : la page du site s'ouvre, et la pilule reste au-dessus.
    func begin(_ item: Item) {
        guard let model, model.vault?.canEdit(item.vaultId) == true else { return }
        if let why = model.unsaved { notice = L("\(why) Réessaie quand ce sera enregistré."); return }
        mission = Mission(itemId: item.id, proposed: item.pendingPassword ?? Generator.generate(model.generator))
        query = ""; password = ""
        show(.mission, keyed: false)
        model.openChangePassword(item)
    }

    /// Depuis le changement pas à pas de la fenêtre, que le navigateur va recouvrir.
    func accompany(_ item: Item, _ proposed: String) {
        aim(fromIcon: false)
        mission = Mission(itemId: item.id, proposed: proposed)
        show(.mission, keyed: false)
    }

    var missionItem: Item? { mission.flatMap { m in model?.items.first { $0.id == m.itemId } } }

    func missionCopy(_ field: Field) {
        guard let model, let mission, let item = missionItem else { return }
        notice = nil
        switch field {
        case .old: model.copy(item.field("password"), secret: true, what: L("Ancien mot de passe copié"), announced: true)
        case .new:
            guard keep(item, mission.proposed) else { return }
            model.copy(mission.proposed, secret: true, what: L("Nouveau mot de passe copié"), announced: true)
        }
        self.mission?.copied = field
        say(field == .old ? L("Ancien mot de passe copié") : L("Nouveau mot de passe copié"))
        // Le clavier retourne au site, pour y coller.
        if panel?.isKeyWindow == true { show(.mission, keyed: false) }
    }

    /// Le nouveau est gardé à côté de l'ancien avant d'être donné : jamais un mot de passe copié et perdu.
    private func keep(_ item: Item, _ proposed: String) -> Bool {
        guard let model else { return false }
        if item.pendingPassword == proposed && model.unsaved == nil { return true }
        guard model.run(nil, { try $0.setPendingPassword(item.id, proposed) }) else { notice = L("Le nouveau mot de passe n'a pas pu être gardé."); return false }
        if let why = model.unsaved { notice = why; return false }
        return true
    }

    func missionSite() { if let item = missionItem { model?.openChangePassword(item) } }

    func missionDone() {
        guard let model, let mission, let item = missionItem else { return }
        confirming = true
        defer { confirming = false }
        guard keep(item, mission.proposed), model.run(nil, { try $0.confirmPendingPassword(item.id) }) else { return }
        model.breached?.remove(item.id)
        notice = model.unsaved
        show(.done, keyed: false)
        say(L("C'est fait. Ta fiche a le nouveau mot de passe."))
    }

    /// Confirmé dans la fenêtre ou sur un autre appareil, ou élément supprimé : elle n'a plus rien à suivre.
    private func itemsChanged(_ items: [Item]) {
        guard page == .mission, !confirming, let mission else { return }
        let item = items.first { $0.id == mission.itemId }
        if item == nil || item?.deletedAt != nil || (item?.pendingPassword == nil && item?.field("password") == mission.proposed) {
            DispatchQueue.main.async { if self.page == .mission && self.mission?.itemId == mission.itemId { self.close() } }
        }
    }

    #if CAPTURES
    var statusWindow: NSWindow? { status?.button?.window }
    #endif

    // MARK: VoiceOver

    func say(_ text: String) {
        guard let panel, panel.isVisible else { return }
        NSAccessibility.post(element: panel, notification: .announcementRequested,
                             userInfo: [.announcement: text, .priority: NSAccessibilityPriorityLevel.medium.rawValue])
    }
}

/// Panneau sans cadre au-dessus des autres apps. `takesKey` : il prend le clavier (demande), ou le laisse à l'app de devant (mission).
final class SukiWindow: NSPanel {
    var takesKey = true
    var pressed: ((NSEvent) -> Bool)?

    override var canBecomeKey: Bool { takesKey }
    override var canBecomeMain: Bool { false }
    /// Sa marge d'ombre peut passer sous la barre des menus.
    override func constrainFrameRect(_ frameRect: NSRect, to screen: NSScreen?) -> NSRect { frameRect }

    override func sendEvent(_ event: NSEvent) {
        if event.type == .keyDown, pressed?(event) == true { return }
        super.sendEvent(event)
    }

    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        if event.type == .keyDown, pressed?(event) == true { return true }
        return super.performKeyEquivalent(with: event)
    }
}

/// Un clic agit du premier coup, même quand une autre app est devant.
private final class SukiHost: NSHostingView<AnyView> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

/// Dit à Suki quelle fenêtre est celle du coffre, et comment en rouvrir une.
struct MainWindowMark: ViewModifier {
    static let id = "coffre"
    @Environment(\.openWindow) private var openWindow

    func body(content: Content) -> some View {
        content.background(Finder()).onAppear { SukiAnywhere.shared.openWindow = { openWindow(id: Self.id) } }
    }

    private struct Finder: NSViewRepresentable {
        func makeNSView(context: Context) -> NSView { Mark() }
        func updateNSView(_ view: NSView, context: Context) {}
    }

    private final class Mark: NSView {
        override func viewDidMoveToWindow() {
            super.viewDidMoveToWindow()
            if let window { SukiAnywhere.shared.mainWindow = window }
        }
    }
}
