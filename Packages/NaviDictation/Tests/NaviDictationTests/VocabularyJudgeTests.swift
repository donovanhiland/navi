import Testing
@testable import NaviDictation

@Suite("VocabularyJudge")
struct VocabularyJudgeTests {
    let dictionary: Set<String> = [
        "mini", "lint", "main", "mail", "code", "ran", "version", "daytime", "sign", "on", "the", "gym", "desk",
        "cloud", "flare", "fleet", "works", "come", "date", "we've", "web", "sphere", "description", "use",
        "find", "my", "high", "level",
    ]
    func knows(_ word: String) -> Bool { dictionary.contains(word.lowercased()) }

    func swap(
        _ heard: String, _ term: String, learned: Bool = true, soundsLike: Bool = false,
        similarity: Float = 0.8, lead: Float = 0, range: Range<Int> = 0 ..< 0
    ) -> VocabularySwap {
        VocabularySwap(
            heard: heard, term: term, isLearned: learned, matchedSoundsLike: soundsLike,
            similarity: similarity, termScore: lead - 5, heardScore: -5, range: range
        )
    }

    func allows(_ swap: VocabularySwap) -> Bool { VocabularyJudge.allows(swap, isKnownWord: knows) }

    @Test("a learned word never replaces real words, however well it scores", arguments: [
        ("mini", "Miami"), ("lint", "Maint"), ("main", "Maint"), ("mail.", "Mailo"), ("Code", "Xcode"),
        ("ran", "Ryan"), ("version", "Verizon"), ("daytime.", "DATETIME"), ("come date", "Comdata"),
        ("description.", "Desription"),
    ])
    func realWordsStay(heard: String, term: String) {
        #expect(!allows(swap(heard, term, similarity: 0.95, lead: 9)))
    }

    @Test("a learned word replaces a non-word that sounds like it", arguments: [
        ("Superbase", "Supabase"), ("nutbox", "NucBox"), ("condata", "Comdata"), ("Cloudflur.", "Cloudflare"),
    ])
    func nonWordsAreFixed(heard: String, term: String) {
        #expect(allows(swap(heard, term, lead: -2)))
        #expect(!allows(swap(heard, term, lead: -4)))
    }

    @Test("a learned word joins its own split spelling")
    func joins() {
        #expect(allows(swap("gym desk", "Gymdesk")))
        #expect(allows(swap("cloud flare.", "Cloudflare")))
        #expect(allows(swap("docu sign", "DocuSign")))
    }

    @Test("a learned word does not take over an everyday phrase or a contraction")
    func everydayPhrases() {
        #expect(!allows(swap("sign on", "SignOn")))
        #expect(!allows(swap("sign-on", "SignOn")))
        #expect(!allows(swap("we've", "Weve")))
        #expect(!allows(swap("find my", "FindMy")))
        #expect(!allows(swap("high level", "HighLevel")))
        #expect(!allows(swap("web sphere", "WebSphere")))
        #expect(allows(swap("web sphere", "WebSphere", learned: false)))
    }

    @Test("a swap never reaches across a comma or the end of a sentence")
    func pauses() {
        #expect(!allows(swap("gym. Desk", "Gymdesk")))
        #expect(!allows(swap("gym, desk", "Gymdesk", learned: false)))
        #expect(allows(swap("gym desk.", "Gymdesk")))
    }

    @Test("a product name Parakeet spelled with inner capitals counts as real")
    func productNames() {
        #expect(!allows(swap("OpenAI", "OpenAPI", similarity: 0.85, lead: -2)))
    }

