#if os(iOS)
import FenpoCore
import FenpoProtocol
import Foundation

/// `FenpoActions` over the two channels: small messages go over BLE, which also works in the
/// background; anything larger, or anything while BLE is down, goes over the Wi-Fi channel.
@MainActor
public final class LiveFenpoActions: FenpoActions {
    private let store: PairedPCStore
    /// `nil` outside the app: the Bluetooth channel and its counters belong to the app process.
    private let central: BLECentral?
    private let wifi: WiFiChannel
    private let transfers: FileTransferService
    private let log = FenpoLog("Actions")

    /// Creates the actions.
    public init(store: PairedPCStore, central: BLECentral?, wifi: WiFiChannel, transfers: FileTransferService) {
        self.store = store
        self.central = central
        self.wifi = wifi
        self.transfers = transfers
    }

    /// Does one thing over a short Wi-Fi connection, for a widget or control whose intent runs in the
    /// extension's process while the app does not run.
    /// - Parameter work: What to ask of the PC.
    public static func once<T: Sendable>(_ work: @Sendable (any FenpoActions) async throws -> T) async throws -> T {
        let wifi = WiFiChannel(client: DataChannelClient(role: .share))
        defer {
            wifi.disconnect()
        }
        let actions = LiveFenpoActions(store: PairedPCStore(), central: nil, wifi: wifi, transfers: FileTransferService(wifi: wifi))
        return try await work(actions)
    }

    public nonisolated func sendText(_ text: String) async throws {
        try await performSendText(text)
    }

    public nonisolated func sendClipboard(_ payload: ClipboardPayload) async throws {
        try await performSendClipboard(payload)
    }

    public nonisolated func fetchPCClipboard() async throws -> String {
        try await performFetchPCClipboard()
    }

    public nonisolated func lockPC() async throws {
        try await deliver(.lockPc(Fenpo_V1_LockPc()), what: "LockPc")
    }

    public nonisolated func openOnPC(_ url: URL) async throws {
        var message = Fenpo_V1_OpenUrl()
        message.url = url.absoluteString
        try await deliver(.openURL(message), what: "OpenUrl")
    }

    public nonisolated func sendFiles(_ files: [OutgoingFile]) async throws {
        try await performSendFiles(files)
    }

    public nonisolated func reportFocus(_ isActive: Bool) async throws {
        try await performReportFocus(isActive)
    }

    public nonisolated func presenter(_ command: PresenterCommand) async throws {
        try await performPresenter(command)
    }

    public nonisolated func wakePC() async throws {
        try await WakeSender.wake(store.load())
    }

    public nonisolated func runCommand(_ id: String) async throws {
        try await performRunCommand(id)
    }

    public nonisolated func testConnection() async throws -> ChannelLinks {
        try await performTestConnection()
    }

    public nonisolated func pcMedia(_ command: PCMediaCommand) async throws {
        try await performPCMedia(command)
    }

    private func performRunCommand(_ id: String) async throws {
        guard store.load() != nil else {
            throw FenpoActionError.notPaired
        }
        var run = Fenpo_V1_RunPcCommand()
        run.id = id
        let body = Fenpo_V1_Envelope.OneOf_Body.runPcCommand(run)
        let reply: Fenpo_V1_Envelope
        do {
            if await bluetoothReady(), let central, let session = central.session {
                guard session.supports(.pcCommands) else {
                    throw FenpoActionError.unsupportedByPC
                }
                reply = try await withTimeout(.seconds(10)) {
                    try await central.request(body)
                }
            } else {
                try await connectWiFi()
                guard wifi.session?.supports(.pcCommands) == true else {
                    throw FenpoActionError.unsupportedByPC
                }
                reply = try await wifi.request(body, timeout: .seconds(10))
            }
        } catch let error as FenpoActionError {
            throw error
        } catch {
            log.error("No answer to a command: \(String(describing: error))")
            throw FenpoActionError.notConnected
        }
        try PCCommand.check(reply)
        log.info("The PC started a command")
    }

    private func performTestConnection() async throws -> ChannelLinks {
        guard store.load() != nil else {
            throw FenpoActionError.notPaired
        }
        guard !ConnectionPause().isOn else {
            throw FenpoActionError.paused
        }
        async let bluetooth = answersOverBluetooth()
        async let wifi = answersOverWiFi()
        let links = ChannelLinks(bluetooth: await bluetooth, wifi: await wifi, usb: false)
        log.info("Connection test: BLE \(links.bluetooth), Wi-Fi \(links.wifi)")
        guard links.isConnected else {
            throw FenpoActionError.notConnected
        }
        return links
    }

    private func answersOverBluetooth() async -> Bool {
        guard let central, central.isConfigured, await bluetoothReady() else {
            return false
        }
        let ping = makePing()
        return (try? await withTimeout(.seconds(5)) {
            try await central.request(ping)
        }) != nil
    }

    private func answersOverWiFi() async -> Bool {
        do {
            try await wifi.connectIfNeeded()
            _ = try await wifi.request(makePing(), timeout: .seconds(5))
            return true
        } catch {
            return false
        }
    }

    private func makePing() -> Fenpo_V1_Envelope.OneOf_Body {
        var ping = Fenpo_V1_Ping()
        ping.nonce = UInt64.random(in: 1...UInt64.max)
        return .ping(ping)
    }

