import AppKit
import Testing

@testable import NaviRecording

@MainActor
@Suite(.enabled(if: !NSScreen.screens.isEmpty && !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion))
struct RegionOverlayMotionTests {
    private struct Released {
        weak var view: RegionOverlayView?
    }

    @Test func closingWhileTheFrameAnimatesFreesTheOverlay() async throws {
        let released = try autoreleasepool {
            let frame = CGRect(origin: NSScreen.screens[0].frame.origin, size: CGSize(width: 200, height: 200))
            let view = RegionOverlayView(frame: CGRect(origin: .zero, size: frame.size))
            view.shape = .init(rect: CGRect(x: 50, y: 50, width: 100, height: 100), isWindow: false)
            let panel = RegionOverlayPanel(screenFrame: frame, view: view)
            panel.orderFrontRegardless()
            view.mouseMoved(with: try #require(NSEvent.mouseEvent(
                with: .mouseMoved, location: CGPoint(x: 50, y: 50), modifierFlags: [], timestamp: 0,
                windowNumber: panel.windowNumber, context: nil, eventNumber: 0, clickCount: 0, pressure: 0
            )))
            panel.orderOut(nil)
            view.stopMotion()
            return Released(view: view)
        }
        for _ in 0 ..< 50 where released.view != nil {
            try? await Task.sleep(for: .milliseconds(20))
        }
        #expect(released.view == nil)
    }
}