    @Test("a refused learned word gives way to the user's own word")
    func runnerUp() {
        let learned = swap("cloud", "Cloudi", similarity: 0.83, lead: 3, range: 4 ..< 9)
        let added = swap("cloud", "Claude", learned: false, similarity: 0.67, lead: 2, range: 4 ..< 9)
        let elsewhere = swap("superbase", "Supabase", similarity: 0.8, range: 20 ..< 29)
        let chosen = VocabularyJudge.chosen(from: [learned], runnersUp: [elsewhere, added], isKnownWord: knows)
        #expect(chosen == [added])
        #expect(VocabularyJudge.chosen(from: [added], runnersUp: [learned], isKnownWord: knows) == [added])
    }

    @Test("a name that ends in s does not get a second one")
    func possessives() {
        #expect(VocabularyJudge.replacement(for: "Jenkin's", term: "Jenkins") == "Jenkins")
        #expect(VocabularyJudge.replacement(for: "superbase's,", term: "Supabase") == "Supabase's,")
    }

    @Test("a plural stays a plural")
    func plurals() {
        #expect(VocabularyJudge.replacement(for: "superbases.", term: "Supabase") == "Supabases.")
        #expect(VocabularyJudge.replacement(for: "supabases", term: "Supabase") == "Supabases")
        #expect(VocabularyJudge.replacement(for: "kubernetis", term: "Kubernetes") == "Kubernetes")
        #expect(VocabularyJudge.replacement(for: "nucbocks", term: "NucBox") == "NucBox")
        #expect(VocabularyJudge.replacement(for: "figmus", term: "Figma") == "Figma")
    }

    @Test("a sounds-like spelling counts only when it is what was heard")
    func soundsLikeIsExact() {
        #expect(VocabularyJudge.saysExactly("Cloud code.", "cloud code"))
        #expect(!VocabularyJudge.saysExactly("clown", "cloud"))
        #expect(!VocabularyJudge.saysExactly("cloud", nil))
    }

    @Test("a phrase needs a closer match than one word, so a neighbor is not swallowed")
    func phrases() {
        #expect(!allows(swap("use superbase", "Supabase", learned: false, similarity: 0.58, lead: 2)))
        #expect(allows(swap("superbase", "Supabase", learned: false, similarity: 0.62, lead: -2)))
    }

    @Test("an added word replaces real words only when the sound clearly says so")
    func addedWords() {
        #expect(!allows(swap("cloud", "Claude", learned: false, lead: 0.4)))
        #expect(allows(swap("cloud", "Claude", learned: false, lead: 2)))
        #expect(allows(swap("sign on", "SignOn", learned: false)))
        #expect(allows(swap("cloud", "Claude", learned: false, soundsLike: true, similarity: 0.3, lead: -2)))
    }

    @Test("words with digits count as real")
    func digits() {
        #expect(!allows(swap("T3", "Tate", lead: 3)))
    }

    @Test("swaps keep the punctuation and the possessive, and leave the rest alone")
    func applying() {
        let text = "Ask “superbase’s” team — then superbase."
        let first = text.utf8Range(of: "superbase’s")
        let last = text.utf8Range(of: "superbase.", last: true)
        let swaps = [swap("superbase’s", "Supabase", range: first), swap("superbase.", "Supabase", range: last)]
        #expect(VocabularyJudge.applying(swaps, to: text) == "Ask “Supabase’s” team — then Supabase.")
    }

    @Test("a range without the period does not double it")
    func noDoublePeriod() {
        let text = "Ship it to superbase."
        let range = text.utf8Range(of: "superbase")
        #expect(VocabularyJudge.applying([swap("superbase.", "Supabase", range: range)], to: text) == "Ship it to Supabase.")
    }

    @Test("a range outside the text changes nothing")
    func badRange() {
        #expect(VocabularyJudge.applying([swap("x", "Supabase", range: 3 ..< 99)], to: "hello") == "hello")
    }
}

private extension String {
    func utf8Range(of part: String, last: Bool = false) -> Range<Int> {
        guard let range = range(of: part, options: last ? .backwards : []) else { return 0 ..< 0 }
        let start = utf8.distance(from: startIndex, to: range.lowerBound)
        return start ..< start + part.utf8.count
    }
}
