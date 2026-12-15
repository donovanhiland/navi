import AppKit
import NaviCore

@MainActor
enum UsagePrompt {
    static func ask(_ telemetry: Telemetry) {
        let alert = NSAlert()
        alert.messageText = "Share usage with the Navi team?"
        alert.informativeText = """
            Navi sends how often you use each feature, plus your Navi and macOS version. Never what you \
            copy, capture, or say. Everyone with Navi can see this list, with the name you give here. \
            You can change this in Settings, About.
            """
        let field = NSTextField(frame: CGRect(x: 0, y: 0, width: 260, height: 24))
        field.placeholderString = "Your name (optional)"
        field.stringValue = telemetry.name
        alert.accessoryView = field
        alert.addButton(withTitle: "Share")
        alert.addButton(withTitle: "Don't Share")
        alert.window.initialFirstResponder = field
        NSApp.activate()
        let share = alert.runModal() == .alertFirstButtonReturn
        telemetry.name = field.stringValue
        telemetry.isSharing = share
        telemetry.hasAsked = true
    }
}
