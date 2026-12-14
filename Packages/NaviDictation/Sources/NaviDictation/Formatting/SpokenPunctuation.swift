// Adapted from Hex, ios/HEXShared/Formatting/SpokenPunctuation.swift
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

enum SpokenPunctuation {
    static func format(_ text: String) -> String {
        let table = english
        guard !text.isEmpty else { return text }
        var writer = Writer(tokens: tokenize(text), table: table)
        return writer.write()
    }

    struct Token {
        let text: String
        let isWord: Bool
        let folded: String
    }

    static func fold(_ text: String) -> String {
        text.folding(options: [.caseInsensitive, .diacriticInsensitive], locale: nil)
            .replacingOccurrences(of: "’", with: "'")
    }

    private static func tokenize(_ text: String) -> [Token] {
        var tokens: [Token] = []
        var current = ""
        var currentIsWord: Bool?
        func flush() {
            guard let isWord = currentIsWord else { return }
            tokens.append(Token(text: current, isWord: isWord, folded: isWord ? fold(current) : current))
        }
        for character in text {
            let isWord = character.isLetter || character.isNumber || character == "'" || character == "’"
            if currentIsWord == isWord {
                current.append(character)
            } else {
                flush()
                current = String(character)
                currentIsWord = isWord
            }
        }
        flush()
        return tokens
    }

    private static let pauseMarks = ",.;:!?…"
    private static let openers: Set<Character> = ["(", "[", "“", "«", "„", "¿", "¡", "\"", "‘"]
    private static let closers: Set<Character> = [")", "]", "”", "»", "“", "\"", "’"]
    private static let contractions: Set<String> = ["s", "t", "d", "m", "ll", "re", "ve"]

    private struct Writer {
        let tokens: [Token]
        let table: Table
        var out = ""
        var capitalizeNext = false
        var lowercaseNext = false

        init(tokens: [Token], table: Table) {
            self.tokens = tokens
            self.table = table
        }

        mutating func write() -> String {
            var index = 0
            while index < tokens.count {
                if tokens[index].isWord, let (command, end) = command(at: index) {
                    if allows(command, from: index, to: end) {
                        index = apply(command, end: end)
                    } else {
                        for token in tokens[index..<end] {
                            emit(token)
                        }
                        index = end
                    }
                    continue
                }
                emit(tokens[index])
                index += 1
            }
            return out
        }

        private mutating func emit(_ token: Token) {
            guard token.isWord else {
                out += token.text
                return
            }
            if lowercaseNext, contractions.contains(token.folded) {
                out += token.text.lowercased()
            } else if capitalizeNext {
                out += capitalized(token.text)
            } else {
                out += token.text
            }
            capitalizeNext = false
            lowercaseNext = false
        }

        private func capitalized(_ word: String) -> String {
            guard let first = word.first, first.isLowercase,
                  !word.dropFirst().contains(where: \.isUppercase) else { return word }
            return first.uppercased() + word.dropFirst()
        }

        func command(at index: Int) -> (Command, Int)? {
            for command in table.commands {
                if let end = phraseEnd(command.words, at: index) { return (command, end) }
            }
            return nil
        }

        private func phraseEnd(_ words: [String], at index: Int) -> Int? {
            var position = index
            for (number, word) in words.enumerated() {
                if number > 0 {
                    guard position < tokens.count, !tokens[position].isWord else { return nil }
                    let separator = tokens[position].text
                    guard separator.count <= 3, separator.allSatisfy({ " -,".contains($0) }),
                          separator.filter({ $0 == "," }).count <= 1 else { return nil }
                    position += 1
                }
                guard position < tokens.count, tokens[position].isWord, tokens[position].folded == word else { return nil }
                position += 1
            }
            return position
        }

        private func count(_ character: Character) -> Int {
            out.reduce(0) { $1 == character ? $0 + 1 : $0 }
        }

        private func isOpen(_ pair: Pair) -> Bool {
            switch pair {
            case .paren:
                return count("(") > count(")")
            case .quote:
                return count(table.quotes.open) > count(table.quotes.close) || count("\"") % 2 == 1
            }
        }

        private func closingQuote(after end: Int, toggles: Bool) -> Bool {
            var index = end
            var wordsBetween = false
            while index < tokens.count {
                if tokens[index].text.contains("\n") { return false }
                if tokens[index].isWord, let (found, commandEnd) = command(at: index) {
                    switch found.mark {
                    case .close(.quote): return wordsBetween
                    case .toggleQuote: return toggles && wordsBetween
                    default: index = commandEnd
                    }
                    wordsBetween = true
                    continue
                }
                wordsBetween = wordsBetween || tokens[index].isWord
                index += 1
            }
            return false
        }

