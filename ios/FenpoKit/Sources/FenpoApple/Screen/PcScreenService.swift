#if os(iOS)
import AVFoundation
import FenpoCore
import FenpoProtocol
import Foundation
import UIKit

/// The PC's screen on this iPhone while its user looks at it (protocol/README.md, "The PC's screen on
/// the phone"), or a second screen of the PC as large as the iPhone's.
@MainActor
public final class PcScreenService {
    /// What the screen shows about it.
    public struct State: Equatable, Sendable {
        /// Where it stands.
        public var phase: PcScreenSession.Phase

        /// The PC's monitors.
        public var monitors: [PCMonitor]

        /// The number of the one shown.
        public var monitor: UInt32

        /// Size of the picture in its own pixels; zero before the first one.
        public var pictureSize: CGSize

        /// The iPhone is a second screen of the PC.
        public var isExtra: Bool

        /// Creates a state.
        public init(phase: PcScreenSession.Phase = .off, monitors: [PCMonitor] = [], monitor: UInt32 = 0, pictureSize: CGSize = .zero, isExtra: Bool = false) {
            self.phase = phase
            self.monitors = monitors
            self.monitor = monitor
            self.pictureSize = pictureSize
            self.isExtra = isExtra
        }
    }

    /// The state now.
    public var state: State {
        State(phase: session.phase, monitors: session.monitors, monitor: session.monitor, pictureSize: pictureSize, isExtra: session.isExtra)
    }

    /// Called when `state` changes.
    public var onChange: (() -> Void)?

    /// Shows the picture; the view puts it in place.
    public private(set) lazy var layer: AVSampleBufferDisplayLayer = {
        let layer = AVSampleBufferDisplayLayer()
        layer.videoGravity = .resize
        return layer
    }()

    private static let answerLimit: Duration = .seconds(10)
    /// The PC gives its user 60 seconds.
    private static let userLimit: Duration = .seconds(75)
    /// A turn of the iPhone comes in steps; the PC is asked once it rests.
    private static let restTime: Duration = .milliseconds(600)
    /// Pictures a second: as many as the display shows, more would only cost battery.
    private static let rates = 60...120
    /// The largest picture wanted.
    private static let longestSide: UInt32 = 1_920
    private let wifi: WiFiChannel
    private var session = PcScreenSession()
    private var pictureSize = CGSize.zero
    private var format: CMVideoFormatDescription?
    private var intake: ScreenIntake?
    private var connection: TLSControlConnection?
    private var showing: Task<Void, Never>?
    private var answerTimer: Task<Void, Never>?
    private var watch: Task<Void, Never>?
    private var turning: Task<Void, Never>?
    private var lastKeyFrameRequest: ContinuousClock.Instant?
    private let log = FenpoLog("Screen")

    /// Creates the service.
    /// - Parameter wifi: Control channel; the media connection goes to the same PC.
    public init(wifi: WiFiChannel) {
        self.wifi = wifi
    }

    /// The user opened the screen, or tries again.
    public func begin() {
        guard FeatureAccess.isAvailable(.pcScreen) else {
            return
        }
        noteOffer()
        perform(session.begin(isConnected: wifi.state == .connected))
    }

    /// The user opened a second screen on the iPhone, or goes there from the PC's screen and back.
    /// - Parameter size: Size of the second screen; `nil` for the PC's own.
    public func show(extra size: ExtraScreenSize?) {
        guard FeatureAccess.isAvailable(.pcScreen), size == nil || FeatureAccess.isAvailable(.extraScreen) else {
            return
        }
        turning?.cancel()
        noteOffer()
        perform(session.show(extra: size, isConnected: wifi.state == .connected))
    }

    /// The area of the iPhone's screen changed: a second screen follows once it rests.
    /// - Parameter size: Measures it, once it rests.
    public func turned(to size: @escaping @MainActor () -> ExtraScreenSize?) {
        turning?.cancel()
        guard session.extra != nil else {
            return
        }
        turning = Task { [weak self] in
            try? await Task.sleep(for: Self.restTime)
            guard let self, !Task.isCancelled, let size = size() else {
                return
            }
            perform(session.turned(to: size))
        }
    }

