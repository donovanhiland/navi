import AppKit
import Observation
import SwiftUI

@MainActor
@Observable
final class PasteFailedModel {
    enum Reason: Equatable {
        case nowhereToPaste
        case needsAccessibility

        var title: String {
            switch self {
            case .nowhereToPaste: "Couldn't paste"
            case .needsAccessibility: "Needs Accessibility"
            }
        }

        var symbol: String {
            switch self {
            case .nowhereToPaste: "rectangle.dashed"
            case .needsAccessibility: "lock"
            }
        }
    }

    var text = ""
    var reason = Reason.nowhereToPaste
    var copied = false
    var isHovered = false
}

struct PasteFailedView: View {
    static let cardWidth: CGFloat = 268
    static let shadowRoom: CGFloat = 8
    static let panelSize = NSSize(width: cardWidth + shadowRoom * 2, height: 104)
    static let copiedHeight: CGFloat = 34

    let model: PasteFailedModel
    var onCopy: () -> Void = {}
    var onClose: () -> Void = {}

    var body: some View {
        Group {
            if model.copied {
                copiedPill.transition(.opacity)
            } else {
                card.transition(.opacity)
            }
        }
        .animation(.easeOut(duration: 0.15), value: model.copied)
        .padding(Self.shadowRoom)
        .frame(width: Self.panelSize.width, height: Self.panelSize.height, alignment: .bottom)
    }

    private var card: some View {
        let shape = RoundedRectangle(cornerRadius: 14, style: .continuous)
        return VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 6) {
                Image(systemName: model.reason.symbol)
                    .font(.system(size: 10, weight: .medium))
                    .foregroundStyle(model.reason == .needsAccessibility ? PillColors.warning : PillColors.muted)
                Text(model.reason.title)
                    .font(.system(size: 11, weight: .medium))
                    .foregroundStyle(PillColors.muted)
                    .lineLimit(1)
                Spacer(minLength: 4)
                CopyButton(action: onCopy)
                CloseButton(action: onClose)
            }
            Text(model.text)
                .font(.system(size: 12))
                .foregroundStyle(PillColors.text)
                .lineLimit(2)
                .truncationMode(.tail)
                .frame(maxWidth: .infinity, alignment: .leading)
                .fixedSize(horizontal: false, vertical: true)
        }
        .padding(.leading, 12)
        .padding(.trailing, 8)
        .padding(.top, 8)
        .padding(.bottom, 10)
        .frame(width: Self.cardWidth)
        .background(shape.fill(PillColors.background))
        .overlay(shape.strokeBorder(PillColors.stroke, lineWidth: 0.5))
        .shadow(color: .black.opacity(0.3), radius: 6, y: 2)
        .onHover { model.isHovered = $0 }
    }

    private var copiedPill: some View {
        HStack(spacing: 7) {
            Image(systemName: "checkmark")
                .font(.system(size: 11, weight: .medium))
                .foregroundStyle(PillColors.success)
            Text("Copied")
                .font(.system(size: 12, weight: .medium))
                .foregroundStyle(PillColors.text)
        }
        .padding(.horizontal, 14)
        .frame(height: Self.copiedHeight)
        .background(Capsule().fill(PillColors.background))
        .overlay(Capsule().strokeBorder(PillColors.stroke, lineWidth: 0.5))
        .shadow(color: .black.opacity(0.3), radius: 6, y: 2)
    }
}

enum PillColors {
    static let background = Color.black.opacity(0.88)
    static let stroke = Color.white.opacity(0.12)
    static let text = Color.white.opacity(0.92)
    static let muted = Color.white.opacity(0.58)
    static let hover = Color.white.opacity(0.12)
    static let pressed = Color.white.opacity(0.2)
    static let success = Color(red: 0.37, green: 0.83, blue: 0.54)
    static let warning = Color(red: 0.95, green: 0.72, blue: 0.29)
}

private struct CopyButton: View {
    let action: () -> Void
    @State private var isHovered = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 5) {
                Image(systemName: "doc.on.doc").font(.system(size: 10, weight: .medium))
                Text("Copy").font(.system(size: 12, weight: .medium))
            }
            .foregroundStyle(PillColors.text)
            .padding(.horizontal, 8)
            .frame(height: 22)
            .background(Capsule().fill(isHovered ? PillColors.pressed : PillColors.hover))
            .contentShape(Capsule())
        }
        .buttonStyle(.plain)
        .onHover { isHovered = $0 }
    }
}

