#if os(iOS)
@preconcurrency import AVFoundation
import FenpoCore
import FenpoProtocol
import Foundation
import Synchronization

/// The camera side of Fenpo Kamera: an `AVCaptureSession` that hands every frame to a handler on
/// its own queue. Frames are turned upright for however the phone is held (the rotation
/// coordinator's horizon-level angle) and always leave as the same landscape size, like a webcam:
/// a portrait picture is cropped to its centered 16:9 part (`FrameFitter`).
final class CapturePipeline: NSObject, @unchecked Sendable {
    /// Receives each frame at the output size, with its presentation time.
    typealias FrameHandler = @Sendable (CVPixelBuffer, CMTime) -> Void

    /// The session, for the preview layer.
    let session = AVCaptureSession()

    // Every frame creates Core Image and Core Media objects; draining after each one keeps the
    // camera's own buffers free and memory flat.
    private let queue = DispatchQueue(label: "com.fenpo.camera", autoreleaseFrequency: .workItem)
    private let output = AVCaptureVideoDataOutput()
    private var input: AVCaptureDeviceInput?
    /// The handler sits in a class box: a function value read through `withLock`'s inout access is
    /// re-abstracted and written back wrapped in a new thunk, one more per frame. That chain made
    /// every frame slower and overflowed the stack when it was freed (the build 26 crash on stop).
    private let handler = Mutex<FrameHandlerBox?>(nil)
    private let fitter = Mutex<FrameFitter?>(nil)
    private var rotationCoordinator: AVCaptureDevice.RotationCoordinator?
    private var rotationObservation: NSKeyValueObservation?
    private var notificationTokens: [NSObjectProtocol] = []
    private let lastAngle = Mutex<CGFloat>(-1)
    private let droppedFrames = Mutex(0)
    private let reconfigured = Mutex<ReconfigureBox?>(nil)
    private let log = FenpoLog("Camera")

    /// What the current camera can do.
    struct Capabilities: Sendable {
        let zoomPresets: [Float]
        /// Largest zoom to offer, as shown to people.
        let maxZoom: Float
        /// The camera has a light next to it.
        let hasLight: Bool
        let frontAvailable: Bool
    }

    /// Called after the picture changed under the encoder (rotation, an interruption ending, a
    /// restart), so the next frame is a key frame and the PC's decoder does not stall.
    /// - Parameter handler: Called on any queue.
    func setReconfiguredHandler(_ handler: (@Sendable () -> Void)?) {
        let box = handler.map(ReconfigureBox.init)
        reconfigured.withLock { $0 = box }
    }

    private func notifyReconfigured() {
        reconfigured.withLock { $0 }?.body()
    }

    /// Sets who receives frames.
    /// - Parameter frameHandler: Called on the capture queue.
    func setFrameHandler(_ frameHandler: FrameHandler?) {
        let box = frameHandler.map(FrameHandlerBox.init)
        handler.withLock { $0 = box }
    }

    /// Picks the camera and the size; call before `start()` and again to flip.
    /// - Parameters:
    ///   - facing: Back or front.
    ///   - picture: Says how large the picture is, once it knows this camera; it learns that here.
    @MainActor
    func configure(facing: Fenpo_V1_CameraFacing, picture: inout CameraPicture) throws -> Capabilities {
        guard let device = Self.device(facing: facing) else {
            throw CameraError.noCamera
        }
        let newInput = try AVCaptureDeviceInput(device: device)

        session.beginConfiguration()
        defer {
            session.commitConfiguration()
        }
        // Every camera has this one: a front camera without 4K could not be added while the session is at 4K.
        session.sessionPreset = .hd1280x720
        if let input {
            session.removeInput(input)
        }
        guard session.canAddInput(newInput) else {
            throw CameraError.cannotAddInput
        }
        session.addInput(newInput)
        input = newInput
        picture.cameraLimit = Self.maxPictureHeight(of: device)
        session.sessionPreset = preset(for: picture.height)

        if !session.outputs.contains(output), session.canAddOutput(output) {
            output.alwaysDiscardsLateVideoFrames = true
            output.videoSettings = [kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange]
            output.setSampleBufferDelegate(self, queue: queue)
            session.addOutput(output)
        }
        if let connection = output.connection(with: .video) {
            if connection.isVideoMirroringSupported {
                connection.automaticallyAdjustsVideoMirroring = false
                connection.isVideoMirrored = false
            }
        }
        let size = dimensions
        fitter.withLock { $0 = FrameFitter(width: size.width, height: size.height) }
        followRotation(of: device)
        Self.keepCenterStageOff()

        let ultraWide = [.builtInTripleCamera, .builtInDualWideCamera].contains(device.deviceType)
        let presets: [Float] = facing == .front ? [1] : (ultraWide ? [0.5, 1, 2] : [1, 2])
        return Capabilities(
            zoomPresets: presets,
            maxZoom: min(Float(min(device.maxAvailableVideoZoomFactor, 10) * device.displayVideoZoomFactorMultiplier), 8),
            hasLight: device.hasTorch && device.isTorchModeSupported(.on),
            frontAvailable: Self.device(facing: .front) != nil
        )
    }

