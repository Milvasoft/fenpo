/// A Fenpo PC that Bonjour found on the network. Anyone can claim any id there; only the pinned
/// certificate proves that it is the paired PC.
public struct FoundPC: Equatable, Hashable, Sendable {
    /// PC id from the TXT record's `id`.
    public let id: String

    /// Name of the Bonjour service.
    public let serviceName: String

    /// Domain of the Bonjour service, e.g. `local.`.
    public let domain: String

    /// Creates an entry.
    /// - Parameters:
    ///   - id: PC id from the TXT record.
    ///   - serviceName: Name of the Bonjour service.
    ///   - domain: Domain of the Bonjour service.
    public init(id: String, serviceName: String, domain: String) {
        self.id = id
        self.serviceName = serviceName
        self.domain = domain
    }
}

/// Which addresses belong to the paired PC.
public enum PCAddresses {
    /// Addresses kept for one PC.
    public static let limit = 10

    /// The addresses the PC says it has, in its order: a VPN's comes last.
    /// - Parameter announced: `host:port` texts from its `DeviceState`.
    public static func known(from announced: [String]) -> [String] {
        var seen: Set<String> = []
        return Array(announced.prefix(100).compactMap(Endpoint.init(parsing:)).map(\.description).filter { seen.insert($0).inserted }.prefix(limit))
    }

    /// The found services that say they are the paired PC.
    /// - Parameters:
    ///   - found: Everything Bonjour found.
    ///   - pcID: Id of the paired PC.
    public static func services(in found: [FoundPC], of pcID: String) -> [FoundPC] {
        found.filter { !pcID.isEmpty && $0.id == pcID }
    }

    /// Puts an address that just worked in front of the known ones and drops the oldest beyond `limit`.
    /// - Parameters:
    ///   - address: Address where the PC answered with the pinned certificate.
    ///   - known: Addresses known so far, as `host:port`.
    public static func adding(_ address: Endpoint, to known: [String]) -> [String] {
        let text = address.description
        return Array(([text] + known.filter { $0 != text }).prefix(limit))
    }
}
