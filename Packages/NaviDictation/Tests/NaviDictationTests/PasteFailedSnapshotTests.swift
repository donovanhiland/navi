import AppKit
import SwiftUI
import Testing

@testable import NaviDictation

@MainActor
@Suite(.enabled(if: ProcessInfo.processInfo.environment["NAVI_SNAPSHOTS"] != nil))
struct PasteFailedSnapshotTests {
    static let size = CGSize(width: 480, height: 200)

    @Test(arguments: [false, true])
    func states(dark: Bool) throws {
        let folder = URL(filePath: ProcessInfo.processInfo.environment["NAVI_SNAPSHOTS"]!)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let states: [(String, PasteFailedModel.Reason, Bool, String)] = [
            ("1-nowhere-long", .nowhereToPaste, false, PillSnapshotTests.typed),
            ("2-nowhere-short", .nowhereToPaste, false, "Send me the deck before Thursday."),
            ("3-copied", .nowhereToPaste, true, PillSnapshotTests.typed),
            ("4-needs-accessibility", .needsAccessibility, false, PillSnapshotTests.typed),
        ]
        for (name, reason, copied, text) in states {
            let model = PasteFailedModel()
            model.reason = reason
            model.copied = copied
            model.text = text
            let scene = ZStack(alignment: .bottom) {
                (dark ? Color(white: 0.12) : Color(white: 0.93))
                PasteFailedView(model: model).padding(.bottom, 21)
            }
            .frame(width: Self.size.width, height: Self.size.height)
            let view = NSHostingView(rootView: scene)
            view.frame = CGRect(origin: .zero, size: Self.size)
            view.layoutSubtreeIfNeeded()
            let rep = try #require(view.bitmapImageRepForCachingDisplay(in: view.bounds))
            view.cacheDisplay(in: view.bounds, to: rep)
            let png = try #require(rep.representation(using: .png, properties: [:]))
            try png.write(to: folder.appending(path: "paste-failed-\(name)-\(dark ? "dark" : "light").png"))
        }
    }
}
