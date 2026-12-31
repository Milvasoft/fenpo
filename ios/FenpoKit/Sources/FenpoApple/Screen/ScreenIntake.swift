#if os(iOS)
import FenpoCore
import FenpoProtocol
import Foundation
import Synchronization

/// Takes the packets of the PC's screen on the reading threads, those of the media connection and of the
/// datagrams, and hands them, in order, to the main thread. When that falls far behind, it leaves everything out until the next key frame.
final class ScreenIntake: Sendable {
    /// What the display gets.
    let outputs: AsyncStream<H264Assembler.Output>

    private let continuation: AsyncStream<H264Assembler.Output>.Continuation
    private let taken = Mutex(Taken())

    /// Two seconds of pictures at the usual rate.
    private static let mostWaiting = 120

    private struct Taken {
        var assembler = H264Assembler()
        var newest = NewestFirst()
    }

    /// Creates an intake for one stream.
    init() {
        (outputs, continuation) = AsyncStream<H264Assembler.Output>.makeStream(bufferingPolicy: .bufferingOldest(Self.mostWaiting))
    }

    /// Nothing can be shown before a key frame comes.
    var needsKeyFrame: Bool {
        taken.withLock { $0.assembler.needsKeyFrame }
    }

    /// Takes a packet.
    /// - Parameter packet: From the PC.
    func take(_ packet: Fenpo_V1_StreamPacket) {
        // Both threads may have something: the order is kept only under the lock.
        taken.withLock { taken in
            guard taken.newest.lets(packet) else {
                return
            }
            for output in taken.assembler.take(packet) {
                if case .dropped = continuation.yield(output) {
                    taken.assembler.startOver()
                    return
                }
            }
        }
    }

    /// The decoder lost its place: nothing more until the next key frame.
    func startOver() {
        taken.withLock { $0.assembler.startOver() }
    }

    /// The stream ended.
    func finish() {
        continuation.finish()
    }
}
#endif
