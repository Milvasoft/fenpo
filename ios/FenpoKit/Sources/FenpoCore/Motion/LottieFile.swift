import Foundation

/// The parts of the Lottie format the logo animation uses, under the format's own short names.
struct LottieFile: Decodable {
    let w: Double
    let fr: Double
    let ip: Double
    let op: Double
    let layers: [Layer]

    struct Layer: Decodable {
        let ty: Int
        let ip: Double
        let parent: Int?
        let ks: Transform
        let shapes: [Group]
    }

    struct Transform: Decodable {
        struct Position: Decodable {
            let k: [Double]
        }

        let p: Position
        let r: Property<Scalar>
    }

    struct Group: Decodable {
        let it: [Item]
    }

    enum Item: Decodable {
        case outline(Property<Outline>)
        case fill([Double])
        case transform
        case other

        private struct Color: Decodable {
            let k: [Double]
        }

        private enum CodingKeys: String, CodingKey {
            case ty, ks, c
        }

        init(from decoder: Decoder) throws {
            let container = try decoder.container(keyedBy: CodingKeys.self)
            switch try container.decode(String.self, forKey: .ty) {
            case "sh": self = .outline(try container.decode(Property<Outline>.self, forKey: .ks))
            case "fl": self = .fill(try container.decode(Color.self, forKey: .c).k)
            case "tr": self = .transform
            default: self = .other
            }
        }
    }

    struct Outline: Decodable {
        let v: [[Double]]
        let i: [[Double]]
        let o: [[Double]]

        /// Per corner: vertex, incoming tangent, outgoing tangent.
        var numbers: [Double] {
            v.indices.flatMap { v[$0] + i[$0] + o[$0] }
        }
    }

    /// A number, or a list with one number in it.
    struct Scalar: Decodable {
        let value: Double

        init(from decoder: Decoder) throws {
            let container = try decoder.singleValueContainer()
            if let list = try? container.decode([Double].self), let first = list.first {
                value = first
            } else {
                value = try container.decode(Double.self)
            }
        }
    }

    struct Easing: Decodable {
        let x: Double
        let y: Double

        private enum CodingKeys: String, CodingKey {
            case x, y
        }

        init(x: Double, y: Double) {
            self.x = x
            self.y = y
        }

        init(from decoder: Decoder) throws {
            let container = try decoder.container(keyedBy: CodingKeys.self)
            x = try container.decode(Scalar.self, forKey: .x).value
            y = try container.decode(Scalar.self, forKey: .y).value
        }
    }

    struct Keyframe<Value: Decodable>: Decodable {
        let t: Double
        let s: [Value]
        let o: Easing?
        let i: Easing?
    }

    enum Property<Value: Decodable>: Decodable {
        case still(Value)
        case moving([Keyframe<Value>])

        private enum CodingKeys: String, CodingKey {
            case a, k
        }

        init(from decoder: Decoder) throws {
            let container = try decoder.container(keyedBy: CodingKeys.self)
            if try container.decode(Int.self, forKey: .a) == 0 {
                self = .still(try container.decode(Value.self, forKey: .k))
            } else {
                self = .moving(try container.decode([Keyframe<Value>].self, forKey: .k))
            }
        }
    }
}
