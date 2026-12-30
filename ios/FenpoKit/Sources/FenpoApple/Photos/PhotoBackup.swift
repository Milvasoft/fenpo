#if os(iOS)
import FenpoCore
import FenpoProtocol
import Foundation
import Photos

/// Photo backup to the PC (protocol/README.md, "Photo backup"): photos and videos taken from the
/// moment the switch was turned on, one at a time, over Wi-Fi, whenever Fenpo runs and the PC is
/// connected. iOS decides when Fenpo runs in the background; the app says so.
@MainActor
public final class PhotoBackup: NSObject, PHPhotoLibraryChangeObserver {


    /// Called when the status changed.
    public var onChange: (() -> Void)?

    /// Whether the iPhone has a Wi-Fi network; set by `FenpoServices`.
    var hasWiFi: () -> Bool? = { nil }

    private let wifi: WiFiChannel
    private let transfers: FileTransferService
    private let store: PairedPCStore
    private let backups = PhotoBackupStore()
    private var task: Task<Void, Never>?
    private var isDeclined = false
    private var isObserving = false
    private var pendingCount = 0
    private let log = FenpoLog("PhotoBackup")

    /// Creates the backup.
    /// - Parameters:
    ///   - wifi: Channel to the PC; the backup never uses Bluetooth.
    ///   - transfers: Sends the files.
    ///   - store: The pairings: each PC has its own backup, and only the active one's runs.
    public init(wifi: WiFiChannel, transfers: FileTransferService, store: PairedPCStore) {
        self.wifi = wifi
        self.transfers = transfers
        self.store = store
    }

    /// The switch is on, for the PC that is active now.
    public var isEnabled: Bool {
        FeatureAccess.isAvailable(.photoBackup) && pcID.map(backups.isOn) == true
    }

    private var pcID: String? {
        store.load()?.pcID
    }

    /// The backup as Settings shows it.
    public var status: PhotoBackupStatus {
        let state = pcID.flatMap(backups.state)
        return PhotoBackupStatus(
            phase: PhotoBackupStatus.phase(
                isOn: isEnabled,
                hasAccess: Self.hasAccess,
                isSupported: wifi.session.map { $0.supports(.photoBackup) },
                isDeclined: isDeclined,
                isRunning: task != nil,
                pendingCount: pendingCount
            ),
            pendingCount: pendingCount,
            savedCount: state?.savedCount ?? 0,
            skippedCount: state?.skippedCount ?? 0,
            lastSavedAt: state?.lastSavedAt
        )
    }

    /// The switch changed. Turning it on asks for photo access and starts from this moment.
    /// - Parameter isOn: New state.
    /// - Returns: The state it has now: off when Fenpo may not read photos or no PC is paired.
    public func setEnabled(_ isOn: Bool) async -> Bool {
        guard let pcID else {
            return false
        }
        guard isOn else {
            backups.set(false, for: pcID)
            log.info("Off")
            onChange?()
            return false
        }
        let turnedOnAt = Date()
        if PHPhotoLibrary.authorizationStatus(for: .readWrite) == .notDetermined {
            _ = await PHPhotoLibrary.requestAuthorization(for: .readWrite)
        }
        guard Self.hasAccess, pcID == self.pcID else {
            return false
        }
        var state = PhotoBackupState(from: turnedOnAt)
        if let previous = backups.state(for: pcID) {
            state = previous
            state.restart(from: turnedOnAt)
        }
        backups.save(state, for: pcID)
        backups.set(true, for: pcID)
        isDeclined = false
        log.info("On")
        check()
        onChange?()
        return true
    }

    /// A PC was removed: paired again, it must not get photos without being asked for.
    /// - Parameter pcID: The PC.
    public func pairingRemoved(_ pcID: String) {
        backups.remove(pcID)
    }

    /// The PC is connected over Wi-Fi: ask it again, also when it said no before.
    public func connected() {
        isDeclined = false
        check()
    }

    /// Something is waiting, for a wake in the background that could bring it to the PC.
    public var hasPending: Bool {
        guard isEnabled, Self.hasAccess, let pcID else {
            return false
        }
        return !pending(for: pcID).isEmpty
    }

    /// An item is being read or sent.
    var isRunning: Bool {
        task != nil
    }

    /// Sends what is new, if the PC is there.
    public func check() {
        guard isEnabled, Self.hasAccess, let pcID else {
            return
        }
        startObserving()
        pendingCount = pending(for: pcID).count
        guard task == nil, pendingCount > 0, canSend else {
            return
        }
        task = Task {
            await run(for: pcID)
            task = nil
            onChange?()
            if pcID != self.pcID {
                // The user went to another PC meanwhile; its backup could not start then.
                check()
            }
        }
        onChange?()
    }

