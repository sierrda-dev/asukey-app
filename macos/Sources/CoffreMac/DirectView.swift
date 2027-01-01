import AVFoundation
import CoffreKit
import CoreImage.CIFilterBuiltins
import SwiftUI

/// Réglages › Appareils : la synchronisation directe par le réseau local (1.0.2), et l'ajout d'un nouvel appareil.
struct DevicesTab: View {
    @EnvironmentObject var model: AppModel
    @State private var adding = false

    var body: some View {
        if model.vault != nil {
            Form {
                Section {
                    Toggle(isOn: Binding(get: { model.directSync }, set: { model.setDirectSync($0) })) {
                        Text(L("Synchroniser par le réseau local"))
                        Text(L("Tes appareils s'envoient le coffre chiffré en direct, sans cloud ni serveur. Ils doivent être sur le même réseau, avec asukey ouvert et déverrouillé."))
                    }
                }
                if model.directSync {
                    Section(L("Appareils synchronisés")) {
                        if model.directDevices.isEmpty {
                            Text(L("Aucun pour l'instant depuis l'ouverture du coffre.")).foregroundStyle(.secondary)
                        }
                        ForEach(model.directDevices.keys.sorted(), id: \.self) { name in
                            LabeledContent(name.isEmpty ? L("Appareil sans nom") : name) {
                                Text(L("À jour à \((model.directDevices[name] ?? Date()).formatted(date: .omitted, time: .shortened))"))
                            }
                        }
                        if let why = model.directError { Text(why).font(.callout).foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true) }
                    }
                    Section {
                        LabeledContent {
                            Button(L("Ajouter un appareil…")) { adding = true }
                        } label: {
                            Text(L("Nouvel appareil"))
                            Text(L("Il reçoit une copie de ton coffre avec un code à usage unique."))
                        }
                    } footer: {
                        Text(L("Les fichiers des coffres partagés ne passent pas par ici : ils restent dans votre dossier commun."))
                            .font(.callout).foregroundStyle(.secondary)
                            .frame(maxWidth: .infinity, alignment: .leading)
                    }
                }
            }
            .sheet(isPresented: $adding) { PairView().environmentObject(model).modifier(AccentTint()) }
        } else {
            LockedPlaceholder()
        }
    }
}

/// Code à donner au nouvel appareil : QR code, et la même chose à recopier. Cinq minutes, une seule fois.
struct PairView: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    @State var invite: PairInvite?
    @State private var until = Date()
    @State private var tried = false

    var body: some View {
        SheetLayout(title: L("Ajouter un appareil"), detail: L("Sur l'autre appareil, ouvre asukey pour la première fois, réponds « Oui, sur un autre appareil », puis « En Wi-Fi, avec un code »."), width: 480) {
            VStack(spacing: 18) {
                if let invite {
                    if let qr = Self.qr(invite.uri) {
                        Image(nsImage: qr).interpolation(.none).resizable().frame(width: 200, height: 200)
                            .padding(14)
                            .background(RoundedRectangle(cornerRadius: 26, style: .continuous).fill(Color.white))
                            .accessibilityLabel(L("QR code d'association"))
                    }
                    Text(invite.display).font(.system(size: 21, weight: .semibold, design: .monospaced)).textSelection(.enabled)
                        .accessibilityLabel(L("Code : ") + invite.code.map(String.init).joined(separator: " "))
                    TimelineView(.periodic(from: .now, by: 1)) { t in
                        let left = max(0, Int(until.timeIntervalSince(t.date)))
                        Text(left == 0 ? L("Ce code a expiré.") : L("Valable encore \(left / 60):\(String(format: "%02d", left % 60)), une seule fois."))
                            .font(.callout).foregroundStyle(.secondary).monospacedDigit()
                    }
                } else if tried {
                    Text(L("Ce Mac n'arrive pas à écouter le réseau local. Vérifie l'autorisation dans Réglages Système › Confidentialité et sécurité › Réseau local."))
                        .foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                } else {
                    ProgressView().controlSize(.small)
                }
                Text(L("Ne montre ce code à personne : il donne ton coffre chiffré. Ton mot de passe maître reste nécessaire pour l'ouvrir et n'est jamais envoyé."))
                    .font(.caption).foregroundStyle(.secondary).multilineTextAlignment(.center).fixedSize(horizontal: false, vertical: true)
            }
            .frame(maxWidth: .infinity)
        } actions: {
            Button(L("Nouveau code")) { Task { await renew() } }.disabled(!tried)
            Spacer()
            Button(L("Fermer")) { dismiss() }.keyboardShortcut(.defaultAction)
        }
        .task { if invite == nil { await renew() } else { until = Date().addingTimeInterval(DirectService.pairLifetime); tried = true } }
        .onDisappear { model.direct?.endPairing() }
        .onChange(of: model.directJoined) { _ in dismiss() }
    }

    private func renew() async {
        invite = nil
        // L'écoute vient peut-être de démarrer : deux secondes au plus.
        for _ in 0..<20 where (model.direct?.port ?? 0) == 0 { try? await Task.sleep(nanoseconds: 100_000_000) }
        invite = model.direct?.beginPairing()
        until = Date().addingTimeInterval(DirectService.pairLifetime)
        tried = true
    }

    static func qr(_ text: String) -> NSImage? {
        let f = CIFilter.qrCodeGenerator()
        f.message = Data(text.utf8)
        f.correctionLevel = "M"
        guard let out = f.outputImage?.transformed(by: CGAffineTransform(scaleX: 12, y: 12)),
              let cg = CIContext().createCGImage(out, from: out.extent) else { return nil }
        return NSImage(cgImage: cg, size: out.extent.size)
    }
}

