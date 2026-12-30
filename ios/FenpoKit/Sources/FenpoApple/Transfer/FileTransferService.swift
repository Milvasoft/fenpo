#if os(iOS)
import CryptoKit
import FenpoCore
import FenpoProtocol
import Foundation
import UserNotifications

/// File transfers in both directions over the Wi-Fi data channel (protocol/README.md, "File transfer").
/// The phone opens every data connection. Also used by the share extension with its own channel.
///
/// A transfer whose connection breaks goes on where it stopped (protocol/README.md, "Resuming"): the
/// sender's side connects again and repeats its offer, the receiver's side keeps the bytes it has.
@MainActor
public final class FileTransferService {
    /// What an offer of the photo backup led to.
    public enum BackupResult: Equatable, Sendable {
        /// The PC has the item now.
        case sent

        /// The PC had it before.
        case alreadyThere
    }

    /// Transfers in progress, by transfer id.
    public private(set) var active: [String: ActiveTransfer] = [:] {
        didSet {
            onChange?()
        }
    }

    /// Something moves or waits to go on by itself; what is paused does not count.
    public var isMoving: Bool {
        active.values.contains { !$0.isPaused }
    }

    /// Called when a transfer starts, moves or ends.
    public var onChange: (() -> Void)?

    private let wifi: WiFiChannel
    private let store: TransferStore
    private let partials: PartialTransferStore
    private var cancelled: Set<String> = []
    /// Cancellations on their way to the PC.
    private var telling = 0
    private var outgoing: [String: Outgoing] = [:]
    private var incoming: [String: Incoming] = [:]
    /// Interrupted transfers from the PC: each ends by itself when the PC does not go on with it.
    private var givingUp: [String: Task<Void, Never>] = [:]
    /// The paused transfers, and what the PC does not know about them yet.
    private var holds = TransferHolds()
    /// The files of paused transfers from the PC, for the history.
    private var heldFiles: [String: (names: [String], sizes: [UInt64])] = [:]
    /// Files the phone asked for (`FileFetch`), by the transfer id it chose: where each goes and who
    /// waits for it.
    private var requested: [String: Requested] = [:]
    private let log = FenpoLog("Transfer")

    private struct Requested {
        let destination: URL
        let continuation: CheckedContinuation<Void, any Error>
        var offered = false
    }

    private nonisolated static let chunkSize = 256 * 1024
    private static let reportEvery: UInt64 = 1024 * 1024
    /// How long the PC may take to say that it has everything.
    private static let verdictLimit: Duration = .seconds(120)
    /// How long nothing may move after the session went on over another connection.
    private static let standstillLimit: Duration = .seconds(3)
    /// Longer than any transfer; what limits it is `ResumeWindow`.
    private static let noLimit: Duration = .seconds(86_400)

    /// Creates the service.
    /// - Parameters:
    ///   - wifi: Control channel the negotiation runs on.
    ///   - store: History.
    public init(wifi: WiFiChannel, store: TransferStore = TransferStore()) {
        self.wifi = wifi
        self.store = store
        let caches = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
        partials = PartialTransferStore(folder: caches.appendingPathComponent("Incoming", isDirectory: true))
        restoreHeld()
    }

    // MARK: - Phone to PC

    /// The PC a transfer that starts now goes to.
    public var activePCID: String? {
        wifi.activePCID
    }

    /// Offers files to the PC and streams them once accepted.
    /// - Parameters:
    ///   - files: Files in order. They have to stay until this returns.
    ///   - transferID: The PC's id when it asked for these files (`PhotoFetch`), so it accepts them
    ///     without asking its user; a new one otherwise.
    ///   - destinationPath: A folder in the PC's shared folders instead of its download folder.
    ///   - pcID: The PC they are meant for, when that was decided before; the active one otherwise. They
    ///     never go to another.
    ///   - thrown: How the user threw them, for a PC that shows it.
    public func send(_ files: [OutgoingFile], transferID: String? = nil, destinationPath: String? = nil, to pcID: String? = nil, thrown: Fenpo_V1_PhotoThrow? = nil) async throws {
        guard !files.isEmpty else {
            throw FenpoActionError.emptyText
        }
        let id = transferID ?? UUID().uuidString
        var offer = TransferPlan.offer(transferID: id, files: files, thrown: thrown)
        if let destinationPath {
            offer.destinationPath = destinationPath
        }
        let job = try Outgoing(offer: offer, files: files, pcID: pcID ?? activePCID)
        do {
            _ = try await deliver(job)
            record(files.map(\.name), sizes: files.map(\.size), direction: .toPC, outcome: .completed)
            log.info("Sent \(files.count) file(s)")
        } catch {
            let reason = Self.reason(for: error)
            log.error("Sending failed: \(String(describing: error))")
            if job.wasOffered {
                let isChoice = reason == .declinedByPC || reason == .cancelled
                record(files.map(\.name), sizes: files.map(\.size), direction: .toPC, outcome: isChoice ? .cancelled : .failed)
            }
            throw reason
        }
    }

