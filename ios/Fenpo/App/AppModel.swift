import FenpoApple
import FenpoCore
import AVFoundation
import CoreBluetooth
import Photos
import Foundation
import Observation
import UIKit

/// App wide state: the session with the paired PC and what the root view presents.
@MainActor
@Observable
final class AppModel {
    /// Screens pushed on the PC tab.
    enum PCScreen: Hashable {
        case touchpad
        case presenter
        case commands
        case notes
    }

    /// Tabs of the root tab bar.
    enum Tab: Hashable {
        case home
        case transfers
        case pc
        case settings
    }

    /// A clipboard copied while Fenpo was away, offered with the system Paste button.
    struct ClipboardOffer: Equatable {
        /// What the pasteboard metadata says it holds.
        enum Kind: Equatable {
            case text
            case link
            case image
        }

        let changeCount: Int
        let kind: Kind
        /// Marked private, or the system sees a number that may be a code.
        let isSensitive: Bool
    }

    /// A short message shown over the tab bar after an action.
    struct Toast: Identifiable {
        let id = UUID()
        let message: LocalizedStringResource
        let isError: Bool
    }

    private let session: any SessionProviding
    private let actions: any FenpoActions
    private let ringer: PhoneRinger?
    private let camera: CameraService?
    private let captureService: CaptureService?
    private let transferActivities: TransferActivities?
    private let readsPermissions: Bool
    private let watchesClipboard: Bool
    /// Fenpo came to the front while the PC was not reachable yet: check the clipboard once it is.
    @ObservationIgnored private var isClipboardCheckWaiting = false

    /// Touchpad, keyboard and presentation remote; `nil` in previews.
    let pcInput: PcInputService?

    /// The Personal Hotspot details for the PC; `nil` in previews.
    let hotspot: HotspotService?

    /// Sends new screenshots to the PC; `nil` in previews.
    let screenshots: ScreenshotSender?

    private let photoBackup: PhotoBackup?
    private let pcSound: PcSoundService?
    private let phoneMicService: PhoneMicService?

    private let notesService: NotesService?
    private let loadService: PcLoadService?

    /// The PC's screen; `nil` in previews.
    let pcScreen: PcScreenService?

    /// The game controller; `nil` in previews.
    let pad: PadService?

    /// Runs the pairing steps.
    let pairing: any PairingProviding
    private let log = FenpoLog("AppModel")

    /// Latest state of the session.
    var snapshot: SessionSnapshot = .unpaired {
        didSet {
            if !isLoaded {
                isLoaded = true
            }
        }
    }

    /// The pairing was read. Until then the tabs show neither "no PC" nor a PC: one of them would
    /// come in and be replaced at once.
    private(set) var isLoaded = false

    /// Permissions shown in Settings.
    var permissions: PermissionsSnapshot = .sample

    /// The card about the last update is due; only the real app shows it.
    private(set) var isWhatsNewDue = false

    /// The user closed the card about the last update.
    func closeWhatsNew() {
        WhatsNew().markSeen()
        isWhatsNewDue = false
    }

    /// Makes the facts of the diagnostic report; set by the app, `nil` in previews.
    var makeReport: (@MainActor (PermissionsSnapshot) async -> DiagnosticReport)?

    /// The photo backup, as Settings shows it.
    private(set) var photoBackupStatus = PhotoBackupStatus(phase: .off)

    /// Where the PC's sound on this iPhone stands.
    private(set) var pcSoundPhase = PcSoundSession.Phase.off

    /// Where the iPhone as the PC's microphone stands.
    var phoneMic = PhoneMicService.State()

    /// How loud the microphone is, 0 to 1.
    private(set) var phoneMicLevel = 0.0

    /// How busy the PC is, while its card is on screen.
    private(set) var pcLoad: PCLoad?

    /// The user's notes to themselves, the last changed first.
    private(set) var notes: [Note] = []

    /// The PC's screen as it stands.
    var pcScreenState = PcScreenService.State()

    /// The screen that shows the PC's screen is open.
    var isPCScreenOpen = false

    /// It opens as a second screen of the PC.
    private(set) var opensExtraScreen = false

    /// Opens the PC's screen, or a second one of it, on this iPhone.
    func openPCScreen(asExtra isExtra: Bool = false) {
        opensExtraScreen = isExtra
        isPCScreenOpen = true
    }

