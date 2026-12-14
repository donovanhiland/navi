// Adapted from Hex, ios/HEXShared/Formatting/SpokenCleanupRules.swift
// https://github.com/anomalyco/hex at 741c789db982 (2026-12-07)
//
// MIT License. Copyright (c) 2026 Christopher Langton.
// Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
// associated documentation files (the "Software"), to deal in the Software without restriction,
// including without limitation the rights to use, copy, modify, merge, publish, distribute,
// sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions: The above copyright notice and this
// permission notice shall be included in all copies or substantial portions of the Software.
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED.

import Foundation

enum SpokenSymbols {
    private static let openingMarks: Set<Character> = ["¿", "¡", "\"", "“", "«", "(", "„"]
    private static let closingMarks: Set<Character> = [",", ".", ";", ":", "!", "?", "…", "\"", "”", "»", ")"]

    static func bare(_ word: String) -> String {
        var scalars = Substring(word)
        while let first = scalars.first, openingMarks.contains(first) {
            scalars = scalars.dropFirst()
        }
        while let last = scalars.last, closingMarks.contains(last) {
            scalars = scalars.dropLast()
        }
        return scalars.lowercased()
    }

    private static func endsSentence(_ word: String) -> Bool {
        var trimmed = Substring(word)
        while let last = trimmed.last, "\"”»)".contains(last) {
            trimmed = trimmed.dropLast()
        }
        guard let last = trimmed.last else { return false }
        return ".!?…".contains(last)
    }

    static func symbols(in text: String) -> String {
        guard text.range(of: "at", options: .caseInsensitive) != nil else {
            return text
        }
        let tokens = splittingGluedDomains(symbolTokens(in: text), in: text)
        var edits: [(range: Range<String.Index>, text: String)] = []
        var editedThrough = -1
        var index = 0
        while index < tokens.count {
            guard let marker = symbolMarker(tokens, at: index) else {
                index += 1
                continue
            }
            let next = marker.end + 1
            if marker.ambiguous, next < tokens.count, bare(tokens[next].word) == "of" {
                index = next
                continue
            }
            if let domain = addressDomain(tokens, from: next) {
                var start = index
                var local: [String] = []
                if index - 1 > editedThrough, let last = tokens[safe: index - 1], let part = localPart(last.word) {
                    local = [part]
                    start = index - 1
                    while start >= 2, start - 2 > editedThrough, tokens[start - 1].word.lowercased() == "dot",
                          let part = localPart(tokens[start - 2].word) {
                        local.insert(part, at: 0)
                        start -= 2
                    }
                }
                let address = (local.joined(separator: ".") + "@" + domain.labels.joined(separator: ".")).lowercased()
                edits.append((tokens[start].range.lowerBound..<tokens[domain.end].range.upperBound, address + domain.trailing))
                editedThrough = domain.end
                index = domain.end + 1
            } else if !marker.ambiguous, !["language", "in", "up", "out", "on", "off"].contains(bare(tokens[safe: next]?.word ?? "")) {
                let last = tokens[marker.end].word
                let trailing = String(last.reversed().prefix { closingMarks.contains($0) }.reversed())
                edits.append((tokens[index].range.lowerBound..<tokens[marker.end].range.upperBound, "@" + trailing))
                index = marker.end + 1
            } else {
                index = marker.end + 1
            }
        }
        guard !edits.isEmpty else { return text }
        var result = ""
        var cursor = text.startIndex
        for edit in edits where edit.range.lowerBound >= cursor {
            result += text[cursor..<edit.range.lowerBound] + edit.text
            cursor = edit.range.upperBound
        }
        return result + text[cursor...]
    }

    private struct SymbolToken {
        let word: String
        let range: Range<String.Index>
    }

    private static func symbolTokens(in text: String) -> [SymbolToken] {
        var tokens: [SymbolToken] = []
        var start: String.Index?
        for index in text.indices {
            if text[index].isWhitespace {
                if let begin = start {
                    tokens.append(SymbolToken(word: String(text[begin..<index]), range: begin..<index))
                    start = nil
                }
            } else if start == nil {
                start = index
            }
        }
        if let begin = start {
            tokens.append(SymbolToken(word: String(text[begin...]), range: begin..<text.endIndex))
        }
        return tokens
    }

    private static func splittingGluedDomains(_ tokens: [SymbolToken], in text: String) -> [SymbolToken] {
        var result: [SymbolToken] = []
        for (index, token) in tokens.enumerated() {
            let lower = token.word.lowercased()
            let before = tokens[safe: index - 1]?.word.lowercased()
            let prefix: String? = if before == "the", tokens[safe: index - 2]?.word.lowercased() == "at",
                                     lower.hasPrefix("rate") {
                "rate"
            } else if before == "at", lower.hasPrefix("sign") {
                "sign"
            } else {
                nil
            }
            guard let prefix, isDomain(String(token.word.dropFirst(prefix.count))) else {
                result.append(token)
                continue
            }
            let cut = text.index(token.range.lowerBound, offsetBy: prefix.count)
            result.append(SymbolToken(word: String(token.word.prefix(prefix.count)), range: token.range.lowerBound..<cut))
            result.append(SymbolToken(word: String(token.word.dropFirst(prefix.count)), range: cut..<token.range.upperBound))
        }
        return result
    }

    private static func isDomain(_ word: String) -> Bool {
        let core = String(word.reversed().drop { closingMarks.contains($0) }.reversed())
        let labels = core.split(separator: ".", omittingEmptySubsequences: false).map(String.init)
        guard labels.count >= 2, let top = labels.last, top.count >= 2, top.allSatisfy(\.isLetter) else { return false }
        return labels.allSatisfy(isDomainLabel)
    }

