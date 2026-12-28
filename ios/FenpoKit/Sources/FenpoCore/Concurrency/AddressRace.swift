/// Tries all addresses of the PC at once and keeps the first connection.
public enum AddressRace {
    /// How the race ended.
    public enum Outcome<Connection: Sendable>: Sendable {
        /// The first connection that came up. All others are closed.
        case connected(Connection)

        /// No address worked, with the reason of each.
        case failed([AddressFailure])
    }

    /// Runs the race. Returns once every attempt has ended, so nothing of it is left behind.
    /// - Parameters:
    ///   - targets: Addresses to try.
    ///   - connect: Opens a connection; cancelled as soon as another attempt has won.
    ///   - discard: Closes a connection that came up too late.
    public static func run<Target: Sendable, Connection: Sendable>(
        _ targets: [Target],
        connect: @escaping @Sendable (Target) async -> Result<Connection, AddressFailure>,
        discard: @escaping @Sendable (Connection) async -> Void
    ) async -> Outcome<Connection> {
        await withTaskGroup(of: Result<Connection, AddressFailure>.self, returning: Outcome<Connection>.self) { group in
            for target in targets {
                group.addTask {
                    await connect(target)
                }
            }
            var winner: Connection?
            var failures: [AddressFailure] = []
            while let result = await group.next() {
                switch result {
                case .success(let connection):
                    if winner == nil {
                        winner = connection
                        group.cancelAll()
                    } else {
                        await discard(connection)
                    }
                case .failure(let failure):
                    failures.append(failure)
                }
            }
            if let winner {
                return .connected(winner)
            }
            return .failed(failures)
        }
    }
}

/// How long one connection attempt may take. While iOS asks for local network access the attempt
/// stays open much longer: the answer is the user's, and the connection goes on after it.
public struct ConnectPatience: Sendable {
    private let limit: Duration
    private let permissionLimit: Duration
    private var connecting: Duration = .zero
    private var asking: Duration = .zero

    /// Creates the limits of one attempt.
    /// - Parameters:
    ///   - limit: Longest time without an answer from the address.
    ///   - permissionLimit: Longest time iOS may hold the connection back for the permission.
    public init(limit: Duration, permissionLimit: Duration) {
        self.limit = limit
        self.permissionLimit = permissionLimit
    }

    /// Counts time that passed.
    /// - Parameters:
    ///   - duration: Time since the last call.
    ///   - isAsking: iOS holds the connection back for the permission.
    /// - Returns: Whether the attempt should be given up.
    public mutating func isOver(after duration: Duration, isAsking: Bool) -> Bool {
        if isAsking {
            // The address gets its full time once the permission is there.
            connecting = .zero
            asking += duration
            return asking >= permissionLimit
        }
        connecting += duration
        return connecting >= limit
    }
}
