import Foundation

public enum WordLearner {
    public struct Sighting: Equatable, Sendable {
        public let text: String
        public let count: Int

        public init(text: String, count: Int) {
            self.text = text
            self.count = count
        }
    }

    public static let rulesVersion = 1
    static let maximumAcronymLength = 6
    static let minimumSightings = 2
    static let minimumLength = 4
    static let maximumLength = 24
    static let maximumTextLength = 20_000
    static let codeMarkers = ["{", "}", "</", "();", "==", "=>", "->", "#include", "import "]
    static let chunkMarkers: [String] = ["://", "@", "/", "\\", "_", "=", "<", ">", "|", "`", "$", "#", "~", "*", "+"]
    static let edgePunctuation = CharacterSet(charactersIn: ".,;:!?\"'()[]“”‘’«»…")
    static let sentenceEnders: Set<Character> = [".", "!", "?"]

    public static func sightings(
        in texts: [String], isKnownWord: (String) -> Bool, looksLikeTypo: (String) -> Bool = { _ in false }
    ) -> [Sighting] {
        worthLearning(repeatedWords(in: texts), isKnownWord: isKnownWord, looksLikeTypo: looksLikeTypo)
    }

    static func repeatedWords(in texts: [String]) -> [Sighting] {
        var counts: [String: Int] = [:]
        var spellings: [String: [String: Int]] = [:]
        for text in texts where !looksLikeCode(text) {
            if Task.isCancelled { return [] }
            for word in candidates(in: text) {
                let key = word.lowercased()
                counts[key, default: 0] += 1
                spellings[key, default: [:]][word, default: 0] += 1
            }
        }
        return counts
            .filter { $0.value >= minimumSightings }
            .compactMap { key, count -> Sighting? in
                guard let spelling = spellings[key]?.max(by: { ($0.value, $1.key) < ($1.value, $0.key) })?.key else {
                    return nil
                }
                return Sighting(text: spelling, count: count)
            }
            .sorted { ($1.count, $0.text) < ($0.count, $1.text) }
    }

    static func worthLearning(
        _ words: [Sighting], isKnownWord: (String) -> Bool, looksLikeTypo: (String) -> Bool
    ) -> [Sighting] {
        words.filter { isWorthLearning($0.text, isKnownWord: isKnownWord, looksLikeTypo: looksLikeTypo) }
    }

    static func isWorthLearning(_ word: String, isKnownWord: (String) -> Bool, looksLikeTypo: (String) -> Bool) -> Bool {
        guard Self.word(in: word) == word, isCandidate(word, atSentenceStart: false), !isKnownWord(word) else { return false }
        return hasSpecialSpelling(word) || !looksLikeTypo(word)
    }

    static func hasSpecialSpelling(_ word: String) -> Bool {
        word.dropFirst().contains(where: \.isUppercase)
    }

    static func isOneEditAway(_ left: String, _ right: String) -> Bool {
        let first = Array(left.lowercased().filter(\.isLetter))
        let second = Array(right.lowercased().filter(\.isLetter))
        guard !right.contains(where: { $0 == " " || $0 == "-" }) else { return false }
        guard abs(first.count - second.count) <= 1 else { return false }
        let start = zip(first, second).prefix { $0 == $1 }.count
        let a = first.dropFirst(start)
        let b = second.dropFirst(start)
        if a.count == b.count, a.count >= 2, a.prefix(2).elementsEqual(b.prefix(2).reversed()), a.dropFirst(2) == b.dropFirst(2) {
            return true
        }
        return a.dropFirst(a.count >= b.count ? 1 : 0).elementsEqual(b.dropFirst(b.count >= a.count ? 1 : 0))
    }

    static func looksLikeCode(_ text: String) -> Bool {
        codeMarkers.contains { text.contains($0) }
    }

    static func candidates(in text: String) -> Set<String> {
        var found: Set<String> = []
        var atSentenceStart = true
        for line in text.prefix(maximumTextLength).split(whereSeparator: \.isNewline) {
            atSentenceStart = true
            for chunk in line.split(whereSeparator: \.isWhitespace) {
                let raw = String(chunk)
                defer { atSentenceStart = endsSentence(raw) }
                guard let word = word(in: raw), isCandidate(word, atSentenceStart: atSentenceStart) else { continue }
                found.insert(word)
            }
        }
        return found
    }

    static func endsSentence(_ chunk: String) -> Bool {
        let trimmed = chunk.trimmingCharacters(in: CharacterSet(charactersIn: "\"')]”’"))
        return trimmed.last.map(sentenceEnders.contains) ?? false
    }

    static func word(in chunk: String) -> String? {
        guard !chunkMarkers.contains(where: { chunk.contains($0) }) else { return nil }
        var word = chunk.trimmingCharacters(in: edgePunctuation)
        for suffix in ["'s", "’s"] where word.hasSuffix(suffix) {
            word = String(word.dropLast(suffix.count))
        }
        guard (minimumLength ... maximumLength).contains(word.count) else { return nil }
        guard word.first?.isLetter == true, word.allSatisfy({ $0.isLetter || $0 == "-" }) else {
            return nil
        }
        guard !word.hasSuffix("-"), !word.contains("--"), word.filter(\.isLetter).count >= 3 else { return nil }
        return word
    }

    static func isCandidate(_ word: String, atSentenceStart: Bool) -> Bool {
        let letters = Array(word.filter(\.isLetter))
        guard let first = letters.first else { return false }
        let uppercase = letters.filter(\.isUppercase).count
        if uppercase == letters.count { return (minimumLength ... maximumAcronymLength).contains(letters.count) }
        let humps = zip(letters, letters.dropFirst()).filter { $0.isLowercase && $1.isUppercase }.count
        if first.isLowercase {
            guard humps == 1 else { return false }
            let prefix = letters.prefix { $0.isLowercase }
            let rest = letters.dropFirst(prefix.count)
            return prefix.count <= 2 || rest.allSatisfy(\.isUppercase)
        }
        if humps == 1 { return true }
        guard humps == 0 else { return false }
        return !atSentenceStart && uppercase == 1
    }
}
