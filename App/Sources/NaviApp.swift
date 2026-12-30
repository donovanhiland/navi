import Carbon.HIToolbox
import NaviCapture
import NaviClipboard
import NaviCore
import NaviDictation
import NaviRecording
import SwiftUI
import os

@main
struct NaviApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var appDelegate

    var body: some Scene {
        Settings { EmptyView() }
    }
}

@MainActor
final class AppDelegate: NSObject, NSApplicationDelegate {
    let inbox = Inbox()
    lazy var clipboard = ClipboardFeature(inbox: inbox)
    lazy var capture = CaptureFeature(inbox: inbox)
    let recording = RecordingFeature()
    let updates = AppUpdates()
    lazy var dictation = DictationFeature(inbox: inbox)
    let telemetry = Telemetry()
    private let historyStore = ShortcutStore.history(defaults: .standard)
    private(set) lazy var historyShortcut: KeyCombo = historyStore.load()
    private var historyHotKey: HotKey?
    private let pickColorStore = ShortcutStore.pickColor(defaults: .standard)
    private(set) lazy var pickColorShortcut: KeyCombo = pickColorStore.load()
    private var pickColorHotKey: HotKey?
    private var menuHotKey: HotKey?
    private var extraHotKeys: [HotKey] = []
    private var screenshotHotKeys: [HotKey] = []
    private var pasteLastHotKey: HotKey?
    private var traceNotePanels: [UUID: NSPanel] = [:]
    private lazy var naviMenu = NaviMenu(app: self)
    private lazy var settingsWindow = SettingsWindowController(app: self)
    private lazy var pickColorRecorder = HistoryShortcutRecorder(
        title: "Pick Color shortcut", defaultCombo: .defaultPickColor,
        apply: { [weak self] in self?.setPickColorShortcut($0) ?? .refused },
        onClose: { [weak self] in self?.resumeAfterRecorder() }
    )
    private lazy var shortcutRecorder = HistoryShortcutRecorder(
        title: "History shortcut", defaultCombo: .defaultHistory,
        apply: { [weak self] in self?.setHistoryShortcut($0) ?? .refused },
        onClose: { [weak self] in self?.resumeAfterRecorder() }
    )
    private lazy var talkKeyRecorder = TalkKeyRecorder(
        apply: { [weak self] in self?.setTalkKey($0) ?? .refused },
        onClose: { [weak self] in self?.resumeAfterRecorder() }
    )
    private var signalSources: [any DispatchSourceSignal] = []
    private let logger = Logger(subsystem: "com.donovanhiland.navi", category: "App")

    func applicationDidFinishLaunching(_ notification: Notification) {
        if !CaptureFeature.hasScreenAccess { CaptureFeature.requestScreenAccess(openSettings: false) }
        updates.holds = { [weak self] in self?.updateHolds ?? [.unknown] }
        updates.onProblem = { CaptureFeature.showMessage($0) }
        clipboard.start()
        clipboard.onAnnotate = { [weak self] item in self?.capture.annotate(inboxID: item.id) }
        clipboard.dictationAction = { [weak self] historyID in
            guard let self, let flag = self.dictation.traceFlag(for: historyID) else { return nil }
            return HistoryDictationAction(isFlagged: flag.isFlagged) { [weak self] in
                self?.flagDictation(id: flag.id, historyID: historyID, flagged: !flag.isFlagged)
            }
        }
        _ = naviMenu
        registerHotKeys()
        quitCleanlyOnSignals()
        wireRecording()
        dictation.onProblem = { CaptureFeature.showMessage($0) }
        if dictation.hasChosen {
            dictation.start()
            syncFnKey()
        }
        switch capture.settings.useNaviScreenshotKeys {
        case true?: setUseNaviScreenshotKeys(true)
        case false?: SystemScreenshotShortcuts.giveBack()
        case nil: askAboutScreenshotKeys()
        }
        if !dictation.hasChosen { askAboutTalkToType() }
        if !telemetry.hasAsked { UsagePrompt.ask(telemetry) }
        telemetry.start(inbox: inbox)
        Task { @MainActor [weak self] in
            try? await Task.sleep(for: .seconds(1))
            self?.settingsWindow.prepare()
        }
        if !ClipboardFeature.hasAccessibility {
            ClipboardFeature.requestAccessibility()
        }
    }

    func flagDictation(id: UUID, historyID: UUID? = nil, flagged: Bool = true) {
        dictation.setTraceFlag(flagged, id: id, historyID: historyID) { [weak self] in
            self?.showTraceNote(id: id)
        }
    }

