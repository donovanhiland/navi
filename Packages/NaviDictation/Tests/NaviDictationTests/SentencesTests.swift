import Testing
@testable import NaviDictation

struct SentencesTests {
    @Test func splitsAfterEndMarks() {
        #expect(Sentences.split("Hi there. How are you? Great!") == ["Hi there.", "How are you?", "Great!"])
        #expect(Sentences.split("no end mark at all") == ["no end mark at all"])
        #expect(Sentences.split("") == [])
    }

    @Test func keepsDotsInsideWordsAndAbbreviations() {
        #expect(Sentences.split("Go to example.com now. Then 3.5 percent.") == ["Go to example.com now.", "Then 3.5 percent."])
        #expect(Sentences.split("Bring snacks, e.g. chips. Done.") == ["Bring snacks, e.g. chips.", "Done."])
    }

    @Test func joinsWithSpacesButNotAfterLineBreaks() {
        #expect(Sentences.join(["One.", "Two."]) == "One. Two.")
        #expect(Sentences.join(["To do:\n1. Call mom\n", "Then rest."]) == "To do:\n1. Call mom\nThen rest.")
        #expect(Sentences.join(["One.", "", "Two."]) == "One. Two.")
    }

    private func token(_ text: String, _ start: Double, _ end: Double) -> Sentences.Token {
        Sentences.Token(text: text, start: start, end: end)
    }

    @Test func findsFinishedSentencesAndCutsInThePause() {
        let tokens = [
            token("▁Ship", 0.0, 0.3), token("▁it.", 0.3, 0.6),
            token("▁Then", 1.0, 1.2), token("▁rest.", 1.2, 1.5),
            token("▁Now", 1.6, 1.8),
        ]
        let finished = Sentences.finished(text: "Ship it. Then rest. Now", tokens: tokens)
        #expect(finished == Sentences.Finished(sentences: ["Ship it."], cut: 0.8))
    }

    @Test func nothingIsFinishedWithOneSentenceOrNoPause() {
        #expect(Sentences.finished(text: "Ship it.", tokens: [token("▁Ship", 0, 0.3), token("▁it.", 0.3, 0.6)]) == nil)
        let tight = [token("▁Ship", 0, 0.3), token("▁it.", 0.3, 0.6), token("▁Now", 0.62, 0.8)]
        #expect(Sentences.finished(text: "Ship it. Now", tokens: tight) == nil)
    }

    @Test func tokensThatDoNotMatchTheTextGiveNothing() {
        let tokens = [token("▁A.", 0, 0.3), token("▁B", 1, 1.3)]
        #expect(Sentences.finished(text: "A. B. C", tokens: tokens) == nil)
    }

    @Test func aDotInsideAWordPieceIsNotASentenceEnd() {
        let tokens = [
            token("▁example", 0, 0.3), token(".", 0.3, 0.35), token("com", 0.35, 0.6),
            token("▁works.", 0.6, 0.9), token("▁Yes", 1.5, 1.8),
        ]
        let finished = Sentences.finished(text: "example.com works. Yes", tokens: tokens)
        #expect(finished == Sentences.Finished(sentences: ["example.com works."], cut: 1.2))
    }
}

struct CleanupGateTests {
    @Test func cleanSentencesSkipTheModel() {
        #expect(!TextCleaner.needsModel("Can you send me the deck before the meeting tomorrow?"))
        #expect(!TextCleaner.needsModel("The server is down."))
    }

    @Test func messySentencesUseTheModel() {
        #expect(TextCleaner.needsModel("Let's meet at 2 actually 3."))
        #expect(TextCleaner.needsModel("Can you can you check the logs."))
        #expect(TextCleaner.needsModel("It was it was a long day."))
        #expect(TextCleaner.needsModel("To do number one call mom number two pay rent."))
        #expect(TextCleaner.needsModel("Open the file app delegate dot swift."))
        #expect(TextCleaner.needsModel("So we should probably move the launch to next week because the payments thing is not done yet."))
    }
}
