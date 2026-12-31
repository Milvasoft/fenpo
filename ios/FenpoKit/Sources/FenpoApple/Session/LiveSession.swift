#if os(iOS)
import FenpoCore
import FenpoProtocol
import Foundation
import UIKit
import UserNotifications

/// Session state from the stored pairing, the BLE channel, the Wi-Fi channel and the transfers.
@MainActor
public final class LiveSession: SessionProviding {
    /// What plays on the PC, from its `MediaState`; set by `FenpoServices`.
    public var pcMedia: PCMedia?

    /// Whether the iPhone has a Wi-Fi network; set by `FenpoServices`, which watches the network.
    var hasWiFi: () -> Bool? = { nil }

    /// Whether a VPN is on; set by `FenpoServices` as well.
    var hasVPN: () -> Bool = { false }

    /// Tries to reach the PC now; set by `FenpoServices`, which owns the attempts.
    var tryNow: () async -> Void = {}

    /// Leaves the PC and stays away; set by `FenpoServices`, which owns the connections.
    var leave: () -> Void = {}

    /// Forgets a paired PC; set by `FenpoServices` as well.
    var forget: (String) async throws -> Void = { _ in }

    /// Goes to another paired PC; set by `FenpoServices` as well.
    var change: (String) async -> Void = { _ in }

    private let store: PairedPCStore
    private let central: BLECentral
    private let wifi: WiFiChannel
    private let transfers: FileTransferService
    private let transferStore: TransferStore
    private let accessories: AccessorySetup
    private let log = FenpoLog("Session")

    /// Creates the session.
    public init(store: PairedPCStore, central: BLECentral, wifi: WiFiChannel, transfers: FileTransferService, transferStore: TransferStore, accessories: AccessorySetup) {
        self.store = store
        self.central = central
        self.wifi = wifi
        self.transfers = transfers
        self.transferStore = transferStore
        self.accessories = accessories
    }

    public nonisolated func snapshot() async -> SessionSnapshot {
        await makeSnapshot()
    }

    public nonisolated func lockPC() async throws {
        try await sendLock()
    }

    public nonisolated func connectNow() async {
        await startAttempt()
    }

    public nonisolated func disconnect() async {
        await startPause()
    }

    public nonisolated func cancelTransfer(_ id: String) async {
        await stopTransfer(id)
    }

    public nonisolated func pauseTransfer(_ id: String, _ isPaused: Bool) async {
        await setTransfer(id, isPaused: isPaused)
    }

    public nonisolated func unpair(_ pcID: String) async throws {
        try await removePC(pcID)
    }

    public nonisolated func use(_ pcID: String) async {
        await changePC(pcID)
    }

    private func removePC(_ pcID: String) async throws {
        try await forget(pcID)
    }

    private func changePC(_ pcID: String) async {
        await change(pcID)
    }

    private func setTransfer(_ id: String, isPaused: Bool) {
        transfers.setPaused(id, isPaused)
    }

    private func startAttempt() async {
        await tryNow()
    }

    private func startPause() {
        leave()
    }

    private func stopTransfer(_ id: String) {
        transfers.cancel(id)
    }

    private func makeSnapshot() -> SessionSnapshot {
        let list = store.list()
        guard let record = list.active else {
            return .unpaired
        }
        let links = ChannelLinks(bluetooth: central.state == .ready && central.problem == nil, wifi: wifi.state == .connected, usb: false, way: wifi.state == .connected ? wifi.way : .wifi)
        let negotiated = links.wifi ? wifi.session : links.bluetooth ? central.session : nil
        return SessionSnapshot(
            pc: PairedPC(id: record.pcID, name: record.name, systemName: "Windows"),
            links: links,
            notificationsShared: central.state == .ready ? central.pcStatus?.notificationsSubscribed : nil,
            proximity: .unknown,
            phoneClipboardPreview: nil,
            pcClipboardPreview: nil,
            readyPhotoCount: 0,
            transfers: transferStore.load(),
            activeTransfers: transfers.active.values.sorted { $0.id < $1.id },
            pcMedia: pcMedia,
            bluetoothProblem: bluetoothProblem(of: record),
            pairingRemovedOnPC: wifi.isForgottenByPC,
            connectionProblem: ConnectionProblem.find(
                links: links,
                failures: wifi.lastFailures,
                hasWiFi: hasWiFi(),
                // Without an accessory iOS says Bluetooth is off even when it is on.
                isBluetoothOff: !accessories.accessories.isEmpty && (central.state == .bluetoothOff || central.state == .unauthorized),
                isPaused: ConnectionPause().isOn,
                hasVPN: hasVPN()
            ),
            commands: PCCommandStore().load(for: record.pcID),
            runsCommands: negotiated.map { $0.supports(.pcCommands) },
            versionGap: negotiated.flatMap { VersionGap.find(in: $0) },
            canWakePC: record.wakeTargets?.isEmpty == false,
            offered: OfferedFeatures.find(in: negotiated, hasWiFi: links.wifi),
            pcScreen: PCScreenAccess.find(in: negotiated, hasWiFi: links.wifi),
            pcs: list.pcs
                .map { PairedPC(id: $0.pcID, name: $0.name, systemName: "Windows") }
                .sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
        )
    }

    private func bluetoothProblem(of record: PairedPCRecord) -> BluetoothProblem? {
        if record.bluetoothReachedAnotherPC == true {
            return .otherPC
        }
        guard let identifier = record.bluetoothIdentifier, !accessories.isGone(identifier) else {
            return .notSetUp
        }
        switch central.problem {
        case .pairingLost:
            return .pairingLost
        case .keyLost:
            return .keyLost
        case nil:
            return nil
        }
    }

    private func sendLock() throws {
        try central.send(.lockPc(Fenpo_V1_LockPc()))
    }
}

/// Everything that must exist once per process: created at launch so BLE state restoration works.
@MainActor
public final class FenpoServices {
    /// Which channel a message came in on, so replies go back the same way.
    public enum Channel: Sendable {
        case bluetooth
        case wifi
    }

    /// The one instance.
    public static let shared = FenpoServices()

