import Foundation

enum FollowingList {
    private static let mostWordsInAnItem = 12
    private static let notItems: Set<String> = ["which", "who", "because", "but", "so", "and", "or", "then", "if", "when", "that", "where", "while"]
    private static let cue = #"\b(the following(?: (?:\w+ )?(?:things|items|steps|tasks|topics|points|changes|features|ingredients|groceries|supplies|questions|people|files|reasons|options|bullets|bullet points))|the following(?=[:,.])|as follows(?=[:,.]))(: |, |\. | )"#
    private static let mark = #"(?:: |, |\. | )$"#
    private static let wordBeforeCue = #"\w[^.?!]*$"#
    private static let sentenceEnd = #"[.?!](?=\s|$)"#
    private static let leadingAnd = #"^(?:and|or) "#
    private static let innerAnd = #" (?:and|or) "#

    static func format(_ text: String) -> String {
        text.split(separator: "\n", omittingEmptySubsequences: false)
            .map { formatLine(String($0)) }
            .joined(separator: "\n")
    }

    private static func formatLine(_ line: String) -> String {
        guard let found = match(cue, in: line) else { return line }
        let phrase = String(line[found])
        guard let ending = match(mark, in: phrase) else { return line }
        let separator = phrase[ending].trimmingCharacters(in: .whitespaces)
        let before = String(line[..<found.lowerBound])
        if separator != ":", match(wordBeforeCue, in: before) == nil { return line }

        let rest = String(line[found.upperBound...])
        let stop = match(sentenceEnd, in: rest)
        if let stop, rest[stop] == "?" { return line }
        let series = String(rest[..<(stop?.lowerBound ?? rest.endIndex)])
        guard let items = split(series) else { return line }
        if separator.isEmpty, !Series.isNoun(items[0]) { return line }

        let isNumbered = phrase.lowercased().contains("steps")
        let list = items.enumerated()
            .map { (isNumbered ? "\($0.offset + 1). " : "- ") + SpokenLists.item($0.element) }
            .joined(separator: "\n")
        let tail = stop.map { rest[$0.upperBound...].trimmingCharacters(in: .whitespaces) } ?? ""
        let lead = before + String(phrase[..<ending.lowerBound])
        let formatted = "\(lead):\n\(list)"
        return tail.isEmpty ? formatted : formatted + "\n" + formatLine(tail)
    }

    private static func split(_ series: String) -> [String]? {
        guard !series.contains(where: { ":;“\"(".contains($0) }) else { return nil }
        var items = series.components(separatedBy: ", ")
        let last = items.removeLast()
        if let and = match(leadingAnd, in: last) {
            items.append(String(last[and.upperBound...]))
        } else {
            guard let and = match(innerAnd, in: last) else { return nil }
            let second = String(last[and.upperBound...])
            guard match(innerAnd, in: second) == nil else { return nil }
            items += [String(last[..<and.lowerBound]), second]
        }
        guard items.count >= 3 else { return nil }
        for item in items {
            let words = item.split(separator: " ")
            guard let first = words.first, words.count <= mostWordsInAnItem,
                  !notItems.contains(SpokenPunctuation.fold(String(first))) else { return nil }
        }
        return items
    }

    private static func match(_ pattern: String, in text: String) -> Range<String.Index>? {
        text.range(of: pattern, options: [.regularExpression, .caseInsensitive])
    }
}
