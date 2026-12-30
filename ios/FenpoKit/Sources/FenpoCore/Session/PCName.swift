import Foundation

/// The name a PC gives itself in its `Hello`.
public enum PCName {
    /// Longest name kept.
    public static let maxLength = 64

    /// The name as Fenpo shows and stores it.
    /// - Parameter name: Name from the PC.
    /// - Returns: `nil` when there is nothing to show; the known name stays then.
    public static func usable(_ name: String?) -> String? {
        guard let name else {
            return nil
        }
        let line = name.components(separatedBy: .newlines).joined(separator: " ").trimmingCharacters(in: .whitespaces)
        return line.isEmpty ? nil : String(line.prefix(maxLength))
    }
}
