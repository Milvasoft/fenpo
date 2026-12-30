#if os(iOS)
import AVFoundation
import FenpoCore
import FenpoProtocol
import Foundation
import MediaPlayer

/// The PC's sound on this iPhone (protocol/README.md, "Sound"). Goes on while the iPhone is locked;
/// ends with a call, with the headphones' plug, from the lock screen and with the connection.
@MainActor
public final class PcSoundService {
    /// Where the sound stands.
    public var phase: PcSoundSession.Phase {
        session.phase
    }

    /// The sound is on or about to be.
    public var isOn: Bool {
        session.phase != .off
    }

    /// Called when `phase` changes.
    public var onChange: (() -> Void)?

    /// Called when the user wanted the sound and it did not come, or it broke off.
    public var onFailure: (() -> Void)?

    /// The PC's name for the lock screen; set by `FenpoServices`.
    var pcName: () -> String? = { nil }

    private static let answerLimit: Duration = .seconds(10)
    /// A PC that plays nothing sends nothing; after this long the sound ends, so that Fenpo does not
    /// stay awake in the background for silence.
    private static let silenceLimit: Duration = .seconds(600)
    private let wifi: WiFiChannel
    private var session = PcSoundSession()
    private var player: SoundPlayer?
    private var connection: TLSControlConnection?
    private var playing: Task<Void, Never>?
    private var answerTimer: Task<Void, Never>?
    private var silenceTimer: Task<Void, Never>?
    private var observers: [NSObjectProtocol] = []
    private let log = FenpoLog("Sound")

    /// Creates the service.
    /// - Parameter wifi: Control channel; the media connection goes to the same PC.
    public init(wifi: WiFiChannel) {
        self.wifi = wifi
    }

    /// Asks the PC for its sound.
    public func turnOn() {
        guard FeatureAccess.isAvailable(.pcSound) else {
            return
        }
        perform(session.turnOn())
    }

    /// Ends the sound.
    public func turnOff() {
        perform(session.turnOff())
    }

    /// Handles the PC's messages about its sound; returns whether it took the message.
    /// - Parameter envelope: Message from a channel.
    func handle(_ envelope: Fenpo_V1_Envelope) -> Bool {
        guard case .pcSound(let message) = envelope.body else {
            return false
        }
        log.info("PC sound \(message.on ? "on" : "off")")
        if FeatureAccess.isAvailable(.pcSound) {
            perform(session.pcSaid(isOn: message.on, id: message.streamID))
        }
        return true
    }

    /// The connection to the PC closed.
    func disconnected() {
        perform(session.disconnected())
    }

    /// The session goes on over another connection: the sound follows it.
    func sessionWentOn() async {
        if let connection, await wifi.leaves(behind: connection) {
            // Its reader opens another one for the same stream.
            await connection.cancel()
        }
    }

    // MARK: - Private

    private func perform(_ actions: [PcSoundSession.Action]) {
        guard !actions.isEmpty else {
            return
        }
        if session.phase != .asking {
            answerTimer?.cancel()
            answerTimer = nil
        }
        for action in actions {
            switch action {
            case .tell(let isOn):
                tell(isOn)
            case .open(let id):
                playing = Task { [weak self] in
                    await self?.play(id)
                }
            case .close:
                close()
            case .report:
                onFailure?()
            }
        }
        onChange?()
    }

    private func tell(_ isOn: Bool) {
        var request = Fenpo_V1_PcSoundRequest()
        request.on = isOn
        Task {
            _ = try? await wifi.send(.pcSoundRequest(request))
        }
        guard isOn else {
            return
        }
        answerTimer = Task { [weak self] in
            try? await Task.sleep(for: Self.answerLimit)
            guard let self, !Task.isCancelled else {
                return
            }
            perform(session.unanswered())
        }
    }

    private func play(_ id: String) async {
        var isFault = true
        do {
            let player = try SoundPlayer()
            self.player = player
            watch(player)
            var open = Fenpo_V1_MediaStreamOpen()
            open.streamID = id
            open.kind = .pcSound
            open.audio = .pcmS16Le
            open.audioSampleRate = UInt32(SoundBuffer.sampleRate)
            open.audioChannels = 2
            var connection = try await PcMediaStream.open(open, over: wifi)
            guard session.streamID == id, !Task.isCancelled else {
                await connection.cancel()
                return
            }
            self.connection = connection
            session.opened(id)
            showOnLockScreen()
            heardSound()
            onChange?()
            log.info("PC sound plays")
            var window = ReopenWindow()
            while true {
                do {
                    try await read(connection, into: player.sink)
                    break
                } catch {
                    await connection.cancel()
                    try Task.checkCancellation()
                    log.info("PC sound broke off: \(String(describing: error))")
                    connection = try await PcMediaStream.reopen(open, over: wifi, within: &window, after: error)
                    guard session.streamID == id, !Task.isCancelled else {
                        await connection.cancel()
                        return
                    }
                    self.connection = connection
                    log.info("PC sound goes on")
                }
            }
            isFault = false
        } catch {
            if !Task.isCancelled {
                log.error("PC sound ended: \(String(describing: error))")
            }
        }
        perform(session.ended(id, isFault: isFault))
    }

