import FenpoProtocol
import Foundation

/// Ctrl, Alt and Shift tapped on the iPhone: they stay down for the next key and are let go after it.
public struct HeldKeys: Equatable, Sendable {
    /// Ctrl is down.
    public var ctrl = false

    /// Alt is down.
    public var alt = false

    /// Shift is down.
    public var shift = false

    /// Creates it with nothing held.
    public init(ctrl: Bool = false, alt: Bool = false, shift: Bool = false) {
        self.ctrl = ctrl
        self.alt = alt
        self.shift = shift
    }

    /// An input together with the held keys, which are let go. Only keys take them.
    /// - Parameter input: What goes to the PC.
    public mutating func release(with input: Fenpo_V1_PcInput) -> Fenpo_V1_PcInput {
        var input = input
        if case .key(var key) = input.action {
            key.ctrl = key.ctrl || ctrl
            key.alt = key.alt || alt
            key.shift = key.shift || shift
            input.key = key
        }
        self = HeldKeys()
        return input
    }

    /// Takes typed text: a letter or digit with Ctrl or Alt is a key, and Shift alone makes capitals.
    /// - Parameter text: Characters added to the field.
    /// - Returns: What goes to the PC, and whether it was a key, which stays out of the field.
    public mutating func type(_ text: String) -> (input: Fenpo_V1_PcInput, isKey: Bool) {
        defer {
            self = HeldKeys()
        }
        // Windows names the keys of letters and digits after them.
        if ctrl || alt, text.count == 1, let ascii = text.uppercased().utf8.first, text.utf8.count == 1, (48...57).contains(ascii) || (65...90).contains(ascii) {
            return (.key(windows: UInt32(ascii), ctrl: ctrl, alt: alt, shift: shift), true)
        }
        // Text, not the key: where a letter lies differs between keyboards.
        return (.text(shift ? text.localizedUppercase : text), false)
    }
}

/// Combinations people use on a PC, as one touch each.
public enum PcShortcut: String, CaseIterable, Sendable {
    case copy
    case paste
    case cut
    case undo
    case selectAll
    case switchWindow
    case closeWindow
    case desktop
    case taskManager
    case middleClick

    /// What goes to the PC.
    public var input: Fenpo_V1_PcInput {
        switch self {
        case .copy: .key(windows: 0x43, ctrl: true)
        case .paste: .key(windows: 0x56, ctrl: true)
        case .cut: .key(windows: 0x58, ctrl: true)
        case .undo: .key(windows: 0x5A, ctrl: true)
        case .selectAll: .key(windows: 0x41, ctrl: true)
        case .switchWindow: .key(windows: 0x09, alt: true)
        case .closeWindow: .key(windows: 0x73, alt: true)
        case .desktop: .key(windows: 0x44, win: true)
        case .taskManager: .key(windows: 0x1B, ctrl: true, shift: true)
        case .middleClick: .click(.middle)
        }
    }
}

extension Fenpo_V1_PcInput {
    /// A key by Windows' own code, pressed and released together with others.
    public static func key(windows code: UInt32, ctrl: Bool = false, alt: Bool = false, shift: Bool = false, win: Bool = false) -> Self {
        var key = Fenpo_V1_PcKey()
        key.virtualKey = code
        key.ctrl = ctrl
        key.alt = alt
        key.shift = shift
        key.win = win
        key.phase = .tap
        var input = Self()
        input.key = key
        return input
    }

    /// F1 to F12.
    /// - Parameter number: 1...12.
    public static func function(_ number: Int) -> Self {
        .key(windows: UInt32(0x6F + min(max(number, 1), 12)))
    }
}