    /// The game controller as it stands.
    var padState = PadService.State()

    /// The screen with the game controller is open.
    var isPadOpen = false

    /// The wake signal is being sent.
    private(set) var isWaking = false

    /// The command the PC was asked to run and has not answered yet.
    private(set) var runningCommand: String?

    /// An attempt the user asked for is running.
    private(set) var isConnecting = false

    /// Selected tab.
    var selectedTab: Tab = .home

    /// Screens pushed on the PC tab.
    var pcPath: [PCScreen] = []

    /// Transfers opened on the Transfers tab.
    var transfersPath: [TransferRoute] = []

    /// The page the PC's user has open, once the PC tab asked for it. Never kept.
    private(set) var pcPage: OpenPage?

    @ObservationIgnored private var pageAsking = OpenPageAsking()
    @ObservationIgnored private var isRefreshScheduled = false

    /// The pairing flow is on screen, opened at this step.
    var pairingEntry: PairingEntry?

    /// Result of the last action, if it is still on screen.
    var toast: Toast?

    /// The clipboard offered on Home, if any.
    var clipboardOffer: ClipboardOffer?

    /// The PC is ringing this iPhone and Fenpo is in front.
    var isRinging = false

    /// The camera screen's state while the iPhone is the PC's webcam.
    var cameraState: CameraService.UIState?

    /// The camera screen opened from Home before the PC asked: it says how to start the camera
    /// on the PC and goes live when the PC's CameraStart arrives.
    var isCameraReadyPresented = false

    /// The photo or document the PC asked for, while its camera is open.
    var capture: PendingCapture?

    /// Creates the model.
    /// - Parameters:
    ///   - session: Source of the session state.
    ///   - pairing: Runs the pairing steps.
    ///   - actions: Clipboard and PC actions.
    ///   - ringer: Plays the ring the PC asks for; `nil` in previews.
    ///   - camera: Fenpo Kamera; `nil` in previews.
    ///   - capture: Photos and documents for the PC; `nil` in previews.
    ///   - transferActivities: Live Activities of large transfers; `nil` in previews.
    ///   - readsPermissions: Reads the real permissions; previews keep the sample.
    ///   - pcInput: Touchpad and presentation remote; `nil` in previews.
    ///   - hotspot: Personal Hotspot details; `nil` in previews.
    ///   - screenshots: Screenshot sending; `nil` in previews.
    ///   - photoBackup: Photo backup to the PC; `nil` in previews.
    ///   - pcSound: The PC's sound; `nil` in previews.
    ///   - phoneMic: The iPhone as a microphone; `nil` in previews.
    ///   - pcScreen: The PC's screen; `nil` in previews.
    ///   - pad: The game controller; `nil` in previews.
    ///   - notes: Notes to yourself; `nil` in previews, which have samples.
    ///   - pcLoad: How busy the PC is; `nil` in previews, which have a sample.
    ///   - watchesClipboard: Offers or sends a new clipboard when Fenpo comes to the front; off in
    ///     previews and screenshot scenes.
    init(
        session: any SessionProviding,
        pairing: any PairingProviding = SamplePairing(),
        actions: any FenpoActions = SampleActions(),
        ringer: PhoneRinger? = nil,
        camera: CameraService? = nil,
        capture: CaptureService? = nil,
        transferActivities: TransferActivities? = nil,
        readsPermissions: Bool = false,
        pcInput: PcInputService? = nil,
        hotspot: HotspotService? = nil,
        screenshots: ScreenshotSender? = nil,
        photoBackup: PhotoBackup? = nil,
        pcSound: PcSoundService? = nil,
        phoneMic: PhoneMicService? = nil,
        pcScreen: PcScreenService? = nil,
        pad: PadService? = nil,
        notes: NotesService? = nil,
        pcLoad: PcLoadService? = nil,
        watchesClipboard: Bool = false
    ) {
        self.session = session
        self.pairing = pairing
        self.actions = actions
        self.ringer = ringer
        self.camera = camera
        captureService = capture
        self.transferActivities = transferActivities
        self.readsPermissions = readsPermissions
        self.pcInput = pcInput
        self.hotspot = hotspot
        self.screenshots = screenshots
        self.photoBackup = photoBackup
        self.pcSound = pcSound
        phoneMicService = phoneMic
        self.pcScreen = pcScreen
        self.pad = pad
        notesService = notes
        loadService = pcLoad
        self.pcLoad = pcLoad == nil ? SampleSession.load : nil
        pcPage = pcLoad == nil ? SampleSession.page : nil
        self.notes = notes?.items ?? SampleSession.notes()
        self.watchesClipboard = watchesClipboard
        capture?.onGivenUp = { [weak self] in
            self?.show(Toast(message: "capture.givenUp", isError: false))
        }
        pcSound?.onFailure = { [weak self] in
            self?.show(Toast(message: "pcSound.failed", isError: true))
        }
        phoneMic?.onStartedByPC = { [weak self] in
            self?.show(Toast(message: "phoneMic.startedByPC", isError: false))
        }
        phoneMic?.onFailure = { [weak self] end in
            // Without the permission a card on the PC tab says what to do.
            if end == .failed || self?.selectedTab != .pc {
                self?.show(Toast(message: end == .failed ? "phoneMic.failed" : "phoneMic.notAllowed.title", isError: true))
            }
        }
        phoneMic?.onLevel = { [weak self] level in
            self?.phoneMicLevel = level
        }
        if watchesClipboard {
            PhoneClipboard.onHandled = { [weak self] in
                self?.clipboardOffer = nil
            }
        }
    }

