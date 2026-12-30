import FenpoProtocol

/// Whether this iPhone can look at the PC's screen and use it.
public enum PCScreenAccess: Equatable, Sendable, CaseIterable {
    /// The PC allows it.
    case ready

    /// The PC does not allow it yet, and can ask its user.
    case ask

    /// It is switched off on the PC, or its Fenpo is too old to ask.
    case off

    /// The data channel is not up.
    case noWiFi

    /// Finds it.
    /// - Parameters:
    ///   - session: What both sides agreed on; `nil` while no PC is connected.
    ///   - hasWiFi: The data channel is up, not Bluetooth alone.
    public static func find(in session: NegotiatedSession?, hasWiFi: Bool) -> PCScreenAccess {
        guard let session, hasWiFi else {
            return .noWiFi
        }
        if session.supports(.pcScreen) {
            return .ready
        }
        return session.supports(.pcScreenAsk) ? .ask : .off
    }
}
