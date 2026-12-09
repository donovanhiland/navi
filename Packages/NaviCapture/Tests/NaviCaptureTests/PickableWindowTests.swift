import CoreGraphics
import Foundation
import Testing

@testable import NaviCapture

@Suite struct PickableWindowTests {
    private func info(owner: String, layer: Int = 0, alpha: Double = 1, bounds: CGRect = CGRect(x: 0, y: 0, width: 1440, height: 900)) -> [String: Any] {
        [
            kCGWindowOwnerName as String: owner,
            kCGWindowLayer as String: layer,
            kCGWindowAlpha as String: alpha,
            kCGWindowNumber as String: CGWindowID(42),
            kCGWindowOwnerPID as String: pid_t(7),
            kCGWindowBounds as String: bounds.dictionaryRepresentation,
        ]
    }

    @Test func keepsAnAppWindow() {
        let window = ScreenGrabber.pickableWindow(info(owner: "Safari"), primaryHeight: 900)
        #expect(window?.id == 42)
        #expect(window?.appName == "Safari")
    }

    @Test func skipsTheDockShowDesktopCover() {
        #expect(ScreenGrabber.pickableWindow(info(owner: "Dock"), primaryHeight: 900) == nil)
    }

    @Test func skipsStageManagerAndTheWindowServer() {
        #expect(ScreenGrabber.pickableWindow(info(owner: "WindowManager"), primaryHeight: 900) == nil)
        #expect(ScreenGrabber.pickableWindow(info(owner: "Window Server"), primaryHeight: 900) == nil)
    }

    @Test func skipsHiddenTinyAndRaisedWindows() {
        #expect(ScreenGrabber.pickableWindow(info(owner: "Safari", alpha: 0), primaryHeight: 900) == nil)
        #expect(ScreenGrabber.pickableWindow(info(owner: "Safari", layer: 25), primaryHeight: 900) == nil)
        let tiny = CGRect(x: 0, y: 0, width: 10, height: 10)
        #expect(ScreenGrabber.pickableWindow(info(owner: "Safari", bounds: tiny), primaryHeight: 900) == nil)
    }
}
