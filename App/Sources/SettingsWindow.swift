import AppKit
import NaviCapture
import NaviClipboard
import NaviCore
import NaviDictation
import SwiftUI
import os

private final class SettingsNSWindow: NSWindow {
    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        let flags = event.modifierFlags.intersection(.deviceIndependentFlagsMask)
        if flags == .command, event.charactersIgnoringModifiers == "w" {
            performClose(nil)
            return true
        }
        return super.performKeyEquivalent(with: event)
    }
}

@MainActor
final class SettingsWindowController: NSObject, NSWindowDelegate {
    private unowned let app: AppDelegate
    private let model = SettingsModel()
    private lazy var window: NSWindow = makeWindow()
    private let logger = Logger(subsystem: "com.donovanhiland.navi", category: "Settings")
    private static let autosaveName = "NaviSettings"

    init(app: AppDelegate) {
        self.app = app
        super.init()
        configure()
    }

    func prepare() {
        _ = window
    }

    func show(page: SettingsPage? = nil) {
        if let page { model.page = page }
        if model.page == .talkToType { model.refreshTraceDirectory() }
        if page == .usage { model.showsUsage = true }
        model.color = colorToggles()
        model.colorChoices = colorChoices()
        model.pickColorShortcut = { [app] in app.pickColorShortcut.display }
        model.changePickColorShortcut = { [app] in app.changePickColorShortcut() }
        model.talkToType = talkToTypeToggles()
        model.talkToTypeOptions = talkToTypeOptions()
        model.refresh()
        let window = window
        if !window.isVisible, !window.setFrameUsingName(Self.autosaveName) {
            window.center()
        }
        logger.info("Settings opened on \(self.model.page.rawValue, privacy: .public)")
        NSApp.activate()
        window.makeKeyAndOrderFront(nil)
    }

    func windowDidBecomeKey(_ notification: Notification) {
        model.talkToType = talkToTypeToggles()
        model.talkToTypeOptions = talkToTypeOptions()
        model.refresh()
    }

    private func makeWindow() -> NSWindow {
        let hosting = NSHostingController(rootView: SettingsView(model: model))
        hosting.sizingOptions = []
        let window = SettingsNSWindow(
            contentRect: CGRect(origin: .zero, size: SettingsMetrics.size),
            styleMask: [.titled, .closable, .miniaturizable, .resizable, .fullSizeContentView],
            backing: .buffered,
            defer: false
        )
        window.contentViewController = hosting
        window.title = "Navi Settings"
        window.toolbarStyle = .unified
        window.setContentSize(SettingsMetrics.size)
        window.contentMinSize = SettingsMetrics.size
        window.isReleasedWhenClosed = false
        window.collectionBehavior = [.moveToActiveSpace]
        window.setFrameAutosaveName(Self.autosaveName)
        window.delegate = self
        return window
    }

    private func configure() {
        let settings = app.capture.settings
        model.captureKeys = captureKeyToggles()
        model.afterShot = afterShotToggles()
        model.whileCapturing = [
            .init(
                id: "hideDesktopIcons", title: "Hide Desktop Icons",
                detail: "Leaves Finder's icons out of shots; the real desktop does not change",
                get: { settings.hideDesktopIcons }, set: { settings.hideDesktopIcons = $0 }
            ),
        ]
        model.talkToType = talkToTypeToggles()
        model.talkToTypeOptions = talkToTypeOptions()
        model.talkToTypeChoices = talkToTypeChoices()
        let dictation = app.dictation
        model.vocabulary = dictation.vocabulary
        model.refreshTraceDirectory = { dictation.refreshTraceDirectory() }
        model.hasTraceDirectory = { dictation.hasTraceDirectory }
        model.traceProblem = { dictation.traceProblem }
        model.isClearingTraces = { dictation.isClearingTraces }
        model.revealTraces = { dictation.revealTraces() }
        model.clearTraces = { dictation.clearTraces() }
        model.permissions = permissions()
        model.saveFolder = { settings.saveFolder }
        model.followsSystemSaveFolder = { settings.saveFolderOverride == nil }
        model.chooseSaveFolder = { [weak self] in self?.chooseSaveFolder() }
        model.resetSaveFolder = { [weak self] in
            settings.saveFolderOverride = nil
            self?.model.refresh()
        }
        model.talkKey = { [app] in app.dictation.trigger.name }
        model.changeTalkKey = { [app] in app.changeTalkKey() }
        model.historyShortcut = { [app] in app.historyShortcut.display }
        model.changeHistoryShortcut = { [app] in app.changeHistoryShortcut() }
        model.clearHistory = { [app] in app.inbox.clearUnpinned() }
        model.isUpdateWaiting = { [app] in app.updates.isWaiting }
        model.restartToUpdate = { [app] in app.updates.restartToUpdate() }
        #if DEBUG
        model.checkForUpdates = {
            guard let releases = URL(string: "https://github.com/donovanhiland/navi/releases") else { return }
            NSWorkspace.shared.open(releases)
        }
        #else
        model.checkForUpdates = { [app, model] in
            if app.updates.isWaiting { model.refresh() } else { app.updates.checkForUpdates() }
        }
        #endif
        let telemetry = app.telemetry
        model.usageSharing = [
            .init(
                id: "shareUsage", title: "Share Usage",
                detail: "Counts how often each feature is used, with no name attached. Never what you capture, copy, or say.",
                get: { telemetry.isSharing }, set: { telemetry.isSharing = $0 }
            ),
        ]
        model.fetchUsage = { try await telemetry.fetchUsage() }
    }