    /// The camera's live picture.
    var cameraSession: AVCaptureSession? {
        camera?.previewSession
    }

    /// Camera screen actions.
    var cameraActions: CameraActions {
        guard let camera else {
            return CameraActions(stop: { [weak self] in
                self?.cameraState = nil
                self?.isCameraReadyPresented = false
            })
        }
        return CameraActions(
            stop: { [weak self] in
                self?.isCameraReadyPresented = false
                camera.stopFromPhone()
            },
            zoom: { camera.setZoom($0) },
            light: { camera.setLight($0) },
            flip: { camera.flip() },
            picture: { camera.setPicture(height: $0) }
        )
    }

    /// The camera that was open for `capture` closed: makes the file and sends it.
    func captureEnded(_ capture: PendingCapture, _ outcome: CaptureOutcome) {
        guard let captureService else {
            return
        }
        let photo: UIImage?
        let pages: [Data]
        switch outcome {
        case .cancelled:
            captureService.refuse(capture.id)
            return
        case .failed(let reason):
            captureService.fail(capture.id)
            show(Toast(message: reason, isError: true))
            return
        case .photo(let image):
            photo = image
            pages = []
        case .document(let scans):
            photo = nil
            pages = scans
        }
        guard captureService.taken(capture.id) else {
            return
        }
        show(Toast(message: "capture.sending", isError: false))
        let time = CaptureFile.time()
        let name = photo == nil ? String(localized: "capture.name.document \(time)") : String(localized: "capture.name.photo \(time)")
        Task {
            do {
                let file = try await Task.detached {
                    if let photo {
                        return try CaptureFiles.write(photo, named: name)
                    }
                    return try CaptureFiles.write(pages, named: name)
                }.value
                await captureService.send(file, for: capture.id)
            } catch {
                log.error("The file for the PC was not made: \(String(describing: error))")
                captureService.fail(capture.id)
                show(Toast(message: "capture.error.notMade", isError: true))
            }
        }
    }

    /// Fenpo came to the front: refresh, stop a background ring, ask for notifications once paired.
    func becameActive() async {
        await refresh()
        await checkClipboard()
        if !isRinging {
            ringer?.stop()
        }
        isWhatsNewDue = WhatsNew().isDue(firstVersion: InstallRecord.firstVersion, currentVersion: LocalDevice.appVersion)
        if snapshot.pc != nil {
            await ringer?.requestPermissionIfNeeded()
        }
    }

    /// Stops the ring.
    func stopRinging() {
        ringer?.stop()
        isRinging = false
    }

    /// Reloads the session state soon, at most ten times a second however often the services
    /// report a change (a transfer reports every chunk).
    func scheduleRefresh() {
        guard !isRefreshScheduled else {
            return
        }
        isRefreshScheduled = true
        Task {
            try? await Task.sleep(for: .milliseconds(100))
            isRefreshScheduled = false
            await refresh()
        }
    }

