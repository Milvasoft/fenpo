/// The PC's sound between the network and the speaker: 16-bit stereo at 48 kHz.
///
/// Keeps about `target` in hand, so a packet that comes late is not heard. When the network delivers
/// faster than the speaker plays, or after a stall, the oldest sound goes: it would only make
/// everything after it late. The storage is made once; reading on the audio thread allocates nothing.
public struct SoundBuffer: Sendable {
    /// Samples a second.
    public static let sampleRate = 48_000

    /// Bytes of one frame: two channels of 16 bits.
    public static let frameSize = 4

    /// Frames in hand before playing starts, 100 ms.
    public static let target = 4_800

    /// With more than this in hand the oldest goes, 200 ms.
    public static let limit = 9_600

    /// Interleaved left and right, as a ring.
    private var samples = [Int16](repeating: 0, count: Self.limit * 2)
    private var first = 0
    private var isPlaying = false
    /// Frames the speaker wanted since sound arrived and before playing started.
    private var waited = 0

    /// Frames in hand.
    public private(set) var count = 0

    /// Frames dropped because too much was in hand.
    public private(set) var dropped = 0

    /// Creates an empty buffer.
    public init() {
    }

    /// Adds a packet from the PC.
    /// - Parameter bytes: Little-endian 16-bit samples, left and right in turn. A frame cut off at the end is ignored.
    public mutating func push(_ bytes: [UInt8]) {
        // Of a packet that is longer than the whole buffer only the end can still be played.
        let frames = min(bytes.count / Self.frameSize, Self.limit)
        guard frames > 0 else {
            return
        }
        if count + frames > Self.limit {
            // Down to the target at once, so that it does not happen again with the next packet.
            let excess = min(count, count + frames - Self.target)
            first = (first + excess) % Self.limit
            count -= excess
            dropped += excess
        }
        var offset = (bytes.count / Self.frameSize - frames) * Self.frameSize
        for _ in 0..<frames {
            let index = (first + count) % Self.limit * 2
            samples[index] = Int16(bitPattern: UInt16(bytes[offset]) | UInt16(bytes[offset + 1]) << 8)
            samples[index + 1] = Int16(bitPattern: UInt16(bytes[offset + 2]) | UInt16(bytes[offset + 3]) << 8)
            count += 1
            offset += Self.frameSize
        }
    }

    /// Takes what the speaker plays next. Gives fewer frames than wanted while there is nothing to
    /// play; the caller fills the rest with silence.
    /// - Parameters:
    ///   - frames: Frames the speaker wants.
    ///   - put: Gets the place, the left and the right sample between -1 and 1.
    /// - Returns: Frames given.
    public mutating func read(_ frames: Int, _ put: (Int, Float, Float) -> Void) -> Int {
        guard count > 0 else {
            isPlaying = false
            waited = 0
            return 0
        }
        if !isPlaying {
            // A short sound never fills the buffer: it plays after the same wait.
            guard count >= Self.target || waited >= Self.target else {
                waited += frames
                return 0
            }
            isPlaying = true
            waited = 0
        }
        let given = min(frames, count)
        for place in 0..<given {
            let index = (first + place) % Self.limit * 2
            put(place, Float(samples[index]) / 32_768, Float(samples[index + 1]) / 32_768)
        }
        first = (first + given) % Self.limit
        count -= given
        return given
    }

    /// Forgets everything in hand, for example after a pause.
    public mutating func clear() {
        first = 0
        count = 0
        waited = 0
        isPlaying = false
    }
}
