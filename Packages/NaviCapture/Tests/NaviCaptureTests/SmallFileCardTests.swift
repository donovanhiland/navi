import AppKit
import SwiftUI
import Testing

@testable import NaviCapture

@MainActor
struct SmallFileCardTests {
    private func card(_ format: Card.VideoFormat, small: Bool = true) throws -> Card {
        let folder = FileManager.default.temporaryDirectory.appending(path: "navi-card-\(UUID().uuidString)", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let mp4 = folder.appending(path: "a.mp4"), tiny = folder.appending(path: "a small.mp4")
        try Data("full".utf8).write(to: mp4)
        try Data("tiny".utf8).write(to: tiny)
        let image = NSImage(size: CGSize(width: 1000, height: 640), flipped: false) { rect in
            NSColor(srgbRed: 0.05, green: 0.07, blue: 0.1, alpha: 1).setFill()
            rect.fill()
            for row in 0 ..< 20 {
                [NSColor.systemRed, .systemBlue, .systemGreen, .white][row % 4].setFill()
                CGRect(x: 60 + row % 3 * 40, y: 20 + row * 30, width: 300 + row * 53 % 400, height: 12).fill()
            }
            return true
        }
        let video = Card.VideoInfo(mp4: mp4, small: small ? tiny : nil, format: format, duration: 8)
        return try Card(inboxID: nil, image: image, png: Data(), createdAt: Date(timeIntervalSince1970: 0), video: video)
    }

    @Test func theSmallFileIsTheOneYouDragAndHasItsOwnName() throws {
        let card = try card(.small)
        #expect(card.dragURL.lastPathComponent.hasSuffix(" small.mp4"))
        #expect(try String(contentsOf: card.dragURL, encoding: .utf8) == "tiny")
        var video = try #require(card.video)
        video.format = .mp4
        card.update(video: video)
        #expect(!card.dragURL.lastPathComponent.contains("small"))
        #expect(try String(contentsOf: card.dragURL, encoding: .utf8) == "full")
    }

    @Test func cancelStopsTheWorkAndClearsTheProgress() async throws {
        let card = try card(.mp4, small: false)
        let task = Task<Void, Never> { while !Task.isCancelled { await Task.yield() } }
        card.smallFileProgress = 0.4
        card.smallFileTask = task
        card.cancelSmallFile()
        await task.value
        #expect(card.smallFileProgress == nil && card.smallFileTask == nil)
    }

    @Test func theMessageSaysTheSizes() {
        #expect(SmallFileText.ready(before: 8_358_000, after: 1_762_000, playsHere: true) == "Small file ready: 1.8 MB instead of 8.4 MB")
        #expect(SmallFileText.ready(before: 120_400_000, after: 42_000, playsHere: false)
            == "Small file ready: 42 KB instead of 120 MB. This Mac cannot play it.")
    }

    @Test(.enabled(if: ProcessInfo.processInfo.environment["NAVI_SNAPSHOTS"] != nil))
    func snapshots() throws {
        let folder = URL(filePath: ProcessInfo.processInfo.environment["NAVI_SNAPSHOTS"]!)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let actions = CardActions(
            copy: { _ in }, save: { _ in }, showInFinder: { _ in }, close: { _ in }, closeAll: {}, annotate: { _ in }, pin: { _ in },
            copyText: { _ in }, background: { _ in }, trim: { _ in }, setFormat: { _, _ in }, makesSmallFiles: { true }
        )
        for (name, format, progress, hovers, overButton) in [
            ("1-hover", Card.VideoFormat.mp4, Double?.none, true, false), ("2-over-button", .mp4, nil, true, true),
            ("3-making", .mp4, 0.42, true, false), ("4-ready", .small, nil, true, false), ("5-rest", .small, nil, false, false),
        ] {
            let card = try card(format)
            card.smallFileProgress = progress
            let view = NSHostingView(rootView: CornerCardView(
                card: card, actions: actions, isHovering: hovers, isOverSmallFile: overButton, onHover: { _ in }
            ).environment(\.displayScale, 3))
            view.frame = CGRect(origin: .zero, size: CardStack.cardSize)
            view.layoutSubtreeIfNeeded()
            let rep = try #require(NSBitmapImageRep(
                bitmapDataPlanes: nil, pixelsWide: 660, pixelsHigh: 420, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true,
                isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0
            ))
            rep.size = view.bounds.size
            view.cacheDisplay(in: view.bounds, to: rep)
            try #require(rep.representation(using: .png, properties: [:])).write(to: folder.appending(path: "small-\(name).png"))
        }
    }
}
