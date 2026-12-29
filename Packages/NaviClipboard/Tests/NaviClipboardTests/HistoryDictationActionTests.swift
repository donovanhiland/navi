import Foundation
import NaviCore
import Testing
@testable import NaviClipboard

@MainActor
struct HistoryDictationActionTests {
    @Test func onlyMatchingDictationRowsOfferAnAction() throws {
        let directory = FileManager.default.temporaryDirectory.appending(path: UUID().uuidString)
        let inbox = Inbox(directory: directory)
        defer {
            inbox.flush()
            try? FileManager.default.removeItem(at: directory)
        }
        let text = try #require(inbox.add(text: "A clipboard item."))
        let dictated = try #require(inbox.add(text: "A dictation.", kind: .dictation))
        var lookedUp: [UUID] = []
        var actedOn: [UUID] = []

        let lookup: (UUID) -> HistoryDictationAction? = { id in
            lookedUp.append(id)
            guard id == dictated.id else { return nil }
            return HistoryDictationAction(isFlagged: false) { actedOn.append(id) }
        }
        #expect(HistoryDictationAction.resolve(text, lookup: lookup) == nil)
        #expect(lookedUp.isEmpty)
        #expect(HistoryDictationAction.resolve(dictated, lookup: { _ in nil }) == nil)
        let action = try #require(HistoryDictationAction.resolve(dictated, lookup: lookup))
        #expect(lookedUp == [dictated.id])
        #expect(actedOn.isEmpty)
        #expect(!action.isFlagged)
        action.perform()
        #expect(actedOn == [dictated.id])
        #expect(HistoryDictationAction.resolve(dictated, lookup: { _ in .init(isFlagged: true) {} })?.isFlagged == true)
    }
}
