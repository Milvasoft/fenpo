/// What the phone does with the PC's sound: either side starts it, every end is final. The caller
/// carries out the actions in their order.
public struct PcSoundSession: Equatable, Sendable {
    /// Where the sound stands.
    public enum Phase: Equatable, Sendable {
        case off

        /// The user turned it on and the PC has not answered yet.
        case asking

        /// The PC is ready; the media connection is being opened.
        case opening

        /// Sound, or silence, arrives.
        case playing
    }

    /// Something to do.
    public enum Action: Equatable, Sendable {
        /// Tell the PC that the phone wants the sound, or no longer.
        case tell(Bool)

        /// Open the media connection for this stream.
        case open(String)

        /// Close the media connection and the speaker.
        case close

        /// The user wanted it and did not get it: say so.
        case report
    }

    /// Longest stream id accepted from the PC.
    public static let maxIDLength = 128

    /// Where the sound stands now.
    public private(set) var phase = Phase.off

    /// The stream that is opened or plays.
    public private(set) var streamID: String?

    /// Creates a session that is off.
    public init() {
    }

    /// The user turned it on.
    public mutating func turnOn() -> [Action] {
        guard phase == .off else {
            return []
        }
        phase = .asking
        return [.tell(true)]
    }

    /// The user turned it off, here or on the lock screen, or a call came.
    public mutating func turnOff() -> [Action] {
        guard phase != .off else {
            return []
        }
        end()
        return [.close, .tell(false)]
    }

    /// `PcSound` arrived.
    /// - Parameters:
    ///   - isOn: The PC sends its sound.
    ///   - id: Id of the stream the phone opens.
    public mutating func pcSaid(isOn: Bool, id: String) -> [Action] {
        guard isOn else {
            let wasAsking = phase == .asking
            guard phase != .off else {
                return []
            }
            end()
            return wasAsking ? [.close, .report] : [.close]
        }
        guard !id.isEmpty, id.utf8.count <= Self.maxIDLength, id != streamID else {
            return []
        }
        let isReplacing = streamID != nil
        phase = .opening
        streamID = id
        return isReplacing ? [.close, .open(id)] : [.open(id)]
    }

    /// The media connection of a stream is open.
    public mutating func opened(_ id: String) {
        if phase == .opening, streamID == id {
            phase = .playing
        }
    }

    /// A stream could not be opened, or it broke or ended. A report about an older one changes nothing.
    /// - Parameters:
    ///   - id: The stream.
    ///   - isFault: It did not end because the PC closed it.
    public mutating func ended(_ id: String, isFault: Bool) -> [Action] {
        guard streamID == id else {
            return []
        }
        end()
        return isFault ? [.close, .tell(false), .report] : [.close]
    }

    /// The PC did not answer in time.
    public mutating func unanswered() -> [Action] {
        guard phase == .asking else {
            return []
        }
        end()
        return [.tell(false), .report]
    }

    /// The connection to the PC closed. The sound does not start again by itself.
    public mutating func disconnected() -> [Action] {
        guard phase != .off else {
            return []
        }
        end()
        return [.close]
    }

    private mutating func end() {
        phase = .off
        streamID = nil
    }
}
