import FenpoProtocol

/// A monitor of the PC, as the user picks it.
public struct PCMonitor: Equatable, Sendable, Identifiable {
    /// Its number, from 1, left to right.
    public let id: UInt32

    /// Its name in Windows; may be empty.
    public let name: String

    /// The PC's main monitor.
    public let isPrimary: Bool

    /// Most monitors shown.
    public static let maxCount = 16

    /// Creates a monitor.
    public init(id: UInt32, name: String, isPrimary: Bool) {
        self.id = id
        self.name = name
        self.isPrimary = isPrimary
    }

    /// The usable entries of the PC's list.
    /// - Parameter monitors: From `PcScreenStatus`.
    public static func list(from monitors: [Fenpo_V1_PcMonitor]) -> [PCMonitor] {
        var seen: Set<UInt32> = []
        return monitors.prefix(maxCount).compactMap { monitor in
            guard monitor.number > 0, seen.insert(monitor.number).inserted else {
                return nil
            }
            return PCMonitor(id: monitor.number, name: PCName.usable(monitor.name) ?? "", isPrimary: monitor.primary)
        }
    }
}

/// What the phone does to show the PC's screen while its user looks at it. The caller carries out the
/// actions in their order.
public struct PcScreenSession: Equatable, Sendable {
    /// Why there is no picture.
    public enum End: Equatable, Sendable, CaseIterable {
        /// The PC's user has not allowed it.
        case notAllowed

        /// The PC is locked.
        case locked

        /// The PC stopped it, for example its user.
        case stopped

        /// It broke, or the PC could not start it.
        case failed

        /// The PC did not answer.
        case noAnswer

        /// The PC is not reachable; it goes on by itself.
        case notConnected
    }

    /// Where it stands.
    public enum Phase: Equatable, Sendable {
        /// Nobody looks.
        case off

        /// The PC was asked and has not answered.
        case asking

        /// The PC is ready; the media connection is being opened.
        case opening

        /// Pictures arrive.
        case showing

        /// There is no picture, and why.
        case ended(End)
    }

    /// Something to do.
    public enum Action: Equatable, Sendable {
        /// Ask for a monitor, 0 for the main one.
        case start(UInt32)

        /// Tell the PC that nobody looks any more.
        case stop

        /// Open the media connection for this stream.
        case open(String)

        /// Close the media connection.
        case close
    }

    /// Where it stands now.
    public private(set) var phase = Phase.off

    /// The stream that is opened or shown.
    public private(set) var streamID: String?

    /// The PC's monitors, as it last listed them.
    public private(set) var monitors: [PCMonitor] = []

    /// The monitor shown or asked for; 0 for the main one before the PC said which that is.
    public private(set) var monitor: UInt32 = 0

    /// Fenpo is in the background, where iOS shows nothing.
    private var isAway = false

    /// Creates a session nobody looks at.
    public init() {
    }

    private var isRunning: Bool {
        phase == .asking || phase == .opening || phase == .showing
    }

    /// The user opened the screen or tries again.
    /// - Parameter isConnected: The data channel is up.
    public mutating func begin(isConnected: Bool) -> [Action] {
        guard !isRunning else {
            return []
        }
        guard isConnected else {
            phase = .ended(.notConnected)
            return []
        }
        phase = .asking
        return [.start(monitor)]
    }

    /// The user closed the screen.
    public mutating func end() -> [Action] {
        let wasRunning = isRunning
        self = PcScreenSession()
        return wasRunning ? [.close, .stop] : []
    }

    /// The user picked another monitor. The picture stays until the PC answers.
    /// - Parameter number: Its number.
    public mutating func choose(_ number: UInt32) -> [Action] {
        guard phase != .off, number != monitor, monitors.contains(where: { $0.id == number }) else {
            return []
        }
        monitor = number
        guard isRunning else {
            return []
        }
        phase = .asking
        return [.start(number)]
    }

    /// `PcScreenStatus` arrived.
    /// - Parameter status: From the PC.
    public mutating func pcSaid(_ status: Fenpo_V1_PcScreenStatus) -> [Action] {
        guard phase != .off, !isAway else {
            return []
        }
        switch status.state {
        case .streaming:
            guard !status.streamID.isEmpty, status.streamID.utf8.count <= PcSoundSession.maxIDLength, status.streamID != streamID else {
                return []
            }
            let isReplacing = streamID != nil
            monitors = PCMonitor.list(from: status.monitors)
            monitor = status.monitor
            streamID = status.streamID
            phase = .opening
            return isReplacing ? [.close, .open(status.streamID)] : [.open(status.streamID)]
        case .locked:
            return finish(.locked)
        case .notAllowed:
            return finish(.notAllowed)
        case .stopped:
            // The end of what was shown before, when another start is already on its way.
            return phase == .asking ? [] : finish(.stopped)
        case .failed:
            return finish(.failed)
        case .unspecified, .UNRECOGNIZED:
            return []
        }
    }

    /// The media connection of a stream is open.
    public mutating func opened(_ id: String) {
        if phase == .opening, streamID == id {
            phase = .showing
        }
    }

    /// The media connection of a stream ended or could not be opened. The PC's reason may still
    /// follow. A report about an older stream changes nothing.
    /// - Parameters:
    ///   - id: The stream.
    ///   - isFault: It did not end because the PC closed it.
    public mutating func closed(_ id: String, isFault: Bool) -> [Action] {
        guard streamID == id else {
            return []
        }
        streamID = nil
        guard phase != .asking else {
            return [.close]
        }
        phase = .ended(isFault ? .failed : .stopped)
        return isFault ? [.close, .stop] : [.close]
    }

    /// The PC did not answer in time.
    public mutating func unanswered() -> [Action] {
        phase == .asking ? finish(.noAnswer) + [.stop] : []
    }

    /// The connection to the PC closed.
    public mutating func disconnected() -> [Action] {
        guard phase != .off, phase != .ended(.notConnected) else {
            return []
        }
        return finish(.notConnected)
    }

    /// The connection to the PC is back: whoever still looks sees the screen again.
    public mutating func connected() -> [Action] {
        phase == .ended(.notConnected) && !isAway ? begin(isConnected: true) : []
    }

    /// Fenpo went to the background.
    public mutating func leave() -> [Action] {
        guard phase != .off, !isAway else {
            return []
        }
        isAway = true
        let wasRunning = isRunning
        return finish(.notConnected) + (wasRunning ? [.stop] : [])
    }

    /// Fenpo is in front again.
    /// - Parameter isConnected: The data channel is up.
    public mutating func comeBack(isConnected: Bool) -> [Action] {
        guard isAway else {
            return []
        }
        isAway = false
        return phase == .off ? [] : begin(isConnected: isConnected)
    }

    private mutating func finish(_ end: End) -> [Action] {
        let hadStream = streamID != nil
        streamID = nil
        phase = .ended(end)
        return hadStream ? [.close] : []
    }
}
