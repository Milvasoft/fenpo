#if os(iOS)
import FenpoCore
import Foundation
import Network

/// Sends wake packets to the PC's last address. Nothing answers them; whether the PC woke shows when
/// Fenpo connects. The router has to know the address still, which iOS gives no way around without
/// Apple's multicast entitlement.
enum WakeSender {
    /// Wakes the paired PC, from any process.
    /// - Parameter record: The pairing.
    /// - Throws: `FenpoActionError` when there is no way to try.
    static func wake(_ record: PairedPCRecord?) async throws {
        guard let record else {
            throw FenpoActionError.notPaired
        }
        guard let targets = record.wakeTargets, !targets.isEmpty else {
            throw FenpoActionError.wakeNotSetUp
        }
        guard await send(to: targets) else {
            throw FenpoActionError.notConnected
        }
        FenpoLog("Wake").info("Wake signal sent to \(targets.count) adapter(s)")
    }

    /// Sends the packet of each adapter a few times: a single one is easily lost.
    /// - Parameter targets: The PC's adapters.
    /// - Returns: Whether iOS let at least one packet out.
    static func send(to targets: [WakeTarget]) async -> Bool {
        await withTaskGroup(of: Bool.self) { group in
            for target in targets {
                group.addTask {
                    await send(target)
                }
            }
            var isSent = false
            for await result in group {
                isSent = isSent || result
            }
            return isSent
        }
    }

    private static func send(_ target: WakeTarget) async -> Bool {
        guard let port = NWEndpoint.Port(rawValue: WakeTarget.port) else {
            return false
        }
        let connection = NWConnection(host: NWEndpoint.Host(target.address), port: port, using: .udp)
        connection.start(queue: .global(qos: .userInitiated))
        // Without a network or the local network permission the packets would wait for ever; cancelling
        // the connection ends their wait.
        let timer = Task {
            try await Task.sleep(for: .seconds(4))
            connection.cancel()
        }
        defer {
            timer.cancel()
            connection.cancel()
        }
        var isSent = false
        for _ in 0..<3 {
            let isOut = await withCheckedContinuation { (continuation: CheckedContinuation<Bool, Never>) in
                connection.send(content: Data(target.packet), completion: .contentProcessed { error in
                    continuation.resume(returning: error == nil)
                })
            }
            isSent = isSent || isOut
            guard isOut else {
                break
            }
            try? await Task.sleep(for: .milliseconds(200))
        }
        return isSent
    }
}
#endif
