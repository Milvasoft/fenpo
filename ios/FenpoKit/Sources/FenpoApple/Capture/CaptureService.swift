#if os(iOS)
import FenpoCore
import FenpoProtocol
import Foundation
import UIKit
import UserNotifications

/// Photos and documents the PC asks for (protocol/README.md, "A photo or a document for the PC").
///
/// iOS only lets an app use the camera in the foreground: a request that arrives while Fenpo is in
/// the background shows a notification, and the camera opens when Fenpo comes to the front.
@MainActor
public final class CaptureService {
    /// What the app shows the camera for, or `nil`.
    public private(set) var presented: PendingCapture? {
        didSet {
            onChange?()
        }
    }

    /// Called when `presented` changes.
    public var onChange: (() -> Void)?

    /// Called when the PC gave up while the camera was open.
    public var onGivenUp: (() -> Void)?

    /// Sends a message on a channel that is open now.
    var report: ((Fenpo_V1_Envelope.OneOf_Body) -> Void)?

    /// The camera is in use for the PC's webcam.
    var isCameraBusy: (() -> Bool)?

    private var requests = CaptureRequests()
    private var limit: Task<Void, Never>?
    private let transfers: FileTransferService
    private let log = FenpoLog("Capture")

    /// Creates the service.
    /// - Parameter transfers: Sends the files.
    public init(transfers: FileTransferService) {
        self.transfers = transfers
        Self.removeLeftovers()
    }

    /// The PC said `Hello`.
    public func connected() {
        tell(requests.repeated())
    }

    /// Handles capture messages from the PC; returns whether it took the message.
    /// - Parameter envelope: Message from a channel.
    public func handle(_ envelope: Fenpo_V1_Envelope) -> Bool {
        switch envelope.body {
        case .captureRequest(let request):
            let before = requests.pending?.id
            tell(requests.received(request))
            if let pending = requests.pending, pending.id != before {
                log.info("The PC asks for a \(String(describing: pending.kind))")
                ask(pending)
            }
        case .captureCancel(let cancel):
            log.info("The PC does not want it any more")
            drop(cancel.transferID)
        default:
            return false
        }
        return true
    }

    /// Fenpo came to the front: open the camera for what the PC asked for meanwhile.
    public func appBecameActive() {
        if requests.pending != nil {
            present()
        }
    }

    /// The user closed the camera.
    /// - Parameter id: The request the camera was open for.
    public func refuse(_ id: String) {
        tell(requests.refuse(id))
        close(id)
    }

    /// There is no camera, Fenpo may not use it, or the file could not be made.
    /// - Parameter id: The request the camera was open for.
    public func fail(_ id: String) {
        tell(requests.fail(id))
        close(id)
    }

    /// The camera closes with something taken; its file is made next.
    /// - Returns: `false` when the PC does not want it any more.
    public func taken(_ id: String) -> Bool {
        let isWanted = requests.taken(id)
        close(id)
        return isWanted
    }

    /// Sends the file of a request that was `taken`, once Wi-Fi is there, and deletes its folder.
    /// - Parameters:
    ///   - file: A file in a folder of its own.
    ///   - id: The request.
    public func send(_ file: URL, for id: String) async {
        defer {
            try? FileManager.default.removeItem(at: file.deletingLastPathComponent())
        }
        let size = (try? file.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0
        guard size > 0 else {
            tell(requests.fail(id))
            return
        }
        let outgoing = OutgoingFile(
            name: file.lastPathComponent,
            size: UInt64(size),
            mimeType: TransferPlan.mimeType(forExtension: file.pathExtension),
            url: file
        )
        let end = ContinuousClock.now + CaptureRequests.wifiWithin
        while requests.isSending(id) {
            do {
                try await transfers.send([outgoing], transferID: id)
                requests.sent(id)
                return
            } catch FenpoActionError.cancelled, FenpoActionError.declinedByPC {
                // The PC knows.
                requests.sent(id)
                return
            } catch let error as FenpoActionError where (error == .notConnected || error == .transferFailed) && ContinuousClock.now < end {
                // Also a connection that was already dead when the offer went out.
                try? await Task.sleep(for: .seconds(1))
            } catch {
                log.error("Not sent: \(String(describing: error))")
                tell(requests.fail(id))
            }
        }
    }

    /// A new folder for the file of one request.
    public nonisolated static func newFolder() throws -> URL {
        let folder = parent.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        return folder
    }

    // MARK: - Private

    private nonisolated static var parent: URL {
        FileManager.default.temporaryDirectory.appendingPathComponent("Capture", isDirectory: true)
    }

    /// Files of a Fenpo that iOS ended before they were sent: nothing leads back to them.
    private nonisolated static func removeLeftovers() {
        try? FileManager.default.removeItem(at: parent)
    }

    private func ask(_ pending: PendingCapture) {
        limit?.cancel()
        limit = nil
        guard isCameraBusy?() != true else {
            log.info("The camera is in use as the PC's webcam")
            fail(pending.id)
            return
        }
        guard UIApplication.shared.applicationState != .active else {
            present()
            return
        }
        // The camera of the request before this one.
        presented = nil
        limit = Task { [weak self] in
            try? await Task.sleep(for: CaptureRequests.openWithin)
            if !Task.isCancelled {
                self?.drop(pending.id)
            }
        }
        Task {
            let settings = await UNUserNotificationCenter.current().notificationSettings()
            guard requests.pending == pending else {
                return
            }
            guard [.authorized, .provisional, .ephemeral].contains(settings.authorizationStatus) else {
                log.info("Fenpo may not show notifications: nobody can be asked")
                fail(pending.id)
                return
            }
            let content = UNMutableNotificationContent()
            content.title = pending.kind == .photo ? String(localized: "capture.notification.photo") : String(localized: "capture.notification.document")
            content.body = String(localized: "capture.notification.body")
            content.sound = .default
            content.interruptionLevel = .active
            try? await UNUserNotificationCenter.current().add(UNNotificationRequest(identifier: CaptureRequests.notificationID, content: content, trigger: nil))
            // It was opened or given up while iOS added it.
            if requests.pending != pending {
                removeNotification()
            }
        }
    }

    private func present() {
        limit?.cancel()
        limit = nil
        removeNotification()
        tell(requests.open())
        presented = requests.pending
    }

    /// Fenpo goes to another PC: this one hears that nothing comes, and is forgotten with its requests.
    func leavePC() {
        if let id = requests.pending?.id {
            tell(requests.refuse(id))
        }
        for id in requests.forgetPC() {
            transfers.cancel(id)
        }
        limit?.cancel()
        limit = nil
        removeNotification()
        if presented != nil {
            presented = nil
        }
    }

    /// The PC gave up, or nobody opened the camera in time.
    private func drop(_ id: String) {
        let wasPresented = presented?.id == id
        if requests.isSending(id) {
            transfers.cancel(id)
        }
        requests.dropped(id)
        close(id)
        if wasPresented {
            onGivenUp?()
        }
    }

    private func close(_ id: String) {
        guard requests.pending == nil else {
            return
        }
        limit?.cancel()
        limit = nil
        removeNotification()
        if presented?.id == id {
            presented = nil
        }
    }

    private func removeNotification() {
        let center = UNUserNotificationCenter.current()
        center.removeDeliveredNotifications(withIdentifiers: [CaptureRequests.notificationID])
        center.removePendingNotificationRequests(withIdentifiers: [CaptureRequests.notificationID])
    }

    private func tell(_ statuses: [Fenpo_V1_CaptureStatus]) {
        for status in statuses {
            report?(.captureStatus(status))
        }
    }
}
#endif
