import AppKit
import OSLog
import Carbon.HIToolbox
import NaviCore

@MainActor
final class SelectionSession {
    enum Mode { case area, window }

    enum Purpose: Equatable {
        case screenshot, text, scroll, record, color
    }

    enum Outcome {
        case area(CapturedImage, NSScreen, rect: CGRect)
        case window(CGWindowID, NSScreen)
        case fullscreen(NSScreen)
        case color(PixelColor, NSScreen)
        case cancelled
    }

    private(set) var mode: Mode
    var purpose: Purpose = .screenshot {
        didSet {
            if purpose == .text || purpose == .scroll || purpose == .color { mode = .area }
            refresh()
            if purpose == .record, oldValue != .record, hasHeldSelection { confirmHeldSelection() }
        }
    }

    var timer = 0
    var keepsPicking = false
    var onColorPicked: ((PixelColor, NSScreen) -> Void)?
    var showsModeBar = false
    var canRecord = false
    var holdsSelection = false
    private weak var heldOverlay: OverlayView?
    var hasHeldSelection: Bool { heldOverlay != nil }
    private var modeBar: ModeBarPanel?
    private(set) var windows: [OnScreenWindow] = []
    private var overlays: [OverlayWindow] = []
    private var keyMonitor: Any?
    private var sessionKeys: [HotKey] = []
    private var completion: ((Outcome) -> Void)?

    init(screens: [NSScreen], mode: Mode, completion: @escaping (Outcome) -> Void) {
        self.mode = mode
        self.completion = completion
        overlays = screens.map { screen in
            OverlayWindow(screen: screen, view: OverlayView(session: nil, screen: screen))
        }
        for overlay in overlays { overlay.overlayView.session = self }
    }

    func freeze(_ images: [(NSScreen, CapturedImage)]) {
        for (screen, captured) in images {
            overlays.first { $0.overlayView.screen == screen }?.overlayView.captured = captured
        }
        reveal()
    }

    private(set) var windowsLoaded = false

    func updateWindows(_ windows: [OnScreenWindow]) {
        self.windows = windows
        windowsLoaded = true
        guard revealed else { return }
        for overlay in overlays { overlay.overlayView.windowsChanged() }
    }

    private var revealed = false
    static let revealLimit: TimeInterval = 0.1