    /// Changes the size of the picture while the camera runs. The zoom and the light can be reset by it.
    /// - Parameter height: Lines of the picture.
    @MainActor
    func setPicture(height: Int) {
        session.beginConfiguration()
        session.sessionPreset = preset(for: height)
        session.commitConfiguration()
        let size = dimensions
        fitter.withLock { $0 = FrameFitter(width: size.width, height: size.height) }
    }

    /// The preset for a size, or the next smaller one the session takes.
    private func preset(for height: Int) -> AVCaptureSession.Preset {
        if height >= CameraPicture.ultraHD, session.canSetSessionPreset(.hd4K3840x2160) {
            return .hd4K3840x2160
        }
        if height >= CameraPicture.fullHD, session.canSetSessionPreset(.hd1920x1080) {
            return .hd1920x1080
        }
        return .hd1280x720
    }

    /// 4K counts only with the usual 30 frames a second.
    private static func maxPictureHeight(of device: AVCaptureDevice) -> Int {
        guard device.supportsSessionPreset(.hd4K3840x2160) else {
            return CameraPicture.fullHD
        }
        let has4K = device.formats.contains { format in
            let size = CMVideoFormatDescriptionGetDimensions(format.formatDescription)
            return size.width == 3840 && size.height == 2160 && format.videoSupportedFrameRateRanges.contains { $0.maxFrameRate >= 30 }
        }
        return has4K ? CameraPicture.ultraHD : CameraPicture.fullHD
    }

    /// Output size for the current preset, landscape.
    var dimensions: (width: Int, height: Int) {
        switch session.sessionPreset {
        case .hd4K3840x2160:
            (3840, 2160)
        case .hd1920x1080:
            (1920, 1080)
        default:
            (1280, 720)
        }
    }

    /// Sets the zoom as shown to people (0.5, 1, 2 ...).
    /// - Parameter ratio: Display zoom ratio.
    func setZoom(_ ratio: Float) {
        guard let device = input?.device, ratio > 0 else {
            return
        }
        let multiplier = Float(device.displayVideoZoomFactorMultiplier)
        let factor = CGFloat(ratio / max(multiplier, 0.01))
        let clamped = min(max(factor, device.minAvailableVideoZoomFactor), min(device.maxAvailableVideoZoomFactor, 10))
        do {
            try device.lockForConfiguration()
            device.videoZoomFactor = clamped
            device.unlockForConfiguration()
        } catch {
            return
        }
    }

    /// Turns the light next to the camera on or off.
    /// - Parameter isOn: On.
    /// - Returns: Whether the light is on now; it can refuse while the phone is hot.
    func setLight(_ isOn: Bool) -> Bool {
        guard let device = input?.device, device.hasTorch, device.isTorchModeSupported(.on) else {
            return false
        }
        do {
            try device.lockForConfiguration()
            defer { device.unlockForConfiguration() }
            guard isOn, device.isTorchAvailable else {
                device.torchMode = .off
                return false
            }
            device.torchMode = .on
            return true
        } catch {
            return false
        }
    }

    /// Center Stage stays off (Buğra, 18 Oct 2026: it did not work well enough for the PC).
    /// In app mode Control Center cannot turn it on for Fenpo either.
    private static func keepCenterStageOff() {
        AVCaptureDevice.centerStageControlMode = .app
        AVCaptureDevice.isCenterStageEnabled = false
    }

    /// Keeps the output upright: the coordinator reports the angle that levels the picture with the
    /// horizon, for the back and the front camera, as the phone turns.
    @MainActor
    private func followRotation(of device: AVCaptureDevice) {
        rotationObservation = nil
        let coordinator = AVCaptureDevice.RotationCoordinator(device: device, previewLayer: nil)
        rotationCoordinator = coordinator
        apply(rotationAngle: coordinator.videoRotationAngleForHorizonLevelCapture)
        rotationObservation = coordinator.observe(\.videoRotationAngleForHorizonLevelCapture, options: [.new]) { [weak self] _, change in
            guard let angle = change.newValue else {
                return
            }
            self?.apply(rotationAngle: angle)
        }
    }

