import AppKit
import NaviCore
import Testing

@testable import NaviCapture

@MainActor
@Suite(.serialized)
struct SmallFileFlowTests {
    private struct Failure: LocalizedError { var errorDescription: String? { "This recording is already as small as Navi can make it." } }

    private let folder = FileManager.default.temporaryDirectory.appending(path: "navi-flow-\(UUID().uuidString)", directoryHint: .isDirectory)

    private func show(_ make: @escaping VideoTools.SmallFileMaker, trimmed: URL? = nil) async throws -> (CaptureFeature, Card) {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let mp4 = folder.appending(path: "a.mp4")
        try Data("a full recording".utf8).write(to: mp4)
        let feature = CaptureFeature(inbox: Inbox(directory: folder.appending(path: "inbox")))
        feature.videoTools = VideoTools(trim: { _ in trimmed }, makeGIF: { $0 }, makeSmallFile: make)
        feature.showRecording(url: mp4, videoURL: mp4, isGIF: false, duration: 8)
        try await wait { feature.cards.hasCards }
        return (feature, try #require(feature.cards.all.first?.card))
    }

    private func wait(_ met: () -> Bool) async throws {
        let end = ContinuousClock.now + .seconds(20)
        while !met(), ContinuousClock.now < end { try await Task.sleep(for: .milliseconds(5)) }
        try #require(met())
    }

    private func small(_ source: URL) throws -> URL {
        let url = source.deletingPathExtension().appendingPathExtension("small.mp4")
        try Data("s".utf8).write(to: url)
        return url
    }

    @Test func makingOneShowsItAndSwitchesBack() async throws {
        let (feature, card) = try await show { source, onProgress in
            onProgress(0.5)
            try await Task.sleep(for: .milliseconds(60))
            return try small(source)
        }
        defer { feature.cards.closeAll() }
        let setFormat = try #require(feature.cards.actions?.setFormat)
        setFormat(card, .small)
        #expect(card.smallFileProgress == 0)
        try await wait { card.smallFileProgress == 0.5 }
        #expect(feature.isSaving)
        try await wait { card.video?.format == .small }
        #expect(card.smallFileProgress == nil)
        #expect(try String(contentsOf: card.dragURL, encoding: .utf8) == "s")
        setFormat(card, .mp4)
        #expect(try String(contentsOf: card.dragURL, encoding: .utf8) == "a full recording")
        setFormat(card, .small)
        #expect(card.video?.format == .small && card.smallFileProgress == nil)
        try await wait { !feature.isSaving }
    }

    @Test func aSecondPressOrClosingTheCardStopsIt() async throws {
        for closes in [false, true] {
            let (feature, card) = try await show { source, _ in
                try await Task.sleep(for: .seconds(60))
                return source
            }
            defer { feature.cards.closeAll() }
            feature.cards.actions?.setFormat(card, .small)
            if closes { feature.cards.close(card) } else { feature.cards.actions?.setFormat(card, .small) }
            #expect(card.smallFileProgress == nil)
            try await wait { !feature.isSaving }
            #expect(card.video?.format == .mp4)
        }
    }

    @Test func aFailureKeepsTheMP4() async throws {
        let (feature, card) = try await show { _, _ in throw Failure() }
        defer { feature.cards.closeAll() }
        feature.cards.actions?.setFormat(card, .small)
        try await wait { card.smallFileProgress == nil }
        #expect(card.video?.format == .mp4 && card.video?.small == nil)
    }

    @Test func trimmingMakesTheSmallFileAgainFromTheTrimmedVideo() async throws {
        let trimmed = folder.appending(path: "b.mp4")
        let (feature, card) = try await show({ source, _ in try small(source) }, trimmed: trimmed)
        defer { feature.cards.closeAll() }
        try Data("shorter".utf8).write(to: trimmed)
        feature.cards.actions?.setFormat(card, .small)
        try await wait { card.video?.format == .small }
        feature.cards.actions?.trim(card)
        try await wait { card.video?.mp4 == trimmed && card.video?.format == .small }
        #expect(card.video?.small?.lastPathComponent == "b.small.mp4")
    }
}