    /// Offers one photo or video for the PC's photo backup. Not in the history: there may be hundreds.
    /// - Parameters:
    ///   - file: The item, with when it was taken.
    ///   - pcID: The PC whose backup it is.
    /// - Throws: `FenpoActionError.declinedByPC` when the PC's backup is off.
    public func sendForBackup(_ file: OutgoingFile, to pcID: String) async throws -> BackupResult {
        let offer = TransferPlan.offer(transferID: UUID().uuidString, files: [file], purpose: .photoBackup)
        let job = try Outgoing(offer: offer, files: [file], pcID: pcID)
        do {
            return try await deliver(job)
        } catch {
            throw Self.reason(for: error)
        }
    }

    /// Stops a transfer in either direction, because the user said so.
    /// - Parameter transferID: Transfer id.
    public func cancel(_ transferID: String) {
        guard active[transferID] != nil else {
            return
        }
        log.info("Transfer cancelled on the iPhone")
        tellCancelled(transferID)
        stop(transferID)
    }

    /// Stops everything that moves or waits, for example before the user disconnects.
    public func cancelAll() {
        for id in active.keys {
            cancel(id)
        }
    }

    /// Fenpo goes to another PC. What moves ends and the PC is told; a paused transfer from the PC stays
    /// on this iPhone for its day, and shows again when that PC is the active one.
    public func leavePC() {
        for (id, transfer) in active {
            guard transfer.isPaused, outgoing[id] == nil, incoming[id] == nil else {
                cancel(id)
                continue
            }
            givingUp.removeValue(forKey: id)?.cancel()
            holds.remove(id)
            heldFiles[id] = nil
            active[id] = nil
        }
    }

    /// Another PC is the active one now: shows the transfers from it that were paused.
    public func pcChanged() {
        restoreHeld()
    }

    /// A PC was removed: what it sent and did not finish goes, too.
    /// - Parameter pcID: The PC.
    public func forgetPC(_ pcID: String) {
        partials.discardAll(from: pcID)
    }

    /// Waits until the PC was told of what was cancelled, but not long: before the channel closes.
    public func cancelsSent() async {
        let limit = ContinuousClock.now + .seconds(1)
        while telling > 0, ContinuousClock.now < limit, !Task.isCancelled {
            try? await Task.sleep(for: .milliseconds(20))
        }
    }

    // MARK: - Pausing

    /// Pauses a transfer in either direction or lets it go on, because the user said so.
    /// - Parameters:
    ///   - transferID: Transfer id.
    ///   - isPaused: Pause it, or let it go on.
    public func setPaused(_ transferID: String, _ isPaused: Bool) {
        guard let transfer = active[transferID], transfer.isPaused != isPaused, transfer.canPause || transfer.isPaused else {
            return
        }
        log.info("Transfer \(isPaused ? "paused" : "goes on"), said the iPhone")
        holds.set(transferID, isPaused: isPaused, byPC: false)
        show(transferID, isPaused: isPaused)
        Task {
            // The PC hears it before the connection closes, so it does not look like a fault.
            await tellPaused(transferID, isPaused)
            apply(transferID, isPaused: isPaused)
        }
    }

    /// The PC's `Hello` arrived: it hears what changed while it was away.
    public func connected() {
        restoreHeld()
        for wish in holds.untold {
            Task {
                await tellPaused(wish.id, wish.isPaused)
            }
        }
    }

    /// The session goes on over another connection. A data connection may still stand on the way that is gone,
    /// and notice that only much later: one on which nothing moves is closed, and the transfer goes on.
    func sessionWentOn() {
        let standing = active.compactMap { id, transfer in
            (outgoing[id]?.movingStream ?? incoming[id]?.movingStream).map { (id: id, stream: $0, bytes: transfer.bytesDone) }
        }
        guard !standing.isEmpty else {
            return
        }
        Task {
            try? await Task.sleep(for: Self.standstillLimit)
            for (id, stream, bytes) in standing where active[id]?.bytesDone == bytes {
                if (outgoing[id]?.movingStream ?? incoming[id]?.movingStream) === stream {
                    log.info("A transfer stands still since the network changed; opening another connection")
                    await stream.cancel()
                }
            }
        }
    }

    /// The PC paused a transfer or lets it go on.
    private func heard(_ pause: Fenpo_V1_TransferPause) {
        let id = pause.transferID
        guard let transfer = active[id], transfer.canPause || transfer.isPaused else {
            return
        }
        log.info("Transfer \(pause.paused ? "paused" : "goes on"), said the PC")
        holds.set(id, isPaused: pause.paused, byPC: true)
        guard transfer.isPaused != pause.paused else {
            return
        }
        show(id, isPaused: pause.paused)
        apply(id, isPaused: pause.paused)
    }

