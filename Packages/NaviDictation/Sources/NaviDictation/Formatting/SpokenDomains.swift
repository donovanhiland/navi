import Foundation

enum SpokenDomains {
    static let suffixes: Set<String> = [
        "com", "org", "net", "io", "dev", "app", "ai", "co", "uk", "us", "ca", "edu", "gov", "me", "info", "biz",
        "txt", "md", "json", "swift", "js", "ts", "tsx", "jsx", "py", "rb", "rs", "kt", "java",
        "cpp", "html", "css", "scss", "yml", "yaml", "toml", "plist", "xml", "csv", "sql", "sh", "zsh", "php",
        "png", "jpg", "jpeg", "gif", "svg", "pdf", "mp4", "mov", "mp3", "wav", "zip", "env", "lock", "log",
    ]

    static let emailSuffixes: Set<String> = ["com", "org", "net", "io", "dev", "app", "ai", "co", "edu", "gov", "me", "info", "us", "uk", "ca"]
    static let emailCues: Set<String> = ["email", "e-mail", "mail", "address", "emails", "addresses"]
    static let emailCueReach = 6
    static let notNames: Set<String> = [
        "the", "a", "an", "this", "that", "these", "those", "my", "your", "our", "their", "his", "her", "its",
        "in", "on", "of", "to", "at", "by", "for", "from", "with", "and", "or", "but", "polka", "red", "blue",
        "black", "white", "green", "little", "small", "big", "tiny", "one", "each", "every", "same", "next",
        "me", "us", "you", "him", "them", "it", "team", "everyone", "everybody", "someone", "people", "logs",
        "server", "site", "website", "page", "office", "home", "work",
    ]

    private struct Word {
        let text: String
        let range: Range<String.Index>
        var bare: String { SpokenSymbols.bare(text) }
        var trailing: String { String(text.reversed().prefix { !$0.isLetter && !$0.isNumber }.reversed()) }
        var core: String { String(text.dropLast(trailing.count)) }
    }

    static func join(in text: String) -> String {
        emails(in: dots(in: text))
    }

    static func dots(in text: String) -> String {
        guard text.range(of: "dot", options: .caseInsensitive) != nil else { return text }
        let words = split(text)
        var edits: [(Range<String.Index>, String)] = []
        var index = 1
        while index + 1 < words.count {
            guard words[index].bare == "dot", words[index].trailing.isEmpty, words[index - 1].trailing.isEmpty,
                  isLabel(words[index - 1].text), !notNames.contains(words[index - 1].bare),
                  suffixes.contains(words[index + 1].bare), words[index + 1].core.allSatisfy(isLabelCharacter) else {
                index += 1
                continue
            }
            var joined = words[index - 1].text + "." + words[index + 1].core.lowercased()
            var last = index + 1
            while last + 2 < words.count, words[last].trailing.isEmpty, words[last + 1].bare == "dot",
                  words[last + 1].trailing.isEmpty,
                  suffixes.contains(words[last + 2].bare) {
                joined += "." + words[last + 2].core.lowercased()
                last += 2
            }
            joined += words[last].trailing
            edits.append((words[index - 1].range.lowerBound..<words[last].range.upperBound, joined))
            index = last + 2
        }
        return apply(edits, to: text)
    }

    static func emails(in text: String) -> String {
        let words = split(text)
        var edits: [(Range<String.Index>, String)] = []
        var lastCue: Int?
        var editedThrough = -1
        for (index, word) in words.enumerated() {
            if emailCues.contains(word.bare) { lastCue = index }
            if word.text.last.map({ ".!?".contains($0) }) == true, !isDomain(word.core) { lastCue = nil }
            guard let cue = lastCue, index - cue <= emailCueReach, word.text.lowercased() == "at",
                  index >= 1, index - 1 > editedThrough, index + 1 < words.count,
                  isLocalPart(words[index - 1].text), !notNames.contains(words[index - 1].bare),
                  isDomain(words[index + 1].core),
                  let top = words[index + 1].core.split(separator: ".").last,
                  emailSuffixes.contains(top.lowercased()) else { continue }
            let next = words[index + 1]
            let address = (words[index - 1].text + "@" + next.core).lowercased() + next.trailing
            edits.append((words[index - 1].range.lowerBound..<next.range.upperBound, address))
            editedThrough = index + 1
        }
        return apply(edits, to: text)
    }

    private static func split(_ text: String) -> [Word] {
        var words: [Word] = []
        var start: String.Index?
        for index in text.indices {
            if text[index].isWhitespace {
                if let begin = start { words.append(Word(text: String(text[begin..<index]), range: begin..<index)) }
                start = nil
            } else if start == nil {
                start = index
            }
        }
        if let begin = start { words.append(Word(text: String(text[begin...]), range: begin..<text.endIndex)) }
        return words
    }

    private static func isLabelCharacter(_ character: Character) -> Bool {
        character.isASCII && (character.isLetter || character.isNumber || character == "-" || character == "_")
    }

    private static func isLabel(_ text: String) -> Bool {
        !text.isEmpty && text.allSatisfy { isLabelCharacter($0) || $0 == "." } && text.last != "."
    }

    private static func isLocalPart(_ text: String) -> Bool {
        guard let first = text.first, let last = text.last, first.isLetter || first.isNumber,
              last.isLetter || last.isNumber else { return false }
        return text.allSatisfy { $0.isASCII && ($0.isLetter || $0.isNumber || "._-+".contains($0)) }
    }

    private static func isDomain(_ text: String) -> Bool {
        let labels = text.split(separator: ".", omittingEmptySubsequences: false)
        guard labels.count >= 2, let top = labels.last, top.count >= 2, top.allSatisfy(\.isLetter) else { return false }
        return labels.allSatisfy { !$0.isEmpty && $0.allSatisfy(isLabelCharacter) }
    }

    private static func apply(_ edits: [(Range<String.Index>, String)], to text: String) -> String {
        guard !edits.isEmpty else { return text }
        var result = ""
        var cursor = text.startIndex
        for (range, replacement) in edits where range.lowerBound >= cursor {
            result += text[cursor..<range.lowerBound] + replacement
            cursor = range.upperBound
        }
        return result + text[cursor...]
    }
}
