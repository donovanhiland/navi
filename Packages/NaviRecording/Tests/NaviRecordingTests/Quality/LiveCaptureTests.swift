import AppKit
import AVFoundation
import Testing
@testable import NaviRecording

@Suite(.serialized)
@MainActor
struct LiveCaptureBench {
    nonisolated static var output: String? { ProcessInfo.processInfo.environment["NAVI_LIVE_CAPTURE"] }

    static let size = CGSize(width: 1000, height: 640)

    @Test(.enabled(if: output != nil)) func recordsAWindow() async throws {
        let url = URL(filePath: try #require(Self.output))
        NSApplication.shared.setActivationPolicy(.accessory)
        let panel = NSPanel(
            contentRect: CGRect(origin: CGPoint(x: 120, y: 160), size: Self.size),
            styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false
        )
        panel.level = .floating
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        let view = NSView(frame: CGRect(origin: .zero, size: Self.size))
        view.wantsLayer = true
        panel.contentView = view
        let picture = CALayer(), scale = panel.backingScaleFactor
        picture.frame = view.bounds
        picture.contentsScale = scale
        picture.magnificationFilter = .nearest
        view.layer?.addSublayer(picture)
        let colors = [CGColor(srgbRed: 1, green: 0, blue: 0, alpha: 1), CGColor(srgbRed: 0, green: 1, blue: 0, alpha: 1),
                      CGColor(srgbRed: 59 / 255, green: 130 / 255, blue: 246 / 255, alpha: 1), CGColor(gray: 0.5, alpha: 1)]
        for (index, color) in colors.enumerated() {
            let patch = CALayer()
            patch.frame = CGRect(x: 40 + index * 60, y: 20, width: 50, height: 50)
            patch.backgroundColor = color
            view.layer?.addSublayer(patch)
        }
        let width = Int(Self.size.width * scale), height = Int(Self.size.height * scale)
        let page = QualityClip.codePage(width: width, lines: 160, rowHeight: 40, size: 25, paper: 0x0D1117, inks: [0xE6EDF3, 0xFF3B30, 0x3B82F6, 0x22C55E, 0xF59E0B])
        let canvas = QualityCanvas(width: width, height: height)
        func show(_ row: Int) {
            canvas.copyRows(from: page, sourceRow: row, to: 0, count: height)
            CATransaction.begin()
            CATransaction.setDisableActions(true)
            picture.contents = canvas.image
            CATransaction.commit()
        }
        show(0)
        panel.orderFrontRegardless()
        try await Task.sleep(for: .milliseconds(600))

        let recorder = ScreenRecorder()
        var options = RecordingOptions()
        options.computerAudio = true
        try await recorder.start(ScreenRecorder.Settings(
            region: .window(CGWindowID(panel.windowNumber)), options: options, outputURL: url,
            excludedWindowIDs: [], recordsAudio: true
        ))
        let clock = ContinuousClock.now
        for frame in 0 ..< 120 {
            show(frame * 14)
            try await Task.sleep(until: clock + .microseconds(frame * 33_333), clock: .continuous)
        }
        try await Task.sleep(for: .seconds(4))
        let length = SpeedBench.milliseconds(ContinuousClock.now - clock) / 1000
        let stop = ContinuousClock.now
        let result = try await recorder.stop()
        panel.orderOut(nil)
        print("LIVE shown \(length) s, recorded \(result.duration) s, stop took \(SpeedBench.milliseconds(ContinuousClock.now - stop)) ms")
    }
}