    private func show(_ id: String, isPaused: Bool) {
        active[id]?.isPaused = isPaused
        if isPaused {
            active[id]?.isWaiting = false
        }
    }

    /// Closes the data connection of a paused transfer, or lets it go on: one to the PC is offered
    /// again, one from the PC waits for its offer.
    private func apply(_ id: String, isPaused: Bool) {
        guard active[id] != nil, holds.isPaused(id) == isPaused else {
            // The user changed it meanwhile, or it ended.
            return
        }
        if let job = outgoing[id] {
            if isPaused {
                job.hold()
            } else {
                job.release()
            }
        } else if let job = incoming[id] {
            if isPaused {
                job.hold()
            }
        } else if isPaused {
            keepHeld(id, since: .now)
        } else {
            partials.hold(id, since: nil)
            active[id]?.isWaiting = true
            giveUpLater(id)
        }
    }

    private func tellPaused(_ id: String, _ isPaused: Bool) async {
        var pause = Fenpo_V1_TransferPause()
        pause.transferID = id
        pause.paused = isPaused
        if (try? await wifi.send(.transferPause(pause))) != nil {
            holds.told(id, isPaused: isPaused)
        }
    }

    /// Keeps what is here of a paused transfer from the PC, for at most a day.
    private func keepHeld(_ id: String, since: Date) {
        partials.hold(id, since: since)
        givingUp.removeValue(forKey: id)?.cancel()
        givingUp[id] = Task {
            while !holds.isOver(id) {
                try? await Task.sleep(for: .seconds(60))
                guard !Task.isCancelled else {
                    return
                }
            }
            log.info("Paused for a day; the transfer ends")
            tellCancelled(id)
            stop(id)
        }
    }

    /// Transfers from the active PC that were paused before Fenpo was started again or went to another PC.
    private func restoreHeld() {
        guard let pcID = activePCID else {
            return
        }
        for held in partials.held(from: pcID) where active[held.id] == nil && incoming[held.id] == nil {
            var transfer = ActiveTransfer(id: held.id, firstFileName: held.names[0], fileCount: held.names.count, direction: .fromPC, bytesDone: held.bytesDone, totalBytes: held.sizes.reduce(0, +))
            transfer.isPaused = true
            transfer.canPause = true
            holds.set(held.id, isPaused: true, byPC: true, since: held.since)
            heldFiles[held.id] = (held.names, held.sizes)
            active[held.id] = transfer
            keepHeld(held.id, since: held.since)
        }
    }

    /// Waits while a transfer to the PC is paused.
    private func stayHeld(_ job: Outgoing) async throws {
        let id = job.offer.transferID
        active[id]?.isWaiting = false
        while job.isHeld {
            await job.pause(for: .seconds(60))
            try Task.checkCancellation()
            guard !cancelled.contains(id) else {
                throw FenpoActionError.cancelled
            }
            if holds.isOver(id) {
                log.info("Paused for a day; the transfer ends")
                tellCancelled(id)
                throw FenpoActionError.cancelled
            }
        }
        job.window.restart(at: .now)
        job.schedule.reset()
    }

    /// Runs a transfer to its end, over as many connections as it takes.
    private func deliver(_ job: Outgoing) async throws -> BackupResult {
        let id = job.offer.transferID
        guard activePCID == job.pcID else {
            throw FenpoActionError.pcChanged
        }
        try await wifi.connectIfNeeded()
        guard wifi.pcID == job.pcID else {
            throw FenpoActionError.pcChanged
        }
        guard wifi.session?.supports(.fileTransfer) == true else {
            throw FenpoActionError.unsupportedByPC
        }
        outgoing[id] = job
        var transfer = ActiveTransfer(id: id, firstFileName: job.files[0].name, fileCount: job.files.count, direction: .toPC, totalBytes: job.offer.totalBytes)
        transfer.isBackup = job.offer.purpose == .photoBackup
        active[id] = transfer
        defer {
            outgoing[id] = nil
            active[id] = nil
            cancelled.remove(id)
            holds.remove(id)
        }
        log.info("Offering \(job.files.count) file(s), \(job.offer.totalBytes) bytes")
        while true {
            do {
                return try await attempt(job)
            } catch FenpoActionError.pcChanged {
                throw FenpoActionError.pcChanged
            } catch {
                guard !cancelled.contains(id) else {
                    throw FenpoActionError.cancelled
                }
                // Before the PC said yes there is nothing to go on with.
                guard job.wasAccepted, job.isHeld || Self.isInterruption(error) else {
                    if job.wasAccepted, job.verdict == nil {
                        // A file that cannot be read any more, for example; the PC would wait for the rest.
                        tellCancelled(id)
                    }
                    throw error
                }
                log.info("Sending \(job.isHeld ? "is paused" : "was interrupted") at \(job.bytesDone) bytes: \(String(describing: error))")
            }
            repeat {
                if job.isHeld {
                    try await stayHeld(job)
                }
                active[id]?.isWaiting = true
                try await reconnect(for: job)
            } while job.isHeld
            guard job.isUnchanged else {
                log.error("A file changed during the interruption")
                tellCancelled(id)
                throw FenpoActionError.transferFailed
            }
            active[id]?.isWaiting = false
        }
    }

