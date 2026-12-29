#if os(iOS)
import FenpoCore
import FileProvider
import Foundation

/// The Files app location of the active PC's shared folders: added under the PC's name while it is the
/// active one, removed when another is used or none is paired. Every PC has a location of its own, so
/// iOS never shows what it keeps of one PC's folders under another.
@MainActor
public enum PCFilesDomain {
    private static var last: Task<Void, Never>?

    /// Makes the Files app match the active PC, one change after the other.
    /// - Parameter pc: The active PC, or `nil` without a pairing.
    public static func sync(_ pc: PairedPCRecord?) {
        let previous = last
        let identifier = pc?.filesDomainID
        let name = pc?.name
        last = Task {
            await previous?.value
            await apply(identifier: identifier, name: name)
        }
    }

    private static func apply(identifier: String?, name: String?) async {
        let log = FenpoLog("Files")
        guard let identifier, let name else {
            do {
                try await NSFileProviderManager.removeAllDomains()
                log.info("Files location removed")
            } catch {
                log.error("Files location not removed: \(String(describing: error))")
            }
            return
        }
        for other in await identifiers() where other != identifier {
            do {
                try await NSFileProviderManager.remove(domain(other, name: ""))
                log.info("Files location of another PC removed")
            } catch {
                log.error("Files location of another PC not removed: \(String(describing: error))")
            }
        }
        do {
            try await NSFileProviderManager.add(domain(identifier, name: name))
            log.info("Files location added")
        } catch {
            log.error("Files location not added: \(String(describing: error))")
        }
    }

    private nonisolated static func domain(_ identifier: String, name: String) -> NSFileProviderDomain {
        NSFileProviderDomain(identifier: NSFileProviderDomainIdentifier(rawValue: identifier), displayName: name)
    }

    private nonisolated static func identifiers() async -> [String] {
        await withCheckedContinuation { continuation in
            NSFileProviderManager.getDomainsWithCompletionHandler { domains, _ in
                continuation.resume(returning: domains.map(\.identifier.rawValue))
            }
        }
    }
}
#endif
