#if os(iOS)
@preconcurrency import AVFoundation
import FenpoCore
import FenpoProtocol
import Foundation
import UIKit
import UserNotifications

/// Fenpo Kamera: the iPhone as the PC's webcam (protocol/README.md, "Camera", "Video").
///
/// iOS only lets an app use the camera in the foreground, so a `CameraStart` that arrives while
/// Fenpo is in the background is answered with `WAITING_FOR_TAP` and a notification; the camera
/// starts when Fenpo comes to the front.
@MainActor
public final class CameraService {
    /// What the camera screen shows.
    public struct UIState: Equatable, Sendable {
        public var consumer: String
        public var facing: Fenpo_V1_CameraFacing
        public var zoom: Float
        public var zoomPresets: [Float]
        public var maxZoom: Float
        public var hasLight: Bool
        public var isLightOn: Bool
        public var frontAvailable: Bool
        public var isStreaming: Bool
        /// Lines of the picture now, e.g. 1080 or 2160.
        public var pictureHeight = CameraPicture.fullHD
        /// Most lines this camera can send.
        public var maxPictureHeight = CameraPicture.fullHD
        /// Why the picture is not the 4K one that was asked for.
        public var pictureProblem: CameraPicture.Obstacle?

        /// A state for previews and screenshots.
        public static let sample = UIState(
            consumer: "",
            facing: .back,
            zoom: 1,
            zoomPresets: [0.5, 1, 2],
            maxZoom: 8,
            hasLight: true,
            isLightOn: false,
            frontAvailable: true,
            isStreaming: true,
            maxPictureHeight: CameraPicture.ultraHD
        )
    }

    /// The camera screen's state, or `nil` when the camera is off.
    public private(set) var state: UIState? {
        didSet {
            onChange?()
        }
    }

    /// Called when `state` changes.
    public var onChange: (() -> Void)?

    /// The capture session, for the preview.
    public var previewSession: AVCaptureSession? {
        pipeline?.session
    }

    private let wifi: WiFiChannel
    private var pendingStart: Fenpo_V1_CameraStart?
    private var request: Fenpo_V1_CameraStart?
    private var streamID: String?
    private var pipeline: CapturePipeline?
    private var encoder: H264Encoder?
    private var sender: MediaSender?
    private let slot = MediaSenderSlot()
    private var window = ReopenWindow()
    private var format = Fenpo_V1_VideoFormat()
    private var picture = CameraPicture()
    private var rate = CameraRate(height: CameraPicture.fullHD)
    /// Looks how the connection keeps up.
    private var watchingRate: Task<Void, Never>?
    /// Changes on every start and stop, so work from an older start stops where it is.
    private var generation = 0
    private static let reconnectAttempts = 3
    private var observers: [NSObjectProtocol] = []
    private let log = FenpoLog("Camera")

    /// Creates the service.
    /// - Parameter wifi: Control channel for status messages; media connections go to the same PC.
    public init(wifi: WiFiChannel) {
        self.wifi = wifi
    }

    /// Handles camera messages from the PC; returns whether it took the message.
    /// - Parameter envelope: Message from a channel.
    public func handle(_ envelope: Fenpo_V1_Envelope) -> Bool {
        switch envelope.body {
        case .cameraStart(let start):
            Task {
                await begin(start)
            }
        case .cameraStop:
            stop(reason: "CameraStop from the PC", sendStop: false)
        case .cameraSettings(let change):
            apply(change.settings, consumer: change.consumer)
        case .requestKeyFrame(let request):
            if request.streamID.isEmpty || request.streamID == streamID {
                encoder?.requestKeyFrame()
            } else {
                log.info("RequestKeyFrame for another stream ignored")
            }
        default:
            return false
        }
        return true
    }

    /// Fenpo came to the front: start a camera the PC asked for while it was in the background.
    public func appBecameActive() {
        if let pending = pendingStart {
            pendingStart = nil
            Task {
                await begin(pending)
            }
        }
    }

    /// The session goes on over another connection: the picture follows it.
    func sessionWentOn() async {
        if let sender, await wifi.leaves(behind: sender.connection) {
            sender.giveUp("the session goes another way")
        }
    }

    /// Stops the camera from the phone and tells the PC.
    /// - Parameter reason: For the log.
    public func stopFromPhone(reason: String = "close button") {
        stop(reason: reason, sendStop: true)
    }

