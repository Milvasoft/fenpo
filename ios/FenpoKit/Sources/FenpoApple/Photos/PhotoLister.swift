#if os(iOS)
import FenpoCore
import FenpoProtocol
import Foundation
import Photos
import SwiftProtobuf
import Synchronization

/// Reads pages and albums of the photo library away from the main thread: counting albums and
/// reading file names can take seconds in a large library.
actor PhotoLister {
    private static let pageLimit = 200
    private static let smartAlbums: [PHAssetCollectionSubtype] = [
        .smartAlbumFavorites,
        .smartAlbumVideos,
        .smartAlbumSelfPortraits,
        .smartAlbumLivePhotos,
        .smartAlbumDepthEffect,
        .smartAlbumPanoramas,
        .smartAlbumTimelapses,
        .smartAlbumSlomoVideos,
        .smartAlbumBursts,
        .smartAlbumScreenshots,
    ]

    /// File names read so far, by item id: the next letter in the search field needs them again.
    private var names: [String: String] = [:]

    /// Counts the searches asked for. An older one still running answers with what it has.
    private let latestSearch = Mutex(0)

    /// Announces a search before it waits for its turn, so the one before it can stop.
    /// - Returns: Its number, for `page`.
    nonisolated func announceSearch() -> Int {
        latestSearch.withLock { latest in
            latest += 1
            return latest
        }
    }

    /// One page of items, newest first.
    /// - Parameters:
    ///   - request: What the PC asked for.
    ///   - search: Number from `announceSearch`.
    func page(_ request: Fenpo_V1_PhotoListRequest, search: Int) -> Fenpo_V1_PhotoList {
        var list = Fenpo_V1_PhotoList()
        list.access = PhotoLibraryService.access
        guard list.access != .denied else {
            return list
        }
        let limit = min(Int(request.limit == 0 ? 100 : request.limit), Self.pageLimit)
        let options = PHFetchOptions()
        options.sortDescriptors = [NSSortDescriptor(key: "creationDate", ascending: false)]
        options.predicate = Self.predicate(for: request)
        if request.query.isEmpty {
            options.fetchLimit = limit + 1
        }
        let assets: PHFetchResult<PHAsset>
        if request.albumID.isEmpty {
            assets = PHAsset.fetchAssets(with: options)
        } else if let album = PHAssetCollection.fetchAssetCollections(withLocalIdentifiers: [request.albumID], options: nil).firstObject {
            assets = PHAsset.fetchAssets(in: album, options: options)
        } else {
            // Deleted since the PC listed the albums.
            return list
        }
        guard request.query.isEmpty else {
            find(request.query, in: assets, limit: limit, search: search, list: &list)
            return list
        }
        list.hasMore_p = assets.count > limit
        list.items = (0..<min(assets.count, limit)).map { index in
            item(for: assets.object(at: index))
        }
        return list
    }

    /// Albums that have something in them: the user's own, then the ones iOS keeps by kind.
    func albums() -> Fenpo_V1_PhotoAlbums {
        var answer = Fenpo_V1_PhotoAlbums()
        answer.access = PhotoLibraryService.access
        guard answer.access != .denied else {
            return answer
        }
        var collections: [PHAssetCollection] = []
        PHAssetCollection.fetchAssetCollections(with: .album, subtype: .any, options: nil).enumerateObjects { collection, _, _ in
            collections.append(collection)
        }
        for subtype in Self.smartAlbums {
            PHAssetCollection.fetchAssetCollections(with: .smartAlbum, subtype: subtype, options: nil).enumerateObjects { collection, _, _ in
                collections.append(collection)
            }
        }
        let options = PHFetchOptions()
        options.sortDescriptors = [NSSortDescriptor(key: "creationDate", ascending: false)]
        answer.albums = collections.compactMap { collection in
            let assets = PHAsset.fetchAssets(in: collection, options: options)
            guard let newest = assets.firstObject else {
                return nil
            }
            var album = Fenpo_V1_PhotoAlbum()
            album.id = collection.localIdentifier
            album.name = collection.localizedTitle ?? ""
            album.count = UInt32(assets.count)
            album.coverID = newest.localIdentifier
            return album
        }
        return answer
    }

    private static func predicate(for request: Fenpo_V1_PhotoListRequest) -> NSPredicate? {
        var parts: [NSPredicate] = []
        if request.hasBefore {
            parts.append(NSPredicate(format: "creationDate < %@", request.before.date as NSDate))
        }
        switch request.kind {
        case .photos:
            parts.append(NSPredicate(format: "mediaType == %d", PHAssetMediaType.image.rawValue))
        case .videos:
            parts.append(NSPredicate(format: "mediaType == %d", PHAssetMediaType.video.rawValue))
        default:
            break
        }
        return parts.isEmpty ? nil : NSCompoundPredicate(andPredicateWithSubpredicates: parts)
    }

    private func find(_ query: String, in assets: PHFetchResult<PHAsset>, limit: Int, search number: Int, list: inout Fenpo_V1_PhotoList) {
        var search = PhotoSearch(query: query, limit: limit, now: .now)
        var index = 0
        while index < assets.count, search.goesOn(at: .now), latestSearch.withLock({ $0 == number }) {
            let asset = assets.object(at: index)
            if search.takes(name(of: asset)) {
                list.items.append(item(for: asset))
            }
            index += 1
        }
        list.hasMore_p = search.hasMore
    }

    private func name(of asset: PHAsset) -> String {
        if let name = names[asset.localIdentifier] {
            return name
        }
        let name = autoreleasepool {
            PhotoFiles.primaryResource(of: asset)?.originalFilename ?? ""
        }
        names[asset.localIdentifier] = name
        return name
    }

    private func item(for asset: PHAsset) -> Fenpo_V1_PhotoItem {
        var item = Fenpo_V1_PhotoItem()
        item.id = asset.localIdentifier
        if let date = asset.creationDate {
            item.takenAt = .init(date: date)
        }
        item.width = UInt32(asset.pixelWidth)
        item.height = UInt32(asset.pixelHeight)
        item.isVideo = asset.mediaType == .video
        if item.isVideo {
            item.durationMs = UInt32(max(0, asset.duration * 1000))
        }
        item.name = name(of: asset)
        return item
    }
}
#endif
