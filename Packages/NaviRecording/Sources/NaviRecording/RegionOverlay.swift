import AppKit
import NaviCore

final class RegionOverlayPanel: NSPanel {
    let overlayView: RegionOverlayView

    init(screenFrame: CGRect, view: RegionOverlayView) {
        overlayView = view
        super.init(contentRect: screenFrame, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        setFrame(screenFrame, display: false)
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        hidesOnDeactivate = false
        isReleasedWhenClosed = false
        acceptsMouseMovedEvents = true
        level = RegionOverlayPanel.overlayLevel
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        contentView = view
    }

    static let overlayLevel = NSWindow.Level.statusBar
    static let barLevel = NSWindow.Level(rawValue: NSWindow.Level.statusBar.rawValue + 1)

    override var canBecomeKey: Bool { false }
}

@MainActor
final class RegionOverlayView: NSView {
    struct Shape: Equatable {
        var rect: CGRect
        var isWindow: Bool
    }

    private enum Drag {
        case draw(from: CGPoint)
        case move(from: CGPoint, start: CGRect)
        case resize(FrameHandle, start: CGRect)
    }

    static let dim = NSColor.black.withAlphaComponent(0.42)

    var shape: Shape? {
        didSet { needsDisplay = true }
    }

    var pixelLabel: ((CGRect) -> String)?
    var onDragChange: ((Bool) -> Void)?
    var onCommit: ((CGRect) -> Void)?

    private var drag: Drag?
    private var dragRect: CGRect?
    private var pointer: CGPoint?
    private var reveal = FrameReveal()
    private var revealLink: CADisplayLink?

    override init(frame: CGRect) {
        super.init(frame: frame)
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError("init(coder:) is not used") }

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    private var isDragging: Bool { drag != nil }

    private var shownRect: CGRect? { dragRect ?? shape?.rect }

    private var editableArea: CGRect? {
        guard let shape, !shape.isWindow else { return nil }
        return shape.rect
    }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        for area in trackingAreas { removeTrackingArea(area) }
        addTrackingArea(NSTrackingArea(
            rect: .zero, options: [.mouseMoved, .mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self
        ))
    }

    override func resetCursorRects() {
        addCursorRect(bounds, cursor: .crosshair)
    }

    override func mouseEntered(with event: NSEvent) {
        mouseMoved(with: event)
    }

    override func mouseExited(with event: NSEvent) {
        guard !isDragging else { return }
        pointer = nil
        updateReveal()
        NSCursor.arrow.set()
    }

    override func mouseMoved(with event: NSEvent) {
        let point = location(of: event)
        pointer = point
        updateReveal()
        cursor(at: point).set()
    }

    private func isOnMoveTab(_ point: CGPoint, area: CGRect) -> Bool {
        reveal.target > 0 && SelectionFrame.tabZone(of: area, in: bounds).contains(point)
    }

    private func cursor(at point: CGPoint) -> NSCursor {
        guard let area = editableArea else { return .crosshair }
        if isOnMoveTab(point, area: area) { return .openHand }
        if let handle = SelectionFrame.resizeHandle(of: area, at: point) { return SelectionFrame.cursor(for: handle) }
        return area.contains(point) ? .openHand : .crosshair
    }

    override func mouseDown(with event: NSEvent) {
        let point = location(of: event)
        pointer = point
        if let area = editableArea {
            let onTab = isOnMoveTab(point, area: area)
            if !onTab, let handle = SelectionFrame.resizeHandle(of: area, at: point) {
                begin(.resize(handle, start: area), rect: area)
                return
            }
            if onTab || area.contains(point) {
                begin(.move(from: point, start: area), rect: area)
                NSCursor.closedHand.set()
                return
            }
        }
        begin(.draw(from: point), rect: CGRect(origin: point, size: .zero))
    }

    override func mouseDragged(with event: NSEvent) {
        guard let drag else { return }
        let point = location(of: event)
        pointer = point
        switch drag {
        case let .draw(from):
            dragRect = SelectionGeometry.rect(from: from, to: point)
        case let .move(from, start):
            dragRect = SelectionGeometry.moved(start, by: CGVector(dx: point.x - from.x, dy: point.y - from.y), within: bounds)
        case let .resize(handle, start):
            dragRect = SelectionGeometry.resized(
                start, handle: handle, to: point, within: bounds, minSize: RecordingMath.minimumAreaSide
            )
        }
        needsDisplay = true
    }

    override func mouseUp(with event: NSEvent) {
        guard isDragging, let rect = dragRect else { return }
        end()
        let isBigEnough = rect.width >= RecordingMath.minimumAreaSide && rect.height >= RecordingMath.minimumAreaSide
        if isBigEnough, rect != shape?.rect {
            shape = Shape(rect: rect, isWindow: false)
            onCommit?(rect)
        }
        let point = location(of: event)
        pointer = point
        updateReveal()
        cursor(at: point).set()
    }

    func cancelDrag() {
        guard isDragging else { return }
        end()
    }

    func showRevealed() {
        _ = reveal.aim(at: 1, time: CACurrentMediaTime(), animated: false)
        needsDisplay = true
    }

    private func begin(_ kind: Drag, rect: CGRect) {
        drag = kind
        dragRect = rect
        onDragChange?(true)
        updateReveal()
        needsDisplay = true
    }

    private func end() {
        drag = nil
        dragRect = nil
        onDragChange?(false)
        updateReveal()
        needsDisplay = true
    }

    private func location(of event: NSEvent) -> CGPoint {
        let point = convert(event.locationInWindow, from: nil)
        return CGPoint(x: min(max(point.x, 0), bounds.width), y: min(max(point.y, 0), bounds.height))
    }

    private func updateReveal() {
        let near = pointer.flatMap { point in shownRect.map { SelectionFrame.isNear(point, frame: $0, in: bounds) } } ?? false
        let animated = !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
        guard reveal.aim(at: isDragging || near ? 1 : 0, time: CACurrentMediaTime(), animated: animated) else { return }
        needsDisplay = true
        guard animated, revealLink == nil else { return }
        let link = displayLink(target: self, selector: #selector(revealStep))
        link.add(to: .main, forMode: .common)
        revealLink = link
    }

    func stopMotion() {
        revealLink?.invalidate()
        revealLink = nil
    }

    @objc private func revealStep() {
        needsDisplay = true
        guard !reveal.isMoving(at: CACurrentMediaTime()) else { return }
        revealLink?.invalidate()
        revealLink = nil
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let context = NSGraphicsContext.current?.cgContext else { return }
        let rect = shownRect
        context.saveGState()
        context.setFillColor(Self.dim.cgColor)
        context.addRect(bounds)
        if let rect { context.addRect(rect) }
        context.fillPath(using: .evenOdd)
        context.restoreGState()
        guard let rect else { return }
        if shape?.isWindow == true, !isDragging {
            drawWindowOutline(rect, in: context)
            return
        }
        let value = reveal.value(at: CACurrentMediaTime())
        SelectionFrame.draw(rect, label: pixelLabel?(rect) ?? "", reveal: value, in: bounds, context: context)
    }

    private func drawWindowOutline(_ frame: CGRect, in context: CGContext) {
        context.saveGState()
        context.setStrokeColor(NSColor.systemBlue.cgColor)
        context.setLineWidth(3)
        context.stroke(frame.insetBy(dx: 1.5, dy: 1.5))
        context.restoreGState()
    }
}