    func begin(revealAfterFreeze: Bool = false) {
        BackgroundCursor.setEnabled(true)
        keyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            guard let self else { return event }
            switch Int(event.keyCode) {
            case kVK_Escape: finish(.cancelled)
            case kVK_Space: toggleMode()
            case kVK_Return, kVK_ANSI_KeypadEnter: confirmHeldSelection()
            default: nudgeColorPicker(keyCode: Int(event.keyCode), shift: event.modifierFlags.contains(.shift))
            }
            return nil
        }
        sessionKeys = [
            HotKey(keyCode: UInt32(kVK_Escape), modifiers: 0) { [weak self] in self?.finish(.cancelled) },
            HotKey(keyCode: UInt32(kVK_Space), modifiers: 0) { [weak self] in self?.toggleMode() },
            HotKey(keyCode: UInt32(kVK_Return), modifiers: 0) { [weak self] in self?.confirmHeldSelection() },
            HotKey(keyCode: UInt32(kVK_ANSI_KeypadEnter), modifiers: 0) { [weak self] in self?.confirmHeldSelection() },
        ].compactMap { $0 } + colorPickerKeys()
        guard revealAfterFreeze else {
            reveal()
            return
        }
        DispatchQueue.main.asyncAfter(deadline: .now() + Self.revealLimit) { [weak self] in self?.reveal() }
    }

    private func reveal() {
        guard !revealed, completion != nil else { return }
        revealed = true
        let mouseScreen = NSScreen.underMouse
        for overlay in overlays {
            if overlay.overlayView.screen == mouseScreen { overlay.overlayView.placeMouse(at: NSEvent.mouseLocation) }
            overlay.overlayView.refreshDisplay(full: true)
            overlay.animationBehavior = .none
            overlay.orderFrontRegardless()
            overlay.animationBehavior = .default
            if overlay.overlayView.screen == mouseScreen {
                overlay.makeKey()
                overlay.makeFirstResponder(overlay.overlayView)
            }
        }
        if showsModeBar, let mouseScreen {
            let bar = ModeBarPanel(session: self, screen: mouseScreen)
            bar.orderFrontRegardless()
            modeBar = bar
        }
        refresh()
        CaptureTiming.markOnScreen("select", "overlay on screen")
    }

    func toggleMode() {
        guard purpose == .screenshot || purpose == .record else { return }
        setMode(mode == .area ? .window : .area)
    }

    func setMode(_ mode: Mode) {
        self.mode = mode
        for overlay in overlays {
            overlay.overlayView.resetDrag()
            overlay.overlayView.endMagnifierResize()
            overlay.overlayView.resetMagnifierMotion()
        }
        heldOverlay = nil
        refresh()
    }

    func holdChanged(_ overlay: OverlayView?) {
        if let overlay {
            for other in overlays where other.overlayView !== overlay { other.overlayView.resetDrag() }
        }
        heldOverlay = overlay
        refresh()
    }

    func confirmHeldSelection() {
        if purpose == .color {
            overlays.first { $0.overlayView.screen == NSScreen.underMouse }?.overlayView.pickColorAtMouse()
            return
        }
        heldOverlay?.finishSelection()
    }

    private static let nudges: [Int: CGVector] = [
        kVK_LeftArrow: CGVector(dx: -1, dy: 0), kVK_RightArrow: CGVector(dx: 1, dy: 0),
        kVK_UpArrow: CGVector(dx: 0, dy: 1), kVK_DownArrow: CGVector(dx: 0, dy: -1),
    ]
    static let bigNudge: CGFloat = 10

    private func colorPickerKeys() -> [HotKey] {
        guard purpose == .color else { return [] }
        return Self.nudges.keys.flatMap { code in
            [UInt32(0), UInt32(shiftKey)].compactMap { modifiers in
                HotKey(keyCode: UInt32(code), modifiers: modifiers) { [weak self] in
                    self?.nudgeColorPicker(keyCode: code, shift: modifiers != 0)
                }
            }
        }
    }

    func nudgeColorPicker(keyCode: Int, shift: Bool) {
        guard purpose == .color, let step = Self.nudges[keyCode] else { return }
        let screen = NSScreen.underMouse
        let pixel = 1 / (screen?.backingScaleFactor ?? 2)
        let distance = pixel * (shift ? Self.bigNudge : 1)
        let mouse = NSEvent.mouseLocation
        var target = CGPoint(x: mouse.x + step.dx * distance, y: mouse.y + step.dy * distance)
        if let frame = screen?.frame {
            target.x = min(max(target.x, frame.minX), frame.maxX - pixel)
            target.y = min(max(target.y, frame.minY + pixel), frame.maxY)
        }
        let primaryHeight = NSScreen.screens.first?.frame.height ?? 0
        CGWarpMouseCursorPosition(CGPoint(x: target.x, y: primaryHeight - target.y))
        CGAssociateMouseAndMouseCursorPosition(1)
        overlays.first { $0.overlayView.screen == screen }?.overlayView.placeMouse(at: target)
    }

    func refresh() {
        (mode == .area ? NSCursor.crosshair : OverlayView.cameraCursor).set()
        modeBar?.refresh()
        for overlay in overlays {
            overlay.overlayView.refreshDisplay(full: true)
            overlay.invalidateCursorRects(for: overlay.overlayView)
        }
    }

    var editsAfterCapture = false
    var onHoverWindow: ((CGWindowID?) -> Void)?

    var keepsOverlayUntilDone: Bool { editsAfterCapture && purpose == .screenshot && timer == 0 }

    func hideEarly() {
        guard !keepsOverlayUntilDone else { return }
        for overlay in overlays { overlay.overlayView.endMagnifierResize() }
        for overlay in overlays { overlay.orderOut(nil) }
        HoverTip.hide()
        modeBar?.orderOut(nil)
        CATransaction.flush()
    }

    func finish(_ outcome: Outcome) {
        guard completion != nil else { return }
        if let keyMonitor { NSEvent.removeMonitor(keyMonitor) }
        keyMonitor = nil
        for key in sessionKeys { key.unregister() }
        sessionKeys = []
        if case .cancelled = outcome {
            for overlay in overlays { overlay.animationBehavior = .none }
            modeBar?.animationBehavior = .none
        }
        HoverTip.hide()
        for overlay in overlays {
            overlay.overlayView.endMagnifierResize()
            overlay.overlayView.resetMagnifierMotion()
        }
        NSCursor.arrow.set()
        BackgroundCursor.setEnabled(false)
        let completion = completion
        self.completion = nil
        let closing = overlays
        overlays = []
        let heldModeBar = modeBar
        let close = { [modeBar] in
            for overlay in closing {
                overlay.orderOut(nil)
                overlay.overlayView.stopMotion()
            }
            modeBar?.orderOut(nil)
        }
        modeBar = nil
        if case .cancelled = outcome {
            close()
            completion?(outcome)
            return
        }
        guard keepsOverlayUntilDone else {
            completion?(outcome)
            close()
            return
        }
        for overlay in closing {
            overlay.animationBehavior = .none
            overlay.ignoresMouseEvents = true
        }
        heldModeBar?.orderOut(nil)
        heldClose = close
        completion?(outcome)
        if !overlayHeld { releaseOverlay() }
    }

    private var heldClose: (() -> Void)?
    private var overlayHeld = false

    func holdOverlay() {
        overlayHeld = true
    }

    func releaseOverlay() {
        overlayHeld = false
        heldClose?()
        heldClose = nil
    }
}