private struct CloseButton: View {
    let action: () -> Void
    @State private var isHovered = false

    var body: some View {
        Button(action: action) {
            Image(systemName: "xmark")
                .font(.system(size: 9, weight: .medium))
                .foregroundStyle(isHovered ? PillColors.text : PillColors.muted)
                .frame(width: 22, height: 22)
                .background(Circle().fill(isHovered ? PillColors.hover : .clear))
                .contentShape(Circle())
        }
        .buttonStyle(.plain)
        .accessibilityLabel("Close")
        .onHover { isHovered = $0 }
    }
}

@MainActor
final class PasteFailedCard {
    static let lifetime: Duration = .seconds(10)
    static let afterHover: Duration = .seconds(3)
    static let copiedLifetime: Duration = .milliseconds(900)
    private static let bottomOffset: CGFloat = 29

    let model = PasteFailedModel()
    private var panel: PasteFailedPanel?
    private var closeTask: Task<Void, Never>?
    private var hoverWatch = false

    var isVisible: Bool { panel?.isVisible == true }

    func show(_ text: String, reason: PasteFailedModel.Reason) {
        model.text = text
        model.reason = reason
        model.copied = false
        model.isHovered = false
        let panel = self.panel ?? makePanel()
        self.panel = panel
        position(panel)
        panel.alphaValue = 0
        panel.orderFrontRegardless()
        NSAnimationContext.runAnimationGroup { context in
            context.duration = 0.12
            panel.animator().alphaValue = 1
        }
        watchHover()
        scheduleClose(after: Self.lifetime)
    }

    func copy() {
        TextInserter.copy(model.text)
        model.copied = true
        scheduleClose(after: Self.copiedLifetime)
    }

    func hide() {
        closeTask?.cancel()
        closeTask = nil
        guard let panel, panel.isVisible else { return }
        NSAnimationContext.runAnimationGroup({ context in
            context.duration = 0.15
            panel.animator().alphaValue = 0
        }, completionHandler: { [weak panel] in
            MainActor.assumeIsolated {
                if let panel, panel.alphaValue == 0 { panel.orderOut(nil) }
            }
        })
    }

    private func scheduleClose(after delay: Duration) {
        closeTask?.cancel()
        closeTask = Task { [weak self] in
            try? await Task.sleep(for: delay)
            guard !Task.isCancelled, let self else { return }
            if self.model.isHovered, !self.model.copied { return }
            self.hide()
        }
    }

    private func watchHover() {
        guard !hoverWatch else { return }
        hoverWatch = true
        withObservationTracking {
            _ = model.isHovered
        } onChange: { [weak self] in
            Task { @MainActor in
                guard let self else { return }
                self.hoverWatch = false
                if !self.model.isHovered, !self.model.copied, self.isVisible {
                    self.scheduleClose(after: Self.afterHover)
                }
                self.watchHover()
            }
        }
    }

    private func makePanel() -> PasteFailedPanel {
        let panel = PasteFailedPanel(size: PasteFailedView.panelSize)
        let view = PasteFailedView(
            model: model,
            onCopy: { [weak self] in self?.copy() },
            onClose: { [weak self] in self?.hide() }
        )
        panel.contentView = FirstMouseHostingView(rootView: view)
        return panel
    }

    private func position(_ panel: NSPanel) {
        let mouse = NSEvent.mouseLocation
        let screen = NSScreen.screens.first { $0.frame.contains(mouse) } ?? NSScreen.main
        guard let area = screen?.visibleFrame else { return }
        let size = panel.frame.size
        let y = area.minY + Self.bottomOffset - PasteFailedView.shadowRoom
        panel.setFrameOrigin(NSPoint(x: area.midX - size.width / 2, y: y))
    }
}

final class PasteFailedPanel: NSPanel {
    init(size: NSSize) {
        super.init(
            contentRect: NSRect(origin: .zero, size: size),
            styleMask: [.borderless, .nonactivatingPanel],
            backing: .buffered,
            defer: false
        )
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
        level = .statusBar
        hidesOnDeactivate = false
        isReleasedWhenClosed = false
        becomesKeyOnlyIfNeeded = true
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
    }

    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }
}

final class FirstMouseHostingView<Content: View>: NSHostingView<Content> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}