    /// Reloads the session state.
    func refresh() async {
        let lastPC = snapshot.pc?.id
        snapshot = await session.snapshot()
        if let lastPC, lastPC != snapshot.pc?.id {
            leftPC()
        }
        if let camera {
            cameraState = camera.state
        }
        if let captureService, capture != captureService.presented {
            capture = captureService.presented
        }
        if let photoBackup, photoBackupStatus != photoBackup.status {
            photoBackupStatus = photoBackup.status
        }
        if let pcSound, pcSoundPhase != pcSound.phase {
            pcSoundPhase = pcSound.phase
        }
        if let phoneMicService, phoneMic != phoneMicService.state {
            phoneMic = phoneMicService.state
        }
        if let loadService, pcLoad != loadService.load {
            pcLoad = loadService.load
        }
        if let notesService, notes != notesService.items {
            notes = notesService.items
        }
        if let pcScreen, pcScreenState != pcScreen.state {
            pcScreenState = pcScreen.state
        }
        if let pad, padState != pad.state {
            padState = pad.state
        }
        transferActivities?.update(snapshot.activeTransfers, pcName: snapshot.pc?.name ?? "")
        if isClipboardCheckWaiting, snapshot.isConnected, UIApplication.shared.applicationState == .active {
            isClipboardCheckWaiting = false
            Task {
                await checkClipboard()
            }
        }
        if readsPermissions {
            permissions = PermissionsSnapshot(
                bluetooth: Self.bluetoothPermission(linkUp: snapshot.links.bluetooth, paired: snapshot.pc != nil),
                // iOS has no API for these: local network is known only once the Wi-Fi channel
                // worked, and the paste setting never.
                localNetwork: snapshot.links.wifi ? .allowed : .unknown,
                paste: .unknown,
                photos: Self.photosPermission
            )
        }
    }

    private static var photosPermission: PermissionState {
        switch PHPhotoLibrary.authorizationStatus(for: .readWrite) {
        case .authorized, .limited:
            .allowed
        case .denied, .restricted:
            .denied
        case .notDetermined:
            .notDetermined
        @unknown default:
            .unknown
        }
    }

    /// Asks for photo access the first time; later the switch is in iOS Settings.
    func requestPhotoAccess() async {
        _ = await PHPhotoLibrary.requestAuthorization(for: .readWrite)
        await refresh()
    }

    /// Pairing goes through AccessorySetupKit, which gives Fenpo its accessory without the system's
    /// Bluetooth prompt: the authorization then stays "not determined" although the link works.
    private static func bluetoothPermission(linkUp: Bool, paired: Bool) -> PermissionState {
        if linkUp {
            return .allowed
        }
        switch CBManager.authorization {
        case .allowedAlways:
            return .allowed
        case .denied, .restricted:
            return .denied
        case .notDetermined:
            return paired ? .allowed : .notDetermined
        @unknown default:
            return .unknown
        }
    }

    /// Why the touchpad and the presentation remote do nothing now, with what to do; `nil` when
    /// they work (and in previews).
    var remoteProblem: LocalizedStringResource? {
        guard let pcInput else {
            return nil
        }
        if !snapshot.isConnected {
            return "action.error.notConnected"
        }
        return pcInput.isAvailable ? nil : "action.error.unsupportedByPC"
    }

    /// The Focus switch in Settings changed: tells the PC the state that now applies.
    func focusSyncChanged() async {
        guard let active = UserDefaults(suiteName: FenpoIdentifiers.appGroup)?.object(forKey: FocusSync.stateKey) as? Bool else {
            return
        }
        do {
            try await actions.reportFocus(active)
        } catch {
            log.info("Focus state not delivered now: \(String(describing: error))")
        }
    }

    /// The storage switch in Settings changed: the PC shows the storage, or forgets it.
    func storageShareChanged() async {
        await actions.reportStorage()
    }

    /// Controls what plays on the PC; only failures show a message.
    func pcMedia(_ command: PCMediaCommand) {
        Task {
            do {
                try await actions.pcMedia(command)
            } catch let error as FenpoActionError {
                show(Toast(message: error.localizedStringResource, isError: true))
            } catch {
                show(Toast(message: "action.error.generic", isError: true))
            }
        }
    }