    /// Connects to the PC again, for as long as the transfer may wait. Returns early when it is paused.
    private func reconnect(for job: Outgoing) async throws {
        while true {
            let pause = job.schedule.next()
            // The session goes on: there is nothing to wait for before the first try.
            await job.pause(for: wifi.goesOn && pause == ReconnectSchedule.waits[0] ? .zero : pause)
            try Task.checkCancellation()
            guard !cancelled.contains(job.offer.transferID) else {
                throw FenpoActionError.cancelled
            }
            guard !job.isHeld else {
                return
            }
            guard !job.window.isOver(at: .now) else {
                log.error("No new byte for too long; giving up")
                tellCancelled(job.offer.transferID)
                throw FenpoActionError.transferFailed
            }
            guard activePCID == job.pcID else {
                throw FenpoActionError.pcChanged
            }
            do {
                try await wifi.connectIfNeeded()
                guard !cancelled.contains(job.offer.transferID) else {
                    // It could not be told before.
                    tellCancelled(job.offer.transferID)
                    throw FenpoActionError.cancelled
                }
                return
            } catch FenpoActionError.cancelled {
                throw FenpoActionError.cancelled
            } catch {
                guard !wifi.isForgottenByPC else {
                    throw error
                }
            }
        }
    }

    /// Offers the files and streams what the PC does not have yet, over one data connection.
    private func attempt(_ job: Outgoing) async throws -> BackupResult {
        let id = job.offer.transferID
        // Without a connection the next lines say so.
        guard wifi.pcID == nil || wifi.pcID == job.pcID else {
            throw FenpoActionError.pcChanged
        }
        let wifi = wifi
        let answer = Task {
            try await wifi.next(timeout: .seconds(120)) { envelope in
                if case .transferAccept(let accept) = envelope.body {
                    return accept.transferID == id
                }
                return false
            }
        }
        job.wait = answer
        defer {
            answer.cancel()
        }
        try await wifi.send(.transferOffer(job.offer))
        job.wasOffered = true
        guard case .transferAccept(let accept) = try await answer.value.body, accept.accepted else {
            throw FenpoActionError.declinedByPC
        }
        if accept.alreadyHave {
            return .alreadyThere
        }
        guard let start = TransferPlan.position(of: accept.resumeFrom, sizes: job.files.map(\.size)) else {
            log.error("The PC wants to go on after the end")
            throw FenpoActionError.transferFailed
        }
        job.wasAccepted = true
        active[id]?.canPause = job.offer.canResume && job.offer.purpose != .photoBackup && wifi.session?.supports(.transferPause) == true
        if accept.resumeFrom > 0 {
            log.info("Going on at \(accept.resumeFrom) bytes")
        }

        let stream = try await wifi.openStream()
        job.stream = stream
        let verdict = Task { () -> Fenpo_V1_Envelope in
            do {
                let envelope = try await wifi.next(timeout: Self.noLimit) { envelope in
                    if case .transferProgress(let progress) = envelope.body {
                        return progress.transferID == id && progress.state != .inProgress && progress.state != .unspecified
                    }
                    return false
                }
                job.verdict = envelope.transferProgress.state
                return envelope
            } catch {
                // Without the control connection the PC is gone; the stream might notice much later.
                await stream.cancel()
                throw error
            }
        }
        job.wait = verdict
        let stall = Task {
            while !job.window.isOver(at: .now) {
                try await Task.sleep(for: .seconds(15))
            }
            await stream.cancel()
        }
        defer {
            verdict.cancel()
            stall.cancel()
        }
        do {
            try await write(job, from: start, offset: accept.resumeFrom, to: stream)
            let timer = Task {
                try await Task.sleep(for: Self.verdictLimit)
                verdict.cancel()
            }
            defer {
                timer.cancel()
            }
            _ = try await verdict.value
            await stream.drain(timeout: .seconds(3))
            await stream.cancel()
        } catch {
            await stream.cancel()
            try Task.checkCancellation()
            // The PC closes the stream when it stops the transfer; its reason may come a moment later.
            if job.verdict == nil {
                try? await Task.sleep(for: .seconds(1))
            }
            if job.verdict == nil {
                if error is CancellationError {
                    throw TimeoutError(duration: Self.verdictLimit)
                }
                throw error
            }
        }
        switch job.verdict {
        case .completed:
            return .sent
        case .cancelled:
            throw FenpoActionError.cancelled
        default:
            throw FenpoActionError.transferFailed
        }
    }