    public nonisolated func photoLibraryDidChange(_ changeInstance: PHChange) {
        Task { @MainActor in
            self.check()
        }
    }

    // MARK: - Private

    private static var hasAccess: Bool {
        let status = PHPhotoLibrary.authorizationStatus(for: .readWrite)
        return status == .authorized || status == .limited
    }

    /// A VPN can carry the channel over mobile data; the backup promises not to use that.
    private var canSend: Bool {
        wifi.state == .connected && wifi.session?.supports(.photoBackup) == true && !isDeclined && hasWiFi() != false
    }



    private func startObserving() {
        guard !isObserving else {
            return
        }
        isObserving = true
        PHPhotoLibrary.shared().register(self)
    }

    private func pending(for pcID: String) -> [PhotoBackupState.Item] {
        guard let state = backups.state(for: pcID) else {
            return []
        }
        let options = PHFetchOptions()
        options.predicate = NSPredicate(
            format: "creationDate >= %@ AND (mediaType == %d OR mediaType == %d)",
            state.from as NSDate,
            PHAssetMediaType.image.rawValue,
            PHAssetMediaType.video.rawValue
        )
        var items: [PhotoBackupState.Item] = []
        PHAsset.fetchAssets(with: options).enumerateObjects { asset, _, _ in
            if let takenAt = asset.creationDate {
                items.append(PhotoBackupState.Item(id: asset.localIdentifier, takenAt: takenAt))
            }
        }
        return state.pending(in: items)
    }

    /// Sends one item after the other until none is left, the PC says no, the connection ends or
    /// another PC is the active one.
    private func run(for pcID: String) async {
        var run = PhotoBackupRun()
        while pcID == self.pcID, isEnabled, canSend {
            let items = pending(for: pcID)
            pendingCount = items.count
            guard !items.isEmpty else {
                update(pcID) { $0.tidy() }
                log.info("Up to date")
                return
            }
            guard let item = run.next(in: items, doubtful: backups.state(for: pcID)?.doubtful ?? []) else {
                return
            }
            onChange?()
            switch await send(item, to: pcID) {
            case .alreadyThere:
                // The PC wrote nothing for it, so it does not show that the PC can.
                break
            case .saved:
                for other in run.saved() {
                    update(pcID) { $0.failed(other) }
                }
            case .gone:
                break
            case .failed:
                update(pcID) { $0.doubt(item) }
                guard run.failed(item) else {
                    log.error("Several items in a row were not saved; stopped until the next try")
                    return
                }
            case .stopped:
                return
            }
        }
    }

    /// What became of one item.
    private enum Outcome {
        /// The PC has it.
        case saved

        /// The PC had it before.
        case alreadyThere

        /// It was deleted since the list was made; the next list does not have it.
        case gone

        /// It did not go although the PC is there.
        case failed

        /// Nothing can go now.
        case stopped
    }

    /// Sends one item.
    private func send(_ item: PhotoBackupState.Item, to pcID: String) async -> Outcome {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("photo-backup", isDirectory: true)
        defer {
            try? FileManager.default.removeItem(at: folder)
        }
        do {
            try? FileManager.default.removeItem(at: folder)
            try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            guard let asset = PHAsset.fetchAssets(withLocalIdentifiers: [item.id], options: nil).firstObject else {
                return .gone
            }
            var taken: Set<String> = []
            guard let file = try await PhotoFiles.export(asset, to: folder, taken: &taken) else {
                throw FenpoActionError.transferFailed
            }
            let result = try await transfers.sendForBackup(file, to: pcID)
            update(pcID) { $0.saved(item, at: Date()) }
            log.info("Item \(result == .sent ? "saved" : "was there already"), \(file.size) bytes")
            return result == .sent ? .saved : .alreadyThere
        } catch FenpoActionError.declinedByPC {
            log.info("The PC's backup is off")
            isDeclined = true
            return .stopped
        } catch FenpoActionError.cancelled {
            log.info("Stopped until the next connection")
            if pcID == self.pcID {
                isDeclined = true
            }
            return .stopped
        } catch FenpoActionError.notConnected, FenpoActionError.pcChanged {
            return .stopped
        } catch {
            log.error("Item not saved: \(String(describing: error))")
            return wifi.state == .connected ? .failed : .stopped
        }
    }

    /// Changes the stored state of a PC's backup, unless the PC was removed meanwhile.
    private func update(_ pcID: String, _ change: (inout PhotoBackupState) -> Void) {
        guard var state = backups.state(for: pcID) else {
            return
        }
        change(&state)
        backups.save(state, for: pcID)
    }
}
#endif