    /// The card with the PC's load came on screen or left it.
    func watchPCLoad(_ isWatched: Bool) {
        loadService?.watch(isWatched)
    }

    /// The PC tab is in front: asks the PC once for the page its user has open. Without an answer the card goes.
    func lookForPCPage() {
        guard snapshot.offered.contains(.openPage) else {
            pcPage = nil
            return
        }
        guard selectedTab == .pc, pageAsking.mayAsk(at: .now) else {
            return
        }
        let pcID = snapshot.pc?.id
        Task {
            let answer = try? await actions.pageOnPC()
            guard pcID == snapshot.pc?.id else {
                return
            }
            if case .found(let page) = answer {
                pcPage = page
            } else {
                pcPage = nil
            }
        }
    }

    /// Goes on with the PC's page on this iPhone.
    func open(_ page: OpenPage) {
        UIApplication.shared.open(page.url)
    }

    /// Asks for the PC's page and opens it at once, for the shortcut.
    private func openPCPage() async {
        do {
            switch try await actions.pageOnPC() {
            case .found(let page):
                open(page)
            case .nothing:
                show(Toast(message: "pcPage.nothing", isError: true))
            case .notAllowed:
                show(Toast(message: "pcPage.notAllowed", isError: true))
            case .isPrivate:
                show(Toast(message: "pcPage.private", isError: true))
            }
        } catch let error as FenpoActionError {
            show(Toast(message: error.localizedStringResource, isError: true))
        } catch {
            show(Toast(message: "action.error.generic", isError: true))
        }
    }

    /// Writes a note or changes one, here and on the PC; an empty text deletes it.
    /// - Returns: Whether it was kept.
    @discardableResult
    func writeNote(_ id: String?, _ text: String) -> Bool {
        guard let notesService else {
            return true
        }
        let isKept = notesService.write(id, text)
        notes = notesService.items
        if !isKept {
            show(Toast(message: "notes.notKept", isError: true))
        }
        return isKept
    }

    /// Copies a note on this iPhone.
    func copyNote(_ note: Note) {
        UIPasteboard.general.string = note.text
        show(Toast(message: "notes.copied", isError: false))
    }

    /// Turns the PC's sound on this iPhone on or off.
    func setPCSound(_ isOn: Bool) {
        guard let pcSound else {
            pcSoundPhase = isOn ? .playing : .off
            return
        }
        if isOn {
            pcSound.turnOn()
        } else {
            pcSound.turnOff()
        }
        pcSoundPhase = pcSound.phase
    }

    /// Lets the PC hear this iPhone, or no longer.
    func setPhoneMic(_ isOn: Bool) {
        guard let phoneMicService else {
            phoneMic = isOn ? .sample : PhoneMicService.State()
            return
        }
        if isOn {
            phoneMicService.turnOn()
        } else {
            phoneMicService.turnOff()
        }
        phoneMic = phoneMicService.state
    }

    /// Mutes the microphone or lets the PC hear again.
    func mutePhoneMic(_ isMuted: Bool) {
        guard let phoneMicService else {
            phoneMic.isMuted = isMuted
            return
        }
        phoneMicService.mute(isMuted)
        phoneMic = phoneMicService.state
    }

    /// "Raw sound" was turned on or off.
    func phoneMicRawChanged() {
        phoneMicService?.rawChanged()
    }

    /// Sends the wake signal and tries to connect while the PC wakes up.
    func wakePC() async {
        guard !isWaking else {
            return
        }
        isWaking = true
        await run(success: "home.toast.wakeSent") {
            try await actions.wakePC()
        }
        isWaking = false
        // Waking takes a while; the attempts Fenpo makes by itself go on after these.
        for _ in 0..<3 where !snapshot.isConnected {
            await connectNow()
        }
    }

    /// Runs a command the PC's user defined.
    func runCommand(_ command: PCCommand) async {
        guard runningCommand == nil else {
            return
        }
        runningCommand = command.id
        await run(success: "commands.toast.started \(command.name)") {
            try await actions.runCommand(command.id)
        }
        runningCommand = nil
    }

    /// Tries to reach the PC now, because the user asked for it.
    func connectNow() async {
        guard !isConnecting else {
            return
        }
        isConnecting = true
        await session.connectNow()
        isConnecting = false
        await refresh()
    }