final class OverlayWindow: NSPanel {
    let overlayView: OverlayView

    init(screen: NSScreen, view: OverlayView) {
        overlayView = view
        super.init(contentRect: screen.frame, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        hidesOnDeactivate = false
        becomesKeyOnlyIfNeeded = false
        setFrame(screen.frame, display: false)
        level = .screenSaver
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        isReleasedWhenClosed = false
        acceptsMouseMovedEvents = true
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        let container = NSView(frame: CGRect(origin: .zero, size: screen.frame.size))
        container.wantsLayer = true
        container.layer?.contentsGravity = .resize
        view.dimView.frame = container.bounds
        view.dimView.autoresizingMask = [.width, .height]
        container.addSubview(view.dimView)
        view.frame = container.bounds
        view.autoresizingMask = [.width, .height]
        container.addSubview(view)
        contentView = container
    }

    override var canBecomeKey: Bool { true }
}

final class DimView: NSView {
    private let dim = CAShapeLayer()
    private let fade = CAShapeLayer()
    private let ringGroup = CALayer()
    private let ring = CAShapeLayer()
    private let halo = CAShapeLayer()
    private static let dimColor = CGColor(gray: 0, alpha: 0.35)

    init() {
        super.init(frame: .zero)
        layer = CALayer()
        wantsLayer = true
        dim.fillRule = .evenOdd
        dim.fillColor = Self.dimColor
        fade.fillColor = nil
        ring.fillColor = nil
        ring.strokeColor = WindowHighlight.purple.cgColor
        ring.lineWidth = 2
        ring.shadowColor = WindowHighlight.purple.cgColor
        ring.shadowOpacity = 0.55
        ring.shadowRadius = 14
        ring.shadowOffset = .zero
        halo.fillColor = nil
        halo.strokeColor = WindowHighlight.purple.withAlphaComponent(0.28).cgColor
        halo.lineWidth = 3
        ringGroup.addSublayer(ring)
        ringGroup.addSublayer(halo)
        for sublayer in [dim, fade, ringGroup] { layer?.addSublayer(sublayer) }
        update(hole: nil, fade: nil, alpha: 1, ring: nil)
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError("init(coder:) is not used") }

    override func hitTest(_ point: NSPoint) -> NSView? { nil }

    override func viewDidChangeBackingProperties() {
        super.viewDidChangeBackingProperties()
        let scale = window?.backingScaleFactor ?? 2
        for sublayer in [dim, fade, ringGroup, ring, halo] { sublayer.contentsScale = scale }
    }

    func update(hole: CGPath?, fade fadeHole: CGPath?, alpha: CGFloat, ring frame: CGRect?) {
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        let path = CGMutablePath()
        path.addRect(bounds)
        if let hole { path.addPath(hole) }
        for sublayer in [dim, fade, ringGroup] { sublayer.frame = bounds }
        ring.frame = bounds
        halo.frame = bounds
        dim.path = path
        fade.path = fadeHole
        fade.fillColor = CGColor(gray: 0, alpha: 0.35 * (1 - alpha))
        if let frame, alpha > 0 {
            let radius: CGFloat = 12
            ring.path = CGPath(roundedRect: frame.insetBy(dx: -1, dy: -1), cornerWidth: radius + 1, cornerHeight: radius + 1, transform: nil)
            halo.path = CGPath(roundedRect: frame.insetBy(dx: -3.5, dy: -3.5), cornerWidth: radius + 3.5, cornerHeight: radius + 3.5, transform: nil)
            ringGroup.opacity = Float(alpha)
            ringGroup.isHidden = false
        } else {
            ringGroup.isHidden = true
        }
        CATransaction.commit()
    }
}

final class OverlayView: NSView {
    weak var session: SelectionSession?
    let screen: NSScreen
    let dimView = DimView()
    private var painted: [CGRect] = []

    var captured: CapturedImage? {
        didSet {
            superview?.layer?.contents = captured?.image
            refreshDisplay(full: true)
            guard captured != nil, let pending = pendingFinish else { return }
            pendingFinish = nil
            pending()
        }
    }

    private var pendingFinish: (() -> Void)?

    private var mouse: CGPoint?
    private var dragStart: CGPoint?
    private var dragCurrent: CGPoint?
    private var pressPoint: CGPoint?
    private var dragBegan = false
    static let clickSlop: CGFloat = 5
    private let highlight = WindowHighlight()

