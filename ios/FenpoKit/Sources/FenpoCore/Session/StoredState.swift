import Foundation

/// A stored value, told apart from "nothing stored" when the storage cannot be read. After a restart
/// iOS keeps Fenpo's storage locked until the iPhone is unlocked once, but may already start Fenpo
/// for Bluetooth; every read then looks empty.
public enum StoredState<Value: Sendable>: Sendable {
    /// Nothing is stored.
    case empty

    /// The storage is locked, or what it holds cannot be understood.
    case unreadable

    case present(Value)

    /// Judges what a read returned.
    /// - Parameters:
    ///   - data: The stored bytes, if the read returned any.
    ///   - hasMarker: A value that every used installation has came back from the same storage.
    ///   - isEmptyTrusted: The storage was unlocked when this process started, so an empty read is true.
    ///   - decode: Reads the value from the bytes.
    public init(data: Data?, hasMarker: Bool, isEmptyTrusted: Bool, decode: (Data) -> Value?) {
        if let data {
            self = decode(data).map(StoredState.present) ?? .unreadable
        } else {
            self = hasMarker || isEmptyTrusted ? .empty : .unreadable
        }
    }

    /// The value, if it is there and readable.
    public var value: Value? {
        if case .present(let value) = self {
            return value
        }
        return nil
    }

    /// Whether the read says anything at all.
    public var isUnreadable: Bool {
        if case .unreadable = self {
            return true
        }
        return false
    }
}

extension StoredState: Equatable where Value: Equatable {
}

/// What the first launch has to do. The keychain outlives a deleted app, so a new installation
/// removes the keys the one before left there. That must never happen to a pairing in use.
public enum FirstLaunchStep: Equatable, Sendable {
    /// Not the first launch.
    case nothing

    /// Cannot be decided now; the next launch decides.
    case wait

    /// An update from a version that did not record its first launch: keep everything.
    case record

    /// A new installation: remove the leftovers, then record.
    case removeLeftoversAndRecord

    /// Decides the step.
    /// - Parameters:
    ///   - isRecorded: The first launch is recorded already.
    ///   - isEmptyTrusted: The storage was unlocked when this process started.
    ///   - pairing: The stored pairing.
    public init<Value>(isRecorded: Bool, isEmptyTrusted: Bool, pairing: StoredState<Value>) {
        guard !isRecorded else {
            self = .nothing
            return
        }
        switch pairing {
        case .present:
            self = .record
        case .empty where isEmptyTrusted:
            self = .removeLeftoversAndRecord
        case .empty, .unreadable:
            self = .wait
        }
    }
}
