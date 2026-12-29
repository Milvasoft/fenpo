import FenpoProtocol

/// Splits what the PC writes on a media connection (`[uint32 length][StreamPacket]`) into packets.
public struct StreamPacketDecoder: Sendable {
    private var frames = EnvelopeFrameDecoder()

    /// Creates an empty decoder.
    public init() {
    }

    /// Adds received bytes and returns the packets they complete.
    /// - Parameter bytes: Newly received bytes, in any chunking.
    /// - Throws: When the stream is not one of packets; nothing after that can be read.
    public mutating func append(_ bytes: some Sequence<UInt8>) throws -> [Fenpo_V1_StreamPacket] {
        try frames.append(bytes).map { try Fenpo_V1_StreamPacket(serializedBytes: $0) }
    }
}
