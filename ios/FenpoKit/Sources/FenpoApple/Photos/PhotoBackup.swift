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
    private static let enabledKey = "feature.photoBackup"
    private static let stateKey = "photoBackup.state"
    private static let pcKey = "photoBackup.pc"

    /// Called when the status changed.
    public var onChange: (() -> Void)?

    /// Whether the iPhone has a Wi-Fi network; set by `FenpoServices`.
    var hasWiFi: () -> Bool? = { nil }

    private let wifi: WiFiChannel
    private let transfers: FileTransferService
    private let store: PairedPCStore
    private let defaults = UserDefaults(suiteName: FenpoIdentifiers.appGroup)
    private var task: Task<Void, Never>?
    private var isDeclined = false
    private var isObserving = false
    private var pendingCount = 0
    private let log = FenpoLog("PhotoBackup")

    /// Creates the backup.
    /// - Parameters:
    ///   - wifi: Channel to the PC; the backup never uses Bluetooth.
    ///   - transfers: Sends the files.
    ///   - store: The pairing: the backup belongs to the PC it was turned on for.
    public init(wifi: WiFiChannel, transfers: FileTransferService, store: PairedPCStore) {
        self.wifi = wifi
        self.transfers = transfers
        self.store = store
    }

    /// The switch is on, for the PC that is paired now.
    public var isEnabled: Bool {
        guard FeatureAccess.isAvailable(.photoBackup), defaults?.bool(forKey: Self.enabledKey) == true, let pcID = store.load()?.pcID else {
            return false
        }
        return defaults?.string(forKey: Self.pcKey) == pcID
    }

    /// The backup as Settings shows it.
    public var status: PhotoBackupStatus {
        let state = state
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
        guard isOn else {
            defaults?.set(false, forKey: Self.enabledKey)
            log.info("Off")
            onChange?()
            return false
        }
        let turnedOnAt = Date()
        if PHPhotoLibrary.authorizationStatus(for: .readWrite) == .notDetermined {
            _ = await PHPhotoLibrary.requestAuthorization(for: .readWrite)
        }
        guard Self.hasAccess, let pcID = store.load()?.pcID else {
            return false
        }
        var state = PhotoBackupState(from: turnedOnAt)
        if defaults?.string(forKey: Self.pcKey) == pcID, let previous = self.state {
            state = previous
            state.restart(from: turnedOnAt)
        }
        save(state)
        defaults?.set(pcID, forKey: Self.pcKey)
        defaults?.set(true, forKey: Self.enabledKey)
        isDeclined = false
        log.info("On")
        check()
        onChange?()
        return true
    }

    /// The PC was removed: the next one must not get photos without being asked for.
    public func pairingRemoved() {
        defaults?.set(false, forKey: Self.enabledKey)
        defaults?.removeObject(forKey: Self.stateKey)
        defaults?.removeObject(forKey: Self.pcKey)
    }

    /// The PC is connected over Wi-Fi: ask it again, also when it said no before.
    public func connected() {
        isDeclined = false
        check()
    }

    /// Something is waiting, for a wake in the background that could bring it to the PC.
    public var hasPending: Bool {
        isEnabled && Self.hasAccess && !pending().isEmpty
    }

    /// An item is being read or sent.
    var isRunning: Bool {
        task != nil
    }

    /// Sends what is new, if the PC is there.
    public func check() {
        guard isEnabled, Self.hasAccess else {
            return
        }
        startObserving()
        pendingCount = pending().count
        guard task == nil, pendingCount > 0, canSend else {
            return
        }
        task = Task {
            await run()
            task = nil
            onChange?()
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

    private var state: PhotoBackupState? {
        guard let data = defaults?.data(forKey: Self.stateKey) else {
            return nil
        }
        return try? JSONDecoder().decode(PhotoBackupState.self, from: data)
    }

    private func save(_ state: PhotoBackupState) {
        defaults?.set(try? JSONEncoder().encode(state), forKey: Self.stateKey)
    }

    private func startObserving() {
        guard !isObserving else {
            return
        }
        isObserving = true
        PHPhotoLibrary.shared().register(self)
    }

    private func pending() -> [PhotoBackupState.Item] {
        guard let state else {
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

    /// Sends one item after the other until none is left, the PC says no or the connection ends.
    private func run() async {
        var run = PhotoBackupRun()
        while isEnabled, canSend {
            let items = pending()
            pendingCount = items.count
            guard !items.isEmpty else {
                if var state {
                    state.tidy()
                    save(state)
                }
                log.info("Up to date")
                return
            }
            guard let item = run.next(in: items, doubtful: state?.doubtful ?? []) else {
                return
            }
            onChange?()
            switch await send(item) {
            case .alreadyThere:
                // The PC wrote nothing for it, so it does not show that the PC can.
                break
            case .saved:
                for other in run.saved() {
                    update { $0.failed(other) }
                }
            case .gone:
                break
            case .failed:
                update { $0.doubt(item) }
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
    private func send(_ item: PhotoBackupState.Item) async -> Outcome {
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
            let result = try await transfers.sendForBackup(file)
            update { $0.saved(item, at: Date()) }
            log.info("Item \(result == .sent ? "saved" : "was there already"), \(file.size) bytes")
            return result == .sent ? .saved : .alreadyThere
        } catch FenpoActionError.declinedByPC {
            log.info("The PC's backup is off")
            isDeclined = true
            return .stopped
        } catch FenpoActionError.cancelled {
            log.info("Stopped until the next connection")
            isDeclined = true
            return .stopped
        } catch FenpoActionError.notConnected {
            return .stopped
        } catch {
            log.error("Item not saved: \(String(describing: error))")
            return wifi.state == .connected ? .failed : .stopped
        }
    }

    /// Changes the stored state, unless the backup was turned off or moved to another PC meanwhile.
    private func update(_ change: (inout PhotoBackupState) -> Void) {
        guard var state else {
            return
        }
        change(&state)
        save(state)
    }
}
#endif
