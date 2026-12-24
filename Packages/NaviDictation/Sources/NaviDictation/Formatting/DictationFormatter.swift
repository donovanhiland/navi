import Foundation

public struct DictationFormatting: Equatable, Sendable {
    public let numbers: Bool
    public let lists: Bool
    public let punctuation: Bool
    public let protectedTerms: [String]

    public init(numbers: Bool = true, lists: Bool = true, punctuation: Bool = true, protectedTerms: [String] = []) {
        self.numbers = numbers
        self.lists = lists
        self.punctuation = punctuation
        self.protectedTerms = protectedTerms
    }

    public static let all = DictationFormatting()
    public static let off = DictationFormatting(numbers: false, lists: false, punctuation: false)
}

public enum DictationFormatter {
    public static func format(_ text: String, with options: DictationFormatting) -> String {
        guard !text.isEmpty else { return text }
        var result = text
        if options.punctuation {
            result = SpokenSymbols.symbols(in: SpokenDomains.join(in: result))
        }
        if options.numbers {
            result = SpokenNumbers.digits(in: SpokenSymbols.counts(in: result), protectedTerms: options.protectedTerms)
        }
        if options.lists {
            result = SpokenLists.format(result)
        }
        if options.punctuation {
            result = SentencePolish.format(SpokenPunctuation.format(result))
        }
        if options.lists {
            result = FollowingList.format(result)
        }
        return result == text ? text : tidy(result)
    }

    static func tidy(_ text: String) -> String {
        text.split(separator: "\n", omittingEmptySubsequences: false)
            .map { tidyLine(String($0)) }
            .joined(separator: "\n")
    }

    private static func tidyLine(_ line: String) -> String {
        var line = line.replacingOccurrences(of: #"[ \t]+"#, with: " ", options: .regularExpression)
        line = line.replacingOccurrences(of: #"([?!])\."#, with: "$1", options: .regularExpression)
        line = line.replacingOccurrences(of: #",([.?!])"#, with: "$1", options: .regularExpression)
        return capitalizingStart(line.trimmingCharacters(in: .whitespaces))
    }

    private static func capitalizingStart(_ line: String) -> String {
        let marker = line.range(of: #"^(?:[-*] |\d{1,2}\. )"#, options: .regularExpression)
        let start = marker?.upperBound ?? line.startIndex
        return String(line[..<start]) + capitalizingWord(String(line[start...]))
    }

    static func capitalizingWord(_ text: String) -> String {
        guard let first = text.first, first.isLetter, first.isLowercase else { return text }
        var word = text.prefix { !$0.isWhitespace }
        while let last = word.last, ".?!,;:".contains(last) { word.removeLast() }
        guard !word.contains("@"), !word.contains("."), !word.dropFirst().contains(where: \.isUppercase) else { return text }
        return first.uppercased() + String(text.dropFirst())
    }
}