    private func chooseSaveFolder() {
        let settings = app.capture.settings
        let picker = NSOpenPanel()
        picker.canChooseFiles = false
        picker.canChooseDirectories = true
        picker.canCreateDirectories = true
        picker.allowsMultipleSelection = false
        picker.prompt = "Use Folder"
        picker.directoryURL = settings.saveFolder
        picker.beginSheetModal(for: window) { [weak self] response in
            MainActor.assumeIsolated {
                guard response == .OK, let url = picker.url else { return }
                settings.saveFolderOverride = url
                self?.logger.info("Save folder set to \(url.path, privacy: .public)")
                self?.model.refresh()
            }
        }
    }

    private func colorChoices() -> [SettingsModel.Choice] {
        let settings = app.capture.settings
        return [
            .init(
                id: "colorFormat", title: "Copy As",
                options: ColorFormat.allCases.map { .init(id: $0.rawValue, title: $0.title) },
                get: { settings.colorFormat.rawValue },
                set: { settings.colorFormat = ColorFormat(rawValue: $0) ?? .standard }
            ),
            .init(
                id: "pickSound", title: "Sound",
                options: PickSound.allCases.map { .init(id: $0.rawValue, title: $0.title) },
                get: { settings.pickSound.rawValue },
                set: {
                    let sound = PickSound(rawValue: $0) ?? .standard
                    settings.pickSound = sound
                    CaptureFeature.preview(sound)
                }
            ),
        ]
    }

    private func colorToggles() -> [SettingsModel.Toggle] {
        let settings = app.capture.settings
        return [
            .init(
                id: "keepsPickingColors", title: "Keep Picking",
                detail: "Stays open for more clicks; Esc closes",
                get: { settings.keepsPickingColors }, set: { settings.keepsPickingColors = $0 }
            ),
        ]
    }

    private func captureKeyToggles() -> [SettingsModel.Toggle] {
        let settings = app.capture.settings
        return [
            .init(
                id: "screenshotKeys", title: "Navi Screenshot Keys",
                detail: "⇧⌘3, ⇧⌘4, ⇧⌘5 open Navi, not macOS",
                get: { settings.useNaviScreenshotKeys == true },
                set: { [app] in app.setUseNaviScreenshotKeys($0) }
            ),
        ]
    }

    private func afterShotToggles() -> [SettingsModel.Toggle] {
        let settings = app.capture.settings
        return [
            .init(
                id: "copyToClipboard", title: "Copy to Clipboard",
                get: { settings.copyToClipboard }, set: { settings.copyToClipboard = $0 }
            ),
            .init(
                id: "editAfterCapture", title: "Mark Up Before Copying",
                detail: "Area shots open the markup tools in place",
                get: { settings.editAfterCapture }, set: { settings.editAfterCapture = $0 }
            ),
        ]
    }

    private func talkToTypeToggles() -> [SettingsModel.Toggle] {
        let dictation = app.dictation
        let key = dictation.trigger.name
        return [
            .init(
                id: "talkToType", title: "Hold \(key) to Talk",
                detail: "Let go and Navi types what you said",
                get: { dictation.isEnabled }, set: { [app] in app.setTalkToType($0) }
            ),
        ]
    }