    /// The user closed the screen.
    public func end() {
        turning?.cancel()
        turning = nil
        perform(session.end())
        clear()
    }

    /// Shows another monitor.
    /// - Parameter number: Its number.
    public func choose(_ number: UInt32) {
        perform(session.choose(number))
    }

    /// Handles the PC's messages about its screen; returns whether it took the message.
    /// - Parameter envelope: Message from a channel.
    func handle(_ envelope: Fenpo_V1_Envelope) -> Bool {
        guard case .pcScreenStatus(let status) = envelope.body else {
            return false
        }
        log.info("PC screen: \(String(describing: status.state)), \(status.monitors.count) monitor(s)\(status.extra ? ", second screen" : "")")
        perform(session.pcSaid(status))
        if session.phase == .waitingForUser {
            giveUp(after: Self.userLimit)
        }
        return true
    }

    /// The connection to the PC is up.
    func connected() {
        noteOffer()
        perform(session.connected())
    }

    /// The connection to the PC closed.
    func disconnected() {
        perform(session.disconnected())
    }

    /// The session goes on over another connection: the picture follows it.
    func sessionWentOn() async {
        if let connection, await wifi.leaves(behind: connection) {
            // Its reader opens another one for the same stream.
            await connection.cancel()
        }
    }

    /// Fenpo came to the front.
    func appBecameActive() {
        noteOffer()
        perform(session.comeBack(isConnected: wifi.state == .connected))
    }

    /// Fenpo went to the background, where nobody sees the picture.
    func appEnteredBackground() {
        perform(session.leave())
    }

    // MARK: - Private

    private func noteOffer() {
        session.isOffered = [.ready, .ask].contains(PCScreenAccess.find(in: wifi.session, hasWiFi: true)) || wifi.session == nil
    }

    private func giveUp(after limit: Duration) {
        answerTimer?.cancel()
        answerTimer = Task { [weak self] in
            try? await Task.sleep(for: limit)
            guard let self, !Task.isCancelled else {
                return
            }
            perform(session.unanswered())
        }
    }

    private func perform(_ actions: [PcScreenSession.Action]) {
        if session.phase != .asking {
            answerTimer?.cancel()
            answerTimer = nil
        }
        for action in actions {
            switch action {
            case .start(let monitor):
                start(monitor, extra: nil)
            case .startExtra(let size):
                start(0, extra: size)
            case .stop:
                send(.pcScreenStop(Fenpo_V1_PcScreenStop()))
            case .open(let id):
                showing = Task { [weak self] in
                    await self?.show(id)
                }
            case .close:
                close()
            }
        }
        onChange?()
    }

    private func start(_ monitor: UInt32, extra: ExtraScreenSize?) {
        var largest = Fenpo_V1_VideoFormat()
        largest.codec = .h264
        largest.width = extra?.width ?? Self.longestSide
        largest.height = extra?.height ?? Self.longestSide
        // The PC lowers it when it cannot keep up, and chooses the bitrate itself.
        largest.fps = UInt32(min(max(UIScreen.main.maximumFramesPerSecond, Self.rates.lowerBound), Self.rates.upperBound))
        var request = Fenpo_V1_PcScreenStart()
        request.max = largest
        request.monitor = monitor
        request.extra = extra != nil
        send(.pcScreenStart(request))
        giveUp(after: Self.answerLimit)
    }

    private func send(_ body: Fenpo_V1_Envelope.OneOf_Body) {
        let wifi = wifi
        Task {
            _ = try? await wifi.send(body)
        }
    }

