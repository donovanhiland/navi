import AppKit
import NaviCore
import Observation
import SwiftUI

enum RecordingFormat {
    case gif
    case video
}

@MainActor
@Observable
final class RecordBarModel {
    var options: RecordingOptions
    private(set) var region: RecordingRegion
    var widthText = ""
    var heightText = ""

    private let displayID: CGDirectDisplayID
    let displayFrame: CGRect
    let scale: CGFloat
    private var windowFrame: CGRect?

    @ObservationIgnored var onRegionChange: (() -> Void)?
    @ObservationIgnored var onCameraChange: ((Bool) -> Void)?
    @ObservationIgnored var onStart: ((RecordingFormat) -> Void)?
    @ObservationIgnored var onCancel: (() -> Void)?

    var canResize: Bool {
        if case .window = region { return false }
        return true
    }

    init?(region: RecordingRegion, options: RecordingOptions) {
        guard let resolved = ResolvedRegion.resolve(region) else { return nil }
        self.region = region
        self.options = options
        displayID = resolved.displayID
        displayFrame = resolved.displayFrame
        scale = resolved.scale
        if case .window = region { windowFrame = resolved.frame }
        syncSizeText()
    }

    var cocoaFrame: CGRect? { ResolvedRegion.resolve(region)?.frame }

    func toggleMicrophone() {
        if options.microphone {
            options.microphone = false
            return
        }
        Task {
            options.microphone = await Permissions.microphone()
        }
    }

    func useFullscreen() {
        region = .display(displayID)
        syncSizeText()
        onRegionChange?()
    }

    func applyTypedSize() {
        guard canResize, let width = Int(widthText), let height = Int(heightText), width > 0, height > 0 else {
            syncSizeText()
            return
        }
        let current = localArea
        let area = RecordingMath.resizedArea(current, toPixelWidth: width, height: height, scale: scale, displaySize: displayFrame.size)
        region = .area(displayID, area)
        syncSizeText()
        onRegionChange?()
    }

    var overlayShape: RegionOverlayView.Shape? {
        guard let frame = cocoaFrame else { return nil }
        let rect = frame.offsetBy(dx: -displayFrame.minX, dy: -displayFrame.minY)
        if case .window = region { return RegionOverlayView.Shape(rect: rect, isWindow: true) }
        return RegionOverlayView.Shape(rect: rect, isWindow: false)
    }

    func pixelLabel(for viewRect: CGRect) -> String {
        RecordingMath.pixelSizeLabel(points: viewRect.size, scale: scale)
    }

    func setArea(viewRect: CGRect) {
        let area = RecordingMath.localArea(forView: viewRect, displaySize: displayFrame.size)
        region = .area(displayID, area)
        syncSizeText()
        onRegionChange?()
    }

    var isFullscreen: Bool {
        if case .display = region { return true }
        return false
    }

    func start(_ format: RecordingFormat) {
        applyTypedSize()
        onStart?(format)
    }

    private var localArea: CGRect {
        switch region {
        case .area(_, let rect): rect
        case .display, .window: CGRect(origin: .zero, size: displayFrame.size)
        }
    }

    private func syncSizeText() {
        let size: CGSize
        switch region {
        case .window: size = windowFrame?.size ?? .zero
        default: size = localArea.size
        }
        widthText = String(Int((size.width * scale).rounded()))
        heightText = String(Int((size.height * scale).rounded()))
    }
}

struct RecordBarView: View {
    @Bindable var model: RecordBarModel

    var body: some View {
        HStack(spacing: 4) {
            BarItem(
                "Mic", symbol: model.options.microphone ? "mic.fill" : "mic.slash",
                tip: model.options.microphone ? "Microphone on" : "Microphone off", isOn: model.options.microphone
            ) { model.toggleMicrophone() }
            optionsMenu
            BarDivider()
            sizeFields
            BarItem("Fullscreen", symbol: "rectangle.inset.filled", tip: "Record the whole display", isOn: model.isFullscreen) {
                model.useFullscreen()
            }
            BarDivider()
            BarActionButton("GIF", symbol: "photo.stack", color: Color.white.opacity(0.14), tip: "Record a GIF") {
                model.start(.gif)
            }
            BarActionButton("Record", symbol: "record.circle.fill", color: .red, tip: "Record a video") {
                model.start(.video)
            }
            BarCancelButton { model.onCancel?() }
                .padding(.leading, 4)
        }
        .barChrome()
        .fixedSize()
        .onChange(of: model.options.camera) { _, isOn in model.onCameraChange?(isOn) }
    }

    private var optionsMenu: some View {
        Menu {
            Toggle("Computer audio", isOn: $model.options.computerAudio)
            Toggle("Camera", isOn: $model.options.camera)
            Toggle("Show clicks", isOn: $model.options.showClicks)
            Toggle("Show keystrokes", isOn: $model.options.showKeystrokes)
            Toggle("Hide desktop icons", isOn: $model.options.hideDesktopIcons)
            Toggle("Mute notifications", isOn: $model.options.muteNotifications)
            Divider()
            Picker("Frame rate", selection: $model.options.framesPerSecond) {
                Text("30 fps").tag(30)
                Text("60 fps").tag(60)
            }
        } label: {
            BarItemLabel("Options", symbol: "slider.horizontal.3", isOn: false)
        }
        .menuStyle(.button)
        .buttonStyle(.plain)
        .menuIndicator(.hidden)
        .fixedSize()
        .hoverTip("Recording options")
    }