    private func write(_ job: Outgoing, from start: (fileIndex: Int, inFile: UInt64), offset: UInt64, to stream: TLSControlConnection) async throws {
        let id = job.offer.transferID
        job.movingStream = stream
        defer {
            job.movingStream = nil
        }
        try await stream.sendRaw(Data(try TransferPlan.headerFrame(transferID: id, offset: offset)))
        var written = offset
        active[id]?.bytesDone = written
        active[id]?.filesDone = start.fileIndex
        for (index, file) in job.files.enumerated().dropFirst(start.fileIndex) {
            let handle = try FileHandle(forReadingFrom: file.url)
            defer {
                try? handle.close()
            }
            if index == start.fileIndex, start.inFile > 0 {
                try handle.seek(toOffset: start.inFile)
            }
            while let chunk = try handle.read(upToCount: Self.chunkSize), !chunk.isEmpty {
                guard !cancelled.contains(id), !job.isHeld, job.verdict == nil else {
                    throw FenpoActionError.cancelled
                }
                try await stream.sendRaw(chunk)
                wifi.noteActivity()
                written += UInt64(chunk.count)
                job.moved(to: written)
                active[id]?.bytesDone = written
            }
            active[id]?.filesDone += 1
        }
    }

    /// The connection went, not the transfer.
    private static func isInterruption(_ error: any Error) -> Bool {
        error is TLSConnectionError || error is WiFiChannel.Error || error is TimeoutError || error as? FenpoActionError == .notConnected
    }

    private static func reason(for error: any Error) -> FenpoActionError {
        if let error = error as? FenpoActionError {
            return error
        }
        return error is CancellationError ? .cancelled : .transferFailed
    }

    /// Tells the PC to throw away what it kept, if it can be told.
    private func tellCancelled(_ transferID: String) {
        var cancel = Fenpo_V1_TransferCancel()
        cancel.transferID = transferID
        telling += 1
        Task {
            _ = try? await wifi.send(.transferCancel(cancel))
            telling -= 1
        }
    }

    // MARK: - Files the phone asks for

    /// Asks the PC for a file in its shared folders and waits until it is written to `destination`.
    /// Not in the history and without a notification: the File Provider shows it.
    /// - Parameters:
    ///   - path: Path in the PC's shared folders.
    ///   - destination: Where the file goes.
    public func fetch(path: String, to destination: URL) async throws {
        try await wifi.connectIfNeeded()
        let id = UUID().uuidString
        let wifi = wifi
        try await withCheckedThrowingContinuation { (continuation: CheckedContinuation<Void, any Error>) in
            requested[id] = Requested(destination: destination, continuation: continuation)
            Task {
                var fetch = Fenpo_V1_FileFetch()
                fetch.path = path
                fetch.transferID = id
                do {
                    _ = try await wifi.send(.fileFetch(fetch))
                } catch {
                    self.finishRequested(id, error: FenpoActionError.notConnected)
                }
            }
            Task {
                // The offer must come soon; the transfer itself may take as long as it takes.
                try? await Task.sleep(for: .seconds(30))
                if self.requested[id]?.offered == false {
                    self.log.error("No offer for a requested file")
                    self.finishRequested(id, error: FenpoActionError.transferFailed)
                }
            }
        }
    }

    private func finishRequested(_ id: String, error: (any Error)?) {
        guard let request = requested.removeValue(forKey: id) else {
            return
        }
        if let error {
            request.continuation.resume(throwing: error)
        } else {
            request.continuation.resume()
        }
    }

    // MARK: - PC to phone

    /// Handles transfer messages from the PC; returns whether it took the message.
    /// - Parameter envelope: Message from the control channel.
    @discardableResult
    public func handle(_ envelope: Fenpo_V1_Envelope) -> Bool {
        switch envelope.body {
        case .transferOffer(let offer):
            start(offer)
            return true
        case .transferProgress(let progress):
            if active[progress.transferID]?.direction == .toPC, progress.state == .inProgress {
                // The PC counts what it received; prefer it to what was written into the socket.
                active[progress.transferID]?.bytesDone = progress.bytesDone
            }
            return true
        case .transferPause(let pause):
            heard(pause)
            return true
        case .transferCancel(let cancel):
            log.info("Transfer cancelled on the PC")
            stop(cancel.transferID)
            return true
        default:
            return false
        }
    }

    /// Ends a transfer that moves, or throws away one that was interrupted.
    private func stop(_ id: String) {
        if let job = outgoing[id] {
            cancelled.insert(id)
            job.stop()
        } else if let job = incoming[id] {
            cancelled.insert(id)
            job.stop()
        } else {
            partials.cancel(id)
            holds.remove(id)
            let files = heldFiles.removeValue(forKey: id)
            if let transfer = active[id] {
                givingUp.removeValue(forKey: id)?.cancel()
                active[id] = nil
                record(files?.names ?? [transfer.firstFileName], sizes: files?.sizes ?? [transfer.totalBytes], direction: .fromPC, outcome: .cancelled)
            }
        }
    }

