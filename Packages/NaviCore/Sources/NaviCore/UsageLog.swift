import Foundation

public enum UsageEvent {
    public static let launch = "launch"

    public static func name(for kind: CaptureKind) -> String {
        switch kind {
        case .text: "clip"
        case .image: "image"
        case .file: "file"
        case .screenshot: "screenshot"
        case .recording: "recording"
        case .dictation: "dictation"
        }
    }

    public static func title(_ event: String) -> String {
        switch event {
        case launch: "Opens"
        case "clip": "Clips"
        case "image": "Images"
        case "file": "Files"
        case "screenshot": "Screenshots"
        case "recording": "Recordings"
        case "dictation": "Dictations"
        default: event.prefix(1).uppercased() + event.dropFirst()
        }
    }
}

public struct UsageIdentity: Equatable, Sendable {
    public var platform: String
    public var channel: String
    public var version: String
    public var os: String

    public init(platform: String, channel: String, version: String, os: String) {
        self.platform = platform
        self.channel = channel
        self.version = version
        self.os = os
    }
}

public struct UsageReport: Codable, Equatable, Sendable {
    public struct Day: Codable, Equatable, Sendable {
        public var day: String
        public var counts: [String: Int]

        public init(day: String, counts: [String: Int]) {
            self.day = day
            self.counts = counts
        }
    }

    public var install: String
    public var platform: String
    public var channel: String
    public var version: String
    public var os: String
    public var days: [Day]
}

public struct UsageLog: Codable, Equatable, Sendable {
    public static let keptDays = 60
    public static let sentDays = 7
    public static let maxCount = 100_000

    public var installID: UUID
    public var days: [String: [String: Int]]
    public var dirty: Bool

    public init(installID: UUID = UUID(), days: [String: [String: Int]] = [:], dirty: Bool = false) {
        self.installID = installID
        self.days = days
        self.dirty = dirty
    }

    public mutating func record(_ event: String, on day: String) {
        let count = days[day, default: [:]][event, default: 0]
        days[day, default: [:]][event] = min(count + 1, Self.maxCount)
        dirty = true
    }

    public mutating func prune(keepingFrom earliest: String) {
        days = days.filter { $0.key >= earliest }
    }

    public func report(_ identity: UsageIdentity) -> UsageReport {
        let recent = days.filter { !$0.value.isEmpty }.keys.sorted().suffix(Self.sentDays)
        return UsageReport(
            install: installID.uuidString,
            platform: identity.platform,
            channel: identity.channel,
            version: identity.version,
            os: identity.os,
            days: recent.map { UsageReport.Day(day: $0, counts: days[$0] ?? [:]) }
        )
    }
}

public enum UsageDay {
    public static func string(for date: Date, calendar: Calendar = .current) -> String {
        let parts = calendar.dateComponents([.year, .month, .day], from: date)
        return String(format: "%04d-%02d-%02d", parts.year ?? 0, parts.month ?? 0, parts.day ?? 0)
    }

    public static func earliestKept(before date: Date, calendar: Calendar = .current) -> String {
        let earliest = calendar.date(byAdding: .day, value: -UsageLog.keptDays, to: date) ?? date
        return string(for: earliest, calendar: calendar)
    }
}

public struct UsageSummary: Decodable, Equatable, Sendable {
    public struct Feature: Equatable, Sendable, Identifiable {
        public var event: String
        public var count: Int

        public var id: String { event }
        public var title: String { UsageEvent.title(event) }
    }

    public var activeWeek: Int
    public var activeMonth: Int
    public var counts: [String: Int]?

    public var headline: String {
        let week = activeWeek == 1 ? "1 person this week" : "\(activeWeek) people this week"
        return "\(week) · \(activeMonth) this month"
    }

    public var features: [Feature] {
        (counts ?? [:])
            .filter { $0.value > 0 }
            .sorted { $0.value == $1.value ? $0.key < $1.key : $0.value > $1.value }
            .map { Feature(event: $0.key, count: $0.value) }
    }
}
