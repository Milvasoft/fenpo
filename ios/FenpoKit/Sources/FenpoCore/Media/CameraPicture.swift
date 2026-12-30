/// Which picture size the camera sends: 4K when it is asked for and the camera, the encoder and the heat
/// allow it, 1080 otherwise (protocol/README.md, "Camera").
public struct CameraPicture: Equatable, Sendable {
    /// Why the picture is not 4K although someone asked for it.
    public enum Obstacle: Equatable, Sendable {
        /// This camera has no 4K.
        case camera

        /// The encoder could not do it on this iPhone.
        case encoder

        /// The iPhone is too hot.
        case heat
    }

    /// Lines of a 4K picture.
    public static let ultraHD = 2160
    /// Lines of the usual picture.
    public static let fullHD = 1080
    /// Lines of the small picture an older PC can ask for.
    public static let small = 720

    /// Most lines the camera in use can send; the front and the back one can differ.
    public var cameraLimit = CameraPicture.fullHD

    /// The iPhone is hot now. Ends a 4K picture; it does not come back by itself, or it would come and go.
    public var isHot = false {
        didSet {
            if isHot, wanted == Self.ultraHD {
                giveUp(.heat)
            }
        }
    }

    /// Why the last wish for 4K was not met.
    public private(set) var obstacle: Obstacle?

    private var wanted = CameraPicture.fullHD
    private var hasEncoderFailed = false

    /// Creates a choice for the usual picture.
    public init() {
    }

    /// Lines to send now.
    public var height: Int {
        min(wanted, limit)
    }

    /// Pixels in a line, for 16:9.
    public var width: Int {
        height * 16 / 9
    }

    /// Most lines this iPhone can send with this camera, for the PC and the camera screen.
    public var limit: Int {
        hasEncoderFailed ? min(cameraLimit, Self.fullHD) : cameraLimit
    }

    /// What to tell the PC and the user: `nil` when the picture is as asked for.
    public var problem: Obstacle? {
        wanted > height ? .camera : obstacle
    }

    /// What the PC asked for when it started the camera.
    /// - Parameters:
    ///   - lines: `CameraSettings.picture_height`; 0 when it does not say.
    ///   - width: Width of the video it asked for; 0 when it does not say.
    public mutating func start(lines: UInt32, width: UInt32) {
        if lines > 0 {
            ask(for: Int(lines))
        } else if width >= 3840 {
            ask(for: Self.ultraHD)
        } else {
            ask(for: width == 0 || width >= 1920 ? Self.fullHD : Self.small)
        }
    }

    /// The user chose a size, here or on the PC.
    /// - Parameter lines: 1080 or 2160.
    public mutating func ask(for lines: Int) {
        obstacle = nil
        guard lines >= Self.ultraHD else {
            wanted = lines >= Self.fullHD ? Self.fullHD : Self.small
            return
        }
        wanted = Self.ultraHD
        if isHot {
            giveUp(.heat)
        } else if hasEncoderFailed {
            giveUp(.encoder)
        }
    }

    /// The encoder does not take 4K here.
    public mutating func encoderFailed() {
        hasEncoderFailed = true
        if wanted == Self.ultraHD {
            giveUp(.encoder)
        }
    }

    private mutating func giveUp(_ reason: Obstacle) {
        wanted = Self.fullHD
        obstacle = reason
    }
}

/// The camera's bitrate: goes down when the connection falls behind or the iPhone is hot, and comes back slowly.
public struct CameraRate: Equatable, Sendable {
    /// How often `look` is meant to be called.
    public static let lookEvery: Duration = .seconds(2)

    /// So many frames left out between two looks mean that the connection is behind; single ones do not.
    private static let tooMany = 4
    /// So many good looks in a row before it goes up again.
    private static let patience = 5

    /// The bitrate to aim at when all is well.
    public let target: Int

    /// The bitrate now, in kbps.
    public private(set) var kbps: Int

    private let floor: Int
    private var isHot = false
    private var lastDropped = 0
    private var goodLooks = 0

    /// Creates the rate for a picture.
    /// - Parameters:
    ///   - height: Lines of the picture.
    ///   - asked: What the PC asked for in kbps, for the size it asked for; 0 when it did not say.
    ///   - askedHeight: Lines of the picture it asked that for.
    public init(height: Int, asked: Int = 0, askedHeight: Int = 0) {
        let usual: Int
        let most: Int
        let least: Int
        switch height {
        case CameraPicture.ultraHD...:
            (usual, most, least) = (25_000, 25_000, 10_000)
        case CameraPicture.fullHD...:
            (usual, most, least) = (6_000, 8_000, 1_500)
        default:
            (usual, most, least) = (3_500, 8_000, 1_000)
        }
        // A number for another size says nothing about this one.
        let target = asked > 0 && askedHeight == height ? min(asked, most) : usual
        self.target = target
        floor = min(target, least)
        kbps = target
    }

    private var ceiling: Int {
        isHot ? max(floor, target / 2) : target
    }

    /// The iPhone got hot or cooled down: a hot one sends half, so that it can keep going.
    public mutating func setHot(_ isHot: Bool) {
        self.isHot = isHot
        kbps = isHot ? min(kbps, ceiling) : ceiling
    }

    /// Looks how the connection keeps up.
    /// - Parameter dropped: Frames left out so far on this connection.
    /// - Returns: Whether `kbps` changed.
    public mutating func look(dropped: Int) -> Bool {
        // A new connection counts from zero again.
        let missed = dropped >= lastDropped ? dropped - lastDropped : dropped
        lastDropped = dropped
        let before = kbps
        if missed >= Self.tooMany {
            goodLooks = 0
            kbps = max(floor, kbps * 3 / 4)
        } else {
            goodLooks += 1
            if goodLooks >= Self.patience {
                goodLooks = 0
                kbps = min(ceiling, kbps * 5 / 4)
            }
        }
        return kbps != before
    }
}
