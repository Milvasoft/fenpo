#if os(iOS)
import AVFoundation
import FenpoCore
import Foundation
import Synchronization

/// What the microphone heard and nobody took yet; shared by the audio thread and the sender.
final class MicIntake: Sendable {
    /// More than this is not kept: the sender stood still.
    private static let limit = 48_000

    private let heard: Mutex<[Float]>

    init() {
        var room: [Float] = []
        room.reserveCapacity(Self.limit)
        heard = Mutex(room)
    }

    /// Adds sound; called on the audio thread.
    func add(_ list: UnsafePointer<AudioBufferList>, frames: Int) {
        let buffers = UnsafeMutableAudioBufferListPointer(UnsafeMutablePointer(mutating: list))
        // One channel is enough: a voice, and the PC takes one.
        guard let first = buffers.first, let data = first.mData else {
            return
        }
        let count = min(frames, Int(first.mDataByteSize) / MemoryLayout<Float>.size)
        let samples = UnsafeBufferPointer(start: data.assumingMemoryBound(to: Float.self), count: count)
        heard.withLock { heard in
            guard heard.count + count <= Self.limit else {
                return
            }
            heard.append(contentsOf: samples)
        }
    }

    /// Takes everything.
    func take() -> [Float] {
        heard.withLock { heard in
            // A real copy: a shared one would make the room new under the lock.
            let taken = heard.map(\.self)
            heard.removeAll(keepingCapacity: true)
            return taken
        }
    }
}

/// The iPhone's microphone while the PC hears it.
@MainActor
final class Microphone {
    /// Why it did not start.
    enum Failure: Error {
        case noMicrophone
    }

    /// The engine, whose changes of route the owner watches.
    let engine = AVAudioEngine()

    /// Where the sound comes out.
    let intake = MicIntake()

    /// Samples a second it gives.
    let rate: Double

    /// Starts to listen. The session has to be on already.
    /// - Parameter isRaw: Without the echo cancelling and noise suppression of a call, for music.
    init(isRaw: Bool) throws {
        let input = engine.inputNode
        if !isRaw {
            try input.setVoiceProcessingEnabled(true)
            // The PC's sound stays as loud as it was.
            input.voiceProcessingOtherAudioDuckingConfiguration = AVAudioVoiceProcessingOtherAudioDuckingConfiguration(enableAdvancedDucking: false, duckingLevel: .min)
        }
        let format = input.outputFormat(forBus: 0)
        guard format.sampleRate > 0, format.channelCount > 0, format.commonFormat == .pcmFormatFloat32, !format.isInterleaved else {
            throw Failure.noMicrophone
        }
        rate = format.sampleRate
        let sink = Self.makeSink(intake)
        engine.attach(sink)
        engine.connect(input, to: sink, format: format)
        engine.prepare()
        try engine.start()
    }

    /// Stops listening.
    func stop() {
        engine.stop()
    }

    /// Made outside the main actor: the block runs on the audio thread.
    private nonisolated static func makeSink(_ intake: MicIntake) -> AVAudioSinkNode {
        AVAudioSinkNode { _, frameCount, list in
            intake.add(list, frames: Int(frameCount))
            return noErr
        }
    }
}
#endif
