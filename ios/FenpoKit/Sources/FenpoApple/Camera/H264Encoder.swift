#if os(iOS)
import CoreMedia
import FenpoCore
import FenpoProtocol
import Foundation
import Synchronization
import VideoToolbox

/// Hardware H.264 for the media connection: real time, no B-frames, a key frame about every two
/// seconds, Annex-B output with SPS/PPS sent as `codec_config` before every key frame
/// (protocol/README.md, "Video").
final class H264Encoder: @unchecked Sendable {
    /// Receives encoded packets on the encoder's thread, in order.
    typealias Output = @Sendable (Fenpo_V1_StreamPacket) -> Void

    private let session: VTCompressionSession
    private let output: Output
    private let onFailure: @Sendable () -> Void
    private let width: Int
    private let height: Int
    private let forceKeyFrame = Mutex(true)
    private let failures = Mutex(0)
    /// So many frames in a row without a picture mean that the encoder does not work.
    private static let failureLimit = 15
    /// No packet leaves once another encoder took over: its first frame must not be followed by one of this one.
    private let isOpen = Mutex(true)
    private let log = FenpoLog("Camera")

    /// Creates an encoder.
    /// - Parameters:
    ///   - width: Encoded width.
    ///   - height: Encoded height.
    ///   - fps: Expected frame rate.
    ///   - bitrateKbps: Average bitrate.
    ///   - output: Receives packets.
    ///   - onFailure: Called once, on any thread, when it keeps failing.
    init(width: Int, height: Int, fps: Int, bitrateKbps: Int, output: @escaping Output, onFailure: @escaping @Sendable () -> Void = {}) throws {
        var created: VTCompressionSession?
        let status = VTCompressionSessionCreate(
            allocator: nil,
            width: Int32(width),
            height: Int32(height),
            codecType: kCMVideoCodecType_H264,
            encoderSpecification: nil,
            imageBufferAttributes: nil,
            compressedDataAllocator: nil,
            outputCallback: nil,
            refcon: nil,
            compressionSessionOut: &created
        )
        guard status == noErr, let created else {
            throw CameraError.encoderUnavailable(status)
        }
        session = created
        self.output = output
        self.onFailure = onFailure
        self.width = width
        self.height = height

        VTSessionSetProperty(created, key: kVTCompressionPropertyKey_RealTime, value: kCFBooleanTrue)
        VTSessionSetProperty(created, key: kVTCompressionPropertyKey_ProfileLevel, value: height >= CameraPicture.ultraHD ? kVTProfileLevel_H264_Main_5_1 : kVTProfileLevel_H264_Main_AutoLevel)
        VTSessionSetProperty(created, key: kVTCompressionPropertyKey_AllowFrameReordering, value: kCFBooleanFalse)
        VTSessionSetProperty(created, key: kVTCompressionPropertyKey_AverageBitRate, value: NSNumber(value: bitrateKbps * 1000))
        Self.limitBursts(created, bitrateKbps: bitrateKbps)
        VTSessionSetProperty(created, key: kVTCompressionPropertyKey_ExpectedFrameRate, value: NSNumber(value: fps))
        VTSessionSetProperty(created, key: kVTCompressionPropertyKey_MaxKeyFrameIntervalDuration, value: NSNumber(value: 2))
        let prepared = VTCompressionSessionPrepareToEncodeFrames(created)
        // Smaller pictures go on as before: their first frame would show a real fault.
        guard prepared == noErr || height < CameraPicture.ultraHD else {
            throw CameraError.encoderUnavailable(prepared)
        }
    }

    deinit {
        VTCompressionSessionInvalidate(session)
    }

    /// Nothing comes out of this encoder any more.
    func close() {
        isOpen.withLock { $0 = false }
    }

    /// Changes the bitrate, for example when the connection falls behind.
    /// - Parameter kbps: New average bitrate.
    func setBitrate(kbps: Int) {
        VTSessionSetProperty(session, key: kVTCompressionPropertyKey_AverageBitRate, value: NSNumber(value: kbps * 1000))
        Self.limitBursts(session, bitrateKbps: kbps)
    }

    /// The average alone lets motion after a still picture burst far above it (2 to 8.7 Mbit/s seen
    /// on the PC); no second may carry more than 1.5 times the average. At a high rate a tenth of a second is
    /// limited too, so that a 4K key frame does not hold up the pictures after it.
    private static func limitBursts(_ session: VTCompressionSession, bitrateKbps: Int) {
        let bytesPerSecond = bitrateKbps * 1000 / 8 * 3 / 2
        var limits = [NSNumber(value: bytesPerSecond), NSNumber(value: 1)]
        if bytesPerSecond > EnvelopeFraming.maxFrameLength {
            limits += [NSNumber(value: EnvelopeFraming.maxFrameLength * 9 / 10), NSNumber(value: 0.1)]
        }
        VTSessionSetProperty(session, key: kVTCompressionPropertyKey_DataRateLimits, value: limits as CFArray)
    }

