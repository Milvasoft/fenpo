#if os(iOS)
import FenpoCore
import FenpoProtocol
import Foundation
import Photos
import UIKit

/// The iPhone's photo library browsed from the PC (protocol/README.md, "Photo library from the PC"):
/// pages of items newest first, albums, thumbnails, and originals sent as one transfer with the PC's id.
/// Lists and thumbnails only go over Wi-Fi; on Bluetooth the answer is `BUSY`.
@MainActor
public final class PhotoLibraryService {
    /// Sends a reply on a channel (set by `FenpoServices`).
    public var reply: ((Fenpo_V1_Envelope.OneOf_Body, UInt64, FenpoServices.Channel) -> Void)?

    private let transfers: FileTransferService
    private let lister = PhotoLister()
    private let imageManager = PHCachingImageManager()
    private let log = FenpoLog("Photos")
    private static let thumbnailLimit = 60
    private static let maxThumbnailPixels = 512

    /// Creates the service.
    /// - Parameter transfers: Sends the originals.
    public init(transfers: FileTransferService) {
        self.transfers = transfers
    }

    /// Handles photo requests; returns whether it took the message.
    /// - Parameters:
    ///   - envelope: Message from the PC.
    ///   - channel: Channel it came on.
    public func handle(_ envelope: Fenpo_V1_Envelope, from channel: FenpoServices.Channel) -> Bool {
        switch envelope.body {
        case .photoListRequest, .photoAlbumsRequest, .photoThumbnailRequest, .photoFetch:
            guard FeatureAccess.isAvailable(.photoLibrary) else {
                var error = Fenpo_V1_Error()
                error.code = .unsupported
                error.message = "The photo library is not available"
                reply?(.error(error), envelope.id, channel)
                return true
            }
            return handleAvailable(envelope, from: channel, of: transfers.activePCID)
        default:
            return false
        }
    }

    private func handleAvailable(_ envelope: Fenpo_V1_Envelope, from channel: FenpoServices.Channel, of pcID: String?) -> Bool {
        switch envelope.body {
        case .photoListRequest, .photoAlbumsRequest, .photoThumbnailRequest:
            guard channel == .wifi else {
                var error = Fenpo_V1_Error()
                error.code = .busy
                error.message = "Photos go over Wi-Fi only"
                reply?(.error(error), envelope.id, channel)
                return true
            }
            if case .photoListRequest(let request) = envelope.body {
                let search = lister.announceSearch()
                Task {
                    let list = await lister.page(request, search: search)
                    log.info("Photo list: \(list.items.count) item(s), more: \(list.hasMore_p), access \(list.access)")
                    answer(.photoList(list), to: envelope.id, on: channel, of: pcID)
                }
            } else if case .photoAlbumsRequest = envelope.body {
                Task {
                    let albums = await lister.albums()
                    log.info("Photo albums: \(albums.albums.count), access \(albums.access)")
                    answer(.photoAlbums(albums), to: envelope.id, on: channel, of: pcID)
                }
            } else if case .photoThumbnailRequest(let request) = envelope.body {
                Task {
                    await sendThumbnails(request, replyTo: envelope.id, on: channel, of: pcID)
                }
            }
            return true
        case .photoFetch(let fetch):
            Task {
                await send(fetch, to: pcID)
            }
            return true
        default:
            return false
        }
    }

    /// What the PC is told about access. Fenpo asks for it in the app; a request from the PC never
    /// shows a prompt.
    public nonisolated static var access: Fenpo_V1_PhotoAccess {
        switch PHPhotoLibrary.authorizationStatus(for: .readWrite) {
        case .authorized:
            .full
        case .limited:
            .limited
        default:
            .denied
        }
    }

    /// Asks for photo access when it was never asked; for the PC's photo browser.
    public func requestAccessIfNeeded() async {
        guard PHPhotoLibrary.authorizationStatus(for: .readWrite) == .notDetermined else {
            return
        }
        _ = await PHPhotoLibrary.requestAuthorization(for: .readWrite)
    }

    /// Answers the PC that asked, unless another one is the active one by now.
    private func answer(_ body: Fenpo_V1_Envelope.OneOf_Body, to replyTo: UInt64, on channel: FenpoServices.Channel, of pcID: String?) {
        guard transfers.activePCID == pcID else {
            return
        }
        reply?(body, replyTo, channel)
    }

    private func sendThumbnails(_ request: Fenpo_V1_PhotoThumbnailRequest, replyTo: UInt64, on channel: FenpoServices.Channel, of pcID: String?) async {
        let ids = Array(request.ids.prefix(Self.thumbnailLimit))
        let side = CGFloat(min(Int(request.maxPx == 0 ? 256 : request.maxPx), Self.maxThumbnailPixels))
        let assets = PHAsset.fetchAssets(withLocalIdentifiers: ids, options: nil)
        var found: [String: PHAsset] = [:]
        assets.enumerateObjects { asset, _, _ in
            found[asset.localIdentifier] = asset
        }
        for id in ids where transfers.activePCID == pcID {
            var thumbnail = Fenpo_V1_PhotoThumbnail()
            thumbnail.id = id
            if let asset = found[id], let jpeg = await jpeg(of: asset, side: side) {
                thumbnail.jpeg = jpeg
            }
            answer(.photoThumbnail(thumbnail), to: replyTo, on: channel, of: pcID)
        }
    }

    private func jpeg(of asset: PHAsset, side: CGFloat) async -> Data? {
        let options = PHImageRequestOptions()
        options.deliveryMode = .highQualityFormat
        options.resizeMode = .fast
        options.isNetworkAccessAllowed = true
        let manager = imageManager
        let image: UIImage? = await withCheckedContinuation { continuation in
            manager.requestImage(for: asset, targetSize: CGSize(width: side, height: side), contentMode: .aspectFit, options: options) { image, info in
                // A degraded first image may come before the final one; answer once, with the final.
                if (info?[PHImageResultIsDegradedKey] as? Bool) == true {
                    return
                }
                continuation.resume(returning: image)
            }
        }
        return image?.jpegData(compressionQuality: 0.75)
    }

    /// Writes the originals to temporary files and offers them with the PC's transfer id.
    private func send(_ fetch: Fenpo_V1_PhotoFetch, to pcID: String?) async {
        let assets = PHAsset.fetchAssets(withLocalIdentifiers: fetch.ids, options: nil)
        var list: [PHAsset] = []
        assets.enumerateObjects { asset, _, _ in
            list.append(asset)
        }
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("photo-fetch-\(fetch.transferID)", isDirectory: true)
        defer {
            try? FileManager.default.removeItem(at: folder)
        }
        do {
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            var files: [OutgoingFile] = []
            var taken: Set<String> = []
            for asset in list {
                if let file = try await PhotoFiles.export(asset, to: folder, taken: &taken) {
                    files.append(file)
                }
            }
            guard !files.isEmpty else {
                log.error("Photo fetch: none of \(fetch.ids.count) item(s) found")
                return
            }
            log.info("Photo fetch: sending \(files.count) original(s)")
            try await transfers.send(files, transferID: fetch.transferID, to: pcID)
        } catch {
            log.error("Photo fetch failed: \(String(describing: error))")
        }
    }
}
#endif
