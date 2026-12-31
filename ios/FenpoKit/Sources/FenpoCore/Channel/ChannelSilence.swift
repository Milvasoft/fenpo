/// A Bluetooth channel that looks open while nobody is at the other end. After Fenpo restarts on the PC
/// the iPhone can keep a subscription the new Fenpo knows nothing about: no error, no answer. Opening the
/// channel again repairs it. A PC that stays silent is asked less and less often.
public struct ChannelSilence: Sendable {
    /// How long a `Hello` may stay without an answer, for each time in a row.
    public static let limits: [Duration] = [.seconds(10), .seconds(20), .seconds(40), .seconds(80), .seconds(160), .seconds(300)]

    private var waitingSince: ContinuousClock.Instant?
    private var reopened = 0

    /// Starts with a closed channel.
    public init() {
    }

    /// The channel opened and the `Hello` went out.
    /// - Parameter now: Current time.
    public mutating func opened(at now: ContinuousClock.Instant) {
        waitingSince = now
    }

    /// The PC answered the `Hello`.
    public mutating func answered() {
        waitingSince = nil
        reopened = 0
    }

    /// The channel closed. How often it was silent before still counts.
    public mutating func closed() {
        waitingSince = nil
    }

    /// Whether to close the channel and open it again.
    /// - Parameter now: Current time.
    public mutating func shouldReopen(at now: ContinuousClock.Instant) -> Bool {
        guard let waitingSince, waitingSince.duration(to: now) >= Self.limits[min(reopened, Self.limits.count - 1)] else {
            return false
        }
        self.waitingSince = nil
        reopened += 1
        return true
    }
}