    /// Zoom from the lens buttons.
    /// - Parameter ratio: Display zoom ratio.
    public func setZoom(_ ratio: Float) {
        guard var current = state else {
            return
        }
        pipeline?.setZoom(ratio)
        // Switching lenses inside the camera changes the picture: start the next frame afresh. The small
        // steps of the PC's slider do not need it.
        if abs(ratio - current.zoom) > 0.4 {
            encoder?.requestKeyFrame()
        }
        current.zoom = ratio
        state = current
        sendSettingsChange()
    }

    /// The light next to the camera.
    public func setLight(_ isOn: Bool) {
        guard var current = state, let pipeline else {
            return
        }
        current.isLightOn = pipeline.setLight(isOn)
        state = current
        sendSettingsChange()
    }

    /// The size of the picture, from the camera screen.
    /// - Parameter height: 1080 or 2160.
    public func setPicture(height: Int) {
        picture.ask(for: height)
        usePicture()
        sendSettingsChange()
    }

    /// Back or front camera.
    public func flip() {
        guard var current = state, let pipeline else {
            return
        }
        let facing: Fenpo_V1_CameraFacing = current.facing == .front ? .back : .front
        do {
            let capabilities = try pipeline.configure(facing: facing, picture: &picture)
            current.facing = facing
            current.zoom = 1
            current.zoomPresets = capabilities.zoomPresets
            current.maxZoom = capabilities.maxZoom
            current.hasLight = capabilities.hasLight
            // Changing the camera turns the light off.
            current.isLightOn = false
            pipeline.setZoom(1)
            encoder?.requestKeyFrame()
            state = current
            // The other camera can have a smaller picture, or the larger one that was asked for.
            usePicture()
            sendSettingsChange()
        } catch {
            log.error("Flipping the camera failed: \(String(describing: error))")
        }
    }

    // MARK: - Private

    private func begin(_ start: Fenpo_V1_CameraStart) async {
        // A new start replaces whatever runs; the PC gets STARTING and STREAMING for the new one.
        stop(reason: "new CameraStart", sendStop: false, reportStopped: false)
        let token = generation
        request = start
        log.info("CameraStart \(start.video.width)x\(start.video.height)@\(start.video.fps), \(start.video.bitrateKbps) kbps")
        guard FeatureAccess.isAvailable(.camera) else {
            await report(.failed, reason: "Fenpo Kamera is not available on this iPhone")
            return
        }
        guard UIApplication.shared.applicationState == .active else {
            pendingStart = start
            await report(.waitingForTap)
            notifyWaiting(consumer: start.consumer)
            log.info("Camera requested in the background; waiting for Fenpo to open")
            return
        }
        do {
            try await wifi.connectIfNeeded()
        } catch {
            log.error("Camera needs the Wi-Fi channel: \(String(describing: error))")
            return
        }
        guard await AVCaptureDevice.requestAccess(for: .video) else {
            await report(.failed, reason: "Camera access is off for Fenpo")
            return
        }
        guard token == generation else {
            log.info("Camera start superseded before capture")
            return
        }

        let id = UUID().uuidString
        streamID = id
        window = ReopenWindow()
        let wanted = start.video
        picture = CameraPicture()
        picture.isHot = Self.isHot
        picture.start(lines: start.settings.pictureHeight, width: wanted.width)
        let pipeline = CapturePipeline()
        do {
            let facing: Fenpo_V1_CameraFacing = start.settings.facing == .front ? .front : .back
            let capabilities = try pipeline.configure(facing: facing, picture: &picture)
            let size = pipeline.dimensions
            format = Fenpo_V1_VideoFormat()
            format.codec = .h264
            format.width = UInt32(size.width)
            format.height = UInt32(size.height)
            format.fps = wanted.fps == 0 ? 30 : min(wanted.fps, 30)
            rate = makeRate(height: size.height)
            format.bitrateKbps = UInt32(rate.target)

            let current = UIState(
                consumer: start.consumer,
                facing: facing,
                zoom: start.settings.zoom > 0 ? start.settings.zoom : 1,
                zoomPresets: capabilities.zoomPresets,
                maxZoom: capabilities.maxZoom,
                hasLight: capabilities.hasLight,
                isLightOn: false,
                frontAvailable: capabilities.frontAvailable,
                isStreaming: false,
                pictureHeight: size.height,
                maxPictureHeight: picture.limit,
                pictureProblem: picture.problem
            )
            pipeline.setZoom(current.zoom)
            self.pipeline = pipeline
            state = current
            await report(.starting)

            let sender = try await openMedia(id: id, token: token)
            guard token == generation else {
                sender.close()
                log.info("Camera start superseded while opening the media connection")
                return
            }
            self.sender = sender
            slot.set(sender)
            do {
                use(try makeEncoder(token: token), in: pipeline)
            } catch let error where size.height >= CameraPicture.ultraHD {
                log.error("No 4K encoder: \(String(describing: error))")
                picture.encoderFailed()
                pipeline.setPicture(height: picture.height)
                formatChanged(to: pipeline.dimensions)
                use(try makeEncoder(token: token), in: pipeline)
            }
            // The rotation coordinator follows the phone's physical orientation, also while the
            // interface stays in portrait.
            UIDevice.current.beginGeneratingDeviceOrientationNotifications()
            pipeline.start()
            UIApplication.shared.isIdleTimerDisabled = true
            // The size or the zoom can have changed while the connection opened.
            state?.isStreaming = true
            usePicture()
            guard token == generation else {
                return
            }
            watchDevice()
            await report(.streaming)
            log.info("Camera streaming \(self.format.width)x\(self.format.height) at \(format.fps) fps, \(format.bitrateKbps) kbps")
        } catch {
            guard token == generation else {
                return
            }
            log.error("Starting the camera failed: \(String(describing: error))")
            stop(reason: "start failed", sendStop: false, reportStopped: false)
            await report(.failed, reason: String(describing: error), streamID: id)
        }
    }