    public let identityStore: DeviceIdentityStore
    public let pairedStore: PairedPCStore
    public let central: BLECentral
    public let wifi: WiFiChannel
    public let transfers: FileTransferService
    public let transferStore: TransferStore
    public let accessories: AccessorySetup
    public let pairing: LivePairing
    public let session: LiveSession
    public let clipboard: PCClipboardReceiver
    public let actions: LiveFenpoActions
    public let ringer: PhoneRinger
    public let statusStore: SharedStatusStore
    public let camera: CameraService
    public let capture: CaptureService
    public let pcInput: PcInputService
    public let pcNotifications: PcNotificationPresenter
    public let hotspot: HotspotService
    public let photos: PhotoLibraryService
    public let screenshots: ScreenshotSender
    public let photoBackup: PhotoBackup
    public let pcSound: PcSoundService
    public let phoneMic: PhoneMicService
    public let pcScreen: PcScreenService
    public let pad: PadService
    public let notes: NotesService
    public let pcLoad: PcLoadService
    public let browser = PCBrowser()

    /// Called whenever the channel state, the PC's status or a transfer changes.
    public var onChange: (() -> Void)?

    /// Handlers for messages other services own (for example the camera), tried before the defaults.
    public var extraHandlers: [(Fenpo_V1_Envelope, Channel) -> Bool] = []

    private var pcBattery: (percent: Int, charging: Bool)?
    /// Wi-Fi opened in the background because the PC asked (`WifiWanted`): the background task
    /// that keeps Fenpo running meanwhile, and when the channel was last used.
    private var wifiTask: UIBackgroundTaskIdentifier = .invalid
    /// Keeps Fenpo running until the PC heard that it leaves.
    private var goodbyeTask: UIBackgroundTaskIdentifier = .invalid
    private var lastWifiActivity = Date.distantPast
    /// When the PC last asked for Wi-Fi, and whether it was for a clipboard item that has not come yet.
    private var wifiWantedAt: Date?
    private var awaitingClipboardOverWifi = false
    /// Messages that arrived over BLE while Fenpo was not in front, by type, and when Fenpo left.
    private var backgroundMessages: [String: Int] = [:]
    private var enteredBackgroundAt: Date?
    private var idleWatch: Task<Void, Never>?
    /// The channel opened for the PC closes this long after its last message.
    private static let wifiIdleLimit: TimeInterval = 30
    /// The PC and name the Files location was last set up for (`.some(nil)`: removed).
    private var filesPlace: String??
    /// The user changes to another PC right now.
    private var isChangingPC = false
    private var isActive = false
    /// The storage was unlocked when this process started: an empty record means "not paired".
    private var isEmptyTrusted = false
    private let network = NetworkWatcher()
    private var schedule = ReconnectSchedule()
    private var reconnecting: Task<Void, Never>?
    /// When the Wi-Fi channel last came up; `nil` while it is down.
    private var wifiUpSince: ContinuousClock.Instant?
    /// A connection that held this long was a good one: after it, waiting starts at the short end again.
    private static let goodConnection: Duration = .seconds(15)
    private let log = FenpoLog("Services")

    private init() {
        identityStore = DeviceIdentityStore()
        pairedStore = PairedPCStore()
        central = BLECentral()
        wifi = WiFiChannel(client: DataChannelClient(store: pairedStore, identityStore: identityStore))
        transferStore = TransferStore()
        transfers = FileTransferService(wifi: wifi, store: transferStore)
        accessories = AccessorySetup()
        pairing = LivePairing(identityStore: identityStore, store: pairedStore, central: central, accessories: accessories)
        session = LiveSession(store: pairedStore, central: central, wifi: wifi, transfers: transfers, transferStore: transferStore, accessories: accessories)
        clipboard = PCClipboardReceiver()
        actions = LiveFenpoActions(store: pairedStore, central: central, wifi: wifi, transfers: transfers)
        ringer = PhoneRinger()
        statusStore = SharedStatusStore()
        camera = CameraService(wifi: wifi)
        capture = CaptureService(transfers: transfers)
        pcInput = PcInputService(central: central, wifi: wifi)
        pcNotifications = PcNotificationPresenter()
        hotspot = HotspotService()
        photos = PhotoLibraryService(transfers: transfers)
        screenshots = ScreenshotSender(transfers: transfers)
        photoBackup = PhotoBackup(wifi: wifi, transfers: transfers, store: pairedStore)
        pcSound = PcSoundService(wifi: wifi)
        phoneMic = PhoneMicService(wifi: wifi)
        pcScreen = PcScreenService(wifi: wifi)
        pad = PadService(wifi: wifi)
        notes = NotesService(wifi: wifi)
        pcLoad = PcLoadService(central: central, wifi: wifi)

        central.onEnvelope = { [weak self] envelope in
            self?.route(envelope, from: .bluetooth)
        }
        central.onStateChange = { [weak self] state in
            if state != .ready {
                self?.pcBattery = nil
                self?.clearMediaIfDisconnected()
            }
            self?.publishStatus()
        }
        wifi.onEnvelope = { [weak self] envelope in
            self?.route(envelope, from: .wifi)
        }
        central.onStatus = { [weak self] status in
            self?.keepWakeTargets(of: status)
        }
        central.onProblemChange = { [weak self] in
            self?.publishStatus()
        }
        accessories.onChange = { [weak self] in
            self?.onChange?()
        }
        central.onHello = { [weak self] in
            self?.confirmBluetoothPC()
            self?.channelGreeted(.bluetooth)
        }
        central.onWrongPC = { [weak self] wrongPC in
            switch wrongPC {
            case .name, .silent:
                self?.questionBluetoothPC()
            case .helloID:
                self?.forgetWrongBluetoothPC()
            }
        }
        pairing.beforeChange = { [weak self] in
            await self?.leaveActivePC()
        }
        pairing.onPaired = { [weak self] isOtherPC in
            guard let self else {
                return
            }
            ConnectionPause().set(false)
            // Wi-Fi may still be connected with the pairing from before.
            if isOtherPC {
                activePCChanged()
            } else {
                wifi.pairingChanged()
            }
            schedule.reset()
            reconnect(after: schedule.next())
            publishStatus()
        }
        wifi.foundPCs = { [weak self] in
            self?.browser.found ?? []
        }
        browser.onFound = { [weak self] pc in
            guard let self, self.wifi.state == .idle || self.wifi.isWaiting, pc.id == self.pairedStore.load()?.pcID else {
                return
            }
            wifi.tryAgain()
            reconnectNow()
        }
        wifi.sendElsewhere = { [weak self] body in
            self?.sendOverBluetooth(body) ?? false
        }
        wifi.onWaiting = { [weak self] isWaiting in
            if isWaiting {
                self?.browser.start(for: .session)
            } else {
                self?.browser.stop(for: .session)
            }
        }
        wifi.onRenewed = { [weak self] in
            self?.sessionWentOn()
        }
        session.hasWiFi = { [weak self] in
            self?.network.hasWiFi
        }
        session.hasVPN = { [weak self] in
            self?.network.hasVPN ?? false
        }
        session.tryNow = { [weak self] in
            await self?.connectNow()
        }
        session.forget = { [weak self] pcID in
            try await self?.forget(pcID)
        }
        session.change = { [weak self] pcID in
            await self?.use(pcID)
        }
        session.leave = { [weak self] in
            self?.leavePC()
        }
        photoBackup.hasWiFi = { [weak self] in
            self?.network.hasWiFi
        }
        photoBackup.onChange = { [weak self] in
            self?.onChange?()
        }
        network.onWiFi = { [weak self] in
            self?.photoBackup.check()
        }
        network.onChange = { [weak self] in
            guard let self else {
                return
            }
            if wifi.state == .connected {
                wifi.networkChanged()
            } else {
                reconnectNow()
            }
        }
        wifi.onSessionChange = { [weak self] in
            self?.keepPCName()
            self?.publishStatus()
        }
        wifi.onStateChange = { [weak self] state in
            guard let self else {
                return
            }
            if state == .connected {
                channelGreeted(.wifi)
            } else {
                clearMediaIfDisconnected()
                pcSound.disconnected()
                phoneMic.disconnected()
                pcScreen.disconnected()
                pad.disconnected()
            }
            wifiChanged(to: state)
            onChange?()
        }
        hotspot.send = { [weak self] body, channel in
            self?.send(body, on: channel)
        }
        photos.reply = { [weak self] body, replyTo, channel in
            self?.reply(body, to: replyTo, on: channel)
        }
        hotspot.openChannels = { [weak self] in
            guard let self else {
                return []
            }
            return (central.state == .ready ? [Channel.bluetooth] : []) + (wifi.state == .connected ? [Channel.wifi] : [])
        }
        transfers.onChange = { [weak self] in
            self?.onChange?()
        }
        camera.onChange = { [weak self] in
            guard let self else {
                return
            }
            if camera.state != nil {
                pcSound.turnOff()
            }
            onChange?()
        }
        pcLoad.onChange = { [weak self] in
            self?.onChange?()
        }
        notes.onChange = { [weak self] in
            self?.onChange?()
        }
        pcScreen.onChange = { [weak self] in
            self?.onChange?()
        }
        pad.onChange = { [weak self] in
            self?.onChange?()
        }
        pcSound.pcName = { [weak self] in
            self?.pairedStore.load()?.name
        }
        pcSound.onChange = { [weak self] in
            self?.soundChanged()
        }
        phoneMic.onChange = { [weak self] in
            self?.soundChanged()
        }
        capture.onChange = { [weak self] in
            self?.onChange?()
        }
        capture.isCameraBusy = { [weak self] in
            self?.camera.state != nil
        }
        capture.report = { [weak self] body in
            guard let self else {
                return
            }
            send(body, on: wifi.state == .connected ? .wifi : .bluetooth)
        }
    }

