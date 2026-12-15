import AppKit
import ApplicationServices

enum PasteTarget: Equatable, Sendable {
    case editable
    case nowhere
    case unknown

    struct Focus: Equatable, Sendable {
        var role: String?
        var valueSettable = false
        var selectionSettable = false
    }

    enum Lookup: Equatable, Sendable {
        case focused(Focus)
        case nothingFocused
        case unanswered
    }

    static let textRoles: Set<String> = ["AXTextField", "AXTextArea", "AXComboBox", "AXSearchField"]

    static let nonTextRoles: Set<String> = [
        "AXApplication", "AXWindow", "AXWebArea", "AXScrollArea", "AXImage", "AXStaticText", "AXLink",
        "AXButton", "AXCheckBox", "AXRadioButton", "AXPopUpButton", "AXMenuButton", "AXDisclosureTriangle",
        "AXSlider", "AXToolbar", "AXTabGroup", "AXSplitGroup", "AXSplitter",
    ]

    static func classify(_ lookup: Lookup) -> PasteTarget {
        switch lookup {
        case .unanswered: return .unknown
        case .nothingFocused: return .nowhere
        case .focused(let focus):
            if let role = focus.role, textRoles.contains(role) { return .editable }
            if focus.valueSettable || focus.selectionSettable { return .editable }
            if let role = focus.role, nonTextRoles.contains(role) { return .nowhere }
            return .unknown
        }
    }

    static let retryDelay: Duration = .milliseconds(150)
    private static let messagingTimeout: Float = 0.25
    private static let manualAccessibility = "AXManualAccessibility"

    @MainActor
    static func current() async -> PasteTarget {
        let first = classify(lookUpFocus())
        guard first == .nowhere else { return first }
        try? await Task.sleep(for: retryDelay)
        return classify(lookUpFocus())
    }

    @MainActor
    static func lookUpFocus() -> Lookup {
        guard let app = NSWorkspace.shared.frontmostApplication else { return .unanswered }
        guard app.processIdentifier != ProcessInfo.processInfo.processIdentifier else { return .unanswered }
        let element = AXUIElementCreateApplication(app.processIdentifier)
        AXUIElementSetMessagingTimeout(element, messagingTimeout)
        AXUIElementSetAttributeValue(element, manualAccessibility as CFString, kCFBooleanTrue)
        var value: CFTypeRef?
        let result = AXUIElementCopyAttributeValue(element, kAXFocusedUIElementAttribute as CFString, &value)
        switch result {
        case .success:
            guard let value, CFGetTypeID(value) == AXUIElementGetTypeID() else { return .unanswered }
            return .focused(focus(of: unsafeDowncast(value, to: AXUIElement.self)))
        case .noValue:
            return .nothingFocused
        default:
            return .unanswered
        }
    }

    @MainActor
    private static func focus(of element: AXUIElement) -> Focus {
        AXUIElementSetMessagingTimeout(element, messagingTimeout)
        var role: CFTypeRef?
        AXUIElementCopyAttributeValue(element, kAXRoleAttribute as CFString, &role)
        return Focus(
            role: role as? String,
            valueSettable: isSettable(kAXValueAttribute, on: element),
            selectionSettable: isSettable(kAXSelectedTextRangeAttribute, on: element)
        )
    }

    @MainActor
    private static func isSettable(_ attribute: String, on element: AXUIElement) -> Bool {
        var settable: DarwinBoolean = false
        let result = AXUIElementIsAttributeSettable(element, attribute as CFString, &settable)
        return result == .success && settable.boolValue
    }
}
