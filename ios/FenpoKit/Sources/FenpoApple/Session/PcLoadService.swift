#if os(iOS)
import FenpoCore
import FenpoProtocol
import Foundation

/// Asks the PC how busy it is while the user looks at it (protocol/README.md). Nobody looking, nothing
/// is sent.
@MainActor
public final class PcLoadService {
    /// The PC's last answer; `nil` until one comes.
    public private(set) var load: PCLoad?

    /// Called when `load` changes.
    public var onChange: (() -> Void)?

    /// The PC stops 40 seconds after a request.
    private static let askAgain: Duration = .seconds(20)
    private let central: BLECentral
    private let wifi: WiFiChannel
    private var asking: Task<Void, Never>?
    private var isWatched = false
    private var isInFront = true

    /// Creates the service.
    /// - Parameters:
    ///   - central: Bluetooth channel.
    ///   - wifi: Wi-Fi channel.
    public init(central: BLECentral, wifi: WiFiChannel) {
        self.central = central
        self.wifi = wifi
    }

    /// The card came on screen or left it.
    /// - Parameter isWatched: It is on screen.
    public func watch(_ isWatched: Bool) {
        self.isWatched = isWatched
        update()
    }

    /// Fenpo came to the front or left it.
    func appIsInFront(_ isInFront: Bool) {
        self.isInFront = isInFront
        update()
    }

    /// A channel to the PC is up: it does not know yet that somebody looks.
    func connected() {
        guard asking != nil else {
            return
        }
        ask(stop: false)
    }

    /// Another PC is the active one: the last one's numbers go.
    func pcChanged() {
        if load != nil {
            load = nil
            onChange?()
        }
    }

    /// Handles the PC's answer; returns whether it took the message.
    /// - Parameter envelope: Message from a channel.
    func handle(_ envelope: Fenpo_V1_Envelope) -> Bool {
        guard case .pcLoad(let message) = envelope.body else {
            return false
        }
        if asking != nil {
            load = PCLoad(message)
            onChange?()
        }
        return true
    }

    private func update() {
        let isNeeded = isWatched && isInFront && FeatureAccess.isAvailable(.pcLoad)
        guard isNeeded != (asking != nil) else {
            return
        }
        guard isNeeded else {
            asking?.cancel()
            asking = nil
            load = nil
            ask(stop: true)
            return
        }
        asking = Task { [weak self] in
            while !Task.isCancelled {
                self?.ask(stop: false)
                try? await Task.sleep(for: Self.askAgain)
            }
        }
    }

    /// Over Wi-Fi when it is up, otherwise over Bluetooth: the numbers are few.
    private func ask(stop: Bool) {
        var request = Fenpo_V1_PcLoadRequest()
        request.stop = stop
        if wifi.state == .connected {
            guard wifi.session?.supports(.pcLoad) == true else {
                return
            }
            let wifi = wifi
            Task {
                _ = try? await wifi.send(.pcLoadRequest(request))
            }
        } else if central.state == .ready, central.session?.supports(.pcLoad) == true {
            try? central.send(.pcLoadRequest(request))
        }
    }
}
#endif