/// QR code d'association lu par la caméra du Mac.
struct PairScanner: View {
    @Environment(\.dismiss) private var dismiss
    let found: (PairInvite) -> Void
    @State private var allowed: Bool?

    static var available: Bool { AVCaptureDevice.default(for: .video) != nil }

    var body: some View {
        SheetLayout(title: L("Scanner le QR code"), detail: L("Montre à la caméra le QR code affiché par ton autre appareil."), width: 520) {
            Group {
                if allowed == true {
                    CameraView { text in
                        guard let invite = PairInvite.parse(text) else { return }
                        found(invite); dismiss()
                    }
                    .clipShape(RoundedRectangle(cornerRadius: 26, style: .continuous))
                } else if allowed == false {
                    Text(L("asukey n'a pas accès à la caméra. Autorise-la dans Réglages Système › Confidentialité et sécurité › Caméra, ou recopie le code."))
                        .foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                } else {
                    Color.clear
                }
            }
            .frame(maxWidth: .infinity).frame(height: 300)
        } actions: {
            Spacer()
            Button(L("Annuler")) { dismiss() }.keyboardShortcut(.cancelAction)
        }
        .task { allowed = await AVCaptureDevice.requestAccess(for: .video) }
    }
}

private struct CameraView: NSViewRepresentable {
    let read: (String) -> Void

    func makeCoordinator() -> Reader { Reader(read) }

    func makeNSView(context: Context) -> NSView {
        let view = NSView()
        view.wantsLayer = true
        if let layer = context.coordinator.start() {
            layer.videoGravity = .resizeAspectFill
            view.layer = layer
        }
        return view
    }

    func updateNSView(_ view: NSView, context: Context) {}

    static func dismantleNSView(_ view: NSView, coordinator: Reader) { coordinator.stop() }

    @MainActor
    final class Reader: NSObject, AVCaptureMetadataOutputObjectsDelegate {
        private let read: (String) -> Void
        private let camera = Camera()

        init(_ read: @escaping (String) -> Void) { self.read = read }

        func start() -> AVCaptureVideoPreviewLayer? {
            guard let device = AVCaptureDevice.default(for: .video), let input = try? AVCaptureDeviceInput(device: device) else { return nil }
            let out = AVCaptureMetadataOutput(), s = camera.session
            guard s.canAddInput(input), s.canAddOutput(out) else { return nil }
            s.addInput(input); s.addOutput(out)
            out.setMetadataObjectsDelegate(self, queue: .main)
            if out.availableMetadataObjectTypes.contains(.qr) { out.metadataObjectTypes = [.qr] }
            camera.run(true)
            return AVCaptureVideoPreviewLayer(session: s)
        }

        func stop() { camera.run(false) }

        nonisolated func metadataOutput(_ output: AVCaptureMetadataOutput, didOutput objects: [AVMetadataObject], from connection: AVCaptureConnection) {
            let texts = objects.compactMap { ($0 as? AVMetadataMachineReadableCodeObject)?.stringValue }
            MainActor.assumeIsolated { texts.forEach(read) } // la file choisie ci-dessus est celle du fil principal
        }
    }

    /// Démarrer la caméra bloque un instant : jamais sur le fil principal.
    private final class Camera: @unchecked Sendable {
        let session = AVCaptureSession()
        private let queue = DispatchQueue(label: "asukey.camera")
        func run(_ on: Bool) { queue.async { if on { self.session.startRunning() } else { self.session.stopRunning() } } }
    }
}