    /// Activates AccessorySetupKit and reconnects to the paired PC. Runs before the app object
    /// exists; `launched` follows.
    public func start() {
        FenpoActionsRegistry.shared.register(actions)
        accessories.activate()
        pairing.resumeChannel()
    }

    /// The app has launched.
    /// - Parameter protectedDataAvailable: `UIApplication.isProtectedDataAvailable` now. When it is
    ///   `false` the iPhone may not have been unlocked since its restart, and an empty storage
    ///   proves nothing for as long as this process runs.
    public func launched(protectedDataAvailable: Bool) {
        isEmptyTrusted = protectedDataAvailable
        InstallRecord.recordFirstLaunch(pairedStore: pairedStore, identityStore: identityStore, isEmptyTrusted: protectedDataAvailable)
        pairing.resumeChannelIfNeeded()
        publishStatus()
    }

    /// The iPhone was unlocked: what could not be read at launch can be read now.
    public func protectedDataBecameAvailable() {
        guard !pairing.isChannelConfigured else {
            return
        }
        pairedStore.reload()
        pairing.resumeChannelIfNeeded()
        publishStatus()
    }

    /// Fenpo came to the front: open the Wi-Fi channel so the PC can send files and start the camera.
    public func appBecameActive() {
        isActive = true
        logReturnToFront()
        // First: everything below reads the pairing.
        protectedDataBecameAvailable()
        clipboard.appBecameActive()
        // In front, Fenpo keeps the channel open anyway.
        idleWatch?.cancel()
        idleWatch = nil
        endWifiTask()
        network.start()
        if wifi.state == .connected {
            wifi.checkNow()
        } else {
            reconnectNow()
        }
        central.checkNow()
        camera.appBecameActive()
        capture.appBecameActive()
        phoneMic.appBecameActive()
        pcScreen.appBecameActive()
        pad.appBecameActive()
        pcLoad.appIsInFront(true)
        screenshots.check()
        photoBackup.check()
    }

    /// Fenpo went to the background: iOS suspends sockets, so close the channel unless a transfer runs.
    public func appEnteredBackground() {
        isActive = false
        stopReconnecting()
        enteredBackgroundAt = .now
        backgroundMessages = [:]
        log.info("Background: BLE \(String(describing: central.state)), PC Hello \(central.session != nil ? "received" : "missing"), Wi-Fi \(String(describing: wifi.state))")
        if camera.state != nil {
            // iOS stops the camera in the background; tell the PC instead of freezing its picture.
            camera.stopFromPhone(reason: "Fenpo went to the background")
        }
        pcScreen.appEnteredBackground()
        pad.appEnteredBackground()
        pcLoad.appIsInFront(false)
        if !transfers.isMoving, !usesSound {
            network.stop()
            sayGoodbye()
        } else {
            // Another network is noticed here too: what goes on moves over to it.
            // Finish the transfer, the sound or the microphone in the background, then close like a channel the PC asked for.
            lastWifiActivity = .now
            beginWifiTask()
            watchWifiIdle()
        }
    }

    /// Closes the Wi-Fi channel because iOS is about to suspend Fenpo, and stays awake until the PC heard it:
    /// it then uses Bluetooth at once instead of waiting for the session to go on.
    private func sayGoodbye() {
        guard let goodbye = wifi.disconnect() else {
            return
        }
        endGoodbyeTask()
        goodbyeTask = UIApplication.shared.beginBackgroundTask(withName: "Fenpo says goodbye") {
            MainActor.assumeIsolated {
                self.endGoodbyeTask()
            }
        }
        Task {
            await goodbye.value
            endGoodbyeTask()
        }
    }

    private func endGoodbyeTask() {
        if goodbyeTask != .invalid {
            UIApplication.shared.endBackgroundTask(goodbyeTask)
            goodbyeTask = .invalid
        }
    }