    /// What the PC asked for says something only about the size it asked it for.
    private func makeRate(height: Int) -> CameraRate {
        let video = request?.video ?? Fenpo_V1_VideoFormat()
        return CameraRate(height: height, asked: Int(video.bitrateKbps), askedHeight: Int(video.height))
    }

    private func makeEncoder(token: Int) throws -> H264Encoder {
        let slot = slot
        return try H264Encoder(
            width: Int(format.width),
            height: Int(format.height),
            fps: Int(format.fps),
            bitrateKbps: rate.kbps,
            output: { packet in
                slot.enqueue(packet)
            },
            onFailure: { [weak self] in
                Task { @MainActor [weak self] in
                    self?.encoderFailed(token: token)
                }
            }
        )
    }

    /// Frames go to this encoder from now on; it starts with `codec_config` and a key frame.
    private func use(_ encoder: H264Encoder, in pipeline: CapturePipeline) {
        self.encoder?.close()
        self.encoder = encoder
        pipeline.setFrameHandler { image, time in
            encoder.encode(image, at: time)
        }
        pipeline.setReconfiguredHandler {
            encoder.requestKeyFrame()
        }
    }

    private func formatChanged(to size: (width: Int, height: Int)) {
        format.width = UInt32(size.width)
        format.height = UInt32(size.height)
        rate = makeRate(height: size.height)
        rate.setHot(Self.isHot)
        format.bitrateKbps = UInt32(rate.target)
    }

    /// Brings the running camera to the size `picture` says, on the same media connection, and shows it.
    private func usePicture() {
        guard let pipeline, encoder != nil, state != nil else {
            // Not started yet: `begin` does this once more at its end.
            return
        }
        if picture.height != Int(format.height) || pipeline.dimensions.height != Int(format.height) {
            let old = format
            pipeline.setPicture(height: picture.height)
            formatChanged(to: pipeline.dimensions)
            do {
                if picture.height == CameraPicture.ultraHD, Int(format.height) != picture.height {
                    throw CameraError.noSuchPicture
                }
                use(try makeEncoder(token: generation), in: pipeline)
            } catch {
                log.error("No encoder for \(self.format.width)x\(self.format.height): \(String(describing: error))")
                if picture.height == CameraPicture.ultraHD {
                    picture.encoderFailed()
                }
                pipeline.setPicture(height: picture.height)
                formatChanged(to: pipeline.dimensions)
                if format.height != old.height {
                    stopAfterFailure()
                    return
                }
                encoder?.requestKeyFrame()
            }
            // Another preset can start with its own zoom and without the light.
            pipeline.setZoom(state?.zoom ?? 1)
            if state?.isLightOn == true {
                state?.isLightOn = pipeline.setLight(true)
            }
            log.info("Camera picture \(self.format.width)x\(self.format.height), \(self.rate.kbps) kbps")
        }
        state?.pictureHeight = Int(format.height)
        state?.maxPictureHeight = picture.limit
        state?.pictureProblem = picture.problem
    }

    /// The encoder takes no frames any more: 4K goes back to 1080, anything else has no way out.
    private func encoderFailed(token: Int) {
        guard token == generation, format.height >= CameraPicture.ultraHD else {
            return
        }
        picture.encoderFailed()
        usePicture()
        reportChange()
    }