        private func allows(_ command: Command, from index: Int, to end: Int) -> Bool {
            let before = index >= 1 ? tokens[index - 1].text : ""
            let after = end < tokens.count ? tokens[end].text : ""
            let previous: Token? = index >= 2 && !before.contains("\n") ? tokens[index - 2] : nil
            let next: Token? = end + 1 < tokens.count && !after.contains("\n") ? tokens[end + 1] : nil
            let nextDirect = next != nil && after.allSatisfy { $0 == " " || $0 == "\t" }
            let mark = command.mark
            let family = command.family

            if let first = after.first, first == "-" || first == "/" { return false }
            if family != .hyphen, let last = before.last, last == "-" || last == "/" { return false }

            if table.capitalizesSentences, tokens[index].text.first?.isUppercase == true, let previous {
                if family == .dash, !before.contains(where: { ".!?".contains($0) }) { return false }
                if family == .smiley, previous.text.first?.isUppercase == true { return false }
            }

            var opens = false
            var closes = false
            switch mark {
            case .open, .prefix:
                opens = true
            case .toggleQuote(let toggles):
                opens = !isOpen(.quote)
                closes = !opens
                if opens {
                    guard next != nil, closingQuote(after: end, toggles: toggles) else { return false }
                }
            case .close(let pair):
                guard isOpen(pair) else { return false }
                closes = true
            default:
                break
            }

            if !opens {
                guard let previous else { return false }
                if !closes, isNounPhrase(before: previous, at: index, family: family) { return false }
            } else if case .prefix = mark, let previous, isNounPhrase(before: previous, at: index, family: family) {
                return false
            }

            if case .open = mark {
                if let previous, table.blockers.contains(previous.folded) { return false }
                if nextDirect, let next, table.followers.contains(next.folded) { return false }
                return next != nil
            }
            if case .toggleQuote = mark, opens {
                return true
            }

            if [.comma, .period, .colon].contains(family), let previous, nextDirect, let next,
               isNumber(previous), isNumber(next) {
                return false
            }

            if nextDirect, let next {
                if table.followers.contains(next.folded) || table.familyFollowers[family]?.contains(next.folded) == true
                    || table.followerPrefixes.contains(where: next.folded.hasPrefix) {
                    return false
                }
            }

            switch mark {
            case .join:
                let joinable = family == .hyphen ? " \t-" : " \t"
                guard before.allSatisfy({ joinable.contains($0) }), nextDirect else { return false }
            case .prefix:
                guard nextDirect else { return false }
            default:
                break
            }

            if command.needsFollowing, next == nil { return false }
            if command.strict {
                let atLineEnd = next == nil
                let pauseAfter = after.first(where: { $0 != " " && $0 != "\t" }).map {
                    pauseMarks.contains($0) || closers.contains($0)
                } ?? false
                let startsClause = nextDirect && next.map {
                    table.starters.contains($0.folded) || table.starterPrefixes.contains(where: $0.folded.hasPrefix)
                        || (table.capitalizesSentences && $0.text.first?.isUppercase == true)
                } ?? false
                let anotherCommand = next != nil && self.command(at: end + 1) != nil
                guard atLineEnd || pauseAfter || startsClause || anotherCommand else { return false }
            }
            return true
        }

        private func isNumber(_ token: Token) -> Bool {
            token.folded.allSatisfy(\.isNumber) || table.numbers.contains(token.folded)
        }

        private func isNounPhrase(before previous: Token, at index: Int, family: Family) -> Bool {
            let word = previous.folded
            if table.blockers.contains(word) || table.familyBlockers[family]?.contains(word) == true { return true }
            if table.prepositions.contains(word),
               !(table.prepositionsEndSentences && [.question, .exclamation, .period].contains(family)) {
                return true
            }
            if table.possessives, word.hasSuffix("'s"), !table.starters.contains(word) { return true }
            if table.adjectivesBeforeNouns, previous.text.first?.isLowercase == true, index >= 4,
               tokens[index - 3].text.allSatisfy({ $0 == " " }), table.blockers.contains(tokens[index - 4].folded) {
                return true
            }
            return false
        }

        private mutating func apply(_ command: Command, end: Int) -> Int {
            let after = end < tokens.count ? tokens[end].text : ""
            let resume = end < tokens.count ? end + 1 : end
            let wordAfter = end + 1 < tokens.count
            func rest(dropping set: String) -> String {
                String(after.drop { set.contains($0) })
            }
            func spaced(_ rest: String) -> String {
                rest.isEmpty && wordAfter ? " " : rest
            }

            switch command.mark {
            case .attach(let mark):
                trimEnd(" \t" + pauseMarks)
                out += mark
                out += spaced(rest(dropping: " \t" + pauseMarks))
                capitalizeNext = ".?!".contains(mark)
            case .lineEnd(let mark, let breaks):
                trimEnd(" \t" + pauseMarks)
                out += mark + breaks
                out += rest(dropping: " \t\n" + pauseMarks)
                capitalizeNext = true
            case .open(let mark):
                openWith(mark)
                out += rest(dropping: " \t" + pauseMarks)
            case .close(let pair):
                closeWith(pair)
                out += spaced(after)
            case .toggleQuote:
                if isOpen(.quote) {
                    closeWith(.quote)
                    out += spaced(after)
                } else {
                    openWith(String(table.quotes.open))
                    out += rest(dropping: " \t" + pauseMarks)
                }
            case .join(let mark):
                trimEnd(command.family == .hyphen ? " \t-" : " \t")
                out += mark
                out += rest(dropping: " \t")
                lowercaseNext = command.family == .apostrophe
            case .prefix(let mark):
                openWith(mark)
                out += rest(dropping: " \t")
            case .spaced(let mark):
                trimEnd(" \t,;:")
                out += " " + mark
                out += spaced(rest(dropping: " \t,;:"))
            case .emoticon(let face):
                trimEnd(" \t,")
                out += " " + face
                out += spaced(rest(dropping: " \t,."))
            }
            return resume
        }

        private mutating func trimEnd(_ set: String) {
            while let last = out.last, set.contains(last) {
                out.removeLast()
            }
        }

        private mutating func openWith(_ mark: String) {
            trimEnd(" \t")
            if let last = out.last, !last.isNewline, !openers.contains(last) {
                out += " "
            }
            out += mark
        }

        private mutating func closeWith(_ pair: Pair) {
            let straight = pair == .quote && count("\"") % 2 == 1
            trimEnd(" \t,;:")
            switch pair {
            case .paren: out += ")"
            case .quote: out.append(straight ? "\"" : table.quotes.close)
            }
        }
    }
}
