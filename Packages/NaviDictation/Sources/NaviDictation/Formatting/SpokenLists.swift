// Adapted from Hex, ios/HEXShared/Formatting/SpokenLists.swift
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

enum SpokenLists {
    static func format(_ text: String) -> String {
        let table = Table.english
        guard !text.isEmpty else { return text }
        return listing(breaking(text, table), table)
    }

    private struct Token {
        let text: String
        let isWord: Bool
        let folded: String
    }

    private static func tokenize(_ text: String) -> [Token] {
        var tokens: [Token] = []
        var current = ""
        var currentIsWord: Bool?
        func flush() {
            guard let isWord = currentIsWord else { return }
            let folded = isWord ? current.folding(options: [.caseInsensitive, .diacriticInsensitive], locale: nil) : current
            tokens.append(Token(text: current, isWord: isWord, folded: folded))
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

    private static func joined(_ tokens: ArraySlice<Token>) -> String {
        tokens.map(\.text).joined()
    }

    private static let clauseBoundaries: Set<Character> = [".", ",", ";", ":", "!", "?", "…", "—", "–", "\n", "(", "¿", "¡"]

    private struct Words {
        let tokens: [Token]
        let table: Table

        func isWord(_ index: Int) -> Bool { tokens.indices.contains(index) && tokens[index].isWord }

        func spacesOnly(_ index: Int) -> Bool {
            tokens.indices.contains(index) && !tokens[index].isWord
                && tokens[index].text.allSatisfy { $0 == " " || $0 == "\t" }
        }

        func phrase(_ words: [String], at index: Int) -> Int? {
            var position = index
            for (number, word) in words.enumerated() {
                if number > 0 {
                    guard spacesOnly(position) else { return nil }
                    position += 1
                }
                guard isWord(position), tokens[position].folded == word else { return nil }
                position += 1
            }
            return position
        }

        func nextWord(after end: Int) -> String? {
            spacesOnly(end) && isWord(end + 1) ? tokens[end + 1].folded : nil
        }

        func previousWord(before index: Int) -> String? {
            index >= 2 && spacesOnly(index - 1) && isWord(index - 2) ? tokens[index - 2].folded : nil
        }

        func startsClause(_ index: Int) -> Bool {
            var position = index
            while position >= 2 {
                if tokens[position - 1].text.contains(where: clauseBoundaries.contains) { return true }
                guard table.connectors.contains(tokens[position - 2].folded) else { return false }
                position -= 2
            }
            return true
        }

        func separator(at end: Int) -> String {
            tokens.indices.contains(end) && !tokens[end].isWord ? tokens[end].text : ""
        }

        func markFollows(_ end: Int) -> Bool {
            let separator = self.separator(at: end)
            guard let mark = separator.first, ",:.)".contains(mark) else { return false }
            return separator.dropFirst().first?.isWhitespace ?? (end + 1 >= tokens.count)
        }

        func number(at index: Int) -> Int? {
            guard isWord(index) else { return nil }
            let word = tokens[index].folded
            if let value = table.cardinals[word] { return value }
            guard word.count <= 2, word.allSatisfy(\.isASCII), let value = Int(word), (1...20).contains(value) else { return nil }
            return value
        }
    }

    private static func breaking(_ text: String, _ table: Table) -> String {
        let words = Words(tokens: tokenize(text), table: table)
        let tokens = words.tokens
        var out = ""
        var index = 0
        var sawWord = false
        while index < tokens.count {
            if tokens[index].isWord, sawWord, let (breaks, end) = lineBreak(at: index, words) {
                var hadComma = false
                while let last = out.last, last == " " || last == "\t" || last == "," || last == ";" {
                    hadComma = hadComma || last == ","
                    out.removeLast()
                }
                if keepsComma(after: out, hadComma: hadComma, table) { out += "," }
                out += breaks
                index = end
                if index < tokens.count, !tokens[index].isWord {
                    out += tokens[index].text.drop { " \t,.;:".contains($0) }
                    index += 1
                }
                continue
            }
            sawWord = sawWord || tokens[index].isWord
            out += tokens[index].text
            index += 1
        }
        return out
    }

    private static func keepsComma(after output: String, hadComma: Bool, _ table: Table) -> Bool {
        let line = String(output.reversed().prefix { $0 != "\n" }.reversed())
        guard let last = line.last, last.isLetter || last.isNumber else { return false }
        let words = tokenize(line).filter(\.isWord).map(\.folded)
        guard let first = words.first else { return false }
        if words.count == 2 || words.count == 3, table.greetings.contains(first) { return hadComma || words.count == 2 }
        return hadComma && words.count <= 3 && table.signOffs.contains(first)
    }

    private static func lineBreak(at index: Int, _ words: Words) -> (String, Int)? {
        for (phrase, breaks) in words.table.breaks {
            guard let end = words.phrase(phrase, at: index) else { continue }
            if let previous = words.previousWord(before: index), words.table.determiners.contains(previous) || previous == "brand" {
                return nil
            }
            if let next = words.nextWord(after: end), words.table.breakFollowers.contains(next) { return nil }
            return (breaks, end)
        }
        return nil
    }

    private enum Family: Equatable {
        case ordinal
        case cardinal
        case keyword(String)
        case bullet
    }

    private struct Marker {
        let family: Family
        let value: Int
        let start: Int
        let end: Int
    }

    private static func markers(_ words: Words) -> [Marker] {
        var found: [Marker] = []
        var index = 0
        while index < words.tokens.count {
            if words.isWord(index), let marker = marker(at: index, words) {
                found.append(marker)
                index = marker.end
            } else {
                index += 1
            }
        }
        return found
    }

    private static func marker(at index: Int, _ words: Words) -> Marker? {
        let table = words.table
        let word = words.tokens[index].folded

        for (phrase, needsMark) in table.finals {
            guard let end = words.phrase(phrase, at: index), words.startsClause(index) else { continue }
            let after = words.separator(at: end)
            if needsMark, !after.hasPrefix(","), !after.hasPrefix(":") { continue }
            return Marker(family: .ordinal, value: 0, start: index, end: end)
        }
        for (phrase, value) in table.ordinalPhrases {
            guard let end = words.phrase(phrase, at: index), words.startsClause(index) else { continue }
            return Marker(family: .ordinal, value: value, start: index, end: end)
        }
        if table.keywords.contains(word), words.spacesOnly(index + 1), let value = words.number(at: index + 2),
           words.startsClause(index) {
            if let next = words.nextWord(after: index + 3), table.keywordFollowers.contains(next) { return nil }
            return Marker(family: .keyword(word), value: value, start: index, end: index + 3)
        }
        for (phrase, placement) in table.bullets {
            guard let end = words.phrase(phrase, at: index) else { continue }
            return bullet(at: index, end: end, placement, words)
        }
        if let value = table.ordinal(word), words.startsClause(index) {
            if words.spacesOnly(index + 1), words.phrase(table.ofAll, at: index + 2) != nil {
                return Marker(family: .ordinal, value: value, start: index, end: index + 1 + 2 * table.ofAll.count)
            }
            if let next = words.nextWord(after: index + 1), table.ordinalFollowers.contains(next) { return nil }
            return Marker(family: .ordinal, value: value, start: index, end: index + 1)
        }
        if let value = words.number(at: index), words.startsClause(index) {
            guard words.markFollows(index + 1) else { return nil }
            return Marker(family: .cardinal, value: value, start: index, end: index + 1)
        }
        return nil
    }

    private static func bullet(at index: Int, end: Int, _ placement: Placement, _ words: Words) -> Marker? {
        let table = words.table
        let previous = words.previousWord(before: index)
        let blocked = previous.map { table.determiners.contains($0) || table.bulletBlockers.contains($0) } ?? false
        guard words.startsClause(index) || (placement == .anywhere && !blocked) else { return nil }
        if placement == .marked, !words.markFollows(end) { return nil }
        if let next = words.nextWord(after: end), table.bulletFollowers.contains(next) { return nil }
        if words.spacesOnly(end), words.number(at: end + 1) != nil {
            let past = end + 2
            if words.markFollows(past) { return Marker(family: .bullet, value: 1, start: index, end: past) }
            guard let after = words.nextWord(after: past), !table.connectors.contains(after),
                  !table.alternatives.contains(after), !table.bulletFollowers.contains(after) else { return nil }
        }
        return Marker(family: .bullet, value: 1, start: index, end: end)
    }

    private static func lists(_ markers: [Marker]) -> [[Marker]] {
        var runs: [[Marker]] = []
        for (position, first) in markers.enumerated() {
            if first.family == .bullet {
                let run = markers[position...].filter { $0.family == .bullet }
                if run.count >= 2 { runs.append(Array(run)) }
                continue
            }
            guard first.value == 1 else { continue }
            var run = [first]
            for marker in markers[(position + 1)...] where marker.family == first.family {
                if marker.value == run.count + 1 {
                    run.append(marker)
                } else if marker.value == 0, run.count >= 2 {
                    run.append(marker)
                    break
                }
            }
            if run.count >= 2 { runs.append(run) }
        }
        return runs
    }

    private static func listing(_ text: String, _ table: Table) -> String {
        let words = Words(tokens: tokenize(text), table: table)
        for run in lists(markers(words)) {
            if let formatted = format(run, words) { return formatted }
        }
        return text
    }

    private static func format(_ run: [Marker], _ words: Words) -> String? {
        let tokens = words.tokens
        let table = words.table
        guard let last = run.last else { return nil }

        var itemsEnd = tokens.count
        var tailStart = tokens.count
        var tailBreak = "\n"
        var sawWord = false
        for index in last.end..<tokens.count {
            if tokens[index].isWord {
                if sawWord, let end = listEnd(at: index, words) {
                    itemsEnd = index - 1
                    tailStart = end + (words.isWord(end) ? 0 : 1)
                    break
                }
                sawWord = true
                continue
            }
            guard sawWord, index + 1 < tokens.count else { continue }
            let separator = tokens[index].text
            if separator.contains("\n") || endsSentence(separator, after: tokens[index - 1].folded) {
                itemsEnd = index
                tailStart = listEnd(at: index + 1, words).map { $0 + 1 } ?? index + 1
                tailBreak = separator.contains("\n\n") ? "\n\n" : "\n"
                break
            }
        }

        var items: [String] = []
        for (number, marker) in run.enumerated() {
            let end = number + 1 < run.count ? run[number + 1].start : itemsEnd
            var raw = joined(tokens[marker.end..<end])
            if number + 1 == run.count, itemsEnd < tokens.count {
                let separator = tokens[itemsEnd].text
                raw += separator.prefix { !$0.isWhitespace }
            }
            let item = cleanItem(raw, table)
            guard !item.isEmpty else { return nil }
            items.append(item)
        }

        var output = lead(joined(tokens[..<run[0].start]), table)
        let isBullet = run[0].family == .bullet
        output += items.enumerated()
            .map { isBullet ? "- " + $0.element : "\($0.offset + 1). " + $0.element }
            .joined(separator: "\n")

        if tailStart < tokens.count {
            let tail = joined(tokens[tailStart...]).trimmingCharacters(in: .whitespacesAndNewlines)
            if !tail.isEmpty {
                output += tailBreak + listing(tail, table)
            }
        }
        return output
    }

    private static func listEnd(at index: Int, _ words: Words) -> Int? {
        let table = words.table
        for phrase in table.listEnds {
            guard let end = words.phrase(phrase, at: index) else { continue }
            if let previous = words.previousWord(before: index),
               table.determiners.contains(previous) || table.listEndBlockers.contains(previous) { return nil }
            if let next = words.nextWord(after: end), table.listEndFollowers.contains(next) { return nil }
            return end
        }
        return nil
    }

    private static func lead(_ text: String, _ table: Table) -> String {
        let trimmed = String(text.reversed().drop { $0 == " " || $0 == "\t" }.reversed())
        if trimmed.hasSuffix("\n") { return trimmed }
        var lead = stripTrailingConnectors(text.trimmingCharacters(in: .whitespacesAndNewlines), table)
        while let mark = lead.last, ",;-–—".contains(mark) {
            lead.removeLast()
            lead = lead.trimmingCharacters(in: .whitespaces)
        }
        guard let mark = lead.last else { return "" }
        return lead + (mark.isLetter || mark.isNumber ? ":\n" : "\n")
    }

    static func item(_ raw: String) -> String { cleanItem(raw, .english) }

    private static let abbreviations: Set<String> = [
        "mr", "mrs", "ms", "dr", "st", "jr", "sr", "prof", "vs", "etc", "inc", "ltd", "approx", "sra", "dra", "ud", "uds",
    ]

    private static func endsSentence(_ separator: String, after word: String) -> Bool {
        guard let markIndex = separator.firstIndex(where: { ".!?…".contains($0) }),
              separator[separator.index(after: markIndex)...].first?.isWhitespace == true else { return false }
        if separator[markIndex] == "." && (abbreviations.contains(word) || (word.count == 1 && word.first?.isLetter == true)) {
            return false
        }
        return true
    }

    private static func cleanItem(_ raw: String, _ table: Table) -> String {
        var item = String(raw.drop { " \t\n,:.;)-–—".contains($0) })
        var previous = ""
        while previous != item {
            previous = item
            item = item.trimmingCharacters(in: .whitespacesAndNewlines)
            if !item.hasSuffix("..."), let mark = item.last, ",;:.".contains(mark) {
                item.removeLast()
            }
            item = stripTrailingConnectors(item, table)
        }
        return capitalizingFirstWord(item)
    }

    private static func stripTrailingConnectors(_ text: String, _ table: Table) -> String {
        var text = text
        while let space = text.lastIndex(where: { $0 == " " || $0 == "," }) {
            let last = text[text.index(after: space)...].folding(options: [.caseInsensitive, .diacriticInsensitive], locale: nil)
            guard table.connectors.contains(last) || table.alternatives.contains(last) else { break }
            text = String(text[..<space]).trimmingCharacters(in: .whitespaces)
            while text.last == "," { text.removeLast() }
        }
        return text
    }

    private static func capitalizingFirstWord(_ text: String) -> String {
        guard let first = text.firstIndex(where: { $0.isLetter || $0.isNumber }), text[first].isLetter else { return text }
        let word = text[first...].prefix { !$0.isWhitespace }
        if word.contains("@") || word.dropFirst().contains(where: \.isUppercase) { return text }
        var result = text
        result.replaceSubrange(first...first, with: String(text[first]).uppercased())
        return result
    }

    private enum Placement {
        case anywhere, clauseStart, marked
    }

    private struct Table {
        let breaks: [([String], String)]
        let determiners: Set<String>
        let breakFollowers: Set<String>
        let connectors: Set<String>
        let alternatives: Set<String>
        let ordinals: [String: Int]
        let digitOrdinalSuffixes: [String]
        let ordinalPhrases: [([String], Int)]
        let ordinalFollowers: Set<String>
        let ofAll: [String]
        let finals: [([String], Bool)]
        let cardinals: [String: Int]
        let keywords: Set<String>
        let keywordFollowers: Set<String>
        let bullets: [([String], Placement)]
        let bulletBlockers: Set<String>
        let bulletFollowers: Set<String>
        let listEnds: [[String]]
        let listEndBlockers: Set<String>
        let listEndFollowers: Set<String>
        let greetings: Set<String>
        let signOffs: Set<String>

        func ordinal(_ word: String) -> Int? {
            if let value = ordinals[word] { return value }
            for suffix in digitOrdinalSuffixes where word.hasSuffix(suffix) {
                let digits = word.dropLast(suffix.count)
                if !digits.isEmpty, digits.count <= 2, digits.allSatisfy(\.isASCII), let value = Int(digits),
                   (1...20).contains(value) {
                    return value
                }
            }
            return nil
        }

        static let english = Table(
            breaks: [(["new", "paragraph"], "\n\n"), (["new", "line"], "\n"), (["line", "break"], "\n")],
            determiners: [
                "a", "an", "the", "this", "that", "these", "those", "my", "your", "his", "her", "its", "our", "their",
                "one", "another", "every", "each", "any", "some", "no", "to", "of", "in", "on", "with", "for", "at",
                "by", "from", "silver", "magic", "rubber", "plastic", "stray", "whole", "entire",
            ],
            breakFollowers: [
                "of", "items", "item", "is", "was", "are", "were", "has", "had", "will", "would", "that", "which",
                "for", "from", "cook", "cooks", "worker", "workers", "manager", "managers", "up", "breaks",
            ],
            connectors: ["and", "then", "also", "plus"],
            alternatives: ["or"],
            ordinals: [
                "first": 1, "firstly": 1, "second": 2, "secondly": 2, "third": 3, "thirdly": 3, "fourth": 4,
                "fourthly": 4, "fifth": 5, "fifthly": 5, "sixth": 6, "seventh": 7, "eighth": 8, "ninth": 9,
                "tenth": 10,
            ],
            digitOrdinalSuffixes: ["st", "nd", "rd", "th"],
            ordinalPhrases: [],
            ordinalFollowers: [
                "time", "times", "place", "thing", "things", "one", "ones", "day", "days", "week", "weeks", "month",
                "months", "year", "years", "half", "class", "person", "people", "hand", "floor", "grade", "round",
                "prize", "guess", "guessed", "guessing", "nature", "rate", "aid", "base", "cousin", "cousins", "date",
                "name", "impression", "choice", "language", "lady", "world", "edition", "gear", "love", "sight",
                "glance", "mate", "chance", "try", "attempt", "look", "night", "kiss", "draft", "opinion", "wave",
                "quarter", "season", "episode", "chapter", "page", "row", "team", "degree", "letter", "word", "words",
                "course", "act", "part", "period", "hour", "minute", "thought", "thoughts", "off", "up", "to", "in",
                "on", "at", "and", "or", "is", "was", "came", "come", "served", "last", "of", "string", "fiddle",
                "semester", "term", "born", "child", "son", "daughter", "baby", "wife", "husband", "job", "line",
                "generation", "step", "steps", "officer", "lieutenant", "amendment", "street", "avenue", "best",
                "most", "largest", "biggest", "point", "points", "bullet", "bullets", "item", "items", "reason", "reasons",
                "question", "option", "priority", "paragraph", "sentence", "section",
            ],
            ofAll: ["of", "all"],
            finals: [(["last", "but", "not", "least"], false), (["finally"], false), (["lastly"], false), (["last"], true)],
            cardinals: [
                "one": 1, "two": 2, "three": 3, "four": 4, "five": 5, "six": 6, "seven": 7, "eight": 8, "nine": 9,
                "ten": 10,
            ],
            keywords: ["number", "step", "item", "point"],
            keywordFollowers: [
                "is", "was", "are", "were", "has", "had", "of", "and", "or", "to", "in", "on", "will", "would", "should", "can",
                "for", "takes", "took", "needs", "says", "said", "percent", "priority", "reason", "fan", "fans", "pick", "choice",
                "seed", "spot", "song", "hit", "rule", "thing", "most", "best", "goal", "concern", "issue", "problem", "pencil", "pencils",
            ],
            bullets: [
                (["next", "bullet", "point"], .anywhere), (["new", "bullet", "point"], .clauseStart),
                (["another", "bullet", "point"], .clauseStart), (["first", "bullet", "point"], .marked),
                (["second", "bullet", "point"], .marked), (["third", "bullet", "point"], .marked),
                (["last", "bullet", "point"], .marked), (["final", "bullet", "point"], .marked),
                (["bullet", "point"], .anywhere), (["next", "bullet"], .anywhere),
                (["new", "bullet"], .clauseStart), (["another", "bullet"], .clauseStart),
                (["first", "bullet"], .marked), (["second", "bullet"], .marked),
                (["third", "bullet"], .marked), (["last", "bullet"], .marked),
                (["final", "bullet"], .marked), (["next", "item"], .anywhere),
                (["bullet"], .anywhere), (["dash"], .clauseStart),
            ],
            bulletBlockers: ["after", "before", "per", "first", "second", "third", "last", "final", "previous"],
            bulletFollowers: [
                "points", "proof", "proofs", "train", "trains", "wound", "wounds", "hole", "holes", "journal",
                "journals", "casing", "casings", "shell", "shells", "ant", "ants", "is", "was", "hit", "hits",
                "went", "flew", "of", "in", "list", "lists", "are", "were", "about", "after", "by", "for", "from", "to", "at",
                "with", "and", "or", "that", "will", "would", "should", "can", "needs", "says", "vest", "vests", "style", "styles",
                "format", "character", "characters", "symbol", "symbols", "number", "numbers", "has", "had", "cam", "cams", "board",
            ],
            listEnds: [
                ["end", "of", "bullet", "points"], ["end", "of", "bullets"], ["end", "of", "list"], ["end", "the", "list"],
                ["end", "bullet", "points"], ["end", "bullets"], ["end", "list"],
            ],
            listEndBlockers: ["back", "front", "high", "low", "dead", "year", "month", "week", "week's", "and", "or"],
            listEndFollowers: ["of", "item", "items", "is", "was", "are", "were"],
            greetings: ["dear", "hi", "hello", "hey"],
            signOffs: ["thanks", "thank", "best", "regards", "kind", "warm", "cheers", "sincerely", "yours", "respectfully", "love"]
        )

    }
}
