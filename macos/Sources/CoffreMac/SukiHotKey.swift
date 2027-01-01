import CoffreKit
import AppKit
import Carbon.HIToolbox
import SwiftUI

/// Raccourci clavier qui appelle Suki depuis n'importe quelle app. ⌥Espace par défaut, modifiable dans les Réglages.
struct SukiShortcut: Equatable {
    let keyCode: UInt32
    /// Modificateurs au format Carbon.
    let modifiers: UInt32
    let name: String

    static let key = "sukiShortcut"
    static let off = "off"
    static let standard = SukiShortcut(keyCode: UInt32(kVK_Space), modifiers: UInt32(optionKey), name: L("Espace"))

    /// Raccourci en vigueur ; nil : désactivé.
    static var current: SukiShortcut? {
        guard let raw = UserDefaults.standard.string(forKey: key), !raw.isEmpty else { return standard }
        return raw == off ? nil : SukiShortcut(raw) ?? standard
    }

    /// Tel qu'il est gardé dans les réglages : « 49:2048:Espace ».
    var stored: String { "\(keyCode):\(modifiers):\(name)" }

    /// « ⌥Espace ».
    var label: String {
        [(controlKey, "⌃"), (optionKey, "⌥"), (shiftKey, "⇧"), (cmdKey, "⌘")].filter { modifiers & UInt32($0.0) != 0 }.map { $0.1 }.joined() + name
    }

    init(keyCode: UInt32, modifiers: UInt32, name: String) {
        self.keyCode = keyCode; self.modifiers = modifiers; self.name = name
    }

    init?(_ raw: String) {
        let parts = raw.split(separator: ":", maxSplits: 2).map(String.init)
        guard parts.count == 3, let code = UInt32(parts[0]), let mods = UInt32(parts[1]) else { return nil }
        self.init(keyCode: code, modifiers: mods, name: parts[2])
    }

    /// Touches enfoncées ; nil sans ⌘, ⌥ ou ⌃ (une touche de fonction suffit seule).
    init?(_ event: NSEvent) {
        let flags = event.modifierFlags
        var mods = 0
        if flags.contains(.control) { mods |= controlKey }
        if flags.contains(.option) { mods |= optionKey }
        if flags.contains(.shift) { mods |= shiftKey }
        if flags.contains(.command) { mods |= cmdKey }
        let function = Self.functionKeys[Int(event.keyCode)]
        guard function != nil || mods & (controlKey | optionKey | cmdKey) != 0 else { return nil }
        let typed = (event.charactersIgnoringModifiers ?? "").trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
        guard let name = function ?? Self.namedKeys[Int(event.keyCode)] ?? (typed.isEmpty ? nil : typed) else { return nil }
        self.init(keyCode: UInt32(event.keyCode), modifiers: UInt32(mods), name: name)
    }

    private static let namedKeys: [Int: String] = [
        kVK_Space: L("Espace"), kVK_Return: "↩", kVK_Tab: "⇥", kVK_Delete: "⌫", kVK_ForwardDelete: "⌦",
        kVK_LeftArrow: "←", kVK_RightArrow: "→", kVK_UpArrow: "↑", kVK_DownArrow: "↓",
        kVK_Home: "↖", kVK_End: "↘", kVK_PageUp: "⇞", kVK_PageDown: "⇟",
    ]
    private static let functionKeys: [Int: String] = [
        kVK_F1: "F1", kVK_F2: "F2", kVK_F3: "F3", kVK_F4: "F4", kVK_F5: "F5", kVK_F6: "F6", kVK_F7: "F7", kVK_F8: "F8",
        kVK_F9: "F9", kVK_F10: "F10", kVK_F11: "F11", kVK_F12: "F12", kVK_F13: "F13", kVK_F14: "F14", kVK_F15: "F15",
        kVK_F16: "F16", kVK_F17: "F17", kVK_F18: "F18", kVK_F19: "F19", kVK_F20: "F20",
    ]
}

/// Enregistre le raccourci auprès de macOS. Aucune autorisation n'est demandée : asukey ne voit que ces touches-là, jamais le reste
/// de ce qui est tapé.
@MainActor
final class SukiHotKey {
    private var hotKey: EventHotKeyRef?
    private var handler: EventHandlerRef?

    /// Faux si macOS refuse le raccourci (déjà réservé).
    func register(_ shortcut: SukiShortcut?) -> Bool {
        if let hotKey { UnregisterEventHotKey(hotKey) }
        hotKey = nil
        guard let shortcut else { return true }
        if handler == nil {
            var pressed = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
            InstallEventHandler(GetApplicationEventTarget(), { _, _, _ in
                // Carbon appelle toujours sur le fil principal.
                MainActor.assumeIsolated { SukiAnywhere.shared.hotKeyPressed() }
                return noErr
            }, 1, &pressed, nil, &handler)
        }
        let id = EventHotKeyID(signature: 0x7375_6B69 /* suki */, id: 1)
        return RegisterEventHotKey(shortcut.keyCode, shortcut.modifiers, id, GetApplicationEventTarget(), 0, &hotKey) == noErr
    }
}

/// Réglages › Général : le raccourci en vigueur. Un clic, et les prochaines touches le remplacent.
struct SukiShortcutField: View {
    @ObservedObject private var suki = SukiAnywhere.shared
    @AppStorage(SukiShortcut.key) private var raw = ""
    @SukiMode private var mode
    @State private var monitor: Any?
    @State private var hint: String?

    var body: some View {
        let current = raw == SukiShortcut.off ? nil : SukiShortcut(raw) ?? SukiShortcut.standard
        LabeledContent {
            HStack(spacing: 8) {
                Button(monitor != nil ? L("Tape le raccourci…") : current?.label ?? L("Aucun")) { monitor == nil ? record() : stop() }
                    .accessibilityLabel(monitor != nil ? L("Tape le nouveau raccourci, Échap pour annuler") : L("Raccourci : \(current?.label ?? "aucun")"))
                if current != nil && monitor == nil { Button(L("Retirer")) { set(SukiShortcut.off) } }
                if current != SukiShortcut.standard && monitor == nil { Button(L("Rétablir \(SukiShortcut.standard.label)")) { set("") } }
            }
            .buttonStyle(SoftPillButton())
        } label: {
            Text(mode == Suki.never ? L("Raccourci depuis toutes les apps") : L("Appeler Suki depuis toutes les apps"))
            if let hint { Text(hint) }
            else if suki.shortcutRefused { Text(L("macOS réserve déjà ce raccourci : choisis-en un autre.")).foregroundStyle(Theme.alert) }
            else { Text(L("Si une autre app utilise le même raccourci, choisis-en un autre ici.")) }
        }
        .onDisappear { stop() }
    }

    private func set(_ value: String) {
        raw = value
        hint = nil
        suki.registerShortcut()
    }

    private func record() {
        hint = L("Échap pour annuler.")
        suki.pauseShortcut() // sinon l'ancien raccourci ouvrirait Suki pendant qu'on le retape
        monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { event in
            if event.keyCode == UInt16(kVK_Escape) { stop(); return nil }
            guard let next = SukiShortcut(event) else { hint = L("Ajoute ⌘, ⌥ ou ⌃."); return nil }
            raw = next.stored
            stop()
            return nil
        }
    }

    private func stop() {
        guard let monitor else { return }
        NSEvent.removeMonitor(monitor)
        self.monitor = nil
        hint = nil
        suki.registerShortcut()
    }
}
