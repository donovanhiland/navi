import Foundation
import Testing
@testable import NaviCore

struct UsageLogTests {
    static let fixture = URL(filePath: #filePath)
        .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
        .deletingLastPathComponent().deletingLastPathComponent()
        .appending(path: "shared-fixtures/telemetry/report.json")

    let identity = UsageIdentity(platform: "mac", channel: "release", version: "0.2.12", os: "26.1")

    @Test func reportMatchesTheSharedFixture() throws {
        var log = UsageLog(installID: UUID(uuidString: "6F1C2B9A-3D4E-4F50-8A61-7B8C9D0E1F23")!)
        log.record("launch", on: "2026-12-14")
        for _ in 0..<4 { log.record("screenshot", on: "2026-12-14") }
        for _ in 0..<12 { log.record("clip", on: "2026-12-14") }
        for _ in 0..<2 { log.record("launch", on: "2026-12-15") }
        for _ in 0..<7 { log.record("dictation", on: "2026-12-15") }
        let expected = try JSONDecoder().decode(UsageReport.self, from: Data(contentsOf: Self.fixture))
        #expect(log.report(identity) == expected)
        let roundTrip = try JSONDecoder().decode(UsageReport.self, from: JSONEncoder().encode(log.report(identity)))
        #expect(roundTrip == expected)
    }

    @Test func recordingMarksTheLogDirty() {
        var log = UsageLog()
        #expect(!log.dirty)
        log.record("clip", on: "2026-12-15")
        #expect(log.dirty)
        #expect(log.days["2026-12-15"]?["clip"] == 1)
    }

    @Test func reportSendsOnlyTheLastSevenDaysOldestFirst() {
        var log = UsageLog()
        for day in 1...10 { log.record("launch", on: String(format: "2026-12-%02d", day)) }
        let days = log.report(identity).days.map(\.day)
        #expect(days == (4...10).map { String(format: "2026-12-%02d", $0) })
    }

    @Test func pruneDropsOldDays() {
        var log = UsageLog()
        log.record("launch", on: "2026-09-01")
        log.record("launch", on: "2026-12-01")
        log.prune(keepingFrom: "2026-10-16")
        #expect(Array(log.days.keys) == ["2026-12-01"])
    }

    @Test func countsStopAtTheServerLimit() {
        var log = UsageLog(days: ["2026-12-15": ["clip": UsageLog.maxCount]])
        log.record("clip", on: "2026-12-15")
        #expect(log.days["2026-12-15"]?["clip"] == UsageLog.maxCount)
    }

    @Test func everyCaptureKindHasAnEvent() {
        let names = CaptureKind.allCases.map(UsageEvent.name(for:))
        #expect(Set(names).count == CaptureKind.allCases.count)
        #expect(UsageEvent.name(for: .text) == "clip")
        #expect(UsageEvent.name(for: .screenshot) == "screenshot")
    }

    @Test func dayStringUsesTheCalendarsDay() throws {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = try #require(TimeZone(identifier: "America/Denver"))
        let lateEvening = Date(timeIntervalSince1970: 1_797_390_000)
        #expect(UsageDay.string(for: lateEvening, calendar: calendar) == "2026-12-15")
        #expect(UsageDay.earliestKept(before: lateEvening, calendar: calendar) == "2026-10-16")
    }
}

struct UsageSummaryTests {
    private func summary(_ json: String) throws -> UsageSummary {
        try JSONDecoder().decode(UsageSummary.self, from: Data(json.utf8))
    }

    @Test func showsTotalsMostUsedFirst() throws {
        let usage = try summary("""
            {"generatedAt":"2026-12-15T18:00:00.000Z","activeWeek":1,"activeMonth":2,
             "counts":{"screenshot":5,"launch":9,"dictation":5,"clip":2,"recording":0},"people":[]}
            """)
        #expect(usage.headline == "1 person this week · 2 this month")
        #expect(usage.features.map(\.title) == ["Opens", "Dictations", "Screenshots", "Clips"])
        #expect(usage.features.map(\.count) == [9, 5, 5, 2])
    }

    @Test func aServerWithoutTotalsShowsNoFeatures() throws {
        let usage = try summary(#"{"activeWeek":2,"activeMonth":3,"people":[]}"#)
        #expect(usage.headline == "2 people this week · 3 this month")
        #expect(usage.features.isEmpty)
    }
}

@MainActor
struct TelemetryTests {
    @Test func inboxAddsAreCountedAndSharingOffStopsCounting() throws {
        let directory = FileManager.default.temporaryDirectory.appending(path: "NaviUsage-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: directory) }
        let defaults = try #require(UserDefaults(suiteName: "NaviUsageTests-\(UUID().uuidString)"))
        let telemetry = Telemetry(directory: directory, defaults: defaults)
        let inbox = Inbox(directory: directory)
        defer { inbox.flush() }
        inbox.onAdd = { [weak telemetry] kind in telemetry?.record(UsageEvent.name(for: kind)) }
        inbox.add(text: "one")
        inbox.add(text: "one")
        inbox.add(text: "said", kind: .dictation)
        telemetry.flush()
        let saved = try JSONDecoder().decode(
            UsageLog.self, from: Data(contentsOf: directory.appending(path: "telemetry.json"))
        )
        let today = UsageDay.string(for: .now)
        #expect(saved.days[today] == ["clip": 2, "dictation": 1])
        #expect(telemetry.isSharing)
        defaults.set(false, forKey: "usage.share")
        telemetry.record("clip")
        telemetry.flush()
        let after = try JSONDecoder().decode(
            UsageLog.self, from: Data(contentsOf: directory.appending(path: "telemetry.json"))
        )
        #expect(after.days[today]?["clip"] == 2)
    }

    @Test func aNameFromAnOlderNaviIsDeleted() throws {
        let directory = FileManager.default.temporaryDirectory.appending(path: "NaviUsage-\(UUID().uuidString)")
        let defaults = try #require(UserDefaults(suiteName: "NaviUsageTests-\(UUID().uuidString)"))
        defaults.set("Alex", forKey: "usage.name")
        _ = Telemetry(directory: directory, defaults: defaults)
        #expect(defaults.object(forKey: "usage.name") == nil)
    }

    @Test func theInstallIDSurvivesARelaunch() throws {
        let directory = FileManager.default.temporaryDirectory.appending(path: "NaviUsage-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: directory) }
        let defaults = try #require(UserDefaults(suiteName: "NaviUsageTests-\(UUID().uuidString)"))
        let first = Telemetry(directory: directory, defaults: defaults)
        first.record("launch")
        first.flush()
        #expect(Telemetry(directory: directory, defaults: defaults).installID == first.installID)
    }
}