    private func show(_ id: String) async {
        guard session.streamID == id, !Task.isCancelled else {
            return
        }
        let intake = ScreenIntake()
        self.intake = intake
        format = nil
        let drawing = Task { [weak self] in
            for await output in intake.outputs {
                self?.draw(output, from: intake)
            }
        }
        var isFault = true
        // New ones for every connection; without them the pictures come on the connection.
        var datagrams = WatchedDatagrams(show: intake.take)
        defer {
            datagrams?.close()
        }
        do {
            var open = Fenpo_V1_MediaStreamOpen()
            open.streamID = id
            open.kind = .pcScreen
            if let datagrams {
                open.datagrams = datagrams.offer
            }
            var connection = try await PcMediaStream.open(open, over: wifi)
            guard session.streamID == id, !Task.isCancelled else {
                await connection.cancel()
                intake.finish()
                drawing.cancel()
                return
            }
            self.connection = connection
            session.opened(id)
            watchDisplay()
            onChange?()
            log.info("PC screen shows")
            let wifi = wifi
            var window = ReopenWindow()
            while true {
                do {
                    try await PcMediaStream.read(connection, heard: {
                        await wifi.noteActivity()
                    }, take: { packet in
                        intake.take(packet)
                    })
                    break
                } catch {
                    await connection.cancel()
                    try Task.checkCancellation()
                    log.info("PC screen broke off: \(String(describing: error))")
                    // The last picture stays; the PC starts the new connection with a key frame.
                    intake.startOver()
                    datagrams?.close()
                    datagrams = WatchedDatagrams(show: intake.take)
                    if let datagrams {
                        open.datagrams = datagrams.offer
                    } else {
                        open.clearDatagrams()
                    }
                    connection = try await PcMediaStream.reopen(open, over: wifi, within: &window, after: error)
                    guard session.streamID == id, !Task.isCancelled else {
                        await connection.cancel()
                        intake.finish()
                        drawing.cancel()
                        return
                    }
                    self.connection = connection
                    log.info("PC screen goes on")
                }
            }
            isFault = false
        } catch {
            if !Task.isCancelled {
                log.error("PC screen ended: \(String(describing: error))")
            }
        }
        intake.finish()
        drawing.cancel()
        perform(session.closed(id, isFault: isFault))
    }

    private func draw(_ output: H264Assembler.Output, from source: ScreenIntake) {
        guard source === intake else {
            return
        }
        switch output {
        case .format(let sps, let pps):
            guard let next = VideoSamples.format(sps: sps, pps: pps) else {
                recover(because: "a format that cannot be shown")
                return
            }
            format = next
            let size = CMVideoFormatDescriptionGetDimensions(next)
            let shown = CGSize(width: CGFloat(size.width), height: CGFloat(size.height))
            if shown != pictureSize {
                pictureSize = shown
                onChange?()
            }
        case .picture(let bytes, let isKeyFrame):
            // Pictures that were on their way when the display started over have no format.
            guard let format, let sample = VideoSamples.sample(bytes, format: format, isKeyFrame: isKeyFrame) else {
                return
            }
            guard !needsRecovery else {
                recover(because: "the display stopped")
                return
            }
            layer.sampleBufferRenderer.enqueue(sample)
        }
    }

    private var needsRecovery: Bool {
        let renderer = layer.sampleBufferRenderer
        return renderer.status == .failed || renderer.requiresFlushToResumeDecoding
    }

    private func recover(because reason: String) {
        log.error("PC screen starts over: \(reason)")
        layer.sampleBufferRenderer.flush()
        format = nil
        intake?.startOver()
        requestKeyFrame()
    }

    private func requestKeyFrame() {
        guard let id = session.streamID, lastKeyFrameRequest.map({ ContinuousClock.now - $0 > .seconds(1) }) ?? true else {
            return
        }
        lastKeyFrameRequest = .now
        var request = Fenpo_V1_RequestKeyFrame()
        request.streamID = id
        send(.requestKeyFrame(request))
    }

    /// A screen at rest sends nothing, so a fault would stay on screen: looks after the display itself.
    private func watchDisplay() {
        watch?.cancel()
        watch = Task { [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(2))
                guard let self, !Task.isCancelled else {
                    return
                }
                if needsRecovery {
                    recover(because: "the display stopped")
                } else if intake?.needsKeyFrame == true {
                    requestKeyFrame()
                }
            }
        }
    }

    private func close() {
        watch?.cancel()
        watch = nil
        showing?.cancel()
        showing = nil
        intake = nil
        lastKeyFrameRequest = nil
        if let connection {
            Task {
                await connection.cancel()
            }
        }
        connection = nil
    }

    /// Nothing of the PC's screen stays in memory once the user closed it.
    private func clear() {
        format = nil
        pictureSize = .zero
        layer.sampleBufferRenderer.flush(removingDisplayedImage: true, completionHandler: nil)
        onChange?()
    }
}
#endif
