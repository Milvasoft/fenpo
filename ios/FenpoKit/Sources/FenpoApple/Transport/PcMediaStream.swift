#if os(iOS)
import FenpoCore
import FenpoProtocol
import Foundation

/// Media connections on which the PC writes: its sound and its screen.
enum PcMediaStream {
    /// Opens one and says what it is for.
    /// - Parameters:
    ///   - message: Stream id, kind and format.
    ///   - wifi: The control connection to the same PC.
    @MainActor
    static func open(_ message: Fenpo_V1_MediaStreamOpen, over wifi: WiFiChannel) async throws -> TLSControlConnection {
        let connection = try await wifi.openStream()
        var sequencer = EnvelopeSequencer()
        do {
            let first = sequencer.envelope(.mediaStreamOpen(message))
            try await connection.sendRaw(Data(try EnvelopeFraming.frame(try first.serializedBytes())))
        } catch {
            await connection.cancel()
            throw error
        }
        return connection
    }

    /// Reads packets, off the main thread, until the PC closes the connection.
    /// - Parameters:
    ///   - connection: The open connection.
    ///   - heard: Called now and then while packets arrive: the PC is there.
    ///   - take: Gets every packet in order.
    nonisolated static func read(_ connection: TLSControlConnection, heard: @Sendable () async -> Void, take: @Sendable (Fenpo_V1_StreamPacket) -> Void) async throws {
        var decoder = StreamPacketDecoder()
        var lastReport: ContinuousClock.Instant?
        while let data = try await connection.receiveRaw() {
            try Task.checkCancellation()
            for packet in try decoder.append(data) {
                take(packet)
            }
            let now = ContinuousClock.now
            if lastReport.map({ now - $0 > .seconds(2) }) ?? true {
                lastReport = now
                await heard()
            }
        }
    }
}
#endif
