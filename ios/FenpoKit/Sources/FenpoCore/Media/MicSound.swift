import FenpoProtocol
import Foundation

/// Brings what the microphone gives (24,000 times a second from some headsets, 44,100 or 48,000 from
/// the iPhone) to the rate the PC gets. A windowed sinc, so that nothing rings or hisses.
public struct MicResampler: Sendable {
    /// Neighbours on each side of a sample.
    private static let reach = 8
    /// Places between two samples the filter is worked out for.
    private static let phases = 128

    /// How far the input moves for one sample of the output.
    private let step: Double
    private let filter: [Float]
    /// The input that is still needed, beginning with silence so that the first sample has neighbours.
    private var input = [Float](repeating: 0, count: MicResampler.reach)
    /// Where the next output sample lies in `input`.
    private var position = Double(MicResampler.reach)

    /// Creates a resampler.
    /// - Parameter rate: Samples a second the microphone gives; `nil` when no microphone can have it.
    public init?(from rate: Double) {
        guard rate.isFinite, rate >= 8_000, rate <= 192_000 else {
            return nil
        }
        step = rate / Double(SoundBuffer.sampleRate)
        // Coming down, what the output cannot hold is left out.
        let cut = min(1, 1 / step)
        let count = 2 * Self.reach
        var filter = [Float](repeating: 0, count: (Self.phases + 1) * count)
        for phase in 0...Self.phases {
            let part = Double(phase) / Double(Self.phases)
            var sum = 0.0
            var row = [Double](repeating: 0, count: count)
            for tap in 0..<count {
                let distance = Double(tap - Self.reach + 1) - part
                let angle = Double.pi * distance * cut
                let sinc = abs(angle) < 1e-9 ? 1 : sin(angle) / angle
                let window = 0.5 + 0.5 * cos(Double.pi * min(abs(distance) / Double(Self.reach), 1))
                row[tap] = sinc * window
                sum += row[tap]
            }
            for tap in 0..<count {
                filter[phase * count + tap] = Float(row[tap] / sum)
            }
        }
        self.filter = filter
    }

    /// Adds sound and returns what is ready of the output.
    /// - Parameter samples: From the microphone, -1 to 1.
    public mutating func take(_ samples: [Float]) -> [Float] {
        guard step != 1 else {
            return samples
        }
        input.append(contentsOf: samples)
        var output: [Float] = []
        output.reserveCapacity(Int(Double(samples.count) / step) + 2)
        let count = 2 * Self.reach
        while Int(position) + Self.reach < input.count {
            let place = Int(position)
            let phase = Int((position - Double(place)) * Double(Self.phases) + 0.5)
            var sum: Float = 0
            for tap in 0..<count {
                sum += input[place - Self.reach + 1 + tap] * filter[phase * count + tap]
            }
            output.append(sum)
            position += step
        }
        let done = min(Int(position) - Self.reach, input.count)
        if done > 0 {
            input.removeFirst(done)
            position -= Double(done)
        }
        return output
    }
}

/// Cuts the microphone's sound into the packets the PC gets: 20 milliseconds of 16 bit sound, one channel.
public struct MicPackets: Sendable {
    /// Samples in a packet.
    public static let samples = SoundBuffer.sampleRate / 50

    private var waiting: [Float] = []
    private var count: UInt64 = 0

    /// Loudest sample of what went out since the level was read.
    private var peak: Float = 0

    /// Creates it without sound.
    public init() {
    }

    /// Adds sound and returns the packets that are full.
    /// - Parameters:
    ///   - samples: -1 to 1, 48,000 a second.
    ///   - isSilent: Only silence goes out; what was heard is thrown away.
    public mutating func take(_ samples: [Float], isSilent: Bool) -> [Fenpo_V1_StreamPacket] {
        if isSilent {
            // Also what waits: it was heard before, but would go out after "muted".
            waiting = [Float](repeating: 0, count: waiting.count + samples.count)
        } else {
            waiting.append(contentsOf: samples)
        }
        var packets: [Fenpo_V1_StreamPacket] = []
        var start = 0
        while waiting.count - start >= Self.samples {
            packets.append(packet(waiting[start..<start + Self.samples]))
            start += Self.samples
        }
        waiting.removeFirst(start)
        return packets
    }

    /// How loud it was since the last call, 0 to 1 as the ear hears it.
    public mutating func level() -> Double {
        defer {
            peak = 0
        }
        return Self.level(of: peak)
    }

    /// From -50 decibels, a quiet room, to 0, the loudest there is.
    static func level(of peak: Float) -> Double {
        guard peak > 0 else {
            return 0
        }
        return min(max(1 + 20 * log10(Double(peak)) / 50, 0), 1)
    }

    private mutating func packet(_ samples: ArraySlice<Float>) -> Fenpo_V1_StreamPacket {
        var bytes: [UInt8] = []
        bytes.reserveCapacity(2 * Self.samples)
        for sample in samples {
            let value = sample.isFinite ? min(max(sample, -1), 1) : 0
            peak = max(peak, abs(value))
            let whole = UInt16(bitPattern: Int16((value * 32_767).rounded()))
            bytes.append(UInt8(truncatingIfNeeded: whole))
            bytes.append(UInt8(truncatingIfNeeded: whole >> 8))
        }
        var packet = Fenpo_V1_StreamPacket()
        packet.track = .audio
        packet.ptsUs = count * 20_000
        packet.data = Data(bytes)
        count += 1
        return packet
    }
}
