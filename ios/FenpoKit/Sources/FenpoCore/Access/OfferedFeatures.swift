import FenpoProtocol

/// The features that show only while the connected PC has them.
public enum OfferedFeatures {
    private static let needs: [(feature: Feature, capability: Fenpo_V1_Capability, needsWiFi: Bool)] = [
        // Playing the PC's sound is the phone's capability; a PC that sends it is known by the notes, which
        // came with it.
        (.pcSound, .notes, true),
        (.phoneMic, .notes, true),
        (.pcScreen, .pcScreen, true),
        (.extraScreen, .extraScreen, true),
        (.notes, .notes, true),
        (.pcLoad, .pcLoad, false),
        (.pad, .pad, true),
    ]

    /// Finds them.
    /// - Parameters:
    ///   - session: What both sides agreed on; `nil` while no PC is connected.
    ///   - hasWiFi: The data channel is up, not Bluetooth alone.
    public static func find(in session: NegotiatedSession?, hasWiFi: Bool) -> Set<Feature> {
        guard let session else {
            return []
        }
        var features = Set(needs.filter { (hasWiFi || !$0.needsWiFi) && session.supports($0.capability) }.map(\.feature))
        // An iPhone cannot say what page is open, so it does not offer this; it only asks.
        if session.peerCapabilities.contains(.openItem) {
            features.insert(.openPage)
        }
        return features.filter(FeatureAccess.isAvailable)
    }
}
