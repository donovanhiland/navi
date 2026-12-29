import Foundation
import Testing
@testable import NaviDictation
#if canImport(Darwin)
import Darwin
#else
import Glibc
#endif

enum TraceFixtures {
    static func load(_ name: String) throws -> DictationTrace {
        let root = URL(filePath: #filePath)
            .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
            .deletingLastPathComponent().deletingLastPathComponent()
        let file = root.appending(path: "shared-fixtures/dictation/traces/\(name).json")
        return try DictationTrace.decode(Data(contentsOf: file))
    }

    static func directory() -> URL {
        guard let path = realpath(FileManager.default.temporaryDirectory.path, nil) else {
            preconditionFailure("Cannot resolve the test temporary directory")
        }
        defer { free(path) }
        return URL(filePath: String(cString: path), directoryHint: .isDirectory)
            .appending(path: "NaviTraceTests-\(UUID().uuidString)", directoryHint: .isDirectory)
    }
}

@Suite struct DictationTraceTests {
    @Test func testDirectoryParentUsesCanonicalPath() throws {
        let parent = TraceFixtures.directory().deletingLastPathComponent()
        let canonical = try #require(realpath(parent.path, nil))
        defer { free(canonical) }
        #expect(parent.path == String(cString: canonical))
    }

    @Test(arguments: ["quiet-reuse", "fresh-tail"])
    func roundTripsAllRequiredKeys(_ name: String) throws {
        let trace = try TraceFixtures.load(name)
        let data = try JSONEncoder().encode(trace)
        #expect(try DictationTrace.decode(data) == trace)
        let dictionary = try #require(JSONSerialization.jsonObject(with: data) as? [String: Any])
        #expect(dictionary["flag_note"] is NSNull)
        #expect(dictionary["locale"] is NSNull)
        #expect(dictionary["capture_id"] as? String == trace.captureID.uuidString.lowercased())
        let wav = try TraceWAV.encode(Array(repeating: 0, count: trace.audio.sampleCount))
        #expect(wav.count == 44 + 2 * trace.audio.sampleCount)
        #expect(try TraceWAV.read(wav, sampleCount: trace.audio.sampleCount).allSatisfy { $0 == 0 })
    }

    @Test func rejectsMissingNullKeyAndUnknownVersion() throws {
        var trace = try TraceFixtures.load("quiet-reuse")
        let encoded = try JSONEncoder().encode(trace)
        var json = try #require(JSONSerialization.jsonObject(with: encoded) as? [String: Any])
        json["flag_note"] = nil
        let missing = try JSONSerialization.data(withJSONObject: json)
        #expect(throws: DictationTrace.Invalid.self) { try DictationTrace.decode(missing) }
        trace.schemaVersion = 2
        let unknown = try JSONEncoder().encode(trace)
        #expect(throws: DictationTrace.Invalid.self) { try DictationTrace.decode(unknown) }
    }

    @Test func keepsRepeatedSentenceOccurrencesAndOmitsOverlappingRawText() throws {
        let reuse = try TraceFixtures.load("quiet-reuse")
        let tail = try TraceFixtures.load("fresh-tail")
        #expect(reuse.segments.map(\.sentenceIndex) == [0, 1])
        #expect(reuse.segments[0].postModel == reuse.segments[1].postModel)
        #expect(reuse.segments.map(\.selectedBy) == [.committed, .reused])
        #expect(tail.segments.map(\.selectedBy) == [.committed, .tail])
        #expect(tail.passes.map(\.status) == [.applied, .failed, .stale, .applied])
        #expect(reuse.rawASR == "  Check the map. Check the map. ")
        #expect(tail.rawASR == nil)
    }

    @Test func rejectsBrokenReferencesAndOutOfBoundsAudio() throws {
        var trace = try TraceFixtures.load("quiet-reuse")
        trace.reusedPassID = 7
        #expect(throws: DictationTrace.Invalid.self) { try trace.validate() }
        trace.reusedPassID = 0
        trace.audio = .init(sampleRateHz: 16_000, channels: 1, sampleCount: 20_000)
        #expect(throws: DictationTrace.Invalid.self) { try trace.validate() }
    }

    @Test(arguments: ["rules_only", "unsaid_words", "accepted"])
    func onlyAcceptedModelDecisionCanChangeRulesOutput(_ decision: String) throws {
        let trace = try TraceFixtures.load("quiet-reuse")
        let encoded = try JSONEncoder().encode(trace)
        var json = try #require(JSONSerialization.jsonObject(with: encoded) as? [String: Any])
        var segments = try #require(json["segments"] as? [[String: Any]])
        segments[0]["post_model"] = "Model changed the rules output."
        segments[0]["model_decision"] = decision
        json["segments"] = segments
        let modified = try JSONSerialization.data(withJSONObject: json)
        if decision == "accepted" {
            #expect(try DictationTrace.decode(modified).segments.first?.postModel == "Model changed the rules output.")
        } else {
            #expect(throws: DictationTrace.Invalid.self) { try DictationTrace.decode(modified) }
        }
    }

    @Test func pcmClampsRoundsAndRefusesMalformedFiles() throws {
        let halfBit: Float = 0.5 / 32768
        var data = try TraceWAV.encode([-2, -1, -0.5, -halfBit, 0, halfBit, 0.5, 1, 2])
        #expect(try TraceWAV.read(data, sampleCount: 9) == [-32768, -32768, -16384, -1, 0, 1, 16384, 32767, 32767])
        #expect(Array(data[44..<48]) == [0, 128, 0, 128])
        #expect(throws: DictationTrace.Invalid.self) { try TraceWAV.read(data, sampleCount: 10) }
        data[24] = 0
        #expect(throws: DictationTrace.Invalid.self) { try TraceWAV.read(data, sampleCount: 9) }
    }
}