    private func performPCMedia(_ command: PCMediaCommand) async throws {
        var message = Fenpo_V1_MediaCommand()
        switch command {
        case .toggle:
            message.action = .toggle
        case .next:
            message.action = .next
        case .previous:
            message.action = .previous
        case .volume(let percent):
            message.action = .setVolume
            message.volumePercent = UInt32(min(100, max(0, percent)))
        }
        try await deliver(.mediaCommand(message), what: "media command")
    }

    private func performPresenter(_ command: PresenterCommand) async throws {
        let input = Fenpo_V1_PcInput.presenter(command == .next ? .next : .previous)
        try await deliver(.pcInput(input), what: "presenter step")
    }

    /// Sends the Focus state again after the PC's `Hello` on a channel: the PC forgets it when the
    /// iPhone disconnects. Does nothing until the filter has reported once.
    /// - Parameter channel: Channel that just finished its handshake.
    public func resendFocus(over channel: FenpoServices.Channel) {
        guard UserDefaults(suiteName: FenpoIdentifiers.appGroup)?.object(forKey: FocusSync.stateKey) != nil else {
            return
        }
        let body = Fenpo_V1_Envelope.OneOf_Body.deviceState(focusState())
        switch channel {
        case .bluetooth:
            guard let central, central.state == .ready else {
                return
            }
            try? central.send(body)
            log.info("Sent Focus state over BLE")
        case .wifi:
            let wifi = wifi
            let log = log
            Task {
                do {
                    _ = try await wifi.send(body)
                    log.info("Sent Focus state over Wi-Fi")
                } catch {
                    log.info("Focus state not sent over Wi-Fi: \(String(describing: error))")
                }
            }
        }
    }

    private func performReportFocus(_ isActive: Bool) async throws {
        UserDefaults(suiteName: FenpoIdentifiers.appGroup)?.set(isActive, forKey: FocusSync.stateKey)
        try await deliver(.deviceState(focusState()), what: "Focus state")
    }

    private func focusState() -> Fenpo_V1_DeviceState {
        let defaults = UserDefaults(suiteName: FenpoIdentifiers.appGroup)
        var state = Fenpo_V1_DeviceState()
        state.focusActive = FocusSync.reportedState(
            filterActive: defaults?.bool(forKey: FocusSync.stateKey) ?? false,
            enabled: FocusSync.isEnabled(in: defaults)
        )
        return state
    }

    private func performSendFiles(_ files: [OutgoingFile]) async throws {
        guard store.load() != nil else {
            throw FenpoActionError.notPaired
        }
        guard !ConnectionPause().isOn else {
            throw FenpoActionError.paused
        }
        try await transfers.send(files)
    }

    private func performSendText(_ text: String) async throws {
        try await performSendClipboard(ClipboardPayload(.text(text)))
    }

    private func performSendClipboard(_ payload: ClipboardPayload) async throws {
        guard !payload.isEmpty else {
            throw FenpoActionError.emptyText
        }
        guard ClipboardOnOpen.isSharingEnabled(in: UserDefaults(suiteName: FenpoIdentifiers.appGroup)) else {
            throw FenpoActionError.sharingOff
        }
        try await deliver(.clipboard(payload.item()), what: "clipboard \(payload.logDescription)")
    }

    private func performFetchPCClipboard() async throws -> String {
        guard store.load() != nil else {
            throw FenpoActionError.notPaired
        }
        let reply: Fenpo_V1_Envelope
        if await bluetoothReady(), let central {
            reply = try await withTimeout(.seconds(5)) {
                try await central.request(.clipboardRequest(Fenpo_V1_ClipboardRequest()))
            }
        } else {
            try await connectWiFi()
            let wifi = wifi
            let answer = Task {
                try await wifi.next(timeout: .seconds(5)) { envelope in
                    if case .clipboard = envelope.body {
                        return true
                    }
                    if case .error = envelope.body {
                        return true
                    }
                    return false
                }
            }
            try await wifi.send(.clipboardRequest(Fenpo_V1_ClipboardRequest()))
            reply = try await answer.value
        }
        switch reply.body {
        case .clipboard(let item):
            switch item.content {
            case .text(let text):
                return text
            case .url(let url):
                return url
            default:
                throw FenpoActionError.nothingFromPC
            }
        default:
            throw FenpoActionError.nothingFromPC
        }
    }

    /// BLE first; Wi-Fi when BLE is down or the message is too large for it.
    private func deliver(_ body: Fenpo_V1_Envelope.OneOf_Body, what: String) async throws {
        guard store.load() != nil else {
            throw FenpoActionError.notPaired
        }
        if await bluetoothReady(), let central {
            do {
                try central.send(body)
                log.info("Sent \(what) over BLE")
                return
            } catch BLEChunking.Error.messageTooLarge {
                log.info("Too large for BLE, using Wi-Fi")
            }
        }
        try await connectWiFi()
        do {
            try await wifi.send(body)
            log.info("Sent \(what) over Wi-Fi")
        } catch {
            throw FenpoActionError.notConnected
        }
    }

    /// Gives a just-launched app a few seconds to reconnect BLE.
    private func bluetoothReady() async -> Bool {
        guard let central, !ConnectionPause().isOn else {
            return false
        }
        if central.state == .ready {
            return true
        }
        return (try? await withTimeout(.seconds(6)) {
            try await central.waitUntilReady()
        }) != nil
    }

    private func connectWiFi() async throws {
        do {
            try await wifi.connectIfNeeded()
        } catch let error as FenpoActionError {
            throw error
        } catch {
            log.info("Wi-Fi channel not available: \(String(describing: error))")
            throw FenpoActionError.notConnected
        }
    }
}
#endif