    private var sizeFields: some View {
        HStack(spacing: 4) {
            sizeField($model.widthText, label: "Width in pixels")
            Text("×").font(.system(size: 12)).foregroundStyle(.secondary)
            sizeField($model.heightText, label: "Height in pixels")
        }
        .padding(.horizontal, 6)
        .disabled(!model.canResize)
        .opacity(model.canResize ? 1 : 0.5)
        .hoverTip(model.canResize ? "Size in pixels. Return to apply" : "A window keeps its own size")
    }

    private func sizeField(_ text: Binding<String>, label: String) -> some View {
        TextField("", text: text)
            .textFieldStyle(.plain)
            .multilineTextAlignment(.center)
            .font(.system(size: 13, weight: .medium).monospacedDigit())
            .frame(width: 52, height: BarStyle.actionHeight)
            .background(Color.primary.opacity(0.08), in: RoundedRectangle(cornerRadius: 8))
            .onSubmit { model.applyTypedSize() }
            .accessibilityLabel(label)
    }
}

private final class BarPanel: NSPanel {
    var onCancel: (() -> Void)?
    override var canBecomeKey: Bool { true }
    override func cancelOperation(_ sender: Any?) { onCancel?() }
}

@MainActor
final class RecordBarController {
    let model: RecordBarModel
    private let barPanel: BarPanel
    private let overlayPanel: RegionOverlayPanel
    private let hosting: BarHostingView<RecordBarView>
    private var escapeMonitor: Any?

    init?(region: RecordingRegion, options: RecordingOptions) {
        guard let model = RecordBarModel(region: region, options: options) else { return nil }
        self.model = model

        hosting = BarHostingView(rootView: RecordBarView(model: model))
        let size = hosting.fittingSize
        barPanel = BarPanel(
            contentRect: CGRect(origin: .zero, size: size),
            styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false
        )
        barPanel.contentView = hosting
        Self.configure(barPanel, level: RegionOverlayPanel.barLevel, hasShadow: true)

        let overlayView = RegionOverlayView(frame: CGRect(origin: .zero, size: model.displayFrame.size))
        overlayPanel = RegionOverlayPanel(screenFrame: model.displayFrame, view: overlayView)
        overlayView.pixelLabel = { [weak model] rect in model?.pixelLabel(for: rect) ?? "" }
        overlayView.onCommit = { [weak model] rect in model?.setArea(viewRect: rect) }

        model.onRegionChange = { [weak self] in self?.layout() }
        barPanel.onCancel = { [weak model] in model?.onCancel?() }
        overlayView.onDragChange = { [weak self] isDragging in self?.setBarHidden(isDragging) }
    }

    private static func configure(_ panel: NSPanel, level: NSWindow.Level, hasShadow: Bool) {
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = hasShadow
        panel.isFloatingPanel = true
        panel.level = level
        panel.hidesOnDeactivate = false
        panel.isReleasedWhenClosed = false
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .ignoresCycle]
    }

    var windowIDs: Set<CGWindowID> {
        Set([barPanel, overlayPanel].compactMap { $0.windowNumber > 0 ? CGWindowID(exactly: $0.windowNumber) : nil })
    }

    func show() {
        BackgroundCursor.setEnabled(true)
        layout()
        overlayPanel.orderFrontRegardless()
        barPanel.orderFrontRegardless()
        barPanel.makeKeyAndOrderFront(nil)
        escapeMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak model] event in
            if event.keyCode == 53 {
                MainActor.assumeIsolated { model?.onCancel?() }
                return nil
            }
            return event
        }
    }

    func close() {
        if let escapeMonitor { NSEvent.removeMonitor(escapeMonitor) }
        escapeMonitor = nil
        overlayPanel.overlayView.cancelDrag()
        barPanel.orderOut(nil)
        overlayPanel.orderOut(nil)
        overlayPanel.overlayView.stopMotion()
        NSCursor.arrow.set()
        BackgroundCursor.setEnabled(false)
    }

    private func setBarHidden(_ hidden: Bool) {
        NSAnimationContext.runAnimationGroup { context in
            context.duration = NSWorkspace.shared.accessibilityDisplayShouldReduceMotion ? 0 : Self.barFadeSeconds
            barPanel.animator().alphaValue = hidden ? 0 : 1
        }
        barPanel.ignoresMouseEvents = hidden
    }

    private static let barFadeSeconds: TimeInterval = 0.12

    private func layout() {
        guard model.cocoaFrame != nil else { return }
        overlayPanel.overlayView.shape = model.overlayShape
        barPanel.setFrame(RecordingMath.barFrame(barSize: barPanel.frame.size, screen: model.displayFrame), display: true)
    }
}