    /// While the Wi-Fi session waits for another connection, what fits goes over Bluetooth.
    private func sendOverBluetooth(_ body: Fenpo_V1_Envelope.OneOf_Body) -> Bool {
        guard central.state == .ready, central.session != nil else {
            return false
        }
        return (try? central.send(body)) != nil
    }

    /// The Wi-Fi session goes on over another connection: what has a connection of its own follows it.
    private func sessionWentOn() {
        Task {
            await camera.sessionWentOn()
            await pcSound.sessionWentOn()
            await phoneMic.sessionWentOn()
            await pcScreen.sessionWentOn()
        }
        transfers.sessionWentOn()
        pad.sessionWentOn()
        // It is not kept for sending again, because the way decides whether it may go.
        Task { await actions.sendStorage() }
    }

    /// Sends a message on a channel, for replies.
    /// - Parameters:
    ///   - body: Message.
    ///   - replyTo: Id of the request it answers.
    ///   - channel: Channel the request came on.
    public func reply(_ body: Fenpo_V1_Envelope.OneOf_Body, to replyTo: UInt64, on channel: Channel) {
        switch channel {
        case .bluetooth:
            try? central.send(body, replyTo: replyTo)
        case .wifi:
            Task {
                _ = try? await wifi.send(body, replyTo: replyTo)
            }
        }
    }

    /// Writes the widget status and tells the app.
    public func publishStatus() {
        let pairing = pairedStore.state(isEmptyTrusted: isEmptyTrusted)
        guard !pairing.isUnreadable else {
            // Not "not paired": the widgets and the Files location keep what they have.
            onChange?()
            return
        }
        let record = pairing.value
        let place = record.map { "\($0.filesDomainID)\n\($0.name)" }
        if filesPlace != .some(place) {
            filesPlace = .some(place)
            PCFilesDomain.sync(record)
        }
        statusStore.save(SharedStatus(
            pcName: record?.name,
            isConnected: record != nil && ((central.state == .ready && central.problem == nil) || wifi.state == .connected),
            pcBatteryPercent: pcBattery?.percent,
            pcCharging: pcBattery?.charging,
            lastTransferName: transferStore.load().first?.fileName
        ))
        onChange?()
    }

    /// Fenpo is in front, paired with a real PC, and the Wi-Fi channel is down.
    private var wantsWiFi: Bool {
        isActive && wifi.state != .connected && !ConnectionPause().isOn && pairedStore.load()?.certificateSHA256.isEmpty == false
    }

    /// Something changed that makes an attempt worthwhile now.
    private func reconnectNow() {
        schedule.reset()
        reconnect(after: nil)
    }

    /// The user asked for an attempt: starts one on both ways and waits until the one over Wi-Fi ended.
    private func connectNow() async {
        log.info("Connect now")
        if ConnectionPause().isOn {
            ConnectionPause().set(false)
            pairing.resumeChannelIfNeeded()
            publishStatus()
        }
        central.checkNow()
        wifi.tryAgain()
        reconnectNow()
        let limit = ContinuousClock.now + .seconds(8)
        repeat {
            try? await Task.sleep(for: .milliseconds(200))
        } while (wifi.state == .connecting || wifi.isWaiting) && ContinuousClock.now < limit && !Task.isCancelled
    }

    /// The user disconnects on purpose: closes both ways and opens neither until they connect again.
    private func leavePC() {
        log.info("Disconnected by the user")
        ConnectionPause().set(true)
        transfers.cancelAll()
        if camera.state != nil {
            camera.stopFromPhone(reason: "Disconnected on the iPhone")
        }
        stopReconnecting()
        Task {
            await transfers.cancelsSent()
            // Connected again in that moment: nothing to close.
            guard ConnectionPause().isOn else {
                return
            }
            central.disconnect()
            wifi.disconnect()
            publishStatus()
        }
    }

    // MARK: - Several PCs

    /// The user goes to another paired PC: everything with the active one ends first, then Fenpo
    /// connects to the other. The PC that is left just sees the iPhone go.
    private func use(_ pcID: String) async {
        guard !isChangingPC, canUse(pcID) else {
            return
        }
        isChangingPC = true
        defer {
            isChangingPC = false
        }
        log.info("Going to another PC")
        await leaveActivePC()
        // It was removed or became the active one in that moment.
        guard canUse(pcID) else {
            return
        }
        // From here to the end nothing else can run in between.
        central.disconnect()
        do {
            try pairedStore.use(pcID)
        } catch {
            log.error("Going to another PC failed: \(String(describing: error))")
        }
        startWithActivePC()
    }

    private func canUse(_ pcID: String) -> Bool {
        let list = pairedStore.list()
        return list.active?.pcID != pcID && list[pcID] != nil
    }

    /// Forgets a PC with its keys and everything kept for it. The others stay; when it was the active
    /// one, Fenpo goes on with the one used before it.
    private func forget(_ pcID: String) async throws {
        guard let identifier = pairedStore.list()[pcID].map(\.bluetoothIdentifier) else {
            return
        }
        if pairedStore.load()?.pcID == pcID {
            endMedia()
            transfers.cancelAll()
            await transfers.cancelsSent()
        }
        let isActive = pairedStore.load()?.pcID == pcID
        if isActive {
            central.disconnect()
        }
        do {
            try pairedStore.remove(pcID)
        } catch {
            if isActive {
                startWithActivePC()
            }
            throw error
        }
        photoBackup.pairingRemoved(pcID)
        PCCommandStore().remove(pcID)
        transfers.forgetPC(pcID)
        if isActive {
            startWithActivePC()
        } else {
            publishStatus()
        }
        if let identifier, !pairedStore.list().isUsed(identifier, byOtherThan: pcID) {
            do {
                try await accessories.remove(bluetoothIdentifier: identifier)
            } catch {
                log.error("Removing the accessory failed: \(String(describing: error))")
            }
        }
    }

    /// Ends what runs with the active PC, which hears it.
    private func leaveActivePC() async {
        endMedia()
        transfers.leavePC()
        await transfers.cancelsSent()
    }

    private func endMedia() {
        if camera.state != nil {
            camera.stopFromPhone(reason: "Fenpo goes to another PC")
        }
        pcSound.turnOff()
        phoneMic.turnOff()
        pcScreen.end()
        pad.end()
        capture.leavePC()
    }

    /// Connects to the PC that is the active one from now on, if there is one.
    private func startWithActivePC() {
        activePCChanged()
        pairing.resumeChannel()
        reconnectNow()
        publishStatus()
    }

