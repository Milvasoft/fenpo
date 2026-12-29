#if os(iOS)
import FenpoCore
import Foundation
import Photos
import UniformTypeIdentifiers

/// The original file of a photo or video in the library.
enum PhotoFiles {
    /// The resource that holds what the user sees: the edited version when there is one.
    /// - Parameter asset: Photo or video.
    static func primaryResource(of asset: PHAsset) -> PHAssetResource? {
        let resources = PHAssetResource.assetResources(for: asset)
        let wanted: [PHAssetResourceType] = asset.mediaType == .video ? [.fullSizeVideo, .video] : [.fullSizePhoto, .photo]
        for type in wanted {
            if let resource = resources.first(where: { $0.type == type }) {
                return resource
            }
        }
        return resources.first
    }

    /// Writes an original to a file, from iCloud when it is not on the iPhone.
    /// - Parameters:
    ///   - asset: Photo or video.
    ///   - folder: Where the file goes.
    ///   - taken: Names in use there; the new one is added.
    /// - Returns: The file, or `nil` when the item has none.
    @MainActor
    static func export(_ asset: PHAsset, to folder: URL, taken: inout Set<String>) async throws -> OutgoingFile? {
        guard let resource = primaryResource(of: asset) else {
            return nil
        }
        let name = TransferPlan.safeFileName(resource.originalFilename, existing: taken)
        taken.insert(name)
        let url = folder.appendingPathComponent(name)
        let options = PHAssetResourceRequestOptions()
        options.isNetworkAccessAllowed = true
        try await PHAssetResourceManager.default().writeData(for: resource, toFile: url, options: options)
        let size = (try FileManager.default.attributesOfItem(atPath: url.path)[.size] as? NSNumber)?.uint64Value ?? 0
        let type = UTType(resource.uniformTypeIdentifier)?.preferredMIMEType ?? TransferPlan.mimeType(forExtension: url.pathExtension)
        return OutgoingFile(name: name, size: size, mimeType: type, url: url, takenAt: asset.creationDate)
    }
}
#endif
