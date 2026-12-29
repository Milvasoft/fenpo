#if os(iOS)
import FenpoCore
import FenpoProtocol
import Foundation
import Synchronization

/// Takes the packets of the PC's screen on the reading thread and hands them, in order, to the main
/// thread. When that falls far behind, it leaves everything out until the next key frame.
final class ScreenIntake: Sendable {
    /// What the display gets.
    let outputs: AsyncStream<H264Assembler.Output>

    private let continuation: AsyncStream<H264Assembler.Output>.Continuation
    private let assembler = Mutex(H264Assembler())

    /// Two seconds of pictures.
    private static let mostWaiting = 60

    /// Creates an intake for one stream.
    init() {
        (outputs, continuation) = AsyncStream<H264Assembler.Output>.makeStream(bufferingPolicy: .bufferingOldest(Self.mostWaiting))
    }

    /// Nothing can be shown before a key frame comes.
    var needsKeyFrame: Bool {
        assembler.withLock { $0.needsKeyFrame }
    }

    /// Takes a packet.
    /// - Parameter packet: From the PC.
    func take(_ packet: Fenpo_V1_StreamPacket) {
        let made = assembler.withLock { $0.take(packet) }
        for output in made {
            if case .dropped = continuation.yield(output) {
                startOver()
                return
            }
        }
    }

    /// The decoder lost its place: nothing more until the next key frame.
    func startOver() {
        assembler.withLock { $0.startOver() }
    }

    /// The stream ended.
    func finish() {
        continuation.finish()
    }
}
#endif
