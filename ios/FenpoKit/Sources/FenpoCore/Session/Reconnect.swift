/// Waits between attempts to reach the PC again: quick at first, then every 15 seconds.
public struct ReconnectSchedule: Sendable {
    /// The waits, in order; the last one repeats.
    public static let waits: [Duration] = [.seconds(1), .seconds(2), .seconds(4), .seconds(8), .seconds(15)]

    private var attempt = 0

    /// Creates a schedule that starts with the shortest wait.
    public init() {
    }

    /// The wait before the next attempt.
    public mutating func next() -> Duration {
        let wait = Self.waits[min(attempt, Self.waits.count - 1)]
        attempt += 1
        return wait
    }

    /// Starts over: something changed that makes an early attempt worthwhile.
    public mutating func reset() {
        attempt = 0
    }
}

/// Whether the PC still answers on a connection. Asks with a Ping when nothing arrived for a while;
/// any message counts as an answer. Told the time, so it can be tested without waiting.
public struct ChannelLiveness: Sendable {
    /// What to do now.
    public enum Step: Equatable, Sendable {
        /// Nothing for this long, then ask again.
        case wait(Duration)

        /// Send a Ping.
        case ping

        /// The PC does not answer any more: close the connection.
        case close
    }

    /// Silence before a Ping.
    public static let interval: Duration = .seconds(15)

    /// Time the PC has to answer a Ping.
    public static let answerLimit: Duration = .seconds(10)

    /// Unanswered Pings in a row that end the connection.
    public static let allowedMisses = 2

    /// Time for the answer when the network changed under a session that can go on: closing the connection
    /// costs nothing then, and until it is closed nothing goes over Bluetooth.
    public static let urgentLimit: Duration = .seconds(2)

    private var lastHeard: ContinuousClock.Instant
    private var pingSent: ContinuousClock.Instant?
    private var misses = 0
    private var isProbing = false
    private var isUrgent = false

    /// Starts watching a connection that just came up.
    /// - Parameter now: Current time.
    public init(now: ContinuousClock.Instant) {
        lastHeard = now
    }

    /// Something arrived from the PC.
    /// - Parameter now: Current time.
    public mutating func heard(at now: ContinuousClock.Instant) {
        lastHeard = now
        pingSent = nil
        misses = 0
        isProbing = false
        isUrgent = false
    }

    /// Something moved on another connection to the PC. After a change of the network that proves nothing about
    /// this one.
    /// - Parameter now: Current time.
    public mutating func movedElsewhere(at now: ContinuousClock.Instant) {
        if !isUrgent {
            heard(at: now)
        }
    }

    /// The network changed: ask at once instead of waiting for silence.
    public mutating func probe() {
        isProbing = true
    }

    /// The network changed and the session can go on over another connection: ask at once, also when an older
    /// question is open, and close after one short wait.
    public mutating func probeUrgently() {
        isProbing = true
        isUrgent = true
        pingSent = nil
    }

    /// Time the PC has to answer the Ping sent last.
    public var answerTime: Duration {
        isUrgent ? Self.urgentLimit : Self.answerLimit
    }

    /// Decides the next step. A `ping` is taken as sent.
    /// - Parameter now: Current time.
    public mutating func next(at now: ContinuousClock.Instant) -> Step {
        if let pingSent {
            let waited = pingSent.duration(to: now)
            guard waited >= answerTime else {
                return .wait(answerTime - waited)
            }
            misses += 1
            if isUrgent || misses >= Self.allowedMisses {
                return .close
            }
        } else if !isProbing {
            let silence = lastHeard.duration(to: now)
            guard silence >= Self.interval else {
                return .wait(Self.interval - silence)
            }
        }
        isProbing = false
        pingSent = now
        return .ping
    }
}