    private static let log = Logger(subsystem: "com.donovanhiland.navi", category: "Capture")

    private static var magnifierStyle = MagnifierStyle.load()
    private static let styleLabelSeconds: Double = 1
    private var magnifierResize: (start: MagnifierStyle, drag: CGVector, cursor: CGPoint)?
    private var showStyleUntil: CFTimeInterval = 0
    private var magnifierGlide = MagnifierGlide()
    private var preferredMagnifierSide = MagnifierPlacement.standardSide
    private var glideLink: CADisplayLink?

    static let cameraCursor: NSCursor = {
        let config = NSImage.SymbolConfiguration(pointSize: 18, weight: .semibold)
        guard let symbol = NSImage(systemSymbolName: "camera.fill", accessibilityDescription: "Camera")?
            .withSymbolConfiguration(config)
        else { return .arrow }
        let pad: CGFloat = 2
        let size = CGSize(width: symbol.size.width + pad * 2, height: symbol.size.height + pad * 2)
        let tinted = { (color: NSColor) in
            NSImage(size: symbol.size, flipped: false) { rect in
                symbol.draw(in: rect)
                color.set()
                rect.fill(using: .sourceAtop)
                return true
            }
        }
        let white = tinted(.white)
        let black = tinted(.black)
        let image = NSImage(size: size, flipped: false) { _ in
            for dx in [-1.5, 0, 1.5] {
                for dy in [-1.5, 0, 1.5] where dx != 0 || dy != 0 {
                    white.draw(at: CGPoint(x: pad + dx, y: pad + dy), from: .zero, operation: .sourceOver, fraction: 1)
                }
            }
            black.draw(at: CGPoint(x: pad, y: pad), from: .zero, operation: .sourceOver, fraction: 1)
            return true
        }
        return NSCursor(image: image, hotSpot: CGPoint(x: size.width / 2, y: size.height / 2))
    }()
    private static let accent = NSColor.systemBlue

    init(session: SelectionSession?, screen: NSScreen) {
        self.session = session
        self.screen = screen
        super.init(frame: CGRect(origin: .zero, size: screen.frame.size))
        highlight.onChange = { [weak self] in self?.refreshDisplay() }
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError("init(coder:) is not used") }

    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    private var mode: SelectionSession.Mode { session?.mode ?? .area }
    private var imageSize: CGSize {
        if let captured { return CGSize(width: captured.image.width, height: captured.image.height) }
        return CGSize(width: bounds.width * screen.backingScaleFactor, height: bounds.height * screen.backingScaleFactor)
    }

    override func keyDown(with event: NSEvent) {
        switch Int(event.keyCode) {
        case kVK_Escape: session?.finish(.cancelled)
        case kVK_Space: session?.toggleMode()
        case kVK_Return, kVK_ANSI_KeypadEnter: session?.confirmHeldSelection()
        default:
            guard session?.purpose == .color else { return super.keyDown(with: event) }
            session?.nudgeColorPicker(keyCode: Int(event.keyCode), shift: event.modifierFlags.contains(.shift))
        }
    }

    func resetDrag() {
        dragStart = nil
        dragCurrent = nil
        preferredMagnifierSide = MagnifierPlacement.standardSide
        pressPoint = nil
        dragBegan = false
        isHolding = false
        moveStart = nil
        resizeStart = nil
        updateFrameReveal()
        updateHighlight()
        refreshDisplay()
    }

    private var isHolding = false
    private var moveStart: (point: CGPoint, rect: CGRect)?
    private var resizeStart: (handle: FrameHandle, rect: CGRect)?
    private var frameReveal = FrameReveal()
    private var revealLink: CADisplayLink?

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        for area in trackingAreas { removeTrackingArea(area) }
        addTrackingArea(NSTrackingArea(
            rect: .zero, options: [.mouseMoved, .mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self
        ))
    }

    override func resetCursorRects() {
        addCursorRect(bounds, cursor: mode == .area ? .crosshair : Self.cameraCursor)
    }

    override func mouseEntered(with event: NSEvent) {
        window?.makeKey()
        mouseMoved(with: event)
    }

    override func mouseExited(with event: NSEvent) {
        mouse = nil
        updateFrameReveal()
        resetMagnifierMotion()
        updateHighlight()
        refreshDisplay()
    }

    func placeMouse(at screenPoint: CGPoint) {
        guard let window else { return }
        let point = convert(window.convertPoint(fromScreen: screenPoint), from: nil)
        guard bounds.contains(point) else { return }
        mouse = point
        updateHighlight()
        refreshDisplay()
    }

    override func mouseMoved(with event: NSEvent) {
        let point = location(of: event)
        mouse = point
        cursor(at: point).set()
        updateFrameReveal()
        updateHighlight()
        refreshDisplay()
    }

