#if os(iOS)
import FenpoCore
import Foundation
import Network

/// Browses `_fenpo._tcp` with Bonjour while someone needs it. For the pairing scanner it makes iOS
/// ask for local network access before the first TLS connection; for the Wi-Fi channel it finds the
/// paired PC at an address nobody told the phone.
@MainActor
public final class PCBrowser {
    /// Who needs the browser.
    public enum Use: Sendable {
        case scanner
        case reconnect
        case session
    }

    /// The PCs that are visible now.
    public private(set) var found: [FoundPC] = []

    /// Called when a PC appears that was not visible before.
    public var onFound: ((FoundPC) -> Void)?

    private var uses: Set<Use> = []
    private var browser: NWBrowser?
    /// Tells a late callback of a replaced browser from one of the current.
    private var generation = 0
    private var restart: Task<Void, Never>?
    private let log = FenpoLog("Bonjour")

    /// Creates the browser.
    public init() {
    }

    /// Starts browsing; safe to call again.
    /// - Parameter use: Who needs it.
    public func start(for use: Use) {
        uses.insert(use)
        if browser == nil {
            browse()
        }
    }

    /// Stops browsing once nobody needs it any more.
    /// - Parameter use: Who is done.
    public func stop(for use: Use) {
        uses.remove(use)
        if uses.isEmpty {
            restart?.cancel()
            browser?.cancel()
            browser = nil
            found = []
        }
    }

    private func browse() {
        let browser = NWBrowser(for: .bonjourWithTXTRecord(type: FenpoIdentifiers.bonjourServiceType, domain: nil), using: .tcp)
        let log = log
        generation += 1
        let current = generation
        browser.stateUpdateHandler = { [weak self] state in
            log.info("Browser \(String(describing: state))")
            guard case .failed = state else {
                return
            }
            MainActor.assumeIsolated {
                guard let self, self.browser != nil, self.generation == current else {
                    return
                }
                self.browseAgain()
            }
        }
        browser.browseResultsChangedHandler = { [weak self] results, _ in
            let pcs = results.compactMap(Self.pc)
            MainActor.assumeIsolated {
                guard let self, self.browser != nil, self.generation == current else {
                    return
                }
                self.update(pcs)
            }
        }
        self.browser = browser
        browser.start(queue: .main)
    }

    /// A failed browser stays failed, for example after iOS restarted its Bonjour service.
    private func browseAgain() {
        browser?.cancel()
        browser = nil
        found = []
        restart?.cancel()
        restart = Task { [weak self] in
            try? await Task.sleep(for: .seconds(2))
            guard let self, !Task.isCancelled, !self.uses.isEmpty, self.browser == nil else {
                return
            }
            browse()
        }
    }

    private func update(_ pcs: [FoundPC]) {
        let new = pcs.filter { !found.contains($0) }
        found = pcs
        for pc in new {
            log.info("Found \(LogRedactor.mark(pc.serviceName)) with id \(pc.id)")
            onFound?(pc)
        }
    }

    private nonisolated static func pc(_ result: NWBrowser.Result) -> FoundPC? {
        guard case .service(let name, _, let domain, _) = result.endpoint, case .bonjour(let record) = result.metadata else {
            return nil
        }
        return FoundPC(id: record.dictionary["id"] ?? "", serviceName: name, domain: domain)
    }
}
#endif