    /// Asks the PC for an answer on every path.
    /// - Returns: The paths it answered on, or `nil` when it did not.
    func testConnection() async -> ChannelLinks? {
        try? await actions.testConnection()
    }

    /// Pauses a transfer or lets it go on.
    func pauseTransfer(_ transfer: ActiveTransfer) async {
        await session.pauseTransfer(transfer.id, !transfer.isPaused)
        await refresh()
    }

    /// Stops a transfer that moves or waits for the connection.
    func cancelTransfer(_ id: String) async {
        await session.cancelTransfer(id)
        await refresh()
    }

    /// Asks the PC to lock.
    func lockPC() async {
        await run(success: "home.toast.locked") {
            try await self.actions.lockPC()
        }
    }

    /// Leaves the PC until the user connects again; the pairing stays.
    func disconnect() async {
        await session.disconnect()
        await refresh()
    }

    /// Forgets a paired PC; the others stay.
    func unpair(_ pc: PairedPC) async {
        do {
            try await session.unpair(pc.id)
        } catch {
            log.error("Unpair failed: \(error.localizedDescription)")
        }
        await refresh()
    }

    /// The menu behind the PC's name; `nil` while there is nothing to choose.
    var pcChoice: PCChoice? {
        guard snapshot.pcs.count > 1 else {
            return nil
        }
        return PCChoice(pcs: snapshot.pcs, use: { [weak self] in self?.use($0) }, add: { [weak self] in self?.pairingEntry = .scan })
    }

    /// The PC to use next, while the user is asked whether a running transfer may stop.
    var pcToConfirm: PairedPC?

    /// Goes to another paired PC; asks first when a transfer would stop.
    func use(_ pc: PairedPC) {
        guard pc.id != snapshot.pc?.id else {
            return
        }
        guard !snapshot.stopsTransfersOnChange else {
            pcToConfirm = pc
            return
        }
        Task { await change(to: pc) }
    }

    /// Leaves the active PC and connects to this one.
    func change(to pc: PairedPC) async {
        await session.use(pc.id)
        await refresh()
        if snapshot.pc?.id == pc.id {
            show(Toast(message: "pcs.toast.using \(pc.name)", isError: false))
        }
    }

    /// Another PC is the active one: closes what showed or controlled the last one.
    private func leftPC() {
        isPCScreenOpen = false
        isPadOpen = false
        isThrowOpen = false
        isCameraReadyPresented = false
        pcPath.removeAll { $0 != .notes }
        pcPage = nil
        pageAsking.startOver()
    }

    /// Sends the phone's clipboard to the PC. Reading it may show the iOS paste prompt.
    func sendClipboard() {
        Task {
            await sendReadClipboard(success: "home.toast.sent")
        }
    }

    /// Sends what the system Paste button handed over; no paste prompt.
    /// - Parameter providers: Items from `PasteButton`.
    func sendPasted(_ providers: [NSItemProvider]) {
        let isMarked = PhoneClipboard.isMarkedSensitive
        Task {
            await run(success: "home.toast.sent") {
                guard let payload = await PhoneClipboard.payload(from: providers, isSensitive: isMarked) else {
                    throw FenpoActionError.emptyText
                }
                try await self.actions.sendClipboard(payload)
                PhoneClipboard.markHandled()
            }
        }
    }

    /// Hides the offer and does not offer this clipboard again.
    func dismissClipboardOffer() {
        PhoneClipboard.markHandled()
        clipboardOffer = nil
    }

    /// Puts the PC's latest clipboard text on the phone.
    func pasteFromPC() {
        Task {
            await run(success: "home.toast.pasted") {
                UIPasteboard.general.string = try await self.actions.fetchPCClipboard()
                PhoneClipboard.markHandled()
            }
        }
    }

