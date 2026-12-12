import AppKit
import Testing

@testable import NaviDictation

@MainActor
@Suite(.enabled(if: !NSScreen.screens.isEmpty))
struct DictationPillTests {
    private struct Released {
        weak var view: NSView?
    }

    private static func wait(_ done: () -> Bool) async {
        for _ in 0 ..< 100 where !done() {
            try? await Task.sleep(for: .milliseconds(20))
        }
    }

    @Test("a hidden pill has no view left to animate")
    func hiddenPillStopsDrawing() async throws {
        let pill = DictationPill()
        pill.show()
        let shown = Released(view: try #require(pill.panel?.contentView))
        pill.hide()
        await Self.wait { pill.panel == nil && shown.view == nil }
        #expect(pill.panel == nil)
        #expect(shown.view == nil)
    }

    @Test("a press while the pill fades out keeps the new pill")
    func pressDuringFade() async throws {
        let pill = DictationPill()
        pill.show()
        let old = Released(view: try #require(pill.panel?.contentView))
        pill.hide()
        pill.show()
        let panel = try #require(pill.panel)
        await Self.wait { old.view == nil && panel.alphaValue == 1 }
        try? await Task.sleep(for: .milliseconds(200))
        #expect(old.view == nil)
        #expect(pill.panel === panel)
        #expect(panel.isVisible)
        #expect(panel.contentView != nil)
        pill.hide()
        await Self.wait { pill.panel == nil }
    }
}
