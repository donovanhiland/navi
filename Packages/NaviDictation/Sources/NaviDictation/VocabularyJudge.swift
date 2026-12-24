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
    static let pauseMarks: Set<Character> = [".", ",", "!", "?", ";", ":", "…", "—", "–"]
    static let closingMarks: Set<Character> = ["\"", "”", "»", ")", "]", "}"]
    static let smallWords: Set<String> = [
        "a", "all", "am", "an", "and", "any", "are", "as", "at", "be", "but", "by", "can", "did", "do", "for", "from",
        "get", "go", "had", "has", "have", "he", "her", "him", "his", "how", "i", "if", "in", "is", "it", "its", "just",
        "let", "me", "my", "no", "not", "now", "of", "off", "on", "one", "or", "our", "out", "own", "she", "so", "some",
        "than", "that", "the", "them", "then", "they", "this", "to", "too", "up", "us", "was", "we", "were", "what",
        "when", "who", "will", "with", "you", "your",
    ]

    static func allows(_ swap: VocabularySwap, isKnownWord: (String) -> Bool) -> Bool {
        let heard = words(in: swap.heard)
        guard !heard.isEmpty, !crossesPause(swap.heard) else { return false }
        let isRealSpeech = heard.allSatisfy { isReal($0, isKnownWord: isKnownWord) }
        if letters(heard.joined()) == letters(swap.term) {
            return allowsRespelling(swap, heard: heard, isRealSpeech: isRealSpeech, isKnownWord: isKnownWord)
        }
        if swap.matchedSoundsLike { return true }
        guard !swallowsNeighbor(heard, term: swap.term) else { return false }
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
        Set(swaps.flatMap { words(in: $0.heard) + [$0.term] })
    }

    static func saysExactly(_ heard: String, _ spelling: String?) -> Bool {
        spelling.map { letters(words(in: heard).joined()) == letters($0) } ?? false
    }

    static func closeness(_ left: String, _ right: String) -> Float {
        let first = Array(letters(left))
        let second = Array(letters(right))
        guard !first.isEmpty, !second.isEmpty else { return 0 }
        var row = Array(0 ... second.count)
        for (index, character) in first.enumerated() {
            var corner = row[0]
            row[0] = index + 1
            for (column, other) in second.enumerated() {
                let above = row[column + 1]
                row[column + 1] = min(above + 1, row[column] + 1, corner + (character == other ? 0 : 1))
                corner = above
            }
        }
        return 1 - Float(row[second.count]) / Float(max(first.count, second.count))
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
        return leading + term + ending(of: core, term: term) + trailing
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

    private static func ending(of heard: Substring, term: String) -> String {
        guard let suffix = ["'s", "’s"].first(where: { heard.hasSuffix($0) }) else {
            return isPlural(String(heard), of: term) ? "s" : ""
        }
        guard !term.hasSuffix(suffix) else { return "" }
        return letters(String(heard)) == letters(term) ? "" : suffix
    }

    private static func isPlural(_ heard: String, of term: String) -> Bool {
        let said = letters(heard)
        let listed = letters(term)
        guard said.hasSuffix("s"), said.count > 3, let end = listed.last, said.dropLast().last == end else { return false }
        guard !["s", "x", "z", "ch", "sh"].contains(where: { listed.hasSuffix($0) }) else { return false }
        return closeness(String(said.dropLast()), listed) > closeness(said, listed)
    }

    private static func swallowsNeighbor(_ heard: [String], term: String) -> Bool {
        guard heard.count > 1 else { return false }
        let whole = closeness(heard.joined(), term)
        return closeness(heard.dropFirst().joined(), term) >= whole || closeness(heard.dropLast().joined(), term) >= whole
    }

    private static func crossesPause(_ phrase: String) -> Bool {
        phrase.split(whereSeparator: \.isWhitespace).dropLast().contains { word in
            word.last.map(closingMarks.contains) ?? false || word.last.map(pauseMarks.contains) ?? false
        }
    }

    private static func allowsRespelling(
        _ swap: VocabularySwap, heard: [String], isRealSpeech: Bool, isKnownWord: (String) -> Bool
    ) -> Bool {
        if !swap.term.contains(where: { "'’".contains($0) }), heard.contains(where: { $0.contains("'") }) { return false }
        guard heard.count > 1, isRealSpeech else { return true }
        let small = heard.filter { smallWords.contains($0.lowercased()) }.count
        if small == heard.count || (swap.isLearned && small > 0) { return false }
        if WordLearner.hasSpecialSpelling(swap.term) { return !swap.isLearned }
        return swap.term.contains(" ") || !isKnownWord(swap.term)
    }

    private static func isReal(_ word: String, isKnownWord: (String) -> Bool) -> Bool {
        word.contains(where: \.isNumber) || WordLearner.hasSpecialSpelling(word) || isKnownWord(word)
    }

    private static func letters(_ text: String) -> String {
        text.lowercased().filter { $0.isLetter || $0.isNumber }
    }
}