    private func showTraceNote(id: UUID) {
        if let panel = traceNotePanels[id] {
            panel.makeKeyAndOrderFront(nil)
            return
        }
        let panel = NSPanel(
            contentRect: NSRect(x: 0, y: 0, width: 360, height: 148),
            styleMask: [.titled], backing: .buffered, defer: false
        )
        panel.title = "Dictation Flagged"
        panel.isReleasedWhenClosed = false
        panel.hidesOnDeactivate = false
        panel.contentViewController = NSHostingController(rootView: TraceNoteView { [weak self] note in
            guard let self else { return }
            if let note { self.dictation.saveTraceNote(note, id: id) }
            self.traceNotePanels.removeValue(forKey: id)?.close()
        })
        traceNotePanels[id] = panel
        panel.center()
        NSApp.activate()
        panel.makeKeyAndOrderFront(nil)
    }

    private var updateHolds: [UpdateHold] {
        let checks: [(UpdateHold, Bool)] = [
            (.recording, recording.isBusy),
            (.dictation, dictation.isBusy),
            (.editing, capture.isEditing || RecordingFeature.isTrimming || !traceNotePanels.isEmpty),
            (.capture, capture.isCapturing),
            (.saving, capture.isSaving || clipboard.isSaving || dictation.isSavingTrace || inbox.isSaving),
            (.question, asksSomething),
            (.window, clipboard.isPanelOpen || hasOpenWindow),
            (.card, capture.hasCards || dictation.showsPasteCard),
            (.pin, capture.hasPins),
            (.model, DictationFeature.isLoadingModel),
        ]
        return checks.filter(\.1).map(\.0)
    }

    private var asksSomething: Bool {
        let asksAtLaunch = !dictation.hasChosen || !telemetry.hasAsked || capture.settings.useNaviScreenshotKeys == nil
            || !CaptureFeature.hasScreenAccess || !ClipboardFeature.hasAccessibility
        return asksAtLaunch || NSApp.modalWindow != nil || DictationFeature.isAskingPermission
    }

    private var hasOpenWindow: Bool {
        NSApp.keyWindow != nil || NSApp.windows.contains {
            $0.styleMask.contains(.titled) && ($0.isVisible || $0.isMiniaturized)
        }
    }

    func applicationShouldTerminate(_ sender: NSApplication) -> NSApplication.TerminateReply {
        updates.shouldTerminate()
    }

    func applicationWillTerminate(_ notification: Notification) {
        SystemScreenshotShortcuts.giveBack()
        dictation.stop()
        dictation.giveBackFnKey()
        recording.stop()
        inbox.flush()
        telemetry.flush()
    }

    private func askAboutTalkToType() {
        let alert = NSAlert()
        alert.messageText = "Use fn for Talk to Type?"
        alert.informativeText = """
            Hold fn, talk, and let go: Navi types what you said. While Navi runs, a tap on fn does nothing \
            else (no emoji picker). Navi puts the fn key back when it quits. You can pick another key in Settings.
            """
        alert.addButton(withTitle: "Use fn")
        alert.addButton(withTitle: "Not Now")
        NSApp.activate()
        let use = alert.runModal() == .alertFirstButtonReturn
        dictation.start()
        setTalkToType(use)
    }

    func setTalkToType(_ on: Bool) {
        dictation.isEnabled = on
        syncFnKey()
        if on { Task { _ = await DictationFeature.requestPermissions() } }
        updatePasteLastHotKey()
    }

    private func syncFnKey() {
        if dictation.needsFnKey { dictation.borrowFnKey() } else { dictation.giveBackFnKey() }
    }

    func changeTalkKey() {
        suspendForRecorder()
        dictation.borrowFnKey()
        talkKeyRecorder.show(current: dictation.trigger, hint: talkKeyHint)
    }

    private var talkKeyHint: String {
        dictation.tapToggles ? "Tap to start, press again to type." : "Hold to talk. Double-tap to lock."
    }

    private func suspendForRecorder() {
        suspendHotKeys()
        dictation.suspendTrigger()
    }

    private func resumeAfterRecorder() {
        resumeHotKeys()
        syncFnKey()
        dictation.resumeTrigger()
    }

    func setTalkKey(_ trigger: DictationTrigger) -> TalkKeyChange {
        if let combo = trigger.shortcut {
            let reserved = reservedShortcuts(except: "Talk to Type")
            if let error = combo.validate(reserved: reserved, allowsBareFunctionKeys: true) { return .invalid(error) }
            guard let probe = register("Talk to Type", combo, action: {}) else { return .refused }
            probe.unregister()
        }
        dictation.setTrigger(trigger)
        return .applied
    }

