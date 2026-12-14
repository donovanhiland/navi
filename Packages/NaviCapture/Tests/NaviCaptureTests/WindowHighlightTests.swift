import AppKit
import Testing

@testable import NaviCapture

@MainActor
struct WindowHighlightTests {
    private static let window = OnScreenWindow(
        id: 7, frame: CGRect(x: 100, y: 100, width: 400, height: 300), appName: "Safari", ownerPID: 0
    )

    private static func spin(_ seconds: TimeInterval) {
        RunLoop.main.run(until: Date(timeIntervalSinceNow: seconds))
    }

    @Test func aGlideEndsByItself() throws {
        let highlight = WindowHighlight()
        highlight.show(Self.window, rect: Self.window.frame)
        let timer = try #require(highlight.timer)
        Self.spin(0.3)
        #expect(!timer.isValid)
        #expect(highlight.frame == Self.window.frame)
        #expect(highlight.alpha == 1)
    }

    @Test func closingTheOverlayMidGlideStopsItsTimer() throws {
        var highlight: WindowHighlight? = WindowHighlight()
        highlight?.show(Self.window, rect: Self.window.frame)
        let timer = try #require(highlight?.timer)
        highlight = nil
        Self.spin(0.1)
        #expect(!timer.isValid)
    }
}
