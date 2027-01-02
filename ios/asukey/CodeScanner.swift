import CoffreKit
import AVFoundation
import SwiftUI
import VisionKit

/// Appareil photo, pour viser le code QR qu'un site affiche sur un autre écran. Aucune image n'est gardée.
struct CodeScanner: View {
    @Environment(\.dismiss) private var dismiss
    /// Textes des codes QR visibles ; vrai si le bon est lu.
    let read: ([String]) -> Bool
    /// Dit sous l'image pourquoi le code visé ne convient pas.
    let hint: String?

    @MainActor static var supported: Bool { DataScannerViewController.isSupported }

    /// Demande l'accès la première fois ; faux s'il est refusé.
    @MainActor static func allowed() async -> Bool {
        guard await AVCaptureDevice.requestAccess(for: .video) else { return false }
        return DataScannerViewController.isAvailable
    }

    var body: some View {
        NavigationStack {
            Scanner { if read($0) { dismiss() } }
                .ignoresSafeArea(edges: .bottom)
                .overlay(alignment: .bottom) {
                    Text(hint ?? L("Vise le code QR affiché par le site")).font(.subheadline.weight(.medium)).multilineTextAlignment(.center)
                        .padding(.horizontal, 20).padding(.vertical, 12)
                        .background(Capsule().fill(Theme.menuPlate))
                        .padding(20)
                }
                .navigationTitle(L("Code QR de la 2FA"))
                .navigationBarTitleDisplayMode(.inline)
                .toolbar { ToolbarItem(placement: .cancellationAction) { Button(L("Annuler"), role: .cancel) { dismiss() } } }
        }
    }

    private struct Scanner: UIViewControllerRepresentable {
        let found: ([String]) -> Void

        func makeUIViewController(context: Context) -> DataScannerViewController {
            let scanner = DataScannerViewController(recognizedDataTypes: [.barcode(symbologies: [.qr])], qualityLevel: .balanced,
                                                    recognizesMultipleItems: true, isHighlightingEnabled: true)
            scanner.delegate = context.coordinator
            try? scanner.startScanning()
            return scanner
        }

        func updateUIViewController(_ scanner: DataScannerViewController, context: Context) { context.coordinator.found = found }

        static func dismantleUIViewController(_ scanner: DataScannerViewController, coordinator: Coordinator) { scanner.stopScanning() }

        func makeCoordinator() -> Coordinator { Coordinator(found) }

        @MainActor
        final class Coordinator: NSObject, DataScannerViewControllerDelegate {
            var found: ([String]) -> Void
            init(_ found: @escaping ([String]) -> Void) { self.found = found }

            func dataScanner(_ dataScanner: DataScannerViewController, didAdd addedItems: [RecognizedItem], allItems: [RecognizedItem]) {
                found(allItems.compactMap { if case .barcode(let code) = $0 { return code.payloadStringValue } else { return nil } })
            }
        }
    }
}