    private var picksHoveredWindow: Bool {
        guard mode == .area, !isHolding, moveStart == nil else { return false }
        return session?.purpose == .screenshot || session?.purpose == .record
    }

    private var clickTarget: OnScreenWindow? {
        guard picksHoveredWindow, !dragBegan, let point = pressPoint ?? mouse else { return nil }
        return hoveredWindow(at: point)
    }

    func windowsChanged() {
        updateHighlight()
        refreshDisplay()
    }

    private func updateHighlight() {
        if dragBegan || !picksHoveredWindow {
            if highlight.window != nil { highlight.hideNow() }
            return
        }
        let target = clickTarget
        if session?.keepsOverlayUntilDone == true { session?.onHoverWindow?(target?.id) }
        highlight.show(target, rect: target.map { $0.frame.intersection(bounds) }, animated: highlightSettled)
        if session?.windowsLoaded == true { highlightSettled = true }
    }

    private var highlightSettled = false

    private func cursor(at point: CGPoint) -> NSCursor {
        guard mode == .area else { return OverlayView.cameraCursor }
        guard isHolding, let area = croppedArea else { return .crosshair }
        if isOnMoveTab(point, area: area) { return .openHand }
        if let handle = SelectionFrame.resizeHandle(of: area, at: point) { return SelectionFrame.cursor(for: handle) }
        return area.contains(point) ? .openHand : .crosshair
    }

    private func isOnMoveTab(_ point: CGPoint, area: CGRect) -> Bool {
        frameReveal.target > 0 && SelectionFrame.tabZone(of: area, in: bounds).contains(point)
    }

