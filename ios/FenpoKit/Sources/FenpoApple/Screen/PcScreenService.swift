#if os(iOS)
import AVFoundation
import FenpoCore
import FenpoProtocol
import Foundation

/// The PC's screen on this iPhone while its user looks at it (protocol/README.md, "The PC's screen on
/// the phone").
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

        /// Creates a state.
        public init(phase: PcScreenSession.Phase = .off, monitors: [PCMonitor] = [], monitor: UInt32 = 0, pictureSize: CGSize = .zero) {
            self.phase = phase
            self.monitors = monitors
            self.monitor = monitor
            self.pictureSize = pictureSize
        }
    }

    /// The state now.
    public var state: State {
        State(phase: session.phase, monitors: session.monitors, monitor: session.monitor, pictureSize: pictureSize)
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
        perform(session.begin(isConnected: wifi.state == .connected))
    }

    /// The user closed the screen.
    public func end() {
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
        log.info("PC screen: \(String(describing: status.state)), \(status.monitors.count) monitor(s)")
        perform(session.pcSaid(status))
        return true
    }

    /// The connection to the PC is up.
    func connected() {
        perform(session.connected())
    }

    /// The connection to the PC closed.
    func disconnected() {
        perform(session.disconnected())
    }

    /// Fenpo came to the front.
    func appBecameActive() {
        perform(session.comeBack(isConnected: wifi.state == .connected))
    }

    /// Fenpo went to the background, where nobody sees the picture.
    func appEnteredBackground() {
        perform(session.leave())
    }

    // MARK: - Private

    private func perform(_ actions: [PcScreenSession.Action]) {
        if session.phase != .asking {
            answerTimer?.cancel()
            answerTimer = nil
        }
        for action in actions {
            switch action {
            case .start(let monitor):
                start(monitor)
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

    private func start(_ monitor: UInt32) {
        var largest = Fenpo_V1_VideoFormat()
        largest.codec = .h264
        largest.width = Self.longestSide
        largest.height = Self.longestSide
        largest.fps = 30
        largest.bitrateKbps = 8_000
        var request = Fenpo_V1_PcScreenStart()
        request.max = largest
        request.monitor = monitor
        send(.pcScreenStart(request))
        answerTimer?.cancel()
        answerTimer = Task { [weak self] in
            try? await Task.sleep(for: Self.answerLimit)
            guard let self, !Task.isCancelled else {
                return
            }
            perform(session.unanswered())
        }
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
        do {
            var open = Fenpo_V1_MediaStreamOpen()
            open.streamID = id
            open.kind = .pcScreen
            let connection = try await PcMediaStream.open(open, over: wifi)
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
            try await PcMediaStream.read(connection, heard: {
                await wifi.noteActivity()
            }, take: { packet in
                intake.take(packet)
            })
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
