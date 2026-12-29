import FenpoProtocol

/// One side runs an older Fenpo than the other, read from what each offers. Both keep working
/// together; the app says where an update brings what is missing.
public enum VersionGap: Equatable, Sendable {
    /// Fenpo on the PC lacks features this app can use.
    case pcIsOlder

    /// The PC offers something this app does not know.
    case phoneIsOlder

    /// What the newest Fenpo for Windows always offers and older ones do not. Its screen is missing
    /// here: the PC offers that only while its user allows it.
    static let expectedOfPC: Set<Fenpo_V1_Capability> = [.photoBackup, .pcCommands, .notes, .pcLoad, .transferPause]

    /// Compares the two sides.
    /// - Parameter session: What the PC said in its `Hello`.
    /// - Returns: `nil` when neither lacks anything.
    public static func find(in session: NegotiatedSession) -> VersionGap? {
        let isUnknown = session.peerCapabilities.contains { capability in
            if case .UNRECOGNIZED = capability {
                return true
            }
            return false
        }
        if isUnknown {
            return .phoneIsOlder
        }
        return expectedOfPC.isSubset(of: session.peerCapabilities) ? nil : .pcIsOlder
    }
}