    private func updatePasteLastHotKey() {
        pasteLastHotKey?.unregister()
        pasteLastHotKey = nil
        guard dictation.isEnabled else { return }
        pasteLastHotKey = register("Paste Last Dictation", NaviHotKeys.pasteLastDictation) { [weak self] in
            self?.dictation.pasteLastDictation()
        }
    }

    private func wireRecording() {
        recording.onError = { CaptureFeature.showMessage($0.localizedDescription) }
        var tools = VideoTools(
            trim: { [recording] url in await recording.trim(url) },
            makeGIF: { url in try await RecordingFeature.makeGIF(from: url) }
        )
        if RecordingFeature.canMakeSmallFiles {
            tools.makeSmallFile = { url, onProgress in
                try await RecordingFeature.makeSmallFile(from: url, onProgress: onProgress)
            }
        }
        capture.videoTools = tools
        capture.onRecordRequest = { [weak self] region in
            guard let self else { return }
            let target: RecordingRegion = switch region {
            case let .display(id): .display(id)
            case let .area(id, rect): .area(id, rect)
            case let .window(id): .window(id)
            }
            var options = RecordingOptions()
            options.hideDesktopIcons = capture.settings.hideDesktopIcons
            recording.showRecordBar(region: target, options: options) { [weak self] result in
                self?.capture.showRecording(
                    url: result.url, videoURL: result.videoURL, isGIF: result.isGIF, duration: result.duration
                )
            }
        }
    }

    private func registerHotKeys() {
        unregisterHotKeys()
        historyHotKey = makeHistoryHotKey(historyShortcut)
        pickColorHotKey = makePickColorHotKey(pickColorShortcut)
        menuHotKey = register("Navi Menu", NaviHotKeys.menu) { [weak self] in self?.naviMenu.popUpAtMouse() }
        extraHotKeys = [
            register("Capture Text", NaviHotKeys.captureText) { [weak self] in self?.capture.captureText() },
            register("Scrolling Capture", NaviHotKeys.scrollingCapture) { [weak self] in
                self?.capture.captureScrolling()
            },
            register("Record Screen", NaviHotKeys.record) { [weak self] in
                guard let self else { return }
                recording.isRecording ? recording.stop() : capture.pickRecordingRegion()
            },
        ].compactMap(\.self)
        if capture.settings.useNaviScreenshotKeys == true {
            screenshotHotKeys = makeScreenshotHotKeys()
        }
        updatePasteLastHotKey()
    }

    private func unregisterHotKeys() {
        historyHotKey?.unregister()
        pickColorHotKey?.unregister()
        pickColorHotKey = nil
        menuHotKey?.unregister()
        for hotKey in extraHotKeys + screenshotHotKeys { hotKey.unregister() }
        pasteLastHotKey?.unregister()
        pasteLastHotKey = nil
        historyHotKey = nil
        menuHotKey = nil
        extraHotKeys = []
        screenshotHotKeys = []
    }

    func suspendHotKeys() {
        logger.info("Navi shortcuts suspended")
        unregisterHotKeys()
    }

    func resumeHotKeys() {
        Task { @MainActor [weak self] in
            guard let self else { return }
            registerHotKeys()
            logger.info("Navi shortcuts resumed, History on \(self.historyShortcut.display, privacy: .public)")
        }
    }

    func showSettings(page: SettingsPage? = nil) {
        settingsWindow.show(page: page)
    }

    func changeHistoryShortcut() {
        suspendForRecorder()
        shortcutRecorder.show(current: historyShortcut)
    }

    func changePickColorShortcut() {
        suspendForRecorder()
        pickColorRecorder.show(current: pickColorShortcut)
    }

    func reservedShortcuts(except name: String) -> [String: KeyCombo] {
        var reserved = NaviHotKeys.reserved
        reserved["History"] = historyShortcut
        reserved["Pick Color"] = pickColorShortcut
        if let talkKey = dictation.trigger.shortcut { reserved["Talk to Type"] = talkKey }
        reserved[name] = nil
        return reserved
    }

    func setPickColorShortcut(_ combo: KeyCombo) -> HistoryShortcutChange {
        if let error = combo.validate(reserved: reservedShortcuts(except: "Pick Color")) { return .invalid(error) }
        let wasRegistered = pickColorHotKey != nil
        pickColorHotKey?.unregister()
        pickColorHotKey = nil
        guard let hotKey = makePickColorHotKey(combo) else {
            if wasRegistered { pickColorHotKey = makePickColorHotKey(pickColorShortcut) }
            return .refused
        }
        if wasRegistered { pickColorHotKey = hotKey } else { hotKey.unregister() }
        pickColorShortcut = combo
        pickColorStore.store(combo)
        return .applied
    }