    private func updateFrameReveal() {
        let near = isHolding && croppedArea.flatMap { area in mouse.map { SelectionFrame.isNear($0, frame: area, in: bounds) } } == true
        let dragging = isHolding && (moveStart != nil || resizeStart != nil)
        let animated = !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
        guard frameReveal.aim(at: near || dragging ? 1 : 0, time: CACurrentMediaTime(), animated: animated) else { return }
        guard animated, revealLink == nil else { return }
        let link = displayLink(target: self, selector: #selector(revealStep))
        link.add(to: .main, forMode: .common)
        revealLink = link
    }

    @objc private func revealStep() {
        refreshDisplay()
        guard !frameReveal.isMoving(at: CACurrentMediaTime()) else { return }
        revealLink?.invalidate()
        revealLink = nil
    }

    private var picksColor: Bool { session?.purpose == .color }

    override func mouseDown(with event: NSEvent) {
        guard magnifierResize == nil else { return }
        let point = location(of: event)
        mouse = point
        if picksColor {
            pressPoint = point
            refreshDisplay()
            return
        }
        switch mode {
        case .window:
            if let window = hoveredWindow(at: point) { session?.finish(.window(window.id, screen)) }
        case .area:
            if isHolding, let selection, let area = croppedArea {
                let onTab = isOnMoveTab(point, area: area)
                if !onTab, let handle = SelectionFrame.resizeHandle(of: area, at: point) {
                    resizeStart = (handle, selection)
                    updateFrameReveal()
                    refreshDisplay()
                    return
                }
                if onTab || selection.contains(point) {
                    moveStart = (point, selection)
                    updateFrameReveal()
                    NSCursor.closedHand.set()
                    return
                }
                session?.holdChanged(nil)
                isHolding = false
            }
            pressPoint = point
            dragBegan = false
            dragStart = snapped(point)
            dragCurrent = dragStart
            preferredMagnifierSide = MagnifierPlacement.standardSide
            updateHighlight()
            refreshDisplay()
        }
    }

    override func mouseDragged(with event: NSEvent) {
        if picksColor {
            mouse = location(of: event)
            refreshDisplay()
            return
        }
        guard mode == .area, dragStart != nil else { return }
        let point = location(of: event)
        mouse = point
        if let resize = resizeStart {
            let rect = CaptureGeometry.resized(resize.rect, handle: resize.handle, to: snapped(point), within: bounds, minSize: 2)
            dragStart = rect.origin
            dragCurrent = CGPoint(x: rect.maxX, y: rect.maxY)
            refreshDisplay()
            return
        }
        if let move = moveStart {
            let rect = CaptureGeometry.moved(
                move.rect, by: CGVector(dx: point.x - move.point.x, dy: point.y - move.point.y), within: bounds
            )
            dragStart = rect.origin
            dragCurrent = CGPoint(x: rect.maxX, y: rect.maxY)
            refreshDisplay()
            return
        }
        if let pressPoint, !dragBegan, !CaptureGeometry.isClick(from: pressPoint, to: point, threshold: Self.clickSlop) {
            dragBegan = true
            updateHighlight()
            if session?.keepsOverlayUntilDone == true, !NSApp.isActive { NSApp.activate() }
        }
        dragCurrent = snapped(point)
        refreshDisplay()
    }

    override func mouseUp(with event: NSEvent) {
        if picksColor {
            guard pressPoint != nil else { return }
            pressPoint = nil
            pickColor(at: location(of: event))
            return
        }
        CaptureTiming.start("shot")
        if mode == .area, pressPoint != nil, !dragBegan, picksHoveredWindow {
            let target = clickTarget
            resetDrag()
            if let target {
                highlight.hideNow()
                session?.finish(.window(target.id, screen))
            } else if session?.holdsSelection == true, session?.purpose != .record {
                session?.holdChanged(nil)
            }
            return
        }
        guard mode == .area, let selection else { return }
        moveStart = nil
        resizeStart = nil
        updateFrameReveal()
        guard selection.width >= 2, selection.height >= 2 else {
            resetDrag()
            if session?.holdsSelection == true, session?.purpose != .record { session?.holdChanged(nil) }
            return
        }
        if session?.holdsSelection == true {
            isHolding = true
            session?.holdChanged(self)
            cursor(at: location(of: event)).set()
            return
        }
        finishSelection()
    }

    func pickColorAtMouse() {
        guard let mouse else { return }
        pickColor(at: mouse)
    }

    private func pickColor(at point: CGPoint) {
        let pick = { [weak self] in
            guard let self else { return }
            let pixel = CaptureGeometry.pixel(at: point, viewSize: bounds.size, imageSize: imageSize)
            guard let captured, let color = PixelColor.read(from: captured.image, x: pixel.x, y: pixel.y) else {
                session?.finish(.cancelled)
                return
            }
            if session?.keepsPicking == true, let onColorPicked = session?.onColorPicked {
                onColorPicked(color, screen)
            } else {
                session?.finish(.color(color, screen))
            }
        }
        if captured == nil { pendingFinish = pick } else { pick() }
    }

    func finishSelection() {
        guard mode == .area, let selection, selection.width >= 2, selection.height >= 2 else { return }
        resetDrag()
        if captured == nil { session?.hideEarly() }
        let finish = { [weak self] in
            guard let self else { return }
            let pixels = CaptureGeometry.pixelRect(forSelection: selection, viewSize: bounds.size, imageSize: imageSize)
            guard let captured, let cropped = captured.image.cropping(to: pixels) else {
                session?.finish(.cancelled)
                return
            }
            let area = CaptureGeometry.viewRect(forPixels: pixels, viewSize: bounds.size, imageSize: imageSize)
            let topLeft = CGRect(x: area.minX, y: bounds.height - area.maxY, width: area.width, height: area.height)
            session?.finish(.area(CapturedImage(image: cropped, scale: captured.scale), screen, rect: topLeft))
        }
        if captured == nil { pendingFinish = finish } else { finish() }
    }

    private func location(of event: NSEvent) -> CGPoint {
        let point = convert(event.locationInWindow, from: nil)
        return CGPoint(x: min(max(point.x, 0), bounds.width), y: min(max(point.y, 0), bounds.height))
    }

    private var selection: CGRect? {
        guard let dragStart, let dragCurrent else { return nil }
        return CaptureGeometry.rect(from: dragStart, to: dragCurrent)
    }

    private var visibleSelection: CGRect? {
        if picksHoveredWindow, !dragBegan { return nil }
        return selection
    }

    private var croppedArea: CGRect? {
        guard let selection = visibleSelection else { return nil }
        let pixels = CaptureGeometry.pixelRect(forSelection: selection, viewSize: bounds.size, imageSize: imageSize)
        return CaptureGeometry.viewRect(forPixels: pixels, viewSize: bounds.size, imageSize: imageSize)
    }

    private var localWindows: [OnScreenWindow] {
        let origin = screen.frame.origin
        return (session?.windows ?? []).map { $0.offsetBy(dx: -origin.x, dy: -origin.y) }
    }

    private func hoveredWindow(at point: CGPoint) -> OnScreenWindow? {
        localWindows.first { $0.frame.contains(point) }
    }

    private func snapped(_ point: CGPoint) -> CGPoint {
        CaptureGeometry.snap(point, toWindows: localWindows.map(\.frame), bounds: bounds, tolerance: 6)
    }

    private var magnifierPoint: CGPoint? {
        guard let mouse else { return nil }
        if moveStart != nil || resizeStart != nil || isHolding && dragStart == nil { return mouse }
        if let dragCurrent, dragStart != nil { return dragCurrent }
        return snapped(mouse)
    }

    private struct Scene {
        var hole: CGRect?
        var showsHighlight: Bool
    }

    private var scene: Scene {
        let hole: CGRect? = switch mode {
        case .area: croppedArea
        case .window: mouse.flatMap { hoveredWindow(at: $0)?.frame }
        }
        return Scene(hole: hole, showsHighlight: hole == nil && picksHoveredWindow && !dragBegan && highlight.frame != nil)
    }

    func refreshDisplay(full: Bool = false) {
        let scene = scene
        if picksColor {
            dimView.update(hole: CGPath(rect: bounds, transform: nil), fade: nil, alpha: 1, ring: nil)
        } else if scene.showsHighlight {
            dimView.update(hole: highlight.holePath, fade: highlight.alpha < 1 ? highlight.holePath : nil, alpha: highlight.alpha, ring: highlight.frame)
        } else {
            dimView.update(hole: scene.hole.map { CGPath(rect: $0, transform: nil) }, fade: nil, alpha: 1, ring: nil)
        }
        let now = paintedRects(scene)
        if full {
            needsDisplay = true
        } else {
            for rect in painted + now { setNeedsDisplay(rect) }
        }
        painted = now
    }

    private func paintedRects(_ scene: Scene) -> [CGRect] {
        var rects: [CGRect] = []
        if scene.showsHighlight, let frame = highlight.frame {
            let visible = frame.intersection(bounds)
            if !visible.isNull { rects.append(CGRect(x: visible.minX, y: visible.maxY - 50, width: visible.width, height: 50)) }
        }
        switch mode {
        case .area:
            if let selection = visibleSelection, let area = croppedArea {
                let margin = isHolding ? SelectionFrame.paintMargin : 12
                rects.append(area.insetBy(dx: -margin, dy: -margin))
                rects.append(CGRect(x: selection.minX - 4, y: selection.minY - 32, width: 200, height: 34))
                rects.append(CGRect(x: selection.minX - 4, y: selection.maxY, width: 200, height: 34))
            }
            if let point = magnifierPoint, captured != nil {
                let panel = MagnifierRenderer.panelSize(for: Self.magnifierStyle)
                let reach = MagnifierPlacement.gap + max(panel.width, panel.height) + 40
                rects.append(CGRect(x: point.x - reach, y: point.y - reach, width: reach * 2, height: reach * 2))
            }
        case .window:
            if let hole = scene.hole { rects.append(hole.insetBy(dx: -4, dy: -4)) }
        }
        return rects.compactMap { rect in
            let clipped = rect.integral.intersection(bounds)
            return clipped.isNull || clipped.isEmpty ? nil : clipped
        }
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let context = NSGraphicsContext.current?.cgContext else { return }
        context.interpolationQuality = .high
        let scene = scene
        let hole = scene.hole
        if scene.showsHighlight {
            highlight.drawLabel(in: bounds, scale: imageSize.width / max(bounds.width, 1))
        }

        switch mode {
        case .area:
            if let selection = visibleSelection, let area = croppedArea {
                if isHolding {
                    SelectionFrame.draw(
                        area, label: sizeText(for: selection), reveal: frameReveal.value(at: CACurrentMediaTime()),
                        in: bounds, context: context
                    )
                } else {
                    context.setStrokeColor(NSColor.white.cgColor)
                    context.setLineWidth(1)
                    context.stroke(area.insetBy(dx: -0.5, dy: -0.5))
                    drawSizeLabel(for: selection)
                }
            }
            if let point = magnifierPoint, let captured { drawMagnifier(at: point, image: captured.image, in: context) }
        case .window:
            if let hole {
                context.setFillColor(Self.accent.withAlphaComponent(0.18).cgColor)
                context.fill(hole)
                context.setStrokeColor(Self.accent.cgColor)
                context.setLineWidth(3)
                context.stroke(hole.insetBy(dx: 1.5, dy: 1.5))
            }
        }

    }

    private func sizeText(for selection: CGRect) -> String {
        let pixels = CaptureGeometry.pixelRect(forSelection: selection, viewSize: bounds.size, imageSize: imageSize)
        return "\(Int(pixels.width)) × \(Int(pixels.height))"
    }

    private func drawSizeLabel(for selection: CGRect) {
        let text = sizeText(for: selection)
        var origin = CGPoint(x: selection.minX, y: selection.minY - 26)
        if origin.y < 4 { origin.y = selection.maxY + 6 }
        drawPill(text, at: origin)
    }

    private func drawMagnifier(at point: CGPoint, image: CGImage, in context: CGContext) {
        let style = Self.magnifierStyle
        let panel = MagnifierRenderer.panelSize(for: style)
        let frame = MagnifierPlacement.frame(for: point, panel: panel, side: shownMagnifierSide(for: point, panel: panel))
        let pixel = CaptureGeometry.pixel(at: point, viewSize: bounds.size, imageSize: imageSize)
        MagnifierRenderer.draw(image: image, pixel: pixel, pixelCount: style.pixelCount, in: frame, context: context)

        if magnifierResize != nil || CACurrentMediaTime() < showStyleUntil {
            let label = "\(Int(style.size)) pt · \(style.pixelCount) px"
            let size = Self.pillSize(label)
            let below = frame.midY < point.y
            let y = below ? max(frame.minY - size.height - 6, 4) : min(frame.maxY + 6, bounds.height - size.height - 4)
            let x = min(max(frame.midX - size.width / 2, 4), bounds.width - size.width - 4)
            drawPill(label, at: CGPoint(x: x, y: y))
        }
    }

    private func shownMagnifierSide(for point: CGPoint, panel: CGSize) -> CGVector {
        if dragStart != nil, let selection {
            preferredMagnifierSide = MagnifierPlacement.awaySide(of: point, from: selection, last: preferredMagnifierSide)
        }
        let target = MagnifierPlacement.side(
            for: point, panel: panel, in: bounds, current: magnifierGlide.heading, preferred: preferredMagnifierSide
        )
        let animates = !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion
        let side = magnifierGlide.side(toward: target, at: CACurrentMediaTime(), animates: animates)
        if magnifierGlide.isGliding, glideLink == nil {
            let link = displayLink(target: self, selector: #selector(glideStep))
            link.add(to: .main, forMode: .common)
            glideLink = link
        }
        return side
    }

    func resetMagnifierMotion() {
        magnifierGlide.reset()
        glideLink?.invalidate()
        glideLink = nil
    }

    func stopMotion() {
        resetMagnifierMotion()
        revealLink?.invalidate()
        revealLink = nil
    }

    @objc private func glideStep() {
        refreshDisplay()
        guard magnifierGlide.isFinished(at: CACurrentMediaTime()) else { return }
        glideLink?.invalidate()
        glideLink = nil
    }

    override func rightMouseDown(with event: NSEvent) {
        guard mode == .area, NSEvent.pressedMouseButtons & 1 == 0 else { return super.rightMouseDown(with: event) }
        let status = CGAssociateMouseAndMouseCursorPosition(0)
        guard status == .success else {
            Self.log.error("Could not hold the cursor for a magnifier resize: \(status.rawValue)")
            return
        }
        magnifierResize = (Self.magnifierStyle, .zero, NSEvent.mouseLocation)
        needsDisplay = true
    }

    override func rightMouseDragged(with event: NSEvent) {
        guard let resize = magnifierResize else { return super.rightMouseDragged(with: event) }
        let drag = resize.start.clampedDrag(CGVector(dx: resize.drag.dx + event.deltaX, dy: resize.drag.dy - event.deltaY))
        magnifierResize = (resize.start, drag, resize.cursor)
        Self.magnifierStyle = resize.start.resized(by: drag)
        needsDisplay = true
    }

    override func rightMouseUp(with event: NSEvent) {
        guard magnifierResize != nil else { return super.rightMouseUp(with: event) }
        endMagnifierResize()
    }

    func endMagnifierResize() {
        guard let resize = magnifierResize else { return }
        magnifierResize = nil
        if NSEvent.mouseLocation != resize.cursor {
            let primaryHeight = NSScreen.screens.first?.frame.height ?? 0
            CGWarpMouseCursorPosition(CGPoint(x: resize.cursor.x, y: primaryHeight - resize.cursor.y))
        }
        let status = CGAssociateMouseAndMouseCursorPosition(1)
        if status != .success { Self.log.error("Could not give the cursor back after a magnifier resize: \(status.rawValue)") }
        Self.magnifierStyle.save()
        showStyleUntil = CACurrentMediaTime() + Self.styleLabelSeconds
        needsDisplay = true
        Task { @MainActor [weak self] in
            try? await Task.sleep(for: .seconds(Self.styleLabelSeconds + 0.05))
            self?.needsDisplay = true
        }
    }

    private static let pillAttributes: [NSAttributedString.Key: Any] = [
        .font: NSFont.monospacedDigitSystemFont(ofSize: 11, weight: .medium),
        .foregroundColor: NSColor.white,
    ]

    private static func pillSize(_ text: String) -> CGSize {
        let size = (text as NSString).size(withAttributes: pillAttributes)
        return CGSize(width: size.width + 12, height: size.height + 6)
    }

    private func drawPill(_ text: String, at origin: CGPoint) {
        let size = Self.pillSize(text)
        let rect = CGRect(origin: origin, size: size)
        NSColor.black.withAlphaComponent(0.75).setFill()
        NSBezierPath(roundedRect: rect, xRadius: 5, yRadius: 5).fill()
        (text as NSString).draw(at: CGPoint(x: rect.minX + 6, y: rect.minY + 3), withAttributes: Self.pillAttributes)
    }
}
