import AppKit
import CoffreKit
import ScreenCaptureKit
import Vision

/// QR code 2FA d'un site, lu à l'écran ou dans une image copiée (1.0.1, mêmes règles que OtpQr.cs). Tout se passe sur ce Mac.
@MainActor
enum OtpScan {
    enum Result: Equatable { case none, found(String), several, export, refused }

    /// Adresses 2FA parmi les textes lus. Un même code vu deux fois (deux écrans) compte pour un.
    nonisolated static func pick(_ texts: [String]) -> Result {
        let codes = Set(texts.filter { $0.lowercased().hasPrefix("otpauth://") && (try? Totp.code($0)) != nil })
        if codes.count > 1 { return .several }
        if let one = codes.first { return .found(one) }
        return texts.contains { $0.lowercased().hasPrefix("otpauth-migration://") } ? .export : .none
    }

    /// L'écran entier, sans les fenêtres d'asukey : le QR code peut être derrière elles.
    static func screen() async -> Result {
        guard #available(macOS 14.0, *) else { return .none }
        guard CGPreflightScreenCaptureAccess() || CGRequestScreenCaptureAccess() else { return .refused }
        guard let content = try? await SCShareableContent.excludingDesktopWindows(false, onScreenWindowsOnly: true) else { return .refused }
        let own = content.applications.filter { $0.processID == ProcessInfo.processInfo.processIdentifier }
        var texts: [String] = []
        for display in content.displays {
            let setup = SCStreamConfiguration()
            let scale = NSScreen.screens.map(\.backingScaleFactor).max() ?? 2
            setup.width = Int(CGFloat(display.width) * scale); setup.height = Int(CGFloat(display.height) * scale)
            setup.showsCursor = false
            let filter = SCContentFilter(display: display, excludingApplications: own, exceptingWindows: [])
            if let image = try? await SCScreenshotManager.captureImage(contentFilter: filter, configuration: setup) { texts += await read(image) }
        }
        return pick(texts)
    }

    /// Image copiée ; `none` quand le presse-papiers n'en contient pas.
    static func pasteboard() async -> Result {
        guard let image = NSImage(pasteboard: .general)?.cgImage(forProposedRect: nil, context: nil, hints: nil) else { return .none }
        return pick(await read(image))
    }

    private nonisolated static func read(_ image: CGImage) async -> [String] {
        await Task.detached(priority: .userInitiated) {
            let request = VNDetectBarcodesRequest()
            request.symbologies = [.qr]
            try? VNImageRequestHandler(cgImage: image).perform([request])
            return (request.results ?? []).compactMap(\.payloadStringValue)
        }.value
    }

    /// « Exemple, lea@exemple.fr » : à qui appartient le code lu, pour vérifier d'un coup d'œil.
    nonisolated static func owner(_ uri: String) -> String {
        guard let c = try? Totp.parse(uri) else { return "" }
        return [c.issuer, c.account].filter { !$0.isEmpty }.joined(separator: ", ")
    }
}
