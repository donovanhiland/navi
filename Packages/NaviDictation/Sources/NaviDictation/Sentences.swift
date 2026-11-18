import Foundation

enum Sentences {
    static func split(_ text: String) -> [String] {
        var sentences: [String] = []
        var current = ""
        let characters = Array(text)
        for (index, character) in characters.enumerated() {
            current.append(character)
            guard ".?!".contains(character) else { continue }
            let next = index + 1 < characters.count ? characters[index + 1] : nil
            guard next == nil || next!.isWhitespace else { continue }
            let lower = current.lowercased()
            if lower.hasSuffix("i.e.") || lower.hasSuffix("e.g.") { continue }
            appendTrimmed(current, to: &sentences)
            current = ""
        }
        appendTrimmed(current, to: &sentences)
        return sentences
    }

    static func join(_ sentences: [String]) -> String {
        sentences.filter { !$0.isEmpty }.reduce(into: "") { result, sentence in
            if result.isEmpty || result.hasSuffix("\n") {
                result += sentence
            } else {
                result += " " + sentence
            }
        }
    }

    struct Token: Equatable, Sendable {
        let text: String
        let start: Double
        let end: Double
    }

    struct Finished: Equatable, Sendable {
        let sentences: [String]
        let cut: Double
    }

    static func finished(text: String, tokens: [Token], minimumGap: Double = 0.16) -> Finished? {
        let sentences = split(text)
        guard sentences.count > 1 else { return nil }

        var ends: [(index: Int, cut: Double, gap: Double)] = []
        for index in tokens.indices.dropLast() {
            let token = tokens[index].text.trimmingCharacters(in: .whitespaces)
            guard let last = token.last, ".?!".contains(last) else { continue }
            let next = tokens[index + 1]
            guard next.text.hasPrefix(" ") || next.text.hasPrefix("▁") else { continue }
            let lower = token.lowercased()
            if lower.hasSuffix("i.e.") || lower.hasSuffix("e.g.") { continue }
            let gap = next.start - tokens[index].end
            ends.append((index, (tokens[index].end + next.start) / 2, gap))
        }
        guard ends.count == sentences.count - 1 else { return nil }

        guard let last = ends.lastIndex(where: { $0.gap >= minimumGap }) else { return nil }
        return Finished(sentences: Array(sentences.prefix(last + 1)), cut: ends[last].cut)
    }

    private static func appendTrimmed(_ piece: String, to sentences: inout [String]) {
        let trimmed = piece.trimmingCharacters(in: .whitespacesAndNewlines)
        if !trimmed.isEmpty { sentences.append(trimmed) }
    }
}
