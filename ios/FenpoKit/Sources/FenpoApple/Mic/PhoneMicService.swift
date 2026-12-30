#if os(iOS)
import AVFoundation
import FenpoCore
import FenpoProtocol
import Foundation
import UIKit
import UserNotifications

/// The iPhone as the PC's microphone (protocol/README.md, "The phone as a microphone"). Goes on while the
/// iPhone is locked; a call pauses it; ends with the connection. What it hears goes to the paired PC only
/// and is never kept or logged.
@MainActor
public final class PhoneMicService {
    /// What the app shows about it.
    public struct State: Equatable, Sendable {
        /// Where it stands.
        public var phase: PhoneMicSession.Phase
        public var isMuted: Bool
        public var isPaused: Bool

        /// Where the PC plays it, once known.
        public var place: PhoneMicPlace?

        /// It is on or about to be.
        public var isOn: Bool {
            switch phase {
            case .off, .ended: false
            case .waitingForTap, .asking, .opening, .running: true
            }
        }

        /// Creates a state.
        public init(phase: PhoneMicSession.Phase = .off, isMuted: Bool = false, isPaused: Bool = false, place: PhoneMicPlace? = nil) {
            self.phase = phase
            self.isMuted = isMuted
            self.isPaused = isPaused
            self.place = place
        }
    }

    /// Where the switch "Raw sound" is kept, in the App Group.
    public static let rawKey = "phoneMic.raw"

    private static let notificationID = "com.fenpo.phoneMic"

    /// The state now.
    public var state: State {
        State(phase: session.phase, isMuted: session.isMuted, isPaused: session.isPaused, place: session.place)
    }

    /// It is on or about to be.
    public var isOn: Bool {
        session.isOn
    }

    /// iOS lets Fenpo run in the background for it.
    var keepsRunning: Bool {
        session.isListening && !session.isPaused
    }

    /// Called when `state` changes.
    public var onChange: (() -> Void)?

    /// How loud it is, 0 to 1, about ten times a second.
    public var onLevel: ((Double) -> Void)?

    /// The PC started it and hears the iPhone now.
    public var onStartedByPC: (() -> Void)?

    /// It was wanted and did not work.
    public var onFailure: ((PhoneMicSession.End) -> Void)?

    /// How long the sender rests between two looks at the intake; half of a packet.
    private static let pause: Duration = .milliseconds(10)
    /// Packets that wait for a slow network; more would come seconds late.
    private static let mostWaiting = 25
    private let wifi: WiFiChannel
    private var session = PhoneMicSession()
    private var microphone: Microphone?
    private var sender: MediaSender?
    private var opening: Task<Void, Never>?
    private var sending: Task<Void, Never>?
    private var window = ReopenWindow()
    private var tapTimer: Task<Void, Never>?
    private var restarting: Task<Void, Never>?
    private var observers: [any NSObjectProtocol] = []
    private let log = FenpoLog("Microphone")

    /// Creates the service.
    /// - Parameter wifi: Control channel; the media connection goes to the same PC.
    public init(wifi: WiFiChannel) {
        self.wifi = wifi
    }

    private static var isRaw: Bool {
        UserDefaults(suiteName: FenpoIdentifiers.appGroup)?.bool(forKey: rawKey) ?? false
    }

    /// Lets the PC hear the iPhone.
    public func turnOn() {
        guard FeatureAccess.isAvailable(.phoneMic) else {
            return
        }
        perform(session.turnOn())
    }

    /// Ends it, or closes the message about what went wrong.
    public func turnOff() {
        perform(session.turnOff())
    }

    /// Mutes it, or lets the PC hear again.
    public func mute(_ isMuted: Bool) {
        perform(session.mute(isMuted))
    }

    /// "Raw sound" was turned on or off: the microphone starts again with it.
    public func rawChanged() {
        if session.isListening, !session.isPaused {
            startAgain()
        }
    }

    /// Handles the PC's messages about the microphone; returns whether it took the message.
    /// - Parameter envelope: Message from a channel.
    func handle(_ envelope: Fenpo_V1_Envelope) -> Bool {
        switch envelope.body {
        case .phoneMicRequest(let request):
            log.info("The PC \(request.on ? "wants the microphone" : "no longer wants the microphone")")
            if FeatureAccess.isAvailable(.phoneMic) {
                perform(session.pcAsked(request.on, isInFront: UIApplication.shared.applicationState == .active))
            }
        case .phoneMicPlace(let message):
            log.info("The PC \(message.asMicrophone ? "offers it as a microphone" : "has no virtual cable")")
            session.pcPlays(PhoneMicPlace(message))
            onChange?()
        default:
            return false
        }
        return true
    }

    /// The connection to the PC closed.
    func disconnected() {
        perform(session.disconnected())
    }

