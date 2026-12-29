import Foundation

/// Takes everything personal out of log lines before they leave the phone: names, addresses, links,
/// file paths, phone numbers and anything long enough to be an id, a key or a token.
///
/// The same value gets the same number everywhere ("<address 2>"), so a report still shows whether
/// two lines are about the same PC.
public struct LogRedactor {
    private let rules: [(kind: String, expression: NSRegularExpression)]
    private var numbers: [String: [String: Int]] = [:]

    /// Marks a name in a log line, so that every report leaves it out: also one of a PC that is not
    /// paired any more.
    /// - Parameter name: Name of a PC or a network service.
    public static func mark(_ name: String?) -> String {
        "«\((name ?? "").replacingOccurrences(of: "»", with: ""))»"
    }

    /// Creates a redactor.
    /// - Parameter names: Names that must not appear, such as the PC's and the phone's.
    public init(names: [String]) {
        var rules: [(String, String)] = [
            ("name", "«[^»]*»"),
            // What a system error says in words can name a file or a device.
            ("details", #"(?<=Code=-?\d{1,10} )".*""#),
            ("details", #"UserInfo=.*"#),
            ("details", "“[^”]*”"),
            ("link", #"\b(?!file:)[a-z][a-z0-9+.-]*://\S+"#),
            ("file", #"(file://\S+|(?<![\w/])/(private|var|Users|System|Library|Applications)/.*)"#),
            ("e-mail", #"[\w.+-]+@[\w-]+(\.[\w-]+)+"#),
        ]
        // A long name first: it may contain a short one.
        for name in names.map({ $0.trimmingCharacters(in: .whitespacesAndNewlines) }).filter({ !$0.isEmpty }).sorted(by: { $0.count > $1.count }) {
            rules.append(("name", #"(?<!\w)"# + NSRegularExpression.escapedPattern(for: name) + #"(?!\w)"#))
        }
        rules += [
            ("id", #"\b[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}\b"#),
            ("hardware address", #"\b[0-9a-f]{2}([:-][0-9a-f]{2}){5}\b"#),
            ("address", #"(?<![\w.])\d{1,3}(\.\d{1,3}){3}(?![\w.]*\d)"#),
            ("address", #"(?<![\w:])([0-9a-f]{0,4}:){2,7}[0-9a-f]{0,4}(%\w+)?(?![\w:])"#),
            ("key", #"\b[0-9a-f]{16,}\b"#),
            ("key", #"(?<![\w+/-])(?=[\w+/-]*\d)[\w+/-]{24,}={0,2}"#),
            ("number", #"(?<![\w.])\+?\(?\d([ ()-]{0,2}\d){8,}(?!\w)"#),
        ]
        self.rules = rules.compactMap { kind, pattern in
            (try? NSRegularExpression(pattern: pattern, options: [.caseInsensitive])).map { (kind, $0) }
        }
    }

    /// Redacts a line of `LogFile`. Its time and area stay as they are.
    /// - Parameter line: One line.
    public mutating func redact(line: String) -> String {
        guard let end = line.range(of: "] ") else {
            return redact(line)
        }
        return line[..<end.upperBound] + redact(String(line[end.upperBound...]))
    }

    /// Redacts text.
    /// - Parameter text: Any text.
    public mutating func redact(_ text: String) -> String {
        var text = text
        for (kind, expression) in rules {
            let matches = expression.matches(in: text, range: NSRange(text.startIndex..., in: text))
            guard !matches.isEmpty else {
                continue
            }
            var result = ""
            var position = text.startIndex
            for match in matches {
                guard let range = Range(match.range, in: text), !range.isEmpty else {
                    continue
                }
                result += text[position..<range.lowerBound]
                result += placeholder(for: String(text[range]), kind: kind)
                position = range.upperBound
            }
            text = result + text[position...]
        }
        return text
    }

    private mutating func placeholder(for value: String, kind: String) -> String {
        if kind == "details" || kind == "file" {
            return "<\(kind)>"
        }
        let key = value.lowercased().trimmingCharacters(in: CharacterSet(charactersIn: "«»"))
        let number = numbers[kind]?[key] ?? (numbers[kind]?.count ?? 0) + 1
        numbers[kind, default: [:]][key] = number
        return "<\(kind) \(number)>"
    }
}
