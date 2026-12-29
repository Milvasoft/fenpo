import AVFoundation
import FenpoApple
import FenpoCore
import SwiftUI
import UniformTypeIdentifiers
import VisionKit

/// The iPhone's own camera or document scanner, open for something the PC asked for.
struct CaptureView: View {
    let capture: PendingCapture
    let onEnd: (CaptureOutcome) -> Void

    @State private var isReady = false

    var body: some View {
        ZStack {
            Color.black
            if isReady {
                switch capture.kind {
                case .photo:
                    PhotoCamera(onEnd: onEnd)
                case .document:
                    DocumentScanner(onEnd: onEnd)
                }
            }
        }
        .ignoresSafeArea()
        .task {
            let isSupported = switch capture.kind {
            case .photo: UIImagePickerController.isSourceTypeAvailable(.camera)
            case .document: VNDocumentCameraViewController.isSupported
            }
            // Without access the system's camera only shows a black picture.
            guard isSupported, await AVCaptureDevice.requestAccess(for: .video) else {
                onEnd(.failed(isSupported ? "capture.error.noAccess" : "capture.error.noCamera"))
                return
            }
            isReady = true
        }
    }
}

/// How the camera closed.
enum CaptureOutcome {
    case photo(UIImage)
    /// The pages as JPEG.
    case document([Data])
    case cancelled
    case failed(LocalizedStringResource)
}

/// The system's camera for one photo.
private struct PhotoCamera: UIViewControllerRepresentable {
    let onEnd: (CaptureOutcome) -> Void

    func makeUIViewController(context: Context) -> UIImagePickerController {
        let picker = UIImagePickerController()
        picker.sourceType = .camera
        picker.mediaTypes = [UTType.image.identifier]
        picker.delegate = context.coordinator
        return picker
    }

    func updateUIViewController(_ picker: UIImagePickerController, context: Context) {}

    func makeCoordinator() -> Coordinator {
        Coordinator(onEnd: onEnd)
    }

    @MainActor
    final class Coordinator: NSObject, UIImagePickerControllerDelegate, UINavigationControllerDelegate {
        private let onEnd: (CaptureOutcome) -> Void

        init(onEnd: @escaping (CaptureOutcome) -> Void) {
            self.onEnd = onEnd
        }

        func imagePickerController(_ picker: UIImagePickerController, didFinishPickingMediaWithInfo info: [UIImagePickerController.InfoKey: Any]) {
            guard let image = info[.originalImage] as? UIImage else {
                onEnd(.failed("capture.error.notMade"))
                return
            }
            onEnd(.photo(image))
        }

        func imagePickerControllerDidCancel(_ picker: UIImagePickerController) {
            onEnd(.cancelled)
        }
    }
}

/// The system's document scanner: finds the sheet, straightens it and takes several pages.
private struct DocumentScanner: UIViewControllerRepresentable {
    let onEnd: (CaptureOutcome) -> Void

    func makeUIViewController(context: Context) -> VNDocumentCameraViewController {
        let scanner = VNDocumentCameraViewController()
        scanner.delegate = context.coordinator
        return scanner
    }

    func updateUIViewController(_ scanner: VNDocumentCameraViewController, context: Context) {}

    func makeCoordinator() -> Coordinator {
        Coordinator(onEnd: onEnd)
    }

    @MainActor
    final class Coordinator: NSObject, @MainActor VNDocumentCameraViewControllerDelegate {
        private let onEnd: (CaptureOutcome) -> Void

        init(onEnd: @escaping (CaptureOutcome) -> Void) {
            self.onEnd = onEnd
        }

        func documentCameraViewController(_ controller: VNDocumentCameraViewController, didFinishWith scan: VNDocumentCameraScan) {
            // As JPEG at once: many pages do not fit in memory as pictures.
            let pages = (0 ..< scan.pageCount).compactMap { index in
                autoreleasepool { scan.imageOfPage(at: index).jpegData(compressionQuality: 0.8) }
            }
            onEnd(pages.count < scan.pageCount ? .failed("capture.error.notMade") : pages.isEmpty ? .cancelled : .document(pages))
        }

        func documentCameraViewControllerDidCancel(_ controller: VNDocumentCameraViewController) {
            onEnd(.cancelled)
        }

        func documentCameraViewController(_ controller: VNDocumentCameraViewController, didFailWithError error: any Error) {
            onEnd(.failed("capture.error.notMade"))
        }
    }
}

/// Makes the file that goes to the PC.
enum CaptureFiles {
    /// A JPEG in a folder of its own.
    nonisolated static func write(_ photo: UIImage, named name: String) throws -> URL {
        guard let data = photo.jpegData(compressionQuality: 0.9) else {
            throw CocoaError(.fileWriteUnknown)
        }
        let file = try newFile(name + ".jpg")
        do {
            try data.write(to: file)
        } catch {
            try? FileManager.default.removeItem(at: file.deletingLastPathComponent())
            throw error
        }
        return file
    }

    /// A PDF with a page for each scan, in a folder of its own.
    nonisolated static func write(_ pages: [Data], named name: String) throws -> URL {
        let file = try newFile(name + ".pdf")
        do {
            // Page by page, straight to the disk; JPEG data stays JPEG in the PDF.
            try UIGraphicsPDFRenderer(bounds: .zero).writePDF(to: file) { context in
                for data in pages {
                    autoreleasepool {
                        guard let image = UIImage(data: data) else {
                            return
                        }
                        let size = CaptureFile.pageSize(width: image.size.width, height: image.size.height)
                        let bounds = CGRect(x: 0, y: 0, width: size.width, height: size.height)
                        context.beginPage(withBounds: bounds, pageInfo: [:])
                        image.draw(in: bounds)
                    }
                }
            }
        } catch {
            try? FileManager.default.removeItem(at: file.deletingLastPathComponent())
            throw error
        }
        return file
    }

    private nonisolated static func newFile(_ name: String) throws -> URL {
        try CaptureService.newFolder().appendingPathComponent(name)
    }
}
