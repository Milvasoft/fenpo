import FenpoProtocol

/// The features that show only while the connected PC has them.
public enum OfferedFeatures {
    private static let needs: [(feature: Feature, capability: Fenpo_V1_Capability, needsWiFi: Bool)] = [
        (.pcSound, .pcSound, true),
        (.pcScreen, .pcScreen, true),
        (.notes, .notes, true),
        (.pcLoad, .pcLoad, false),
    ]

    /// Finds them.
    /// - Parameters:
    ///   - session: What both sides agreed on; `nil` while no PC is connected.
    ///   - hasWiFi: The data channel is up, not Bluetooth alone.
    public static func find(in session: NegotiatedSession?, hasWiFi: Bool) -> Set<Feature> {
        guard let session else {
            return []
        }
        return Set(needs.filter { (hasWiFi || !$0.needsWiFi) && session.supports($0.capability) && FeatureAccess.isAvailable($0.feature) }.map(\.feature))
    }
}