    /// "Açılınca panoyu gönder": offers or sends a clipboard copied while Fenpo was away. Decides on
    /// pasteboard metadata, which needs no paste prompt; each clipboard is read at most once.
    private func checkClipboard() async {
        guard watchesClipboard else {
            return
        }
        let defaults = UserDefaults(suiteName: FenpoIdentifiers.appGroup)
        let changeCount = PhoneClipboard.changeCount
        guard let handled = ClipboardOnOpen.handledChangeCount(in: defaults) else {
            // First launch: what was copied before Fenpo was installed is not news.
            ClipboardOnOpen.markHandled(changeCount, in: defaults)
            return
        }
        guard handled != changeCount else {
            return
        }
        let hasContent = PhoneClipboard.hasContent
        let isMarked = PhoneClipboard.isMarkedSensitive
        let mightHoldCode = hasContent ? await PhoneClipboard.mightHoldCode() : false
        let isConnected = snapshot.isConnected && FeatureAccess.isAvailable(.clipboard)
        let mode = ClipboardOnOpen.mode(in: defaults)
        let decision = ClipboardOnOpen.decide(
            changeCount: changeCount,
            handled: handled,
            hasContent: hasContent,
            mightBeSensitive: isMarked || mightHoldCode,
            isConnected: isConnected,
            sharingEnabled: ClipboardOnOpen.isSharingEnabled(in: defaults),
            mode: mode
        )
        log.info("Clipboard on open: changeCount \(handled) -> \(changeCount), content \(hasContent), marked \(isMarked), number \(mightHoldCode), connected \(isConnected), mode \(mode.rawValue): \(decision)")
        isClipboardCheckWaiting = hasContent && !isConnected && snapshot.pc != nil && mode != .off
        switch decision {
        case .nothing:
            break
        case .offer:
            let pasteboard = UIPasteboard.general
            let kind: ClipboardOffer.Kind = pasteboard.hasImages ? .image : (pasteboard.hasURLs ? .link : .text)
            clipboardOffer = ClipboardOffer(changeCount: changeCount, kind: kind, isSensitive: isMarked || mightHoldCode)
        case .send:
            await sendReadClipboard(success: "home.toast.sentOnOpen")
        }
    }

    /// Reads the clipboard (iOS may ask) and sends it. A clipboard that could not be read is not
    /// tried again, so the prompt shows once per copy.
    private func sendReadClipboard(success: LocalizedStringResource) async {
        let hadContent = PhoneClipboard.hasContent
        guard let payload = PhoneClipboard.read() else {
            PhoneClipboard.markHandled()
            show(Toast(message: hadContent ? "home.toast.pasteNotAllowed" : "action.error.emptyText", isError: true))
            return
        }
        await run(success: success) {
            try await self.actions.sendClipboard(payload)
            PhoneClipboard.markHandled()
        }
    }

    /// The photo picker is on screen.
    var isPhotoPickerPresented = false

    /// The screen for throwing photos is open.
    var isThrowOpen = false

    @ObservationIgnored private var picksAfterThrow = false

    /// Opens the newest photos for throwing one to the PC, or the picker when Fenpo may not see them.
    func throwPhotos() {
        if permissions.photos == .denied {
            sendPhotos()
        } else {
            isThrowOpen = true
        }
    }

    /// Goes from the throwing screen to the picker, which can open only once that screen is gone.
    func pickInsteadOfThrow() {
        picksAfterThrow = true
        isThrowOpen = false
    }

    /// The throwing screen is gone.
    func throwScreenClosed() {
        if picksAfterThrow {
            picksAfterThrow = false
            sendPhotos()
        }
    }

    /// The newest photos of the library.
    func latestPhotos() -> [LatestPhotos.Photo] {
        guard readsPermissions else {
            return [1.5, 0.75, 1].enumerated().map { LatestPhotos.Photo(id: "sample-\($0.offset)", shape: $0.element, takenAt: .now) }
        }
        return permissions.photos == .allowed ? LatestPhotos.load() : []
    }

    /// A photo for its card.
    func picture(of id: String) async -> UIImage? {
        readsPermissions ? await LatestPhotos.picture(of: id, side: 1_600) : nil
    }

    /// Sends a photo that was thrown.
    /// - Returns: Whether it arrived.
    func throwPhoto(_ id: String, flick: PhotoFlick, picture: UIImage?) async -> Bool {
        guard readsPermissions else {
            return true
        }
        let pcID = snapshot.pc?.id
        var hasArrived = false
        await run(success: "throw.sent") {
            let file = try await LatestPhotos.file(of: id)
            defer {
                try? FileManager.default.removeItem(at: file.url.deletingLastPathComponent())
            }
            guard pcID == self.snapshot.pc?.id else {
                throw FenpoActionError.pcChanged
            }
            let preview = picture.map { LatestPhotos.preview(of: $0) } ?? Data()
            try await self.actions.throwPhoto(file, flick: flick, preview: preview)
            hasArrived = true
        }
        await refresh()
        return hasArrived
    }

