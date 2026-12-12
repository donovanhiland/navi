import Foundation

struct VocabularySwap: Equatable, Sendable {
    let heard: String
    let term: String
    let isLearned: Bool
    let matchedSoundsLike: Bool
    let similarity: Float
    let termScore: Float
    let heardScore: Float
    let range: Range<Int>
}

enum VocabularyJudge {
    static let minimumSimilarity: Float = 0.6
    static let minimumPhraseSimilarity: Float = 0.7
    static let minimumLearnedLead: Float = -3
    static let minimumRealWordLead: Float = 1.5
    static let pauseMarks: Set<Character> = [".", ",", "!", "?", ";", ":"]

    static func allows(_ swap: VocabularySwap, isKnownWord: (String) -> Bool) -> Bool {
        let heard = words(in: swap.heard)
        guard !heard.isEmpty, !crossesPause(swap.heard) else { return false }
        let isRealSpeech = heard.allSatisfy { isReal($0, isKnownWord: isKnownWord) }
        if letters(heard.joined()) == letters(swap.term) {
            return allowsRespelling(swap, heard: heard, isRealSpeech: isRealSpeech)
        }
        if swap.matchedSoundsLike { return true }
        guard swap.similarity >= (heard.count > 1 ? minimumPhraseSimilarity : minimumSimilarity) else { return false }
        let lead = swap.termScore - swap.heardScore
        if swap.isLearned { return !isRealSpeech && lead >= minimumLearnedLead }
        return !isRealSpeech || lead >= minimumRealWordLead
    }

    static func chosen(
        from winners: [VocabularySwap], runnersUp: [VocabularySwap], isKnownWord: (String) -> Bool
    ) -> [VocabularySwap] {
        let allowed = winners.filter { allows($0, isKnownWord: isKnownWord) }
        let rejected = winners.filter { !allowed.contains($0) }
        return runnersUp
            .filter { runnerUp in rejected.contains { $0.range.overlaps(runnerUp.range) } }
            .filter { allows($0, isKnownWord: isKnownWord) }
            .sorted { $0.similarity > $1.similarity }
            .reduce(allowed) { chosen, swap in
                chosen.contains { $0.range.overlaps(swap.range) } ? chosen : chosen + [swap]
            }
    }

    static func heardWords(in swaps: [VocabularySwap]) -> Set<String> {
        Set(swaps.flatMap { words(in: $0.heard) })
    }

    static func applying(_ swaps: [VocabularySwap], to text: String) -> String {
        swaps.sorted { $0.range.lowerBound > $1.range.lowerBound }.reduce(text) { text, swap in
            guard let heard = phrase(in: text, range: swap.range),
                  let before = phrase(in: text, range: 0 ..< swap.range.lowerBound),
                  let after = phrase(in: text, range: swap.range.upperBound ..< text.utf8.count)
            else { return text }
            return before + replacement(for: heard, term: swap.term) + after
        }
    }

    static func phrase(in text: String, range: Range<Int>) -> String? {
        let bytes = Array(text.utf8)
        guard range.lowerBound >= 0, range.upperBound <= bytes.count else { return nil }
        return String(bytes: bytes[range], encoding: .utf8)
    }

    static func replacement(for heard: String, term: String) -> String {
        let leading = heard.prefix { !$0.isLetter && !$0.isNumber }
        let trailing = String(heard.reversed().prefix { !$0.isLetter && !$0.isNumber }.reversed())
        let core = heard.dropFirst(leading.count).dropLast(trailing.count)
        return leading + term + possessive(of: core, term: term) + trailing
    }

    static func words(in phrase: String) -> [String] {
        phrase
            .split { $0.isWhitespace || $0 == "-" }
            .map { word in
                let trimmed = word.trimmingCharacters(in: .punctuationCharacters).replacingOccurrences(of: "’", with: "'")
                return trimmed.hasSuffix("'s") ? String(trimmed.dropLast(2)) : trimmed
            }
            .filter { !$0.isEmpty }
    }

    private static func possessive(of heard: Substring, term: String) -> String {
        guard let suffix = ["'s", "’s"].first(where: { heard.hasSuffix($0) }), !term.hasSuffix(suffix) else { return "" }
        return letters(String(heard)) == letters(term) ? "" : suffix
    }

    private static func crossesPause(_ phrase: String) -> Bool {
        phrase.split(whereSeparator: \.isWhitespace).dropLast().contains { $0.last.map(pauseMarks.contains) ?? false }
    }

    private static func allowsRespelling(_ swap: VocabularySwap, heard: [String], isRealSpeech: Bool) -> Bool {
        guard swap.isLearned else { return true }
        if heard.contains(where: { $0.contains("'") }) { return false }
        guard heard.count > 1, isRealSpeech else { return true }
        return !WordLearner.hasSpecialSpelling(swap.term)
    }

    private static func isReal(_ word: String, isKnownWord: (String) -> Bool) -> Bool {
        word.contains(where: \.isNumber) || WordLearner.hasSpecialSpelling(word) || isKnownWord(word)
    }

    private static func letters(_ text: String) -> String {
        text.lowercased().filter { $0.isLetter || $0.isNumber }
    }
}