    /// The session goes on over another connection: the sound follows it.
    func sessionWentOn() async {
        if let sender, await wifi.leaves(behind: sender.connection) {
            sender.giveUp("the session goes another way")
        }
    }

    /// Fenpo came to the front.
    func appBecameActive() {
        perform(session.cameToFront())
        // iOS does not always say that a call ended.
        if session.isPaused {
            goOn()
        }
    }

    // MARK: - Private

    private func perform(_ actions: [PhoneMicSession.Action]) {
        if session.phase != .waitingForTap {
            tapTimer?.cancel()
            tapTimer = nil
        }
        for action in actions {
            switch action {
            case .notify:
                notify()
            case .withdraw:
                removeNotification()
            case .askPermission:
                askPermission()
            case .listen(let id):
                listen(id)
            case .open(let id):
                opening = Task { [weak self] in
                    await self?.open(id)
                }
            case .tell(let status):
                tell(status)
            case .close:
                close()
            case .announce:
                onStartedByPC?()
            case .report:
                if case .ended(let end) = session.phase {
                    onFailure?(end)
                }
            }
        }
        onChange?()
    }

    private func tell(_ status: Fenpo_V1_PhoneMicStatus) {
        let wifi = wifi
        Task {
            _ = try? await wifi.send(.phoneMicStatus(status))
        }
    }

    private func askPermission() {
        Task { [weak self] in
            let isAllowed = await AVAudioApplication.requestRecordPermission()
            guard let self else {
                return
            }
            perform(session.permission(isAllowed, id: UUID().uuidString))
        }
    }

    private func listen(_ id: String) {
        do {
            try SoundSession.take(.microphone)
            microphone = try Microphone(isRaw: Self.isRaw)
            watch()
        } catch {
            log.error("The microphone did not start: \(String(describing: error))")
            perform(session.broke(id, reason: "The microphone did not start"))
            return
        }
        log.info("The microphone listens")
        perform(session.listening(id))
    }

    private func open(_ id: String) async {
        window = ReopenWindow()
        do {
            try await connect(id)
            perform(session.opened(id))
        } catch {
            guard !Task.isCancelled else {
                return
            }
            log.error("No connection for the microphone: \(String(describing: error))")
            perform(session.broke(id, reason: "The media connection did not open"))
        }
    }

    /// The media connection broke. While the session goes on the microphone keeps listening and another one is
    /// opened for the same stream; what it hears meanwhile is not sent.
    private func connectionLost(_ id: String, reason: String) {
        guard session.isListening, session.streamID == id else {
            return
        }
        sending?.cancel()
        sending = nil
        sender = nil
        window.broke(at: .now)
        opening = Task { [weak self] in
            while let pause = self?.pauseBeforeReopening(id) {
                try? await Task.sleep(for: pause)
                guard !Task.isCancelled else {
                    return
                }
                do {
                    try await self?.connect(id)
                    self?.window.opened(at: .now)
                    self?.log.info("The microphone goes on")
                    return
                } catch {
                    self?.log.info("The microphone has no connection yet: \(String(describing: error))")
                }
            }
            guard let self, !Task.isCancelled else {
                return
            }
            perform(session.broke(id, reason: reason))
        }
    }

    /// The wait before the next try; `nil` when it is too late or the PC does not wait.
    private func pauseBeforeReopening(_ id: String) -> Duration? {
        wifi.goesOn && session.streamID == id ? window.next(at: .now) : nil
    }

    /// Opens the media connection of a stream and sends what the microphone hears from now on.
    private func connect(_ id: String) async throws {
        var open = Fenpo_V1_MediaStreamOpen()
        open.streamID = id
        open.kind = .phoneMic
        open.audio = .pcmS16Le
        open.audioSampleRate = UInt32(SoundBuffer.sampleRate)
        open.audioChannels = 1
        let connection = try await PcMediaStream.open(open, over: wifi)
        guard session.streamID == id, !Task.isCancelled else {
            await connection.cancel()
            throw CancellationError()
        }
        let sender = MediaSender(connection: connection, log: log) { [weak self] reason in
            Task { @MainActor [weak self] in
                self?.connectionLost(id, reason: reason)
            }
        }
        self.sender = sender
        sender.start()
        startSending(to: sender)
    }

