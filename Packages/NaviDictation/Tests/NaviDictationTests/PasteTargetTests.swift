import Testing

@testable import NaviDictation

struct PasteTargetTests {
    @Test(arguments: ["AXTextField", "AXTextArea", "AXComboBox", "AXSearchField"])
    func textRolesTakeThePaste(role: String) {
        #expect(PasteTarget.classify(.focused(.init(role: role))) == .editable)
    }

    @Test func nothingFocusedHasNowhereToPaste() {
        #expect(PasteTarget.classify(.nothingFocused) == .nowhere)
    }

    @Test func anAppThatDoesNotAnswerStillGetsThePaste() {
        #expect(PasteTarget.classify(.unanswered) == .unknown)
    }

    @Test(arguments: ["AXWebArea", "AXWindow", "AXButton", "AXImage", "AXScrollArea", "AXStaticText"])
    func plainElementsHaveNowhereToPaste(role: String) {
        #expect(PasteTarget.classify(.focused(.init(role: role))) == .nowhere)
    }

    @Test func aSettableValueIsEditableWhateverItsRole() {
        #expect(PasteTarget.classify(.focused(.init(role: "AXGroup", valueSettable: true))) == .editable)
        #expect(PasteTarget.classify(.focused(.init(role: "AXWebArea", selectionSettable: true))) == .editable)
    }

    @Test(arguments: ["AXGroup", "AXTable", "AXList", "AXOutline", "AXUnknown"])
    func elementsThatMayTakeAPasteAreNotBlocked(role: String) {
        #expect(PasteTarget.classify(.focused(.init(role: role))) == .unknown)
    }

    @Test func aMissingRoleIsNotBlocked() {
        #expect(PasteTarget.classify(.focused(.init(role: nil))) == .unknown)
    }
}