    /// Another PC, or none, is the active one from this moment on. Nothing of the last one stays, also
    /// not what it began while it was left.
    private func activePCChanged() {
        endMedia()
        transfers.leavePC()
        wifi.pairingChanged()
        ConnectionPause().set(false)
        schedule.reset()
        pcBattery = nil
        session.pcMedia = nil
        wifiWantedAt = nil
        awaitingClipboardOverWifi = false
        pcLoad.pcChanged()
        screenshots.pcChanged()
        transfers.pcChanged()
    }

    /// Tries to open the Wi-Fi channel until it is up or Fenpo leaves the front.
    /// - Parameter pause: Wait before the first attempt.
    private func reconnect(after pause: Duration?) {
        reconnecting?.cancel()
        guard wantsWiFi else {
            stopReconnecting()
            return
        }
        browser.start(for: .reconnect)
        reconnecting = Task { [weak self] in
            var pause = pause
            while !Task.isCancelled {
                if let pause {
                    try? await Task.sleep(for: pause)
                }
                guard let self, !Task.isCancelled else {
                    return
                }
                guard wantsWiFi else {
                    stopReconnecting()
                    return
                }
                do {
                    try await wifi.connectIfNeeded()
                    return
                } catch {
                    log.info("Wi-Fi channel not available: \(String(describing: error))")
                }
                guard !Task.isCancelled else {
                    return
                }
                if wifi.isForgottenByPC {
                    // Asking again changes nothing; Home says what to do.
                    onChange?()
                    stopReconnecting()
                    return
                }
                pause = schedule.next()
            }
        }
    }

    private func stopReconnecting() {
        reconnecting?.cancel()
        reconnecting = nil
        browser.stop(for: .reconnect)
    }

    private func wifiChanged(to state: WiFiChannel.State) {
        switch state {
        case .connected:
            wifiUpSince = .now
            browser.stop(for: .reconnect)
        case .connecting:
            break
        case .idle:
            if !isActive {
                network.stop()
            }
            // Also the end of an attempt that failed; the loop that made it goes on by itself.
            guard let since = wifiUpSince else {
                return
            }
            wifiUpSince = nil
            if since.duration(to: .now) >= Self.goodConnection {
                schedule.reset()
            }
            reconnect(after: schedule.next())
        }
    }

    /// The PC's `Hello` arrived on a channel: send what the PC forgets when the iPhone disconnects.
    private func channelGreeted(_ channel: Channel) {
        keepPCName()
        actions.resendFocus(over: channel)
        hotspot.sendInfo(over: channel)
        capture.connected()
        pcLoad.connected()
        switch channel {
        case .wifi:
            // The PC is there. If its Fenpo restarted, the Bluetooth channel may only look open.
            central.checkAnswers()
            photoBackup.connected()
            transfers.connected()
            pcScreen.connected()
            pad.connected()
            notes.connected()
            Task { await actions.sendStorage() }
        case .bluetooth:
            backUpPhotosInBackground()
        }
    }

    /// The PC came near and woke Fenpo: use the time iOS gives for photos that wait for it.
    private func backUpPhotosInBackground() {
        guard !isActive, wifi.state == .idle, central.session?.supports(.photoBackup) == true, photoBackup.hasPending else {
            return
        }
        log.info("Opening Wi-Fi for the photo backup")
        lastWifiActivity = .now
        beginWifiTask()
        Task {
            do {
                try await wifi.connectIfNeeded()
            } catch {
                log.info("No Wi-Fi channel for the photo backup: \(String(describing: error))")
                endWifiTask()
                return
            }
            watchWifiIdle()
        }
    }

    /// Sends a message that is not a reply.
    private func send(_ body: Fenpo_V1_Envelope.OneOf_Body, on channel: Channel) {
        switch channel {
        case .bluetooth:
            do {
                try central.send(body)
            } catch {
                log.error("Not sent over BLE: \(String(describing: error))")
            }
        case .wifi:
            Task {
                _ = try? await wifi.send(body)
            }
        }
    }

    /// The PC has something that needs Wi-Fi while only Bluetooth is up, typically with Fenpo in the
    /// background: open the control connection now, hold a background task while it is used, and
    /// close it after half a minute without traffic.
    private func wifiWanted(_ wanted: Fenpo_V1_WifiWanted) {
        let remaining = UIApplication.shared.backgroundTimeRemaining
        let budget = remaining > 1_000_000 ? "unlimited" : String(format: "%.1f s", remaining)
        log.info("Wi-Fi wanted by PC for \(wanted.reason); app \(UIApplication.shared.applicationState.logName), background time \(budget), Wi-Fi \(String(describing: wifi.state))")
        lastWifiActivity = .now
        wifiWantedAt = .now
        awaitingClipboardOverWifi = wanted.reason.localizedCaseInsensitiveContains("clipboard")
        guard !isActive else {
            if wifi.state != .connected {
                reconnectNow()
            }
            return
        }
        beginWifiTask()
        Task {
            do {
                try await wifi.connectIfNeeded()
                // The PC waits 10 s for the Wi-Fi Hello, then gives up on the item.
                log.info("Wi-Fi channel open for the PC after \(Self.seconds(since: wifiWantedAt))")
            } catch {
                log.error("Wi-Fi channel for the PC failed after \(Self.seconds(since: wifiWantedAt)): \(String(describing: error))")
                if awaitingClipboardOverWifi {
                    log.error("The PC's clipboard image cannot arrive: no Wi-Fi channel")
                    awaitingClipboardOverWifi = false
                }
                endWifiTask()
                return
            }
            watchWifiIdle()
        }
    }

