import Foundation

/// The report a user can send when something does not work: versions, states and the last log lines,
/// without names, addresses, keys, file names or anything they sent.
public struct DiagnosticReport: Sendable {
    /// A titled list of facts.
    public struct Section: Equatable, Sendable {
        /// Heading.
        public let title: String

        /// What is known, in order.
        public let facts: [Fact]

        /// Creates a section.
        public init(title: String, facts: [Fact]) {
            self.title = title
            self.facts = facts
        }
    }

    /// One line of a section.
    public struct Fact: Equatable, Sendable {
        /// What it is about.
        public let name: String

        /// Its value; never something personal.
        public let value: String

        /// Creates a fact.
        public init(_ name: String, _ value: String) {
            self.name = name
            self.value = value
        }
    }

    /// The states and versions.
    public let sections: [Section]

    /// Names to take out of the log: the PC's, the phone's.
    public let names: [String]

    /// Creates a report.
    public init(sections: [Section], names: [String]) {
        self.sections = sections
        self.names = names
    }

    /// Writes the report. It is in English for whoever reads it, like the log.
    /// - Parameters:
    ///   - log: The log file's text.
    ///   - lineLimit: How many of the last log lines to take.
    ///   - date: When it is made.
    public func text(log: String, lineLimit: Int = 1500, date: Date = Date()) -> String {
        var redactor = LogRedactor(names: names)
        var lines = ["Fenpo report · \(date.formatted(.iso8601))"]
        for section in sections {
            lines += ["", section.title]
            lines += section.facts.map { "  \($0.name): \(redactor.redact($0.value))" }
        }
        lines += ["", "Log"]
        lines += log.split(separator: "\n").suffix(lineLimit).map { redactor.redact(line: String($0)) }
        return lines.joined(separator: "\n") + "\n"
    }
}