    private func apply(rotationAngle angle: CGFloat) {
        let changed = lastAngle.withLock { last in
            defer { last = angle }
            return last != angle
        }
        if changed {
            log.info("Capture rotation \(Int(angle))°")
            notifyReconfigured()
        }
        let output = output
        queue.async {
            guard let connection = output.connection(with: .video), connection.isVideoRotationAngleSupported(angle) else {
                return
            }
            connection.videoRotationAngle = angle
        }
    }

    /// Starts capturing (off the main thread).
    func start() {
        watchSession()
        let session = session
        queue.async {
            session.startRunning()
        }
    }

    /// Stops capturing.
    func stop() {
        for token in notificationTokens {
            NotificationCenter.default.removeObserver(token)
        }
        notificationTokens = []
        setFrameHandler(nil)
        setReconfiguredHandler(nil)
        let session = session
        queue.async {
            session.stopRunning()
        }
    }

    /// Logs interruptions and errors of the capture session, and restarts it after a runtime error
    /// (for example when the media server resets), so a frozen picture shows up in the log.
    private func watchSession() {
        let center = NotificationCenter.default
        let session = session
        let queue = queue
        let log = log
        notificationTokens = [
            center.addObserver(forName: AVCaptureSession.wasInterruptedNotification, object: session, queue: nil) { notification in
                let reason = notification.userInfo?[AVCaptureSessionInterruptionReasonKey] as? Int ?? -1
                log.error("Capture interrupted, reason \(reason)")
            },
            center.addObserver(forName: AVCaptureSession.interruptionEndedNotification, object: session, queue: nil) { [weak self] _ in
                log.info("Capture interruption ended")
                self?.notifyReconfigured()
            },
            center.addObserver(forName: AVCaptureSession.runtimeErrorNotification, object: session, queue: nil) { [weak self] notification in
                let error = notification.userInfo?[AVCaptureSessionErrorKey] as? NSError
                log.error("Capture runtime error \(error?.code ?? 0); restarting")
                self?.notifyReconfigured()
                queue.async {
                    session.startRunning()
                }
            },
        ]
    }

    private static func device(facing: Fenpo_V1_CameraFacing) -> AVCaptureDevice? {
        if facing == .front {
            return AVCaptureDevice.default(.builtInWideAngleCamera, for: .video, position: .front)
        }
        let types: [AVCaptureDevice.DeviceType] = [.builtInTripleCamera, .builtInDualWideCamera, .builtInDualCamera, .builtInWideAngleCamera]
        return AVCaptureDevice.DiscoverySession(deviceTypes: types, mediaType: .video, position: .back).devices.first
    }
}

extension CapturePipeline: AVCaptureVideoDataOutputSampleBufferDelegate {
    func captureOutput(_ output: AVCaptureOutput, didOutput sampleBuffer: CMSampleBuffer, from connection: AVCaptureConnection) {
        autoreleasepool {
            guard
                let handler = handler.withLock({ $0 })?.body,
                let image = CMSampleBufferGetImageBuffer(sampleBuffer),
                let fitted = fitter.withLock({ $0 })?.fit(image)
            else {
                return
            }
            handler(fitted, CMSampleBufferGetPresentationTimeStamp(sampleBuffer))
        }
    }

    func captureOutput(_ output: AVCaptureOutput, didDrop sampleBuffer: CMSampleBuffer, from connection: AVCaptureConnection) {
        let count = droppedFrames.withLock { count in
            count += 1
            return count
        }
        if count == 1 || count % 100 == 0 {
            let reason = CMGetAttachment(sampleBuffer, key: kCMSampleBufferAttachmentKey_DroppedFrameReason, attachmentModeOut: nil) as? String ?? "unknown"
            log.info("Capture dropped a late frame (\(reason)), \(count) so far")
        }
    }
}
/// Holds the reconfigured handler by reference, like `FrameHandlerBox`.
final class ReconfigureBox: Sendable {
    let body: @Sendable () -> Void

    init(_ body: @escaping @Sendable () -> Void) {
        self.body = body
    }
}

/// Holds a frame handler by reference (see `CapturePipeline.handler`).
final class FrameHandlerBox: Sendable {
    let body: CapturePipeline.FrameHandler

    init(_ body: @escaping CapturePipeline.FrameHandler) {
        self.body = body
    }
}
#endif
