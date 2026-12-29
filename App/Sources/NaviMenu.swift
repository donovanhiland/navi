import AppKit
import NaviCapture
import NaviCore
import NaviDictation

@MainActor
final class NaviMenu: NSObject, NSMenuDelegate {
    private unowned let app: AppDelegate
    private let statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
    private let menu = NSMenu()

    init(app: AppDelegate) {
        self.app = app
        super.init()
        statusItem.button?.image = NSImage(systemSymbolName: "sparkle", accessibilityDescription: "Navi")
        menu.delegate = self
        statusItem.menu = menu
    }

    func popUpAtMouse() {
        NSApp.activate()
        menu.popUp(positioning: nil, at: NSEvent.mouseLocation, in: nil)
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        menu.removeAllItems()
        let capture = app.capture

        let ownsKeys = capture.settings.useNaviScreenshotKeys == true
        menu.addItem(item("All-in-One", key: ownsKeys ? "5" : "", [.command, .shift]) { capture.captureAllInOne() })
        menu.addItem(shortcutItem("Pick Color", app.pickColorShortcut) { capture.pickColor() })
        menu.addItem(captureSubmenu(ownsKeys: ownsKeys))
        if app.recording.isRecording {
            menu.addItem(item("Stop Recording", key: "5", [.command, .shift, .option]) { [app] in app.recording.stop() })
        } else {
            menu.addItem(item("Record Screen…", key: "5", [.command, .shift, .option]) { capture.pickRecordingRegion() })
        }
        if app.dictation.isEnabled {
            menu.addItem(item("Paste Last Dictation", key: "v", [.shift, .option]) { [app] in
                app.dictation.pasteLastDictation()
            })
        }
        if app.dictation.savesTraces {
            if let id = app.dictation.lastTraceToFlag {
                menu.addItem(item("Flag Last Dictation") { [app] in app.flagDictation(id: id) })
            } else {
                let unavailable = NSMenuItem(title: "Flag Last Dictation", action: nil, keyEquivalent: "")
                unavailable.isEnabled = false
                menu.addItem(unavailable)
            }
        }
        menu.addItem(.separator())
        menu.addItem(shortcutItem("Open History", app.historyShortcut) { [app] in app.clipboard.togglePanel() })
        if capture.hasCards {
            menu.addItem(item("Close All Cards") { capture.closeAllCards() })
        }
        if capture.hasPins {
            menu.addItem(item("Unlock Pinned Shots") { capture.unlockPins() })
            menu.addItem(item("Close Pinned Shots") { capture.closeAllPins() })
        }
        menu.addItem(.separator())
        if app.updates.isWaiting { menu.addItem(restartToUpdateItem()) }
        menu.addItem(item("Settings…", key: ",", .command) { [app] in app.showSettings() })
        let usage = item("Usage…", key: ",", [.command, .option]) { [app] in app.showSettings(page: .usage) }
        usage.isAlternate = true
        menu.addItem(usage)
        menu.addItem(item("Quit Navi", key: "q", .command) { NSApp.terminate(nil) })
    }

    private func restartToUpdateItem() -> NSMenuItem {
        let title = "Restart to Update"
        guard let reason = app.updates.workHold?.reason else {
            return item(title) { [app] in app.updates.restartToUpdate() }
        }
        let held = NSMenuItem(title: title, action: nil, keyEquivalent: "")
        held.subtitle = reason
        held.isEnabled = false
        return held
    }

    private func captureSubmenu(ownsKeys: Bool) -> NSMenuItem {
        let capture = app.capture
        let submenu = NSMenu()
        submenu.addItem(item("Area", key: ownsKeys ? "4" : "", [.command, .shift]) { capture.captureArea() })
        submenu.addItem(item("Window") { capture.captureWindow() })
        submenu.addItem(item("Fullscreen", key: ownsKeys ? "3" : "", [.command, .shift]) {
            capture.captureFullscreen()
        })
        submenu.addItem(item("Scrolling", key: "4", [.command, .shift, .option]) { capture.captureScrolling() })
        submenu.addItem(item("Text", key: "t", [.command, .shift, .option]) { capture.captureText() })
        submenu.addItem(.separator())
        let timer = NSMenuItem(title: "Self-Timer", action: nil, keyEquivalent: "")
        timer.submenu = NSMenu()
        for seconds in [3, 5, 10] {
            timer.submenu?.addItem(item("\(seconds) Seconds") { capture.captureArea(timer: seconds) })
        }
        submenu.addItem(timer)
        let parent = NSMenuItem(title: "Capture", action: nil, keyEquivalent: "")
        parent.submenu = submenu
        return parent
    }

    private func shortcutItem(
        _ title: String, _ combo: KeyCombo, action: @escaping @MainActor () -> Void
    ) -> NSMenuItem {
        guard combo.keyName.count == 1 else { return item("\(title) (\(combo.display))", action: action) }
        return item(title, key: combo.keyName.lowercased(), combo.cocoaModifiers, action: action)
    }

    private func item(
        _ title: String, key: String = "", _ modifiers: NSEvent.ModifierFlags = [], on: Bool? = nil,
        action: @escaping @MainActor () -> Void
    ) -> NSMenuItem {
        let item = ActionMenuItem(title: title, action: action)
        item.keyEquivalent = key
        item.keyEquivalentModifierMask = modifiers
        if let on { item.state = on ? .on : .off }
        return item
    }
}

@MainActor
private final class ActionMenuItem: NSMenuItem {
    private let handler: @MainActor () -> Void

    init(title: String, action: @escaping @MainActor () -> Void) {
        handler = action
        super.init(title: title, action: #selector(run), keyEquivalent: "")
        target = self
    }

    @available(*, unavailable)
    required init(coder: NSCoder) { fatalError("init(coder:) is not used") }

    @objc private func run() { handler() }
}
