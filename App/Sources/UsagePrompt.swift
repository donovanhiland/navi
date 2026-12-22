import AppKit
import NaviCore

@MainActor
enum UsagePrompt {
    static func ask(_ telemetry: Telemetry) {
        let alert = NSAlert()
        alert.messageText = "Share usage with the Navi team?"
        alert.informativeText = """
            Navi counts how often each feature is used, plus your Navi and macOS version, with no name \
            attached. Never what you copy, capture, or say. You can change this in Settings, About.
            """
        alert.addButton(withTitle: "Share")
        alert.addButton(withTitle: "Don't Share")
        NSApp.activate()
        let share = alert.runModal() == .alertFirstButtonReturn
        telemetry.isSharing = share
        telemetry.hasAsked = true
    }
}