    /// Takes what the microphone heard and sends it; without a microphone, as during a call, nothing goes out.
    private func startSending(to sender: MediaSender) {
        // What was heard before the PC listened is not for it.
        _ = microphone?.intake.take()
        sending?.cancel()
        sending = Task { [weak self] in
            var packets = MicPackets()
            var resampler: MicResampler?
            var source: ObjectIdentifier?
            var looks = 0
            while !Task.isCancelled {
                try? await Task.sleep(for: Self.pause, tolerance: .milliseconds(2))
                guard let self, !Task.isCancelled else {
                    return
                }
                if let microphone {
                    if source != ObjectIdentifier(microphone.intake) {
                        source = ObjectIdentifier(microphone.intake)
                        resampler = MicResampler(from: microphone.rate)
                    }
                    let sound = resampler?.take(microphone.intake.take()) ?? []
                    for packet in packets.take(sound, isSilent: session.isSilent) where sender.waiting < Self.mostWaiting {
                        sender.enqueue(packet)
                    }
                }
                looks += 1
                if looks.isMultiple(of: 10) {
                    let level = packets.level()
                    onLevel?(level)
                }
            }
        }
    }

    private func close() {
        restarting?.cancel()
        restarting = nil
        opening?.cancel()
        opening = nil
        sending?.cancel()
        sending = nil
        sender?.close()
        sender = nil
        for observer in observers {
            NotificationCenter.default.removeObserver(observer)
        }
        observers = []
        microphone?.stop()
        microphone = nil
        SoundSession.give(.microphone)
        onLevel?(0)
        log.info("The microphone is off")
    }

    // MARK: - Calls and changes of the route

    private func watch() {
        for observer in observers {
            NotificationCenter.default.removeObserver(observer)
        }
        let center = NotificationCenter.default
        observers = [
            center.addObserver(forName: AVAudioSession.interruptionNotification, object: nil, queue: .main) { [weak self] notification in
                let raw = notification.userInfo?[AVAudioSessionInterruptionTypeKey] as? UInt
                let hasBegun = raw == AVAudioSession.InterruptionType.began.rawValue
                MainActor.assumeIsolated {
                    if hasBegun {
                        self?.rest()
                    } else {
                        self?.goOn()
                    }
                }
            },
            center.addObserver(forName: .AVAudioEngineConfigurationChange, object: microphone?.engine, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated {
                    self?.routeChanged()
                }
            },
            center.addObserver(forName: AVAudioSession.mediaServicesWereResetNotification, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated {
                    self?.startAgain()
                }
            },
        ]
    }

    private func rest() {
        log.info("A call or another app has the microphone")
        perform(session.pause(true))
        microphone?.stop()
        microphone = nil
    }

    private func goOn() {
        guard session.isPaused else {
            return
        }
        do {
            try restart()
            perform(session.pause(false))
            log.info("The microphone listens again")
        } catch {
            // Stays paused: the call may still run, and Fenpo coming to the front tries again.
            log.info("The microphone is not free yet: \(String(describing: error))")
        }
    }

    /// iOS stopped the engine because the way in or out changed. Several changes come together, and a
    /// start may cause one itself: it waits a moment.
    private func routeChanged() {
        restarting?.cancel()
        restarting = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(200))
            guard let self, !Task.isCancelled, microphone?.engine.isRunning != true else {
                return
            }
            startAgain()
        }
    }

    /// The way in changed, or the sound the user wants: the format may be another one now.
    private func startAgain() {
        guard session.isListening, !session.isPaused, let id = session.streamID else {
            return
        }
        do {
            try restart()
        } catch {
            log.error("The microphone did not start again: \(String(describing: error))")
            perform(session.broke(id, reason: "The microphone did not start again"))
        }
    }

    private func restart() throws {
        microphone?.stop()
        microphone = nil
        try SoundSession.take(.microphone)
        microphone = try Microphone(isRaw: Self.isRaw)
        watch()
    }

    // MARK: - The notification

    private func notify() {
        tapTimer = Task { [weak self] in
            try? await Task.sleep(for: PhoneMicSession.tapWithin)
            guard let self, !Task.isCancelled else {
                return
            }
            perform(session.unanswered())
        }
        Task {
            let center = UNUserNotificationCenter.current()
            let settings = await center.notificationSettings()
            guard session.phase == .waitingForTap else {
                return
            }
            guard [.authorized, .provisional, .ephemeral].contains(settings.authorizationStatus) else {
                log.info("Fenpo may not show notifications: nobody can be asked")
                perform(session.unanswered())
                return
            }
            let content = UNMutableNotificationContent()
            content.title = String(localized: "phoneMic.notification.title")
            content.body = String(localized: "phoneMic.notification.body")
            content.sound = .default
            content.interruptionLevel = .active
            try? await center.add(UNNotificationRequest(identifier: Self.notificationID, content: content, trigger: nil))
            // It was answered or given up while iOS added it.
            if session.phase != .waitingForTap {
                removeNotification()
            }
        }
    }

    private func removeNotification() {
        let center = UNUserNotificationCenter.current()
        center.removePendingNotificationRequests(withIdentifiers: [Self.notificationID])
        center.removeDeliveredNotifications(withIdentifiers: [Self.notificationID])
    }
}
#endif