    /// Tells the PC what is applied, unless the change ended the camera.
    private func reportChange() {
        guard state != nil else {
            return
        }
        Task {
            await report(.streaming)
        }
    }

    private func stopAfterFailure() {
        let id = streamID
        stop(reason: "no encoder", sendStop: false, reportStopped: false)
        Task {
            await report(.failed, reason: "The video encoder did not start", streamID: id)
        }
    }

    private static var isHot: Bool {
        ProcessInfo.processInfo.thermalState.rawValue >= ProcessInfo.ThermalState.serious.rawValue
    }

    /// Lowers the bitrate while the connection falls behind.
    private func watchRate() {
        watchingRate?.cancel()
        watchingRate = Task { [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(for: CameraRate.lookEvery)
                guard let self, !Task.isCancelled else {
                    return
                }
                if let sender, rate.look(dropped: sender.droppedVideoFrames) {
                    encoder?.setBitrate(kbps: rate.kbps)
                    log.info("Camera bitrate \(self.rate.kbps) kbps")
                }
            }
        }
    }

    /// Opens a media connection and sends `MediaStreamOpen`; the sender is started.
    private func openMedia(id: String, token: Int) async throws -> MediaSender {
        let connection = try await wifi.openStream()
        var open = Fenpo_V1_MediaStreamOpen()
        open.streamID = id
        open.kind = .camera
        open.video = format
        open.audio = .unspecified
        var sequencer = EnvelopeSequencer()
        let first = sequencer.envelope(.mediaStreamOpen(open))
        do {
            try await connection.sendRaw(Data(try EnvelopeFraming.frame(try first.serializedBytes())))
        } catch {
            await connection.cancel()
            throw error
        }
        let sender = MediaSender(connection: connection) { [weak self] reason in
            Task { @MainActor in
                await self?.mediaLost(reason: reason, id: id, token: token)
            }
        }
        sender.start()
        log.info("Media connection open to \(connection.name)")
        return sender
    }

    /// The media connection broke while the camera runs: open a new one for the same stream. The camera and the
    /// encoder keep running meanwhile.
    private func mediaLost(reason: String, id: String, token: Int) async {
        guard token == generation, streamID == id, state != nil else {
            return
        }
        slot.set(nil)
        sender = nil
        window.broke(at: .now)
        var attempt = 0
        while let pause = pauseBeforeReopening(after: attempt) {
            try? await Task.sleep(for: pause)
            guard token == generation else {
                return
            }
            attempt += 1
            log.info("Reopening the media connection, attempt \(attempt)")
            do {
                let sender = try await openMedia(id: id, token: token)
                guard token == generation else {
                    sender.close()
                    return
                }
                window.opened(at: .now)
                self.sender = sender
                slot.set(sender)
                encoder?.requestKeyFrame()
                return
            } catch {
                log.error("Reopening failed: \(String(describing: error))")
            }
            guard token == generation else {
                return
            }
        }
        stop(reason: "media connection lost: \(reason)", sendStop: false, reportStopped: false)
        await report(.failed, reason: "The media connection to the PC was lost", streamID: id)
    }

    /// The wait before the next try; `nil` when it is too late. A PC that does not wait for the session to go on
    /// gets a few tries.
    private func pauseBeforeReopening(after attempts: Int) -> Duration? {
        guard !wifi.goesOn else {
            return window.next(at: .now)
        }
        guard wifi.state == .connected, attempts < Self.reconnectAttempts else {
            return nil
        }
        return attempts == 0 ? .zero : .seconds(1)
    }

    /// Logs memory warnings and heat while streaming; a hot phone leaves 4K and gets half the bitrate so it
    /// can keep going instead of being stopped by iOS.
    private func watchDevice() {
        let center = NotificationCenter.default
        observers = [
            center.addObserver(forName: UIApplication.didReceiveMemoryWarningNotification, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated {
                    self?.log.error("Memory warning while the camera runs")
                }
            },
            center.addObserver(forName: ProcessInfo.thermalStateDidChangeNotification, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated {
                    self?.thermalStateChanged()
                }
            },
        ]
        thermalStateChanged()
        watchRate()
    }

    private func thermalStateChanged() {
        let thermal = ProcessInfo.processInfo.thermalState
        log.info("Thermal state \(thermal.rawValue)")
        let isHot = Self.isHot
        picture.isHot = isHot
        rate.setHot(isHot)
        if picture.height != Int(format.height) {
            usePicture()
            reportChange()
        } else {
            encoder?.setBitrate(kbps: rate.kbps)
        }
    }