    private func start(_ offer: Fenpo_V1_TransferOffer) {
        let id = offer.transferID
        guard !offer.files.isEmpty else {
            return
        }
        if holds.isPaused(id), holds.isUntold(id) {
            // Paused here while the PC was away: it hears that now instead of a yes.
            Task {
                await tellPaused(id, true)
            }
            return
        }
        // An offer of a paused transfer means that it goes on.
        holds.remove(id)
        partials.hold(id, since: nil)
        // The PC noticed an interruption that this side has not seen yet: its new offer counts.
        let previous = incoming[id]
        previous?.isReplaced = true
        previous?.stop()
        let job = Incoming()
        incoming[id] = job
        job.task = Task {
            await previous?.task?.value
            await receive(offer, job: job)
            if incoming[id] === job {
                incoming[id] = nil
                cancelled.remove(id)
            }
        }
    }

    private func receive(_ offer: Fenpo_V1_TransferOffer, job: Incoming) async {
        let id = offer.transferID
        let files = offer.files
        log.info("PC offers \(files.count) file(s), \(offer.totalBytes) bytes")
        givingUp.removeValue(forKey: id)?.cancel()
        guard !partials.isCancelled(id) else {
            log.info("It was cancelled here before")
            var accept = Fenpo_V1_TransferAccept()
            accept.transferID = id
            _ = try? await wifi.send(.transferAccept(accept))
            return
        }
        var transfer = ActiveTransfer(id: id, firstFileName: files[0].name, fileCount: files.count, direction: .fromPC, totalBytes: offer.totalBytes)
        transfer.canPause = offer.canResume && requested[id] == nil && wifi.session?.supports(.transferPause) == true
        active[id] = transfer
        heldFiles[id] = nil
        requested[id]?.offered = true
        // A file the phone asked for goes where the asker wants it, and only that one file.
        let destination = requested[id]?.destination
        guard destination == nil || files.count == 1 else {
            log.error("A requested transfer offered \(files.count) files")
            active[id] = nil
            finishRequested(id, error: FenpoActionError.transferFailed)
            return
        }

        var hadArrived = false
        do {
            let partial = try partials.open(offer, from: wifi.pcID)
            hadArrived = partial.isFinished
            let stream = try await accept(offer, partial: partial, job: job)
            defer {
                Task {
                    await stream.cancel()
                }
            }
            if partial.isFinished {
                // The PC did not hear that everything had arrived.
                try await report(id, bytes: offer.totalBytes, state: .completed)
                active[id] = nil
            } else {
                try await read(files, partial: partial, from: stream, of: job)
                try await check(files, in: partial)
                let names = try place(files, of: partial, at: destination)
                partials.finish(id)
                holds.remove(id)
                try? await report(id, bytes: offer.totalBytes, state: .completed)
                active[id] = nil
                await received(files, names: names, destination: destination, transferID: id)
            }
            await stream.drain(timeout: .seconds(5))
        } catch {
            guard !hadArrived else {
                // The files are in their place; only the PC may still not know.
                active[id] = nil
                return
            }
            await failed(offer, job: job, error: error)
        }
    }

    /// Accepts the offer and opens the data connection, which starts after the bytes that are here.
    private func accept(_ offer: Fenpo_V1_TransferOffer, partial: PartialTransfer, job: Incoming) async throws -> TLSControlConnection {
        var accept = Fenpo_V1_TransferAccept()
        accept.transferID = offer.transferID
        accept.accepted = true
        accept.resumeFrom = partial.resumeFrom
        try await wifi.send(.transferAccept(accept))
        if partial.resumeFrom > 0 {
            log.info("Going on at \(partial.resumeFrom) bytes")
        }
        let stream = try await wifi.openStream()
        job.stream = stream
        do {
            guard !job.isStopped else {
                throw FenpoActionError.cancelled
            }
            try await stream.sendRaw(Data(try TransferPlan.headerFrame(transferID: offer.transferID, offset: partial.resumeFrom)))
        } catch {
            await stream.cancel()
            throw error
        }
        return stream
    }

    /// Writes the stream into the partial files until every byte is there.
    private func read(_ files: [Fenpo_V1_FileInfo], partial: PartialTransfer, from stream: TLSControlConnection, of job: Incoming) async throws {
        let id = partial.id
        job.movingStream = stream
        defer {
            job.movingStream = nil
        }
        var handles: [FileHandle] = []
        defer {
            for handle in handles {
                try? handle.close()
            }
        }
        for url in partial.files {
            let handle = try FileHandle(forWritingTo: url)
            handles.append(handle)
            try handle.seekToEnd()
        }
        let wifi = wifi
        let control = Task {
            do {
                _ = try await wifi.next(timeout: Self.noLimit) { _ in false }
            } catch is CancellationError {
                return
            } catch {
                // Without the control connection the PC is gone; the stream might notice much later.
                await stream.cancel()
            }
        }
        defer {
            control.cancel()
        }
        var splitter = IncomingFileSplitter(sizes: files.map(\.size), startingAt: partial.resumeFrom)
        var lastReport = splitter.bytesDone
        active[id]?.bytesDone = splitter.bytesDone
        active[id]?.filesDone = splitter.currentFileIndex
        while !splitter.isComplete {
            guard let data = try await stream.receiveRaw() else {
                throw TLSConnectionError.closed
            }
            guard !cancelled.contains(id) else {
                throw FenpoActionError.cancelled
            }
            wifi.noteActivity()
            for piece in splitter.consume(Array(data)) {
                try handles[piece.fileIndex].write(contentsOf: piece.bytes)
                if piece.completesFile {
                    active[id]?.filesDone += 1
                }
            }
            active[id]?.bytesDone = splitter.bytesDone
            if splitter.bytesDone - lastReport >= Self.reportEvery {
                lastReport = splitter.bytesDone
                try await report(id, bytes: splitter.bytesDone, state: .inProgress)
            }
        }
    }