    private func talkToTypeOptions() -> [SettingsModel.Toggle] {
        let dictation = app.dictation
        let isOn: @MainActor () -> Bool = { dictation.isEnabled }
        let key = dictation.trigger.name
        return [
            .init(
                id: "tapToggles", title: "Tap \(key) to Start and Stop",
                detail: "One tap locks; the next press types",
                get: { dictation.tapToggles }, set: { dictation.tapToggles = $0 }, isShown: isOn
            ),
            .init(
                id: "showsLiveText", title: "Show Words While Talking",
                detail: "Live words in the pill",
                get: { dictation.showsLiveText }, set: { dictation.showsLiveText = $0 }, isShown: isOn
            ),
            .init(
                id: "keepsMicrophoneReady", title: "Keep Microphone Ready",
                detail: "Faster start; the mic dot stays on",
                get: { dictation.keepsMicrophoneReady }, set: { dictation.keepsMicrophoneReady = $0 },
                isShown: isOn
            ),
            .init(
                id: "keepsHeadphoneSound", title: "Keep Headphone Sound Clear",
                detail: "Uses the Mac's mic with Bluetooth headphones",
                get: { dictation.keepsHeadphoneSound }, set: { dictation.keepsHeadphoneSound = $0 },
                isShown: isOn
            ),
            .init(
                id: "learnsWords", title: "Learn Words from Clipboard",
                detail: "Names and terms you copy help Parakeet hear them",
                get: { dictation.learnsWords }, set: { dictation.learnsWords = $0 }, isShown: isOn
            ),
            .init(
                id: "writesNumbersAsDigits", title: "Write Numbers as Digits",
                detail: "Twenty five dollars becomes $25; one idea stays one",
                get: { dictation.writesNumbersAsDigits }, set: { dictation.writesNumbersAsDigits = $0 },
                isShown: isOn
            ),
            .init(
                id: "formatsLists", title: "Format Spoken Lists",
                detail: "First, second or bullet make list lines; new line breaks",
                get: { dictation.formatsLists }, set: { dictation.formatsLists = $0 }, isShown: isOn
            ),
            .init(
                id: "writesSpokenPunctuation", title: "Spoken Punctuation",
                detail: "Comma, period, question mark, and dot com become marks",
                get: { dictation.writesSpokenPunctuation }, set: { dictation.writesSpokenPunctuation = $0 },
                isShown: isOn
            ),
            .init(
                id: "saveTraces", title: "Save Dictation Traces",
                detail: "Keeps speech audio, transcript and cleanup steps, the front app’s name and identifier, and vocabulary including learned words in files on this Mac. Anyone with access to your account can read them.",
                get: { dictation.savesTraces }, set: { dictation.savesTraces = $0 }, isShown: isOn
            ),
        ]
    }

    private func talkToTypeChoices() -> [SettingsModel.Choice] {
        let dictation = app.dictation
        return [
            .init(
                id: "pillGlow", title: "Pill Look",
                options: PillGlowStyle.allCases.map { .init(id: $0.rawValue, title: $0.title) },
                get: { dictation.pillGlow.rawValue },
                set: { dictation.pillGlow = PillGlowStyle(rawValue: $0) ?? .standard },
                isShown: { dictation.isEnabled }
            ),
        ]
    }

    private func permissions() -> [SettingsModel.Permission] {
        [
            .init(
                id: "accessibility", title: "Accessibility",
                detail: "Paste from history and type dictated text",
                isGranted: { ClipboardFeature.hasAccessibility },
                request: { ClipboardFeature.requestAccessibility() }
            ),
            .init(
                id: "screen", title: "Screen Recording",
                detail: "Screenshots and recordings",
                isGranted: { CaptureFeature.hasScreenAccess },
                request: { CaptureFeature.requestScreenAccess() }
            ),
            .init(
                id: "microphone", title: "Microphone and Speech",
                detail: "Talk to type and recording audio",
                isGranted: { DictationPermissions.allGranted },
                request: { [weak self] in
                    Task { @MainActor in
                        _ = await DictationFeature.requestPermissions()
                        self?.model.refresh()
                    }
                }
            ),
        ]
    }
}
