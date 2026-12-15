import Foundation
import Testing
@testable import NaviCore

struct UsageLogTests {
    static let fixture = URL(filePath: #filePath)
        .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
        .deletingLastPathComponent().deletingLastPathComponent()
        .appending(path: "shared-fixtures/telemetry/report.json")

    let alex = UsageIdentity(name: "Alex", platform: "mac", channel: "release", version: "0.2.12", os: "26.1")

    @Test func reportMatchesTheSharedFixture() throws {
        var log = UsageLog(installID: UUID(uuidString: "6F1C2B9A-3D4E-4F50-8A61-7B8C9D0E1F23")!)
        log.record("launch", on: "2026-12-14")
        for _ in 0..<4 { log.record("screenshot", on: "2026-12-14") }
        for _ in 0..<12 { log.record("clip", on: "2026-12-14") }
        for _ in 0..<2 { log.record("launch", on: "2026-12-15") }
        for _ in 0..<7 { log.record("dictation", on: "2026-12-15") }
        let expected = try JSONDecoder().decode(UsageReport.self, from: Data(contentsOf: Self.fixture))
        #expect(log.report(alex) == expected)
        let roundTrip = try JSONDecoder().decode(UsageReport.self, from: JSONEncoder().encode(log.report(alex)))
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
        let days = log.report(alex).days.map(\.day)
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

    @Test func namesAreTrimmedAndBlankNamesAreLeftOut() throws {
        #expect(UsageLog.cleanName("  Sam \n") == "Sam")
        #expect(UsageLog.cleanName("   ") == nil)
        #expect(UsageLog.cleanName(String(repeating: "x", count: 80))?.count == 60)
        var anonymous = alex
        anonymous.name = " "
        let json = try JSONEncoder().encode(UsageLog().report(anonymous))
        #expect(!String(decoding: json, as: UTF8.self).contains("name"))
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
    let json = """
        {"generatedAt":"2026-12-15T18:00:00.000Z","activeWeek":1,"activeMonth":2,"people":[
          {"name":"Alex","platform":"mac","channel":"release","version":"0.2.12","os":"26.1",
           "firstSeen":"2026-11-20T10:00:00.000Z","lastSeen":"2026-12-15T09:00:00.000Z","activeDays":2,
           "counts":{"screenshot":5,"launch":9,"dictation":5,"clip":2,"recording":1}},
          {"name":null,"platform":"windows","channel":"dev","version":"0.2.11","os":"10.0.26100",
           "firstSeen":"2026-11-01T10:00:00Z","lastSeen":"2026-12-01T09:00:00Z","activeDays":1,"counts":{"launch":3}}
        ]}
        """

    @Test func decodesTheServerSummary() throws {
        let summary = try JSONDecoder().decode(UsageSummary.self, from: Data(json.utf8))
        #expect(summary.headline == "1 person this week · 2 this month")
        #expect(summary.people[0].displayName == "Alex")
        #expect(summary.people[0].platformTitle == "Mac")
        #expect(summary.people[0].topFeatures == "Dictations 5 · Screenshots 5 · Clips 2")
        #expect(summary.people[1].displayName == "Anonymous")
        #expect(summary.people[1].platformTitle == "Windows (Dev)")
        #expect(summary.people[1].topFeatures == "Opened Navi 3×")
    }

    @Test func lastSeenReadsAsDays() throws {
        let summary = try JSONDecoder().decode(UsageSummary.self, from: Data(json.utf8))
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = try #require(TimeZone(identifier: "UTC"))
        let now = try #require(UsageSummary.date("2026-12-15T20:00:00Z"))
        #expect(summary.people[0].lastSeenText(now: now, calendar: calendar) == "Today")
        #expect(summary.people[1].lastSeenText(now: now, calendar: calendar) == "14 days ago")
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
