import Foundation
import Testing
@testable import NaviDictation

@Suite struct SharedFormattingTests {
    struct Case: Decodable, Sendable, CustomTestStringConvertible {
        let heard: String
        let written: String

        var testDescription: String { heard }
    }

    struct Fixture: Decodable, Sendable {
        let format: [Case]
        let keep: [String]
        let lists: [Case]
        let listsKeep: [String]
        let punctuation: [Case]
        let punctuationKeep: [String]
    }

    static let fixture: Fixture = {
        let file = URL(filePath: #filePath)
            .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
            .deletingLastPathComponent().deletingLastPathComponent()
            .appending(path: "shared-fixtures/dictation/formatting.json")
        do {
            return try JSONDecoder().decode(Fixture.self, from: Data(contentsOf: file))
        } catch {
            fatalError("Could not read \(file.path): \(error)")
        }
    }()

    private func format(_ text: String) -> String {
        DictationFormatter.format(text, with: DictationFormatting(numbers: false))
    }

    @Test(arguments: fixture.format) func formatsTheSharedCases(_ shared: Case) {
        #expect(format(shared.heard) == shared.written)
        #expect(format(shared.written) == shared.written)
    }

    @Test(arguments: fixture.keep) func proseStaysAsSaid(_ text: String) {
        #expect(format(text) == text)
    }

    @Test(arguments: fixture.lists) func listsMatchTheSharedCases(_ shared: Case) {
        #expect(SpokenLists.format(shared.heard) == shared.written)
    }

    @Test(arguments: fixture.listsKeep) func listsLeaveProse(_ text: String) {
        #expect(SpokenLists.format(text) == text)
    }

    @Test(arguments: fixture.punctuation) func punctuationMatchesTheSharedCases(_ shared: Case) {
        #expect(SpokenPunctuation.format(shared.heard) == shared.written)
    }

    @Test(arguments: fixture.punctuationKeep) func punctuationLeavesProse(_ text: String) {
        #expect(SpokenPunctuation.format(text) == text)
    }
}
