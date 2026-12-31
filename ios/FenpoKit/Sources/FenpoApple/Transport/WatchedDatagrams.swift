import CryptoKit
import Darwin
import FenpoCore
import FenpoProtocol
import Foundation
import Synchronization

/// Takes the PC's pictures as datagrams (protocol/README.md, "Pictures as datagrams"), on a thread of its own.
public final class WatchedDatagrams: Sendable {
    /// What the first frame of the media connection says about it.
    public let offer: Fenpo_V1_MediaDatagrams

    private static let largest = 2_048
    private static let waitingBytes: Int32 = 2 * 1_024 * 1_024
    /// How long the thread waits for a datagram before it looks for what is missing.
    private static let tick: Int32 = 5
    private static let restingTick: Int32 = 50
    private static let restsAfter: UInt64 = 1_000

    private let isClosed = Atomic(false)

    /// Listens on a free port.
    /// - Parameter show: Gets pictures in the form of the media connection.
    /// - Returns: `nil` when that is not possible: the pictures then come on the connection.
    public init?(show: @escaping @Sendable (Fenpo_V1_StreamPacket) -> Void) {
        let descriptor = socket(AF_INET, SOCK_DGRAM, 0)
        guard descriptor >= 0 else {
            return nil
        }
        var buffer = Self.waitingBytes
        _ = setsockopt(descriptor, SOL_SOCKET, SO_RCVBUF, &buffer, socklen_t(MemoryLayout<Int32>.size))
        guard let port = Self.bindToFreePort(descriptor) else {
            Darwin.close(descriptor)
            return nil
        }
        let key = SymmetricKey(size: .bits256).withUnsafeBytes { Array($0) }
        var offer = Fenpo_V1_MediaDatagrams()
        offer.port = UInt32(port)
        offer.key = Data(key)
        self.offer = offer
        let thread = Thread { [self] in
            run(descriptor, key: key, show: show)
        }
        thread.name = "Fenpo datagrams"
        thread.qualityOfService = .userInteractive
        thread.start()
    }

    /// Stops it; nothing is shown any more soon after.
    public func close() {
        isClosed.store(true, ordering: .relaxed)
    }

    /// The thread has the socket, so that it is never closed under its hands.
    private func run(_ descriptor: Int32, key: [UInt8], show: (Fenpo_V1_StreamPacket) -> Void) {
        defer {
            Darwin.close(descriptor)
        }
        var receiver = DatagramReceiver(seal: DatagramSeal(key: key))
        var bytes = [UInt8](repeating: 0, count: Self.largest)
        var pc: sockaddr_in?
        var heard: UInt64 = 0
        while !isClosed.load(ordering: .relaxed) {
            let isResting = DispatchTime.now().uptimeNanoseconds / 1_000_000 - heard > Self.restsAfter
            var wanted = pollfd(fd: descriptor, events: Int16(POLLIN), revents: 0)
            let ready = poll(&wanted, 1, isResting ? Self.restingTick : Self.tick)
            let now = DispatchTime.now().uptimeNanoseconds / 1_000_000
            if ready > 0 {
                var from = sockaddr_in()
                var length = socklen_t(MemoryLayout<sockaddr_in>.size)
                let count = withUnsafeMutablePointer(to: &from) { pointer in
                    pointer.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                        recvfrom(descriptor, &bytes, Self.largest, 0, $0, &length)
                    }
                }
                if count > 0 {
                    heard = now
                    let (packets, isNewest) = receiver.take(Array(bytes[..<count]), at: now)
                    if isNewest {
                        pc = from
                    }
                    packets.forEach(show)
                } else if count < 0, errno != EAGAIN, errno != EINTR {
                    // The network changes just now.
                    usleep(useconds_t(Self.tick) * 1_000)
                }
            } else if ready < 0, errno != EINTR {
                usleep(useconds_t(Self.tick) * 1_000)
            }
            if var to = pc, let report = receiver.report(at: now) {
                // One that cannot be sent is lost, like any other datagram may be.
                _ = withUnsafePointer(to: &to) { pointer in
                    pointer.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                        sendto(descriptor, report, report.count, 0, $0, socklen_t(MemoryLayout<sockaddr_in>.size))
                    }
                }
            }
        }
    }

    private static func bindToFreePort(_ descriptor: Int32) -> UInt16? {
        var address = sockaddr_in()
        address.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
        address.sin_family = sa_family_t(AF_INET)
        address.sin_addr.s_addr = INADDR_ANY
        var length = socklen_t(MemoryLayout<sockaddr_in>.size)
        let isBound = withUnsafeMutablePointer(to: &address) { pointer in
            pointer.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                bind(descriptor, $0, length) == 0 && getsockname(descriptor, $0, &length) == 0
            }
        }
        return isBound ? UInt16(bigEndian: address.sin_port) : nil
    }
}