    /// Opens the photo picker.
    func sendPhotos() {
        isPhotoPickerPresented = true
    }

    /// The file picker is on screen.
    var isFilePickerPresented = false

    /// Opens the file picker.
    func pickFiles() {
        isFilePickerPresented = true
    }

    /// Says that some picked files could not be read, e.g. ones iCloud Drive has not downloaded.
    func filesUnreadable() {
        show(Toast(message: "transfers.toast.unreadable", isError: true))
    }

    /// Goes where a widget button or a shortcut leads.
    /// - Parameter request: What it asked for.
    func open(_ request: AppRequests.Request) {
        guard snapshot.pc != nil else {
            show(Toast(message: "action.error.notPaired", isError: true))
            return
        }
        switch request {
        case .sendPhotos:
            sendPhotos()
        case .sendFiles:
            pickFiles()
        case .lastReceivedFile:
            selectedTab = .transfers
            guard let record = snapshot.transfers.first(where: { $0.direction == .fromPC && $0.outcome == .completed }) else {
                transfersPath = []
                show(Toast(message: "transfers.toast.nothingReceived", isError: true))
                return
            }
            transfersPath = [TransferRoute(id: record.id, opensFile: true)]
        case .pageOnPC:
            Task { await openPCPage() }
        }
    }

    /// The switch for saving received pictures was turned on: asks for permission and says how to fix a refusal.
    /// - Returns: Whether the switch can stay on.
    func allowSavingPhotos() async -> Bool {
        let allowed = await PhotoLibrarySaver.requestAccess()
        if !allowed {
            show(Toast(message: "settings.savePhotos.denied", isError: true))
        }
        return allowed
    }

    /// The facts of the diagnostic report.
    func diagnosticReport() async -> DiagnosticReport {
        await makeReport?(permissions) ?? DiagnosticReport(sections: [], names: [])
    }

    /// Turns the photo backup on or off.
    /// - Returns: The state it has now: off when Fenpo may not read photos.
    func setPhotoBackup(_ isOn: Bool) async -> Bool {
        guard let photoBackup else {
            return isOn
        }
        let result = await photoBackup.setEnabled(isOn)
        photoBackupStatus = photoBackup.status
        if isOn, !result {
            show(Toast(message: "photoBackup.denied", isError: true))
        }
        return result
    }

    /// Sends picked or shared files to the PC and removes the temporary copies afterwards.
    /// - Parameters:
    ///   - urls: Local files.
    ///   - pcID: The PC that was the active one when they were picked; loading them can take a while.
    func sendFiles(_ urls: [URL], to pcID: String? = nil) {
        guard !urls.isEmpty else {
            return
        }
        Task {
            await run(success: "home.toast.filesSent") {
                defer {
                    for url in urls {
                        try? FileManager.default.removeItem(at: url)
                    }
                }
                guard pcID == nil || pcID == self.snapshot.pc?.id else {
                    throw FenpoActionError.pcChanged
                }
                let files = try urls.map(OutgoingFile.init(fileAt:))
                try await self.actions.sendFiles(files)
            }
            await refresh()
        }
    }

    /// Called when the pairing flow finishes or is closed. A pairing the PC accepted stays; Home
    /// offers the steps that are left.
    func pairingFinished() async {
        pairingEntry = nil
        await refresh()
    }

    private func run(success: LocalizedStringResource, _ action: @MainActor () async throws -> Void) async {
        do {
            try await action()
            show(Toast(message: success, isError: false))
        } catch let error as FenpoActionError {
            log.info("Action failed: \(error)")
            show(Toast(message: error.localizedStringResource, isError: error != .cancelled))
        } catch {
            log.error("Action failed: \(String(describing: error))")
            show(Toast(message: "action.error.generic", isError: true))
        }
    }

    private func show(_ toast: Toast) {
        self.toast = toast
        Task {
            try? await Task.sleep(for: .seconds(3))
            if self.toast?.id == toast.id {
                self.toast = nil
            }
        }
    }
}