    private func makePickColorHotKey(_ combo: KeyCombo) -> HotKey? {
        register("Pick Color", combo) { [weak self] in self?.capture.pickColor() }
    }

    func setHistoryShortcut(_ combo: KeyCombo) -> HistoryShortcutChange {
        if let error = combo.validate(reserved: reservedShortcuts(except: "History")) { return .invalid(error) }
        let wasRegistered = historyHotKey != nil
        historyHotKey?.unregister()
        historyHotKey = nil
        guard let hotKey = makeHistoryHotKey(combo) else {
            if wasRegistered { historyHotKey = makeHistoryHotKey(historyShortcut) }
            return .refused
        }
        if wasRegistered { historyHotKey = hotKey } else { hotKey.unregister() }
        historyShortcut = combo
        historyStore.store(combo)
        return .applied
    }

    private func makeHistoryHotKey(_ combo: KeyCombo) -> HotKey? {
        register("History", combo) { [weak self] in self?.clipboard.togglePanel() }
    }

    func setUseNaviScreenshotKeys(_ use: Bool) {
        capture.settings.useNaviScreenshotKeys = use
        for hotKey in screenshotHotKeys { hotKey.unregister() }
        screenshotHotKeys = []
        guard use else {
            SystemScreenshotShortcuts.giveBack()
            return
        }
        SystemScreenshotShortcuts.takeOver()
        screenshotHotKeys = makeScreenshotHotKeys()
    }

    private func makeScreenshotHotKeys() -> [HotKey] {
        [
            register("Capture Fullscreen", NaviHotKeys.fullscreen) { [weak self] in self?.capture.captureFullscreen() },
            register("Capture Area", NaviHotKeys.area) { [weak self] in self?.capture.captureArea() },
            register("All-in-One", NaviHotKeys.allInOne) { [weak self] in self?.capture.captureAllInOne() },
            register("Capture Fullscreen to Clipboard", NaviHotKeys.fullscreenToClipboard) { [weak self] in
                self?.capture.captureFullscreenToClipboard()
            },
            register("Capture Area to Clipboard", NaviHotKeys.areaToClipboard) { [weak self] in
                self?.capture.captureAreaToClipboard()
            },
        ].compactMap(\.self)
    }

    private func askAboutScreenshotKeys() {
        let alert = NSAlert()
        alert.messageText = "Use Navi for the screenshot keys?"
        alert.informativeText = """
            While Navi runs, ⇧⌘3, ⇧⌘4, and ⇧⌘5 take screenshots with Navi, and ⌃⇧⌘3 and ⌃⇧⌘4 also copy them. Navi turns off the macOS screenshot \
            keys while it runs, and turns them back on when it quits. You can change this in Settings.
            """
        alert.addButton(withTitle: "Use Navi")
        alert.addButton(withTitle: "Not Now")
        NSApp.activate()
        setUseNaviScreenshotKeys(alert.runModal() == .alertFirstButtonReturn)
    }

    private func quitCleanlyOnSignals() {
        for sig in [SIGTERM, SIGINT, SIGHUP] {
            signal(sig, SIG_IGN)
            let source = DispatchSource.makeSignalSource(signal: sig, queue: .main)
            source.setEventHandler { NSApp.terminate(nil) }
            source.resume()
            signalSources.append(source)
        }
    }

    private func register(_ name: String, _ combo: KeyCombo, action: @escaping () -> Void) -> HotKey? {
        guard let hotKey = HotKey(keyCode: combo.keyCode, modifiers: combo.modifiers, action: action) else {
            logger.error("Could not register \(name, privacy: .public). Another app may own it.")
            return nil
        }
        return hotKey
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        clipboard.showPanel()
        return false
    }
}

private struct TraceNoteView: View {
    let finish: (String?) -> Void
    @State private var note = ""
    @FocusState private var editing: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Add a note about this dictation (optional).")
            TextField("What went wrong?", text: $note)
                .focused($editing)
                .onChange(of: note) { _, value in
                    if value.unicodeScalars.count > 500 { note = String(value.unicodeScalars.prefix(500)) }
                }
            HStack {
                Spacer()
                Button("Skip") { finish(nil) }.keyboardShortcut(.cancelAction)
                Button("Save Note") { finish(note) }
                    .keyboardShortcut(.defaultAction)
                    .disabled(note.isEmpty)
            }
        }
        .padding(18)
        .frame(width: 360)
        .onAppear { editing = true }
    }
}