    /// Compares each file with the hash the PC gave, if it gave one: the whole file, also what came
    /// before an interruption.
    private func check(_ files: [Fenpo_V1_FileInfo], in partial: PartialTransfer) async throws {
        for (index, file) in files.enumerated() where !file.sha256.isEmpty {
            guard try await Self.sha256(of: partial.files[index]) == file.sha256 else {
                log.error("SHA-256 mismatch in file \(index)")
                throw FenpoActionError.transferFailed
            }
        }
    }

    private nonisolated static func sha256(of url: URL) async throws -> Data {
        let handle = try FileHandle(forReadingFrom: url)
        defer {
            try? handle.close()
        }
        var hasher = SHA256()
        while let chunk = try handle.read(upToCount: chunkSize), !chunk.isEmpty {
            hasher.update(data: chunk)
        }
        return Data(hasher.finalize())
    }

    /// Moves the complete files to the inbox, or where the asker wants the one it asked for.
    /// - Returns: The names they got.
    private func place(_ files: [Fenpo_V1_FileInfo], of partial: PartialTransfer, at destination: URL?) throws -> [String] {
        let inbox = destination?.deletingLastPathComponent() ?? TransferStore.inboxURL
        try FileManager.default.createDirectory(at: inbox, withIntermediateDirectories: true)
        if let destination {
            try FileManager.default.moveItem(at: partial.files[0], to: destination)
            return [destination.lastPathComponent]
        }
        var taken = Set((try? FileManager.default.contentsOfDirectory(atPath: inbox.path)) ?? [])
        return try zip(files, partial.files).map { file, url in
            let name = TransferPlan.safeFileName(file.name, existing: taken)
            taken.insert(name)
            try FileManager.default.moveItem(at: url, to: inbox.appendingPathComponent(name))
            return name
        }
    }

    private func received(_ files: [Fenpo_V1_FileInfo], names: [String], destination: URL?, transferID: String) async {
        guard destination == nil else {
            log.info("Received a requested file")
            finishRequested(transferID, error: nil)
            return
        }
        store.add(zip(files, names).reversed().map { file, name in
            TransferRecord(fileName: name, direction: .fromPC, date: Date(), outcome: .completed, size: file.size, localFileName: name)
        })
        onChange?()
        log.info("Received \(files.count) file(s)")
        notifyReceived(count: files.count, firstName: names[0])
        if IncomingPhotos.isEnabled(in: UserDefaults(suiteName: FenpoIdentifiers.appGroup)) {
            await PhotoLibrarySaver.save(names.map { TransferStore.inboxURL.appendingPathComponent($0) })
        }
    }

    /// Keeps the bytes of an interrupted transfer when the PC can go on with it, ends it otherwise.
    private func failed(_ offer: Fenpo_V1_TransferOffer, job: Incoming, error: any Error) async {
        let id = offer.transferID
        guard !job.isReplaced else {
            return
        }
        let isCancelled = cancelled.contains(id)
        if job.isHeld || holds.isPaused(id), !isCancelled {
            log.info("Receiving is paused")
            heldFiles[id] = (offer.files.map(\.name), offer.files.map(\.size))
            if holds.isPaused(id) {
                active[id]?.isWaiting = false
                keepHeld(id, since: .now)
            } else {
                // The user let it go on before the connection had closed.
                active[id]?.isWaiting = true
                giveUpLater(id)
            }
            return
        }
        log.error("Receiving \(isCancelled ? "cancelled" : "failed"): \(String(describing: error))")
        if offer.canResume, requested[id] == nil, !isCancelled, Self.isInterruption(error) {
            active[id]?.isWaiting = true
            heldFiles[id] = (offer.files.map(\.name), offer.files.map(\.size))
            giveUpLater(id)
            return
        }
        let bytes = active[id]?.bytesDone ?? 0
        active[id] = nil
        if isCancelled {
            partials.cancel(id)
        } else {
            partials.discard(id)
        }
        if requested[id] != nil {
            // The Files app asks again by itself, with a new id.
            finishRequested(id, error: FenpoActionError.transferFailed)
            tellCancelled(id)
            return
        }
        try? await report(id, bytes: bytes, state: isCancelled ? .cancelled : .failed)
        record(offer.files.map(\.name), sizes: offer.files.map(\.size), direction: .fromPC, outcome: isCancelled ? .cancelled : .failed)
    }

