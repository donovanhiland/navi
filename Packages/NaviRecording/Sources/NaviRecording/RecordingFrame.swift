import AppKit

@MainActor
final class RecordingFrame {
    static let gap: CGFloat = 2
    static let lineWidth: CGFloat = 2

    private let panel: NSPanel

    init(around area: CGRect) {
        let outset = Self.gap + Self.lineWidth + 1
        let frame = area.insetBy(dx: -outset, dy: -outset)
        panel = NSPanel(contentRect: frame, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        panel.isFloatingPanel = true
        panel.level = .statusBar
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.ignoresMouseEvents = true
        panel.hidesOnDeactivate = false
        panel.isReleasedWhenClosed = false
        panel.animationBehavior = .none
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        panel.contentView = RecordingFrameView(frame: CGRect(origin: .zero, size: frame.size), outset: outset)
        panel.setFrame(frame, display: false)
        panel.orderFrontRegardless()
    }

    var windowID: CGWindowID? {
        panel.windowNumber > 0 ? CGWindowID(exactly: panel.windowNumber) : nil
    }

    func remove() {
        panel.orderOut(nil)
    }
}

private final class RecordingFrameView: NSView {
    private let outset: CGFloat

    init(frame: CGRect, outset: CGFloat) {
        self.outset = outset
        super.init(frame: frame)
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError("init(coder:) is not used") }

    override func draw(_ dirtyRect: NSRect) {
        guard let context = NSGraphicsContext.current?.cgContext else { return }
        let area = bounds.insetBy(dx: outset, dy: outset)
        let line = area.insetBy(dx: -(RecordingFrame.gap + RecordingFrame.lineWidth / 2), dy: -(RecordingFrame.gap + RecordingFrame.lineWidth / 2))
        context.setStrokeColor(NSColor.black.withAlphaComponent(0.35).cgColor)
        context.setLineWidth(RecordingFrame.lineWidth + 2)
        context.stroke(line)
        context.setStrokeColor(NSColor.systemRed.cgColor)
        context.setLineWidth(RecordingFrame.lineWidth)
        context.setLineDash(phase: 0, lengths: [6, 4])
        context.stroke(line)
    }
}
