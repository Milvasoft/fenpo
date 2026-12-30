#if os(iOS)
import FenpoCore
import Foundation
import Photos
import UIKit

/// The newest photos of the library, for throwing one to the PC. Reads only what is shown.
@MainActor
public enum LatestPhotos {
    /// One of them.
    public struct Photo: Identifiable, Equatable, Sendable {
        /// The library's id.
        public let id: String

        /// Width divided by height.
        public let shape: Double

        /// When it was taken.
        public let takenAt: Date?

        /// Creates an entry.
        public init(id: String, shape: Double, takenAt: Date?) {
            self.id = id
            self.shape = shape
            self.takenAt = takenAt
        }
    }

    /// More than anyone goes through one by one; the picker has the rest.
    private static let limit = 40

    /// The newest photos, without videos.
    public static func load() -> [Photo] {
        let options = PHFetchOptions()
        options.sortDescriptors = [NSSortDescriptor(key: "creationDate", ascending: false)]
        options.fetchLimit = limit
        var photos: [Photo] = []
        PHAsset.fetchAssets(with: .image, options: options).enumerateObjects { asset, _, _ in
            let shape = asset.pixelHeight > 0 ? Double(asset.pixelWidth) / Double(asset.pixelHeight) : 1
            photos.append(Photo(id: asset.localIdentifier, shape: shape, takenAt: asset.creationDate))
        }
        return photos
    }

    /// A photo for the screen, upright, from iCloud when it is not on the iPhone.
    /// - Parameters:
    ///   - id: Its id.
    ///   - side: Longest side in pixels.
    public static func picture(of id: String, side: CGFloat) async -> UIImage? {
        guard let asset = asset(id) else {
            return nil
        }
        let options = PHImageRequestOptions()
        options.deliveryMode = .highQualityFormat
        options.resizeMode = .fast
        options.isNetworkAccessAllowed = true
        return await withCheckedContinuation { continuation in
            PHImageManager.default().requestImage(for: asset, targetSize: CGSize(width: side, height: side), contentMode: .aspectFit, options: options) { image, info in
                if (info?[PHImageResultIsDegradedKey] as? Bool) == true {
                    return
                }
                continuation.resume(returning: image)
            }
        }
    }

    /// Writes the original to a temporary file. The caller deletes its folder.
    /// - Parameter id: Its id.
    public static func file(of id: String) async throws -> OutgoingFile {
        guard let asset = asset(id) else {
            throw CocoaError(.fileNoSuchFile)
        }
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("photo-throw-\(UUID().uuidString)", isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        var taken: Set<String> = []
        do {
            guard let file = try await PhotoFiles.export(asset, to: folder, taken: &taken) else {
                throw CocoaError(.fileNoSuchFile)
            }
            return file
        } catch {
            try? FileManager.default.removeItem(at: folder)
            throw error
        }
    }

    /// The small picture that flies in on the PC until the photo is there.
    /// - Parameter image: The picture from the screen.
    public static func preview(of image: UIImage) -> Data {
        let longest = max(image.size.width, image.size.height)
        guard longest > 0 else {
            return Data()
        }
        let format = UIGraphicsImageRendererFormat()
        format.scale = 1
        format.opaque = true
        for side in PhotoFlick.previewSides {
            let scale = min(CGFloat(side) / longest, 1)
            let size = CGSize(width: max(1, (image.size.width * scale).rounded()), height: max(1, (image.size.height * scale).rounded()))
            // Drawn again, so that it is upright without a note about it.
            let jpeg = UIGraphicsImageRenderer(size: size, format: format).jpegData(withCompressionQuality: 0.6) { _ in
                image.draw(in: CGRect(origin: .zero, size: size))
            }
            if jpeg.count <= PhotoFlick.previewLimit {
                return jpeg
            }
        }
        return Data()
    }

    private static func asset(_ id: String) -> PHAsset? {
        PHAsset.fetchAssets(withLocalIdentifiers: [id], options: nil).firstObject
    }
}
#endif