    private func read(_ connection: TLSControlConnection, into sink: SoundSink) async throws {
        let wifi = wifi
        try await PcMediaStream.read(connection, heard: { [weak self] in
            await wifi.noteActivity()
            await self?.heardSound()
        }, take: { packet in
            if packet.track != .video, !packet.codecConfig {
                sink.push(packet.data)
            }
        })
    }

    /// Sound arrived: the wait for silence starts again.
    private func heardSound() {
        silenceTimer?.cancel()
        silenceTimer = Task { [weak self] in
            try? await Task.sleep(for: Self.silenceLimit)
            guard !Task.isCancelled else {
                return
            }
            self?.stop(because: "the PC has been silent for long")
        }
    }

    private func close() {
        silenceTimer?.cancel()
        silenceTimer = nil
        playing?.cancel()
        playing = nil
        if let connection {
            Task {
                await connection.cancel()
            }
        }
        connection = nil
        for observer in observers {
            NotificationCenter.default.removeObserver(observer)
        }
        observers = []
        guard let player else {
            return
        }
        player.stop()
        self.player = nil
        leaveLockScreen()
        log.info("PC sound off")
    }

    private func watch(_ player: SoundPlayer) {
        let center = NotificationCenter.default
        observers = [
            center.addObserver(forName: AVAudioSession.interruptionNotification, object: nil, queue: .main) { [weak self] notification in
                let raw = notification.userInfo?[AVAudioSessionInterruptionTypeKey] as? UInt
                guard raw == AVAudioSession.InterruptionType.began.rawValue else {
                    return
                }
                MainActor.assumeIsolated {
                    self?.stop(because: "a call or another app took the speaker")
                }
            },
            center.addObserver(forName: AVAudioSession.routeChangeNotification, object: nil, queue: .main) { [weak self] notification in
                let raw = notification.userInfo?[AVAudioSessionRouteChangeReasonKey] as? UInt
                guard raw == AVAudioSession.RouteChangeReason.oldDeviceUnavailable.rawValue else {
                    return
                }
                MainActor.assumeIsolated {
                    self?.stop(because: "the headphones are gone")
                }
            },
            center.addObserver(forName: .AVAudioEngineConfigurationChange, object: player.engine, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated {
                    self?.restart()
                }
            },
            center.addObserver(forName: AVAudioSession.mediaServicesWereResetNotification, object: nil, queue: .main) { [weak self] _ in
                MainActor.assumeIsolated {
                    self?.stop(because: "iOS restarted its audio")
                }
            },
        ]
    }

    private func stop(because reason: String) {
        log.info("PC sound stops: \(reason)")
        turnOff()
    }

    private func restart() {
        do {
            try player?.restartIfStopped()
        } catch {
            stop(because: String(describing: error))
        }
    }

    /// Without this iOS would show nothing to stop the sound with on the lock screen.
    private func showOnLockScreen() {
        MPNowPlayingInfoCenter.default().nowPlayingInfo = [
            MPMediaItemPropertyTitle: String(localized: "pcSound.title"),
            MPMediaItemPropertyArtist: pcName() ?? "",
            MPNowPlayingInfoPropertyIsLiveStream: true,
            MPNowPlayingInfoPropertyPlaybackRate: 1.0,
        ]
        let center = MPRemoteCommandCenter.shared()
        center.playCommand.isEnabled = false
        for command in [center.pauseCommand, center.stopCommand, center.togglePlayPauseCommand] {
            command.isEnabled = true
            command.addTarget { @Sendable [weak self] _ in
                Task { @MainActor [weak self] in
                    self?.stop(because: "the user stopped it outside Fenpo")
                }
                return .success
            }
        }
    }

    private func leaveLockScreen() {
        MPNowPlayingInfoCenter.default().nowPlayingInfo = nil
        let center = MPRemoteCommandCenter.shared()
        for command in [center.pauseCommand, center.stopCommand, center.togglePlayPauseCommand] {
            command.removeTarget(nil)
            command.isEnabled = false
        }
    }
}
#endif
