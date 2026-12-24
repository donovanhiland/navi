import Foundation
import Testing
@testable import NaviDictation

@Suite("Vocabulary rules shared with Windows")
struct SharedVocabularyTests {
    struct SwapCase: Decodable {
        let heard: String
        let term: String
        let source: String
        let typed: String?
    }

    struct LearningCase: Decodable {
        let name: String
        let texts: [String]
        let learned: [String]
    }

    struct Fixture: Decodable {
        let unknown: Set<String>
        let swaps: [SwapCase]
        let neighbors: [SwapCase]
        let learning: [LearningCase]
    }

    static let folder = URL(filePath: #filePath)
        .deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
        .deletingLastPathComponent().deletingLastPathComponent()
        .appending(path: "shared-fixtures/dictation")

    static func data(_ name: String) throws -> Data { try Data(contentsOf: folder.appending(path: name)) }

    static func swap(_ test: SwapCase, lead: Float) -> VocabularySwap {
        VocabularySwap(
            heard: test.heard, term: test.term, isLearned: test.source == "learned", matchedSoundsLike: false,
            similarity: VocabularyJudge.closeness(test.heard, test.term), termScore: lead, heardScore: 0,
            range: 0 ..< test.heard.utf8.count
        )
    }

    @Test("right swaps happen even when the sound is a little unsure, and wrong ones never do")
    func swaps() throws {
        let fixture = try JSONDecoder().decode(Fixture.self, from: Self.data("vocabulary.json"))
        let isKnown = { (word: String) in !fixture.unknown.contains(word.lowercased()) }
        #expect(fixture.swaps.count > 30)
        for test in fixture.swaps {
            let swap = Self.swap(test, lead: test.typed == nil ? 9 : -2)
            let allowed = VocabularyJudge.allows(swap, isKnownWord: isKnown)
            #expect(allowed == (test.typed != nil), "\(test.heard) -> \(test.term)")
            guard let typed = test.typed else { continue }
            #expect(VocabularyJudge.applying([swap], to: test.heard) == typed)
        }
        for test in fixture.neighbors {
            #expect(!VocabularyJudge.allows(Self.swap(test, lead: 9), isKnownWord: isKnown), "\(test.heard)")
        }
    }

    @Test("the same words are learned as on Windows")
    func learning() throws {
        let fixture = try JSONDecoder().decode(Fixture.self, from: Self.data("vocabulary.json"))
        for test in fixture.learning {
            let found = WordLearner.sightings(in: test.texts, isKnownWord: { !fixture.unknown.contains($0.lowercased()) })
            #expect(Set(found.map(\.text)) == Set(test.learned), "\(test.name)")
        }
    }

    @Test("a list written by either app reads the same")
    func lists() throws {
        let mac = try JSONDecoder().decode(Vocabulary.self, from: Self.data("vocabulary-list.json"))
        let windows = try JSONDecoder().decode(Vocabulary.self, from: Self.data("vocabulary-list-windows.json"))
        #expect(mac == windows)
        #expect(mac.terms.map(\.text) == ["Navi Dev", "Cloudflare"])
        #expect(mac.learnedRules == 1)
    }
}