    private static func symbolMarker(_ tokens: [SymbolToken], at index: Int) -> (end: Int, ambiguous: Bool)? {
        func word(_ offset: Int) -> String? { tokens[safe: index + offset]?.word.lowercased() }
        if bare(tokens[index].word) == "at-sign" { return (index, false) }
        guard word(0) == "at" else { return nil }
        if let sign = word(1), bare(sign) == "sign" { return (index + 1, false) }
        if word(1) == "the", let rate = word(2), bare(rate) == "rate" { return (index + 2, true) }
        return nil
    }

    private static func addressDomain(
        _ tokens: [SymbolToken],
        from index: Int
    ) -> (labels: [String], end: Int, trailing: String)? {
        var labels: [String] = []
        var position = index
        var trailing = ""
        while let token = tokens[safe: position] {
            let core = String(token.word.reversed().drop { closingMarks.contains($0) }.reversed())
            let parts = core.split(separator: ".", omittingEmptySubsequences: false).map(String.init)
            guard !core.isEmpty, parts.allSatisfy(isDomainLabel) else { return nil }
            labels += parts
            trailing = String(token.word.dropFirst(core.count))
            guard trailing.isEmpty,
                  tokens[safe: position + 1]?.word.lowercased() == "dot",
                  let following = tokens[safe: position + 2],
                  isDomainLabel(String(following.word.reversed().drop { closingMarks.contains($0) }.reversed())
                      .split(separator: ".").first.map(String.init) ?? "") else { break }
            position += 2
        }
        guard labels.count >= 2, let top = labels.last, top.count >= 2, top.allSatisfy(\.isLetter) else { return nil }
        return (labels, position, trailing)
    }

    private static func isDomainLabel(_ label: String) -> Bool {
        !label.isEmpty && label.count <= 63 && label.first != "-" && label.last != "-"
            && label.allSatisfy { ($0.isLetter || $0.isNumber || $0 == "-") && $0.isASCII }
    }

    private static func localPart(_ word: String) -> String? {
        guard !word.isEmpty, let last = word.last, last.isLetter || last.isNumber,
              word.first.map({ $0.isLetter || $0.isNumber }) == true,
              word.allSatisfy({ ($0.isLetter || $0.isNumber || "._-+".contains($0)) && $0.isASCII }) else { return nil }
        return word
    }

    private static let countWords: [String: Int] = [
        "one": 1, "two": 2, "three": 3, "four": 4, "five": 5, "six": 6, "seven": 7, "eight": 8, "nine": 9, "ten": 10,
        "eleven": 11, "twelve": 12, "thirteen": 13, "fourteen": 14, "fifteen": 15, "sixteen": 16, "seventeen": 17,
        "eighteen": 18, "nineteen": 19, "twenty": 20,
    ]

    static func counts(in text: String) -> String {
                let tokens = symbolTokens(in: text)
        var edits: [(range: Range<String.Index>, text: String)] = []
        var index = 0
        while index < tokens.count {
            if let digits = joinedCount(tokens, at: index) {
                edits.append((tokens[index].range, digits))
                index += 1
                continue
            }
            var count: [(value: Int, trailing: String)] = []
            while let token = tokens[safe: index + count.count], let number = countNumber(token.word),
                  number.value == count.count + 1 {
                count.append(number)
                guard number.trailing.isEmpty || number.trailing == "," else { break }
            }
            let previous = tokens[safe: index - 1].map { bare($0.word) } ?? ""
            let followsNumber = countNumber(previous) != nil || previous == "zero"
                || (!previous.isEmpty && previous.allSatisfy(\.isNumber))
            guard count.count >= 3, !followsNumber else {
                index += 1
                continue
            }
            let last = index + count.count - 1
            let written = count.enumerated().map { offset, number in
                "\(number.value)" + (offset == count.count - 1 ? number.trailing : ",")
            }
            edits.append((tokens[index].range.lowerBound..<tokens[last].range.upperBound, written.joined(separator: " ")))
            index = last + 1
        }
        guard !edits.isEmpty else { return text }
        var result = ""
        var cursor = text.startIndex
        for edit in edits where edit.range.lowerBound >= cursor {
            result += text[cursor..<edit.range.lowerBound] + edit.text
            cursor = edit.range.upperBound
        }
        return result + text[cursor...]
    }

    private static func countNumber(_ word: String) -> (value: Int, trailing: String)? {
        let core = String(word.reversed().drop { closingMarks.contains($0) }.reversed())
        let trailing = String(word.dropFirst(core.count))
        if let value = countWords[core.lowercased()] { return (value, trailing) }
        guard core.count <= 2, core.first != "0", core.allSatisfy({ $0.isASCII && $0.isNumber }),
              let value = Int(core) else { return nil }
        return (value, trailing)
    }

    private static func joinedCount(_ tokens: [SymbolToken], at index: Int) -> String? {
        guard let before = tokens[safe: index - 1], ["test", "testing"].contains(bare(before.word)),
              !endsSentence(before.word) else { return nil }
        let word = tokens[index].word
        let core = String(word.reversed().drop { closingMarks.contains($0) }.reversed())
        let trailing = word.dropFirst(core.count)
        guard core.count >= 3, "123456789".hasPrefix(core), !trailing.isEmpty || index == tokens.count - 1 else {
            return nil
        }
        return core.map(String.init).joined(separator: ", ") + trailing
    }
}

extension Array {
    subscript(safe index: Int) -> Element? {
        indices.contains(index) ? self[index] : nil
    }
}