    private func beginWifiTask() {
        guard wifiTask == .invalid else {
            return
        }
        wifiTask = UIApplication.shared.beginBackgroundTask(withName: "Fenpo Wi-Fi for the PC") {
            MainActor.assumeIsolated {
                self.log.info("Background time ran out; closing the Wi-Fi channel\(self.awaitingClipboardOverWifi ? " before the PC's clipboard item arrived" : "")")
                self.awaitingClipboardOverWifi = false
                // While the PC's sound plays or the microphone listens iOS lets Fenpo run without a background task.
                var goodbye: Task<Void, Never>?
                if !self.isActive, self.pcSound.phase != .playing, !self.phoneMic.keepsRunning {
                    goodbye = self.wifi.disconnect()
                }
                guard let goodbye else {
                    self.endWifiTask()
                    return
                }
                // iOS leaves a moment, and the PC then does not wait for this iPhone.
                Task {
                    await goodbye.value
                    self.endWifiTask()
                }
            }
        }
    }

    private func endWifiTask() {
        guard wifiTask != .invalid else {
            return
        }
        UIApplication.shared.endBackgroundTask(wifiTask)
        wifiTask = .invalid
    }

    /// Closes the channel opened for the PC once nothing used it for `wifiIdleLimit`; a transfer in
    /// progress counts as use.
    private func watchWifiIdle() {
        idleWatch?.cancel()
        idleWatch = Task { [weak self] in
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(5))
                guard let self, !Task.isCancelled else {
                    return
                }
                if isActive || wifi.state != .connected {
                    endWifiTask()
                    return
                }
                if transfers.isMoving || photoBackup.isRunning || usesSound {
                    lastWifiActivity = .now
                    continue
                }
                if Date().timeIntervalSince(lastWifiActivity) > Self.wifiIdleLimit {
                    log.info("Wi-Fi channel idle; closing it")
                    if awaitingClipboardOverWifi {
                        log.error("Closing Wi-Fi without the clipboard item the PC asked Wi-Fi for")
                        awaitingClipboardOverWifi = false
                    }
                    sayGoodbye()
                    endWifiTask()
                    return
                }
            }
        }
    }

    private func route(_ envelope: Fenpo_V1_Envelope, from channel: Channel) {
        if channel == .wifi {
            lastWifiActivity = .now
        } else if !isActive {
            backgroundMessages[envelope.bodyName, default: 0] += 1
        }
        for handler in extraHandlers where handler(envelope, channel) {
            return
        }
        if camera.handle(envelope) {
            return
        }
        if capture.handle(envelope) {
            return
        }
        if pcSound.handle(envelope) {
            return
        }
        if phoneMic.handle(envelope) {
            return
        }
        if pcScreen.handle(envelope) {
            return
        }
        if pad.handle(envelope) {
            return
        }
        if notes.handle(envelope) {
            return
        }
        if pcLoad.handle(envelope) {
            return
        }
        if photos.handle(envelope, from: channel) {
            return
        }
        if transfers.handle(envelope) {
            publishStatus()
            return
        }
        switch envelope.body {
        case .clipboard(let item):
            if channel == .wifi, awaitingClipboardOverWifi {
                awaitingClipboardOverWifi = false
                log.info("Clipboard item over Wi-Fi \(Self.seconds(since: wifiWantedAt)) after the PC asked for Wi-Fi")
            }
            clipboard.handle(item, over: channel == .bluetooth ? "BLE" : "Wi-Fi")
        case .clipboardRequest:
            // iOS does not let a background app read the pasteboard; the iPhone sends its
            // clipboard on purpose instead (App Intents, controls).
            var error = Fenpo_V1_Error()
            error.code = .unsupported
            error.message = "The iPhone sends its clipboard on request from the phone only"
            reply(.error(error), to: envelope.id, on: channel)
        case .deviceState(let state):
            apply(state)
        case .ring(let request):
            ringer.handle(request)
        case .openURL(let message):
            openFromPC(message.url)
        case .dialNumber(let message):
            askToCall(message)
        case .mediaState(let state):
            apply(state)
        case .pcStatus(let status):
            keepWakeTargets(of: status)
        case .pcCommandList(let list):
            guard let pcID = pairedStore.load()?.pcID else {
                return
            }
            let commands = PCCommand.list(from: list)
            if PCCommandStore().save(commands, for: pcID) {
                log.info("The PC offers \(commands.count) command(s)")
                onChange?()
            }
        case .wifiWanted(let wanted):
            wifiWanted(wanted)
        case .pcNotification(let notification):
            if let pcID = pairedStore.load()?.pcID {
                pcNotifications.show(notification, from: pcID)
            }
        case .pcNotificationRemoved(let removed):
            if let pcID = pairedStore.load()?.pcID {
                pcNotifications.remove(removed.id, from: pcID)
            }
        case .hotspotRequest:
            reply(.hotspotStatus(hotspot.handleRequest()), to: envelope.id, on: channel)
        case .screenStart:
            // Only the user can start a broadcast: say how, and wait for the extension's STREAMING.
            var status = Fenpo_V1_ScreenStatus()
            status.state = .waitingForConsent
            status.controlAvailable = false
            reply(.screenStatus(status), to: envelope.id, on: channel)
            notifyScreenRequested()
        case .screenInput:
            var error = Fenpo_V1_Error()
            error.code = .unsupported
            error.message = "The iPhone cannot be controlled from the PC"
            reply(.error(error), to: envelope.id, on: channel)
        default:
            break
        }
    }

    /// The PC may have been renamed since the pairing.
    private func keepPCName() {
        guard var record = pairedStore.load(), let name = PCName.usable((wifi.session ?? central.session)?.peerName), record.name != name else {
            return
        }
        record.name = name
        do {
            try pairedStore.update(record)
            log.info("The PC has a new name")
        } catch {
            log.error("Saving the PC's new name failed: \(String(describing: error))")
        }
    }

    /// The PC's sound plays here or the PC hears the iPhone.
    private var usesSound: Bool {
        pcSound.isOn || phoneMic.isOn
    }

    /// The PC's sound or the microphone began or ended. When the last one ends in the background, or a
    /// call pauses it, nothing keeps Fenpo running any more: the time iOS gives is for telling the PC,
    /// then the channel closes as unused.
    private func soundChanged() {
        if pcSound.phase != .playing, !phoneMic.keepsRunning, !isActive, wifi.state == .connected {
            lastWifiActivity = .now
            beginWifiTask()
            watchWifiIdle()
        }
        onChange?()
    }

    /// Remembers how to wake the PC, for when it sleeps and cannot say so any more.
    private func keepWakeTargets(of status: Fenpo_V1_PcStatus) {
        let targets = status.wakeTargets.compactMap(WakeTarget.init)
        guard var record = pairedStore.load(), (record.wakeTargets ?? []) != targets else {
            return
        }
        record.wakeTargets = targets
        do {
            try pairedStore.update(record)
            log.info("The PC can be woken through \(targets.count) adapter(s)")
        } catch {
            log.error("Saving how to wake the PC failed: \(String(describing: error))")
        }
    }

    /// The PC's player: shown on the PC tab while something plays or is paused. A state over
    /// Bluetooth comes without artwork; the cover of the same track is kept until Wi-Fi sends it.
    private func apply(_ state: Fenpo_V1_MediaState) {
        guard state.active else {
            session.pcMedia = nil
            onChange?()
            return
        }
        let previous = session.pcMedia
        var artwork = state.artworkJpeg.isEmpty ? nil : state.artworkJpeg
        if artwork == nil, previous?.title == state.title, previous?.appName == state.appName {
            artwork = previous?.artwork
        }
        session.pcMedia = PCMedia(
            appName: state.appName,
            title: state.title,
            artist: state.artist,
            isPlaying: state.playing,
            durationMs: state.durationMs,
            positionMs: state.positionMs,
            positionAt: state.hasPositionAt ? Date(timeIntervalSince1970: TimeInterval(state.positionAt.seconds) + TimeInterval(state.positionAt.nanos) / 1_000_000_000) : .now,
            volumePercent: Int(state.volumePercent),
            canPrevious: state.canPrevious,
            canNext: state.canNext,
            artwork: artwork
        )
        onChange?()
    }

    /// Tells apart "the channel was down" from "messages came but did nothing" after a stay in the background.
    private func logReturnToFront() {
        guard let since = enteredBackgroundAt else {
            return
        }
        enteredBackgroundAt = nil
        let received = backgroundMessages.sorted { $0.key < $1.key }.map { "\($0.key) \($0.value)" }.joined(separator: ", ")
        log.info("Front again after \(Self.seconds(since: since)) away: BLE \(String(describing: central.state)), PC Hello \(central.session != nil ? "received" : "missing"); over BLE meanwhile: \(received.isEmpty ? "nothing" : received)")
        backgroundMessages = [:]
    }

    private static func seconds(since date: Date?) -> String {
        guard let date else {
            return "?"
        }
        return String(format: "%.1f s", Date().timeIntervalSince(date))
    }

    /// The PC answered with its id over Bluetooth: this accessory is the paired PC, whatever its
    /// name is now or becomes later.
    private func confirmBluetoothPC() {
        guard var record = pairedStore.load(), record.bluetoothIdentifier != nil, record.bluetoothConfirmed != true else {
            return
        }
        record.bluetoothConfirmed = true
        do {
            try pairedStore.update(record)
        } catch {
            log.error("Saving the confirmed Bluetooth accessory failed: \(String(describing: error))")
        }
    }

    /// The picked accessory has a Bluetooth name that does not fit the PC. It may still be the right
    /// one, so it stays, unused, until the user says so or picks another.
    private func questionBluetoothPC() {
        guard var record = pairedStore.load() else {
            return
        }
        record.bluetoothReachedAnotherPC = true
        do {
            try pairedStore.update(record)
        } catch {
            log.error("Saving the questioned Bluetooth accessory failed: \(String(describing: error))")
        }
        onChange?()
    }

    /// The Bluetooth accessory is another Fenpo PC (two PCs nearby advertise the same service):
    /// forget it so Fenpo stops connecting and iOS stops asking to pair with that PC. Wi-Fi keeps
    /// working; Home asks the user to pair again.
    private func forgetWrongBluetoothPC() {
        guard var record = pairedStore.load() else {
            return
        }
        let identifier = record.bluetoothIdentifier
        record.bluetoothIdentifier = nil
        record.bluetoothConfirmed = nil
        record.bluetoothReachedAnotherPC = true
        do {
            try pairedStore.update(record)
        } catch {
            log.error("Saving the dropped Bluetooth accessory failed: \(String(describing: error))")
        }
        onChange?()
        guard let identifier, !pairedStore.list().isUsed(identifier, byOtherThan: record.pcID) else {
            // None, or it belongs to another PC this iPhone is paired with: that one keeps it.
            return
        }
        Task {
            do {
                try await accessories.remove(bluetoothIdentifier: identifier)
                log.info("Removed the Bluetooth accessory of another PC")
            } catch {
                log.error("Removing the accessory of another PC failed: \(String(describing: error))")
            }
        }
    }

    private func clearMediaIfDisconnected() {
        guard central.state != .ready, wifi.state != .connected, session.pcMedia != nil else {
            return
        }
        session.pcMedia = nil
        onChange?()
    }

    private func apply(_ state: Fenpo_V1_DeviceState) {
        if state.hasBatteryPercent {
            pcBattery = (Int(state.batteryPercent), state.hasCharging && state.charging)
        }
        let addresses = PCAddresses.known(from: state.addresses)
        if !addresses.isEmpty, var record = pairedStore.load(), record.endpoints != addresses {
            record.endpoints = addresses
            try? pairedStore.update(record)
            wifi.tryAgain()
            if wifi.state != .connected {
                reconnectNow()
            }
        }
        log.info("PC state: battery \(state.hasBatteryPercent ? "\(state.batteryPercent)%" : "unknown"), \(state.addresses.count) address(es)")
        publishStatus()
    }

    private func notifyScreenRequested() {
        log.info("PC asked for the screen")
        let content = UNMutableNotificationContent()
        content.title = String(localized: "screen.notification.title")
        content.body = String(localized: "screen.notification.body")
        content.interruptionLevel = .active
        UNUserNotificationCenter.current().add(UNNotificationRequest(identifier: "com.fenpo.screen", content: content, trigger: nil))
    }

    /// "Open on iPhone": only possible while Fenpo is in front; iOS does not let a background app open links.
    /// In front, the link is not opened at once: the user gets a notification and it opens only when tapped.
    private func openFromPC(_ text: String) {
        guard PCLink.webURL(text) != nil else {
            log.error("Ignored OpenUrl with an unsupported link")
            return
        }
        guard UIApplication.shared.applicationState == .active else {
            log.info("OpenUrl arrived in the background; not opened")
            return
        }
        let content = UNMutableNotificationContent()
        content.title = String(localized: "openurl.notification.title")
        content.body = String(localized: "openurl.notification.body")
        content.subtitle = URL(string: text)?.host ?? ""
        content.interruptionLevel = .active
        content.userInfo = [PCLink.userInfoKey: text]
        UNUserNotificationCenter.current().add(UNNotificationRequest(identifier: PCLink.notificationID, content: content, trigger: nil))
        log.info("Asked before opening a link from the PC")
    }

    /// A number from the PC: a notification asks, and the dialer opens when it is tapped (app delegate).
    /// Unlike a link this also works in the background, because tapping brings Fenpo to the front.
    private func askToCall(_ message: Fenpo_V1_DialNumber) {
        guard let request = DialRequest(message) else {
            log.error("Ignored DialNumber without a number")
            return
        }
        let content = UNMutableNotificationContent()
        content.title = request.name.isEmpty ? request.number : request.name
        content.subtitle = request.name.isEmpty ? "" : request.number
        content.body = request.url == nil ? String(localized: "dial.notification.code") : String(localized: "dial.notification.body")
        content.sound = .default
        content.interruptionLevel = .active
        content.userInfo = [DialRequest.userInfoKey: request.number]
        UNUserNotificationCenter.current().add(UNNotificationRequest(identifier: DialRequest.notificationID, content: content, trigger: nil))
        log.info("Asked before calling a number from the PC")
    }

    // MARK: - Device tests (Developer menu)

    #if DEBUG
    /// Pairs with the macOS test peripheral: fixed key, AccessorySetupKit picker, bond, the tool's Hello.
    public func pairWithTestPeripheral() async throws {
        log.info("Test pairing started")
        central.disconnect()
        wifi.disconnect()
        try pairedStore.save(
            PairedPCRecord(pcID: TestPeripheral.pcID, name: TestPeripheral.name, certificateSHA256: [], endpoints: []),
            bleChannelKey: TestPeripheral.bleChannelKey
        )
        activePCChanged()
        try await pairing.bondBluetooth(.automatic)
        try await pairing.waitForNotificationSharing()
        log.info("Test pairing finished")
    }
    #endif

    /// Sends a Ping over BLE.
    public func sendPing() throws {
        var ping = Fenpo_V1_Ping()
        ping.nonce = UInt64.random(in: 1...UInt64.max)
        try central.send(.ping(ping))
        log.info("Ping sent")
    }

    /// Forgets every pairing and the phone's TLS identity.
    public func resetEverything() async throws {
        log.info("Reset requested")
        // The active one last, so Fenpo does not connect to the next one in between.
        for pc in pairedStore.list().pcs.reversed() {
            try await forget(pc.pcID)
        }
        try identityStore.delete()
    }

    /// What the diagnostic report says about the connection and this phone: versions, states and
    /// counts. Names go along only to be taken out of the log.
    /// - Parameter permissions: What iOS allows Fenpo.
    public func diagnosticReport(permissions: PermissionsSnapshot) async -> DiagnosticReport {
        typealias Fact = DiagnosticReport.Fact
        let pcs = pairedStore.list().pcs
        let record = pcs.first
        let snapshot = await session.snapshot()
        let peer = wifi.session ?? central.session
        let app = DiagnosticReport.Section(title: "App", facts: [
            Fact("Version", "\(LocalDevice.appVersion) (\(Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? "?"))"),
            Fact("System", LocalDevice.osVersion),
            Fact("Model", LocalDevice.model),
            Fact("Language", Bundle.main.preferredLocalizations.first ?? "?"),
            Fact("Bluetooth permission", String(describing: permissions.bluetooth)),
            Fact("Local network permission", String(describing: permissions.localNetwork)),
            Fact("Photos permission", String(describing: permissions.photos)),
        ])
        let connection = DiagnosticReport.Section(title: "Connection", facts: [
            Fact("Paired PCs", String(pcs.count)),
            Fact("Bluetooth channel", String(describing: central.state)),
            Fact("Bluetooth problem", central.problem.map { String(describing: $0) } ?? "none"),
            Fact("Wi-Fi channel", String(describing: wifi.state)),
            Fact("Way to the PC", wifi.state == .connected ? wifi.way.rawValue : "none"),
            Fact("On Wi-Fi", network.hasWiFi.map { $0 ? "yes" : "no" } ?? "unknown"),
            Fact("Known addresses", String(record?.endpoints.count ?? 0)),
            Fact("Adapters that can wake the PC", String(record?.wakeTargets?.count ?? 0)),
            Fact("Problem", snapshot.connectionProblem.map { String(describing: $0) } ?? "none"),
        ])
        let pc = DiagnosticReport.Section(title: "PC", facts: [
            Fact("Fenpo", peer?.peerAppVersion ?? "not connected"),
            Fact("Protocol", peer.map { String($0.protocolVersion) } ?? "not connected"),
            Fact("Both support", peer.map { $0.capabilities.map { String(describing: $0) }.sorted().joined(separator: ", ") } ?? "not connected"),
            Fact("Older side", snapshot.versionGap.map { String(describing: $0) } ?? "none"),
        ])
        let use = DiagnosticReport.Section(title: "Use", facts: [
            Fact("Transfers now", String(snapshot.activeTransfers.count)),
            Fact("Transfers completed", String(snapshot.transfers.count(where: { $0.outcome == .completed }))),
            Fact("Transfers failed", String(snapshot.transfers.count(where: { $0.outcome == .failed }))),
            Fact("Commands", String(snapshot.commands.count)),
            Fact("Photo backup", String(describing: photoBackup.status.phase)),
        ])
        // iOS gives most apps only "iPhone" here, which says nothing about its owner.
        let phoneName = UIDevice.current.name == "iPhone" ? nil : UIDevice.current.name
        let names = pcs.map(\.name) + [peer?.peerName, hotspot.details?.ssid, phoneName].compactMap { $0 }
        return DiagnosticReport(sections: [app, connection, pc, use], names: names)
    }

    /// What the Developer menu shows.
    public func diagnostics() -> Diagnostics {
        let record = pairedStore.load()
        let counters = record.flatMap { try? pairedStore.counters(for: $0.pcID) }
        let capabilities = (wifi.session ?? central.session).map { $0.capabilities.map { String(describing: $0) }.sorted() } ?? []
        return Diagnostics(
            bluetoothState: String(describing: central.state),
            wifiState: String(describing: wifi.state),
            peerName: central.session?.peerName ?? wifi.session?.peerName,
            capabilities: capabilities,
            pcName: record?.name,
            pcID: record?.pcID,
            bluetoothIdentifier: record?.bluetoothIdentifier?.uuidString,
            endpoints: record?.endpoints ?? [],
            counters: counters,
            deviceID: LocalDevice.deviceID,
            appVersion: LocalDevice.appVersion,
            build: Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? "?"
        )
    }

    /// Snapshot for the Developer menu.
    public struct Diagnostics: Equatable, Sendable {
        public let bluetoothState: String
        public let wifiState: String
        public let peerName: String?
        public let capabilities: [String]
        public let pcName: String?
        public let pcID: String?
        public let bluetoothIdentifier: String?
        public let endpoints: [String]
        public let counters: BLEChannelCounters?
        public let deviceID: String
        public let appVersion: String
        public let build: String
    }
}

/// A link the PC asked to open. It opens only after the user taps the notification that asks for it.
public enum PCLink {
    /// Identifier of the notification that asks; the app delegate opens the link when it is tapped.
    public static let notificationID = "com.fenpo.openurl"

    /// Key in the notification's user info that holds the link.
    public static let userInfoKey = "url"

    /// The link in `text` when it is an http or https address; `nil` otherwise.
    public static func webURL(_ text: String) -> URL? {
        guard let url = URL(string: text), let scheme = url.scheme?.lowercased(), ["http", "https"].contains(scheme) else {
            return nil
        }
        return url
    }
}
#endif
