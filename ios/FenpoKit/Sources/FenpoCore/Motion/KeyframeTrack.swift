import Foundation

/// A list of numbers that changes over time: keyframes with a cubic easing curve between each pair.
struct KeyframeTrack: Sendable {
    private struct Keyframe: Sendable {
        let time: Double
        let values: [Double]
        let start: LottieFile.Easing
        let end: LottieFile.Easing
    }

    private let keyframes: [Keyframe]

    init<Value>(_ property: LottieFile.Property<Value>, numbers: (Value) -> [Double]) {
        let linear = (LottieFile.Easing(x: 0, y: 0), LottieFile.Easing(x: 1, y: 1))
        switch property {
        case .still(let value):
            keyframes = [Keyframe(time: 0, values: numbers(value), start: linear.0, end: linear.1)]
        case .moving(let list):
            // The last keyframe has no easing: nothing follows it.
            keyframes = list.map {
                Keyframe(time: $0.t, values: numbers($0.s[0]), start: $0.o ?? linear.0, end: $0.i ?? linear.1)
            }
        }
    }

    func values(at frame: Double) -> [Double] {
        guard let index = keyframes.lastIndex(where: { $0.time <= frame }) else {
            return keyframes[0].values
        }
        let from = keyframes[index]
        guard index + 1 < keyframes.count else {
            return from.values
        }
        let to = keyframes[index + 1]
        let progress = Self.ease((frame - from.time) / (to.time - from.time), from.start, from.end)
        return zip(from.values, to.values).map { $0 + ($1 - $0) * progress }
    }

    /// The curve gives time on x and progress on y: find the point with this time by halving.
    private static func ease(_ time: Double, _ start: LottieFile.Easing, _ end: LottieFile.Easing) -> Double {
        var low = 0.0
        var high = 1.0
        for _ in 0 ..< 24 {
            let middle = (low + high) / 2
            if curve(middle, start.x, end.x) < time {
                low = middle
            } else {
                high = middle
            }
        }
        return curve((low + high) / 2, start.y, end.y)
    }

    private static func curve(_ t: Double, _ first: Double, _ second: Double) -> Double {
        let rest = 1 - t
        return 3 * rest * rest * t * first + 3 * rest * t * t * second + t * t * t
    }
}