    /// Ends an interrupted transfer from the PC when the PC does not go on with it.
    private func giveUpLater(_ id: String) {
        givingUp.removeValue(forKey: id)?.cancel()
        givingUp[id] = Task {
            try? await Task.sleep(for: ResumeWindow.limit)
            guard !Task.isCancelled else {
                return
            }
            givingUp[id] = nil
            active[id] = nil
            holds.remove(id)
            log.info("The PC did not go on with an interrupted transfer")
            if let files = heldFiles.removeValue(forKey: id) {
                record(files.names, sizes: files.sizes, direction: .fromPC, outcome: .failed)
            }
        }
    }

    private func report(_ id: String, bytes: UInt64, state: Fenpo_V1_TransferState) async throws {
        var progress = Fenpo_V1_TransferProgress()
        progress.transferID = id
        progress.bytesDone = bytes
        progress.state = state
        try await wifi.send(.transferProgress(progress))
    }

    private func record(_ names: [String], sizes: [UInt64], direction: TransferRecord.Direction, outcome: TransferRecord.Outcome) {
        store.add(zip(names, sizes).reversed().map { name, size in
            TransferRecord(fileName: name, direction: direction, date: Date(), outcome: outcome, size: size)
        })
    }

    private func notifyReceived(count: Int, firstName: String) {
        let content = UNMutableNotificationContent()
        content.title = String(localized: "transfer.notification.title")
        content.body = count == 1 ? firstName : String(localized: "transfer.notification.body \(count)")
        let request = UNNotificationRequest(identifier: "com.fenpo.transfer.\(UUID().uuidString)", content: content, trigger: nil)
        UNUserNotificationCenter.current().add(request)
    }
}

/// One transfer to the PC, over as many connections as it takes.
@MainActor
private final class Outgoing {
    let offer: Fenpo_V1_TransferOffer
    let files: [OutgoingFile]
    /// The only PC it goes to.
    let pcID: String?
    var window = ResumeWindow(now: .now)
    var schedule = ReconnectSchedule()

    /// The PC got the offer, so the transfer belongs in the history.
    var wasOffered = false

    /// The PC said yes once: from here on an interruption is not the end.
    var wasAccepted = false

    /// The transfer is paused.
    private(set) var isHeld = false

    /// How the PC says the transfer ended.
    var verdict: Fenpo_V1_TransferState?

    /// What the current attempt waits for and writes to.
    var wait: Task<Fenpo_V1_Envelope, any Error>?
    var stream: TLSControlConnection?

    /// The same while bytes should be moving on it.
    var movingStream: TLSControlConnection?
    private var pausing: Task<Void, Never>?

    private(set) var bytesDone: UInt64 = 0
    private let fingerprints: [FileFingerprint]

    init(offer: Fenpo_V1_TransferOffer, files: [OutgoingFile], pcID: String?) throws {
        self.offer = offer
        self.files = files
        self.pcID = pcID
        fingerprints = try files.map { try FileFingerprint(of: $0.url) }
    }

    /// The files are still the ones that were offered.
    var isUnchanged: Bool {
        (try? files.map { try FileFingerprint(of: $0.url) }) == fingerprints
    }

    func moved(to bytes: UInt64) {
        if bytes > bytesDone {
            schedule.reset()
        }
        bytesDone = bytes
        window.moved(to: bytes, at: .now)
    }

    /// Waits before the next connection, unless the transfer is stopped.
    func pause(for duration: Duration) async {
        let pause = Task {
            _ = try? await Task.sleep(for: duration)
        }
        pausing = pause
        await withTaskCancellationHandler {
            await pause.value
        } onCancel: {
            pause.cancel()
        }
    }

    /// Closes the connection and waits for `release()`.
    func hold() {
        isHeld = true
        stop()
    }

    func release() {
        isHeld = false
        pausing?.cancel()
    }

    func stop() {
        wait?.cancel()
        pausing?.cancel()
        if let stream {
            Task {
                await stream.cancel()
            }
        }
    }
}

/// One offer from the PC while its files arrive.
@MainActor
private final class Incoming {
    var task: Task<Void, Never>?
    var stream: TLSControlConnection?

    /// The same while bytes should be moving on it.
    var movingStream: TLSControlConnection?

    /// The PC offered the transfer again: that offer goes on, this one leaves no trace.
    var isReplaced = false
    private(set) var isStopped = false

    /// The connection closed because the transfer is paused.
    private(set) var isHeld = false

    func hold() {
        isHeld = true
        stop()
    }

    func stop() {
        isStopped = true
        if let stream {
            Task {
                await stream.cancel()
            }
        }
    }
}
#endif
