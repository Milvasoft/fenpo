import FenpoProtocol

/// Turns the packets of the PC's screen into what the iPhone's decoder takes: the parameter sets
/// apart, the pictures with length prefixes. Leaves out everything before the first key frame and,
/// after a fault, everything before the next one.
public struct H264Assembler: Sendable {
    /// Something for the decoder, in order.
    public enum Output: Equatable, Sendable {
        /// The pictures from here on have this format.
        case format(sps: [UInt8], pps: [UInt8])

        /// One picture; every NAL unit has its length in 4 bytes in front.
        case picture([UInt8], isKeyFrame: Bool)
    }

    /// Longest parameter set accepted; real ones have some 10 to 40 bytes.
    public static let maxParameterSetLength = 1_024

    private var sps: [UInt8]?
    private var pps: [UInt8]?
    private var isFormatOut = false

    /// Pictures arrive that cannot be shown before a key frame does: ask the PC for one.
    public private(set) var needsKeyFrame = true

    /// Creates an assembler that waits for a key frame.
    public init() {
    }

    /// The decoder lost its place: wait for the next key frame.
    public mutating func startOver() {
        needsKeyFrame = true
        isFormatOut = false
    }

    /// Takes a packet.
    /// - Parameter packet: Packet from the PC; anything but video is ignored.
    public mutating func take(_ packet: Fenpo_V1_StreamPacket) -> [Output] {
        guard packet.track != .audio, !packet.data.isEmpty else {
            return []
        }
        let bytes = [UInt8](packet.data)
        var picture: [UInt8] = []
        var isKeyFrame = false
        for unit in AnnexB.units(in: bytes) {
            switch bytes[unit.lowerBound] & 0x1F {
            case 7:
                keep(bytes[unit], as: \.sps)
            case 8:
                keep(bytes[unit], as: \.pps)
            case 5:
                isKeyFrame = true
                append(bytes[unit], to: &picture)
            case 1:
                append(bytes[unit], to: &picture)
            default:
                // Delimiters and side information: the decoder does not need them.
                break
            }
        }
        guard !picture.isEmpty, !needsKeyFrame || isKeyFrame, let sps, let pps else {
            return []
        }
        needsKeyFrame = false
        guard !isFormatOut else {
            return [.picture(picture, isKeyFrame: isKeyFrame)]
        }
        guard isKeyFrame else {
            // New parameter sets in the middle belong to the next key frame.
            return [.picture(picture, isKeyFrame: false)]
        }
        isFormatOut = true
        return [.format(sps: sps, pps: pps), .picture(picture, isKeyFrame: true)]
    }

    private mutating func keep(_ unit: ArraySlice<UInt8>, as set: WritableKeyPath<H264Assembler, [UInt8]?>) {
        guard unit.count <= Self.maxParameterSetLength, self[keyPath: set].map({ !$0.elementsEqual(unit) }) ?? true else {
            return
        }
        self[keyPath: set] = Array(unit)
        isFormatOut = false
    }

    private func append(_ unit: ArraySlice<UInt8>, to picture: inout [UInt8]) {
        let length = UInt32(unit.count)
        picture.append(UInt8(truncatingIfNeeded: length >> 24))
        picture.append(UInt8(truncatingIfNeeded: length >> 16))
        picture.append(UInt8(truncatingIfNeeded: length >> 8))
        picture.append(UInt8(truncatingIfNeeded: length))
        picture.append(contentsOf: unit)
    }
}
