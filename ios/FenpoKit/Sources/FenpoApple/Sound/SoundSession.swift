#if os(iOS)
import AVFoundation

/// iOS gives an app one audio session. The PC's sound, the ring and the microphone share it here, so
/// that none of them takes it away from another.
@MainActor
enum SoundSession {
    /// What needs it.
    enum Use: Hashable {
        case pcSound
        case ring
        case microphone
    }

    private static var uses: Set<Use> = []

    /// Sets the session up for this as well and turns it on; other apps' sound stops.
    /// - Parameter use: What begins.
    static func take(_ use: Use) throws {
        uses.insert(use)
        do {
            try setUp()
            try AVAudioSession.sharedInstance().setActive(true)
        } catch {
            give(use)
            throw error
        }
    }

    /// This one ended; without another one other apps may play again.
    /// - Parameter use: What ended.
    static func give(_ use: Use) {
        guard uses.remove(use) != nil else {
            return
        }
        if uses.isEmpty {
            try? AVAudioSession.sharedInstance().setActive(false, options: .notifyOthersOnDeactivation)
        } else {
            try? setUp()
        }
    }

    private static func setUp() throws {
        let session = AVAudioSession.sharedInstance()
        guard uses.contains(.microphone) else {
            try session.setCategory(.playback, mode: .default)
            return
        }
        // Headphones only play: with their microphone (the hands-free profile) the PC's sound on them
        // would be as thin as a call. The iPhone's own microphone, or one on its plug, hears better.
        try session.setCategory(.playAndRecord, mode: .default, options: [.defaultToSpeaker, .allowBluetoothA2DP])
        try? session.setPreferredSampleRate(48_000)
        try? session.setPreferredIOBufferDuration(0.01)
        // Without this iOS keeps the iPhone from shaking for the game controller while it listens.
        try? session.setAllowHapticsAndSystemSoundsDuringRecording(true)
    }
}
#endif