    /// Turns everything off. Also cancels a start in progress.
    /// - Parameters:
    ///   - reason: For the log.
    ///   - sendStop: Also send `CameraStop` (the phone ended it).
    ///   - reportStopped: Report `STOPPED` when something was running.
    private func stop(reason: String, sendStop: Bool, reportStopped: Bool = true) {
        generation += 1
        let wasRunning = pipeline != nil || sender != nil
        if encoder != nil {
            UIDevice.current.endGeneratingDeviceOrientationNotifications()
        }
        for observer in observers {
            NotificationCenter.default.removeObserver(observer)
        }
        observers = []
        watchingRate?.cancel()
        watchingRate = nil
        let oldStreamID = streamID
        streamID = nil
        pipeline?.stop()
        pipeline = nil
        slot.set(nil)
        sender?.close()
        sender = nil
        encoder?.close()
        encoder = nil
        state = nil
        UIApplication.shared.isIdleTimerDisabled = false
        guard wasRunning || sendStop else {
            return
        }
        log.info("Camera stopped: \(reason)")
        guard reportStopped else {
            return
        }
        Task {
            if sendStop {
                _ = try? await wifi.send(.cameraStop(Fenpo_V1_CameraStop()))
            }
            await report(.stopped, streamID: oldStreamID)
        }
    }

    private func apply(_ settings: Fenpo_V1_CameraSettings, consumer: String) {
        guard var current = state else {
            return
        }
        if !consumer.isEmpty {
            current.consumer = consumer
        }
        state = current
        if settings.facing != .unspecified, settings.facing != current.facing {
            flip()
        }
        if settings.zoom > 0 {
            setZoom(settings.zoom)
        }
        if settings.light != (state?.isLightOn ?? false) {
            setLight(settings.light)
        }
        if settings.pictureHeight > 0, settings.pictureHeight != format.height {
            picture.ask(for: Int(settings.pictureHeight))
            usePicture()
        }
        // Center Stage and the microphone are not offered (CapturePipeline keeps Center Stage off);
        // the PC's center_stage and microphone fields are ignored.
        reportChange()
    }

    private func currentSettings() -> Fenpo_V1_CameraSettings {
        var settings = Fenpo_V1_CameraSettings()
        settings.facing = state?.facing ?? .back
        settings.zoom = state?.zoom ?? 1
        settings.microphone = false
        settings.centerStage = false
        settings.light = state?.isLightOn ?? false
        settings.pictureHeight = UInt32(state?.pictureHeight ?? 0)
        return settings
    }

    private func sendSettingsChange() {
        guard state != nil else {
            return
        }
        var change = Fenpo_V1_CameraSettingsChange()
        change.settings = currentSettings()
        change.consumer = state?.consumer ?? ""
        Task {
            _ = try? await wifi.send(.cameraSettings(change))
            await report(.streaming)
        }
    }

    private func report(_ cameraState: Fenpo_V1_CameraState, reason: String = "", streamID: String? = nil) async {
        var status = Fenpo_V1_CameraStatus()
        status.state = cameraState
        status.streamID = streamID ?? self.streamID ?? ""
        status.settings = currentSettings()
        status.video = format
        status.zoomPresets = state?.zoomPresets ?? []
        status.frontAvailable = state?.frontAvailable ?? true
        status.lightAvailable = state?.hasLight ?? false
        status.maxZoom = state?.maxZoom ?? 0
        status.maxPictureHeight = UInt32(state?.maxPictureHeight ?? 0)
        status.reason = reason.isEmpty && cameraState == .streaming ? Self.text(for: picture.problem) : reason
        do {
            try await wifi.send(.cameraStatus(status))
        } catch {
            log.error("Camera status not sent: \(String(describing: error))")
        }
    }

    /// Why the PC gets 1080 instead of 4K.
    private static func text(for problem: CameraPicture.Obstacle?) -> String {
        switch problem {
        case .camera:
            "This camera has no 4K"
        case .encoder:
            "The iPhone cannot encode 4K"
        case .heat:
            "The iPhone is too hot for 4K"
        case nil:
            ""
        }
    }

    private func notifyWaiting(consumer: String) {
        let content = UNMutableNotificationContent()
        content.title = String(localized: "camera.notification.title")
        content.body = consumer.isEmpty ? String(localized: "camera.notification.body") : String(localized: "camera.notification.body.consumer \(consumer)")
        content.interruptionLevel = .active
        let request = UNNotificationRequest(identifier: "com.fenpo.camera", content: content, trigger: nil)
        UNUserNotificationCenter.current().add(request)
    }
}
#endif
