#if os(iOS)
import AVFoundation
import FenpoCore
import Foundation
import Synchronization

/// The sound buffer shared by the network and the audio thread.
final class SoundSink: Sendable {
    private let buffer = Mutex(SoundBuffer())

    /// Adds sound from the PC.
    func push(_ data: Data) {
        let bytes = [UInt8](data)
        buffer.withLock { $0.push(bytes) }
    }

    /// Fills the speaker's buffers; what is missing becomes silence.
    func fill(_ list: UnsafeMutablePointer<AudioBufferList>, frames: Int) {
        let channels = UnsafeMutableAudioBufferListPointer(list)
        for channel in channels {
            if let data = channel.mData {
                memset(data, 0, Int(channel.mDataByteSize))
            }
        }
        guard channels.count == 2,
              let left = channels[0].mData?.assumingMemoryBound(to: Float.self),
              let right = channels[1].mData?.assumingMemoryBound(to: Float.self),
              min(channels[0].mDataByteSize, channels[1].mDataByteSize) >= UInt32(frames * MemoryLayout<Float>.size) else {
            return
        }
        buffer.withLock { buffer in
            _ = buffer.read(frames) { place, leftSample, rightSample in
                left[place] = leftSample
                right[place] = rightSample
            }
        }
    }
}

/// Plays what a `SoundSink` holds, also while the iPhone is locked and when it is on silent.
@MainActor
final class SoundPlayer {
    /// Where the sound goes in.
    let sink = SoundSink()

    /// The engine, whose changes of route the owner watches.
    let engine = AVAudioEngine()

    /// Why the speaker did not start.
    enum Failure: Error {
        case format
    }

    /// Takes the speaker and starts; other apps' sound stops.
    init() throws {
        let session = AVAudioSession.sharedInstance()
        try session.setCategory(.playback, mode: .default)
        try session.setActive(true)
        guard let format = AVAudioFormat(standardFormatWithSampleRate: Double(SoundBuffer.sampleRate), channels: 2) else {
            throw Failure.format
        }
        let source = Self.makeSource(format: format, sink: sink)
        engine.attach(source)
        engine.connect(source, to: engine.mainMixerNode, format: format)
        engine.prepare()
        try engine.start()
    }

    /// Starts again after the way out changed, for example to headphones; iOS stops the engine then.
    func restartIfStopped() throws {
        guard !engine.isRunning else {
            return
        }
        try engine.start()
    }

    /// Stops.
    /// - Parameter keepsSession: Something else of Fenpo still plays, for example the ring.
    func stop(keepsSession: Bool) {
        engine.stop()
        if !keepsSession {
            try? AVAudioSession.sharedInstance().setActive(false, options: .notifyOthersOnDeactivation)
        }
    }

    /// Made outside the main actor: the block runs on the audio thread.
    private nonisolated static func makeSource(format: AVAudioFormat, sink: SoundSink) -> AVAudioSourceNode {
        AVAudioSourceNode(format: format) { _, _, frameCount, bufferList in
            sink.fill(bufferList, frames: Int(frameCount))
            return noErr
        }
    }
}
#endif
