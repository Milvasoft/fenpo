import CryptoKit
import FenpoCore
import Foundation

/// AES-256-GCM on the datagrams of a media connection (protocol/README.md, "Pictures as datagrams"):
/// `number (8) || ciphertext || tag (16)`. Its key must never be given to a second one of the same side.
public struct DatagramSeal: DatagramSealing {
    /// Key size in bytes.
    public static let keyLength = 32

    private static let numberLength = 8
    private static let tagLength = 16
    private static let associatedData = Array("fenpo-media-v1".utf8)

    private let key: SymmetricKey
    private let sender: BLEChannelNonce.Sender
    private let peer: BLEChannelNonce.Sender
    private var last: UInt64 = 0

    /// Creates a seal.
    /// - Parameters:
    ///   - key: `MediaDatagrams.key`, 32 bytes.
    ///   - sender: This side; the phone, but for tests.
    public init(key: [UInt8], sender: BLEChannelNonce.Sender = .phone) {
        self.key = SymmetricKey(data: key)
        self.sender = sender
        peer = sender == .phone ? .pc : .phone
    }

    public mutating func seal(_ plaintext: [UInt8]) throws -> [UInt8] {
        last += 1
        let nonce = BLEChannelNonce.make(sender: sender, counter: last)
        let box = try AES.GCM.seal(plaintext, using: key, nonce: AES.GCM.Nonce(data: nonce), authenticating: Self.associatedData)
        var datagram: [UInt8] = Array(nonce.suffix(Self.numberLength))
        datagram += box.ciphertext
        datagram += box.tag
        return datagram
    }

    public func open(_ datagram: [UInt8]) -> (number: UInt64, plaintext: [UInt8])? {
        guard datagram.count >= Self.numberLength + Self.tagLength else {
            return nil
        }
        let number = datagram.prefix(Self.numberLength).reduce(UInt64(0)) { $0 << 8 | UInt64($1) }
        guard let nonce = try? AES.GCM.Nonce(data: BLEChannelNonce.make(sender: peer, counter: number)),
              let box = try? AES.GCM.SealedBox(nonce: nonce, ciphertext: datagram[Self.numberLength..<(datagram.count - Self.tagLength)], tag: datagram.suffix(Self.tagLength)),
              let plaintext = try? AES.GCM.open(box, using: key, authenticating: Self.associatedData) else {
            return nil
        }
        return (number, Array(plaintext))
    }
}