    /// The next frame becomes a key frame (after `RequestKeyFrame` or a lost connection).
    func requestKeyFrame() {
        forceKeyFrame.withLock { $0 = true }
    }

    /// Encodes one camera frame.
    /// - Parameters:
    ///   - image: Frame at the encoder's size; one of another size, from before a change, is left out.
    ///   - presentationTime: When it was captured.
    func encode(_ image: CVPixelBuffer, at presentationTime: CMTime) {
        guard CVPixelBufferGetWidth(image) == width, CVPixelBufferGetHeight(image) == height else {
            return
        }
        let key = forceKeyFrame.withLock { value in
            defer { value = false }
            return value
        }
        let properties: CFDictionary? = key ? [kVTEncodeFrameOptionKey_ForceKeyFrame: kCFBooleanTrue] as CFDictionary : nil
        VTCompressionSessionEncodeFrame(
            session,
            imageBuffer: image,
            presentationTimeStamp: presentationTime,
            duration: .invalid,
            frameProperties: properties,
            infoFlagsOut: nil
        ) { [weak self] status, _, buffer in
            guard status == noErr, let buffer else {
                self?.failed(status)
                return
            }
            self?.failures.withLock { $0 = 0 }
            self?.emit(buffer)
        }
    }

    /// Logs the first encoder error and then every 30th, so a stuck encoder shows in the log.
    private func failed(_ status: OSStatus) {
        let count = failures.withLock { count in
            count += 1
            return count
        }
        if count == 1 || count % 30 == 0 {
            log.error("Encoding failed (\(status)), \(count) frame(s) in a row")
        }
        if count == Self.failureLimit {
            onFailure()
        }
    }

    private func emit(_ buffer: CMSampleBuffer) {
        let attachments = CMSampleBufferGetSampleAttachmentsArray(buffer, createIfNecessary: false) as? [[CFString: Any]]
        let isKeyFrame = !((attachments?.first?[kCMSampleAttachmentKey_NotSync] as? Bool) ?? false)
        let seconds = CMTimeGetSeconds(CMSampleBufferGetPresentationTimeStamp(buffer))
        let ptsMicroseconds = seconds.isFinite ? UInt64(max(0, seconds * 1_000_000)) : 0

        var headerLength = 4
        if isKeyFrame, let format = CMSampleBufferGetFormatDescription(buffer) {
            let (config, length) = Self.parameterSets(of: format)
            headerLength = length
            if !config.isEmpty {
                var packet = Fenpo_V1_StreamPacket()
                packet.track = .video
                packet.ptsUs = ptsMicroseconds
                packet.keyFrame = true
                packet.codecConfig = true
                packet.data = Data(config)
                send(packet)
            }
        }

        guard let block = CMSampleBufferGetDataBuffer(buffer) else {
            return
        }
        let length = CMBlockBufferGetDataLength(block)
        var avcc = [UInt8](repeating: 0, count: length)
        guard CMBlockBufferCopyDataBytes(block, atOffset: 0, dataLength: length, destination: &avcc) == kCMBlockBufferNoErr else {
            return
        }

        var packet = Fenpo_V1_StreamPacket()
        packet.track = .video
        packet.ptsUs = ptsMicroseconds
        packet.keyFrame = isKeyFrame
        packet.data = Data(AnnexB.from(avcc: avcc, lengthSize: headerLength))
        send(packet)
    }

    private func send(_ packet: Fenpo_V1_StreamPacket) {
        isOpen.withLock { isOpen in
            if isOpen {
                output(packet)
            }
        }
    }

    /// SPS and PPS in Annex-B, and the AVCC NAL length size.
    private static func parameterSets(of format: CMFormatDescription) -> ([UInt8], Int) {
        var count = 0
        var headerLength: Int32 = 4
        guard CMVideoFormatDescriptionGetH264ParameterSetAtIndex(
            format,
            parameterSetIndex: 0,
            parameterSetPointerOut: nil,
            parameterSetSizeOut: nil,
            parameterSetCountOut: &count,
            nalUnitHeaderLengthOut: &headerLength
        ) == noErr else {
            return ([], 4)
        }
        var config: [UInt8] = []
        for index in 0..<count {
            var pointer: UnsafePointer<UInt8>?
            var size = 0
            if CMVideoFormatDescriptionGetH264ParameterSetAtIndex(
                format,
                parameterSetIndex: index,
                parameterSetPointerOut: &pointer,
                parameterSetSizeOut: &size,
                parameterSetCountOut: nil,
                nalUnitHeaderLengthOut: nil
            ) == noErr, let pointer {
                config += AnnexB.startCode
                config += Array(UnsafeBufferPointer(start: pointer, count: size))
            }
        }
        return (config, Int(headerLength))
    }
}

/// Why the camera could not start.
enum CameraError: Error {
    case encoderUnavailable(OSStatus)
    case noCamera
    case cannotAddInput
    case noSuchPicture
}
#endif
