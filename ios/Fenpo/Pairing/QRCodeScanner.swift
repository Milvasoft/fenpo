import AVFoundation
import SwiftUI
import VisionKit

/// Live camera that reports the QR codes it recognizes until one is taken.
struct QRCodeScanner: UIViewControllerRepresentable {
    /// Gets each new code; returns whether it was the right one, which ends the scan.
    let onCode: (String) -> Bool

    /// The device has a camera that VisionKit can scan with, and access is granted.
    @MainActor
    static var isAvailable: Bool {
        DataScannerViewController.isSupported && DataScannerViewController.isAvailable
    }

    func makeUIViewController(context: Context) -> DataScannerViewController {
        let scanner = DataScannerViewController(
            recognizedDataTypes: [.barcode(symbologies: [.qr])],
            qualityLevel: .balanced,
            recognizesMultipleItems: false,
            isHighFrameRateTrackingEnabled: false,
            isPinchToZoomEnabled: true,
            isGuidanceEnabled: false,
            isHighlightingEnabled: false
        )
        scanner.delegate = context.coordinator
        return scanner
    }

    func updateUIViewController(_ scanner: DataScannerViewController, context: Context) {
        if !scanner.isScanning {
            try? scanner.startScanning()
        }
    }

    static func dismantleUIViewController(_ scanner: DataScannerViewController, coordinator: Coordinator) {
        scanner.stopScanning()
    }

    func makeCoordinator() -> Coordinator {
        Coordinator(onCode: onCode)
    }

    @MainActor
    final class Coordinator: NSObject {
        private let onCode: (String) -> Bool
        private var isDone = false
        /// The camera finds the same code again and again; each one is reported once in a row.
        private var lastRejected: String?

        init(onCode: @escaping (String) -> Bool) {
            self.onCode = onCode
        }

        fileprivate func handle(_ items: [RecognizedItem]) {
            for item in items where !isDone {
                guard case .barcode(let barcode) = item, let payload = barcode.payloadStringValue, payload != lastRejected else {
                    continue
                }
                if onCode(payload) {
                    isDone = true
                } else {
                    lastRejected = payload
                }
            }
        }
    }
}

extension QRCodeScanner.Coordinator: DataScannerViewControllerDelegate {
    func dataScanner(_ dataScanner: DataScannerViewController, didAdd addedItems: [RecognizedItem], allItems: [RecognizedItem]) {
        handle(addedItems)
    }

    /// A code can become readable, or change, after the camera first saw it.
    func dataScanner(_ dataScanner: DataScannerViewController, didUpdate updatedItems: [RecognizedItem], allItems: [RecognizedItem]) {
        handle(updatedItems)
    }
}

/// Camera permission and torch helpers for the scanner.
enum CameraAccess {
    /// Camera state as the scanner screen shows it.
    enum State {
        case checking
        case ready
        case denied
        case unavailable
    }

    /// Asks for camera access when needed and reports whether scanning can start.
    @MainActor
    static func prepare() async -> State {
        switch AVCaptureDevice.authorizationStatus(for: .video) {
        case .notDetermined:
            let granted = await AVCaptureDevice.requestAccess(for: .video)
            return granted ? availability : .denied
        case .authorized:
            return availability
        default:
            return .denied
        }
    }

    @MainActor
    private static var availability: State {
        QRCodeScanner.isAvailable ? .ready : .unavailable
    }

    /// The back camera has a torch.
    static var hasTorch: Bool {
        AVCaptureDevice.default(for: .video)?.hasTorch ?? false
    }

    /// Turns the torch on or off; does nothing without a torch.
    /// - Parameter isOn: Desired torch state.
    static func setTorch(_ isOn: Bool) {
        guard let device = AVCaptureDevice.default(for: .video), device.hasTorch else {
            return
        }
        do {
            try device.lockForConfiguration()
            device.torchMode = isOn ? .on : .off
            device.unlockForConfiguration()
        } catch {
            return
        }
    }
}
