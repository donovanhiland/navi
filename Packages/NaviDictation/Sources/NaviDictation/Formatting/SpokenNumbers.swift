// Adapted from Hex, ios/HEXShared/Formatting/SpokenNumbers.swift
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

enum SpokenNumbers {
    static func digits(in said: String, protectedTerms: [String] = []) -> String {
        guard !said.isEmpty else { return said }
        let text = said.replacingOccurrences(of: #"([a-z])\$([0-9])"#, with: #"$1 \$$2"#, options: .regularExpression)
        let t = protect(tokenize(text), terms: protectedTerms)
        var result = ""
        var cursor = text.startIndex
        var edited = false
        var index = 0
        while index < t.count {
            switch match(t, at: index) {
            case let .edit(first, last, written):
                result += text[cursor..<t[first].range.lowerBound]
                result += written
                cursor = t[last].range.upperBound
                edited = true
                index = last + 1
            case let .skip(last):
                index = max(last, index) + 1
            case .none:
                index += 1
            }
        }
        return edited ? result + text[cursor...] : text
    }

    private struct Token {
        let range: Range<String.Index>
        let lead: String
        let core: String
        let trail: String
        let word: String
        let hasDigit: Bool
        let startsSentence: Bool
        var protected = false
        var open: Bool { trail.isEmpty }
    }

    private static func tokenize(_ text: String) -> [Token] {
        var tokens: [Token] = []
        var index = text.startIndex
        while index < text.endIndex {
            guard !text[index].isWhitespace else {
                index = text.index(after: index)
                continue
            }
            var end = index
            while end < text.endIndex, !text[end].isWhitespace { end = text.index(after: end) }
            let chunk = text[index..<end]
            let startsSentence: Bool = {
                guard let previous = tokens.last else { return true }
                if text[previous.range.upperBound..<index].contains(where: \.isNewline) { return true }
                return previous.trail.last.map { ".!?…:".contains($0) } ?? false
            }()
            let lead = chunk.prefix { !$0.isLetter && !$0.isNumber }
            let rest = chunk.dropFirst(lead.count)
            let core = String(rest.reversed().drop { !$0.isLetter && !$0.isNumber }.reversed())
            tokens.append(Token(
                range: index..<end,
                lead: String(lead),
                core: core,
                trail: String(rest.dropFirst(core.count)),
                word: core.lowercased(),
                hasDigit: chunk.contains(where: \.isNumber),
                startsSentence: startsSentence
            ))
            index = end
        }
        return tokens
    }

    private static func protect(_ tokens: [Token], terms: [String]) -> [Token] {
        func split(_ text: String) -> [String] {
            text.lowercased().split { !$0.isLetter && !$0.isNumber }.map(String.init)
        }
        var flat: [(word: String, token: Int)] = []
        for (index, token) in tokens.enumerated() {
            for word in split(token.core) { flat.append((word, index)) }
        }
        var result = tokens
        for term in terms {
            let wanted = split(term)
            guard !wanted.isEmpty, wanted.count <= flat.count,
                  wanted.contains(where: { number(of: $0) != nil || ordinals[$0] != nil || $0 == "oh" }) else { continue }
            for start in 0...(flat.count - wanted.count)
            where (0..<wanted.count).allSatisfy({ flat[start + $0].word == wanted[$0] }) {
                for offset in 0..<wanted.count { result[flat[start + offset].token].protected = true }
            }
        }
        for idiom in idioms where idiom.count <= tokens.count {
            for start in 0...(tokens.count - idiom.count) {
                let same = idiom.indices.allSatisfy { offset in
                    let token = tokens[start + offset]
                    return token.word == idiom[offset] && (offset + 1 == idiom.count || token.open)
                }
                guard same else { continue }
                for offset in idiom.indices { result[start + offset].protected = true }
            }
        }
        return result
    }

    private enum Outcome {
        case edit(Int, Int, String)
        case skip(Int)
        case none

        func isEdit(at index: Int) -> Bool {
            if case let .edit(first, _, _) = self { return first == index }
            return false
        }
    }

    private enum Kind { case digit, teen, tens, tensUnit, hundred, big }

    private struct NumberWord {
        let kind: Kind
        let value: Int

        var isTwoDigits: Bool { kind == .teen || kind == .tens || kind == .tensUnit }
        var isScale: Bool { kind == .hundred || kind == .big }
        var isUnit: Bool { kind == .digit && value > 0 }
    }

    private struct Span {
        let value: Int
        let end: Int
    }

    private struct Written {
        let text: String
        let end: Int
    }

    private static func words(_ list: String) -> Set<String> {
        Set(list.split { $0 == " " || $0 == "\n" }.map(String.init))
    }

    private static let digitWords: [String: Int] = [
        "zero": 0, "one": 1, "two": 2, "three": 3, "four": 4, "five": 5, "six": 6, "seven": 7, "eight": 8, "nine": 9,
    ]
    private static let teenWords: [String: Int] = [
        "ten": 10, "eleven": 11, "twelve": 12, "thirteen": 13, "fourteen": 14, "fifteen": 15, "sixteen": 16,
        "seventeen": 17, "eighteen": 18, "nineteen": 19,
    ]
    private static let tensWords: [String: Int] = [
        "twenty": 20, "thirty": 30, "forty": 40, "fifty": 50, "sixty": 60, "seventy": 70, "eighty": 80, "ninety": 90,
    ]
    private static let bigWords: [String: Int] = [
        "thousand": 1_000, "million": 1_000_000, "billion": 1_000_000_000, "trillion": 1_000_000_000_000,
    ]
    private static let ordinals: [String: Int] = [
        "first": 1, "second": 2, "third": 3, "fourth": 4, "fifth": 5, "sixth": 6, "seventh": 7, "eighth": 8,
        "ninth": 9, "tenth": 10, "eleventh": 11, "twelfth": 12, "thirteenth": 13, "fourteenth": 14,
        "fifteenth": 15, "sixteenth": 16, "seventeenth": 17, "eighteenth": 18, "nineteenth": 19,
        "twentieth": 20, "thirtieth": 30, "fortieth": 40, "fiftieth": 50, "sixtieth": 60, "seventieth": 70,
        "eightieth": 80, "ninetieth": 90, "hundredth": 100, "thousandth": 1_000,
    ]
    private static let idioms: [[String]] = """
        two birds with one stone
        two birds one stone
        two and two together
        two peas in a pod
        two left feet
        in two minds
        of two minds
        two thumbs up
        two wrongs
        two can play
        takes two to tango
        two of a kind
        three of a kind
        cloud nine
        high five
        whole nine yards
        seven seas
        seven deadly sins
        nine lives
        six feet under
        two way
        three way
        four way
        two faced
        two factor
        four letter word
        four letter words
        one two punch
        final four
        big four
        fantastic four
        eight ball
        three musketeers
        forty winks
        twenty questions
        two in one
        three in one
        four in one
        six degrees of separation
        eleventh hour
        six of one
        """.split(separator: "\n").map { $0.split(separator: " ").map(String.init) }
    private static let months = words("""
        january february march april may june july august september october november december
        """)
    private static let units = words("""
        k km kg mph kph gb mb tb kb lb lbs oz ml mg cm mm ft mile foot inch kilo kilogram gram pound ounce
        degree liter litre gallon meter metre kilometer kilometre
        """)
    private static let oneUnits = words("""
        km kg mph gb mb tb kb lb oz mile inch kilo kilogram gram pound ounce degree liter litre gallon meter
        metre kilometer kilometre hour gigabyte megabyte terabyte kilobyte
        """)
    private static let minuteLeads = words("""
        takes took within every exactly about under least
        """)
    private static let compoundUnits = words("""
        second minute hour day week month year mile foot inch pound ounce gallon page person dollar percent star
        point story bedroom step gigabyte gig megabyte terabyte meter metre liter litre watt volt amp gb tb mb
        kg km mm cm man
        """)
    private static let irregularPlurals = words("""
        people children men women feet teeth mice geese cattle
        """)
    private static let bridges = words("""
        more other extra new old big small little different separate additional whole full main quick short long
        free good great bad major minor key young large huge tiny
        """)
    private static let notPlural = words("""
        this his hers its yes less unless perhaps always towards besides whereas across plus minus thus was has
        does goes gets says seems means makes equals times ours yours theirs sometimes lets afterwards nowadays
        looks sounds needs wants takes comes works feels stays becomes remains keeps tells gives knows thinks
        """)
    private static let fractions = words("""
        half halves third thirds quarter quarters fourths fifths sixths sevenths eighths ninths tenths
        """)
    private static let decades = words("""
        twenties thirties forties fifties sixties seventies eighties nineties hundreds thousands millions
        billions dozen dozens
        """)
    private static let possessives = words("""
        my your his her our their
        """)
    private static let determiners = words("""
        the you us we them those these other last first next all any my your his her our their
        """)
    private static let pronounLeads = words("""
        this that the which another any each every no either some only good last
        """)
    private static let nounStops = words("""
        of and or but are were is was will can could should would have had do did that who which to in on at for
        from with by as than then so if when we i you he she it they not just also both really might may must
        came went left won because while where
        """)
    private static let labels = words("""
        step version chapter phase option part section page level tier round question room item team week month
        year player formula unit lesson episode season volume scene figure lane gate terminal platform channel
        milestone stage sprint slide tab column row priority category building apartment suite
        """)
    private static let pluralLabels = words("""
        steps versions chapters phases options parts sections pages levels tiers rounds questions rooms items
        teams weeks months years players units lessons episodes seasons volumes figures gates channels stages
        sprints slides tabs numbers
        """)
    private static let echoedLabels = words("""
        number day point plan test case group line type class table
        """)
    private static let codeLabels = words("""
        code pin route room extension gate flight bus channel area unit apartment building highway interstate
        suite zip exit
        """)
    private static let labelFollowers = words("""
        is was are and or to through in on at for from with then but so because before after again will failed
        passed today tomorrow by if when we please now also of has needs ratio odds score lead vote split margin
        """)
    private static let onePeople = words("""
        us them you these those
        """)
    private static let operators = words("""
        plus minus times over
        """)
    private static let zeroLeads = words("""
        to is equals was from below above than at of returns are be
        """)
    private static let zeroFollowers = words("""
        and to or for when if by because so but
        """)
    private static let timeLeads = words("""
        at by until till before after from
        """)
    private static let priceVerbs = words("""
        sold priced valued selling bought listed trading capped grew up down increased reduced cut rose fell
        went dropped raised
        """)
    private static let timeFollowers = words("""
        and or but on in to until till for if so today tomorrow tonight sharp this every with because then when
        at is was works eastern pacific central mountain est pst cst mst et pt ct utc gmt monday tuesday
        wednesday thursday friday saturday sunday we i you he she they please instead
        """)
    private static let timeNouns = words("""
        seconds minutes hours days weeks months years
        """)
    private static let ordinalLeads = words("""
        the my our your his her their on this every until by
        """)
    private static let ordinalNouns = words("""
        floor century birthday street avenue anniversary of day week year edition annual amendment president
        """)
    private static let yearLeads = words("""
        in since year until circa
        """)
    private static let clockDays = words("""
        today tomorrow tonight sharp monday tuesday wednesday thursday friday saturday sunday
        """)
    private static let rangeNouns = words("""
        percent per dollars ratio odds score lead vote split margin
        """)
    private static let notDecimalLeads = words("""
        at some that this any the one a which every
        """)

    private static let seriesLinks = words("and or but plus")
    private static let seriesArticles = words("a an some")
    private static let openingLeads = words("""
        at on in for to from by with after before of if when the these those all once since during
        """)
    private static let looseNouns = words("thing way point time go hand side sense bit another")
    private static let spanNouns = words("""
        second minute hour day night morning afternoon evening weekend week month year
        """)
    private static let notAfterOne = words("""
        got made said took gave lost kept ran broke died fell went still always never just only already even again too
        either each per about like here there now today yesterday tomorrow tonight out up down back off away missing
        come go if though although however maybe
        """)
    private static let irregularSingulars = [
        "people": "person", "children": "child", "men": "man", "women": "woman", "feet": "foot", "teeth": "tooth",
        "mice": "mouse", "geese": "goose",
    ]

    private static func number(of word: String) -> NumberWord? {
        if let value = digitWords[word] { return NumberWord(kind: .digit, value: value) }
        if let value = teenWords[word] { return NumberWord(kind: .teen, value: value) }
        if let value = tensWords[word] { return NumberWord(kind: .tens, value: value) }
        if word == "hundred" { return NumberWord(kind: .hundred, value: 100) }
        if let value = bigWords[word] { return NumberWord(kind: .big, value: value) }
        let parts = hyphenated(word)
        if parts.count == 2, let tens = tensWords[parts[0]], let unit = digitWords[parts[1]], unit > 0 {
            return NumberWord(kind: .tensUnit, value: tens + unit)
        }
        return nil
    }

    private static func hyphenated(_ word: String) -> [String] {
        word.split(separator: "-", omittingEmptySubsequences: false).map(String.init)
    }

    private static func numberWord(_ t: [Token], _ k: Int) -> NumberWord? {
        guard k >= 0, k < t.count, !t[k].hasDigit, !t[k].protected else { return nil }
        return number(of: t[k].word)
    }

    private static func isNumberish(_ token: Token) -> Bool {
        !token.hasDigit && !token.protected && number(of: token.word) != nil
    }

    private static func isNumeric(_ token: Token) -> Bool { token.hasDigit || isNumberish(token) }

    private static func isOrdinal(_ word: String) -> Bool {
        if ordinals[word] != nil { return true }
        let parts = hyphenated(word)
        return parts.count == 2 && tensWords[parts[0]] != nil && ordinals[parts[1]] != nil
    }

    private static func spokenDigit(_ token: Token) -> Int? {
        guard !token.hasDigit, !token.protected else { return nil }
        return token.word == "oh" ? 0 : digitWords[token.word]
    }

    private static func before(_ t: [Token], _ i: Int, _ back: Int = 1) -> String {
        guard i - back >= 0, t[(i - back)..<i].allSatisfy(\.open) else { return "" }
        return t[i - back].word
    }

    private static func after(_ t: [Token], _ end: Int, _ ahead: Int = 1) -> String {
        guard end + ahead < t.count, t[end..<(end + ahead)].allSatisfy(\.open) else { return "" }
        return t[end + ahead].word
    }

    private static func numericBefore(_ t: [Token], _ i: Int, _ back: Int) -> Bool {
        !before(t, i, back).isEmpty && isNumeric(t[i - back])
    }

    private static func numericAfter(_ t: [Token], _ end: Int, _ ahead: Int) -> Bool {
        !after(t, end, ahead).isEmpty && isNumeric(t[end + ahead])
    }

    private static func followsNumber(_ t: [Token], _ i: Int) -> Bool {
        i > 0 && t[i - 1].open && isNumeric(t[i - 1])
    }

    private static func match(_ t: [Token], at i: Int) -> Outcome {
        if let outcome = splitTime(t, at: i) { return outcome }
        let token = t[i]
        guard !token.hasDigit, !token.protected else { return .none }
        if months.contains(token.word), token.open,
           !["may", "march"].contains(token.word) || startsUpper(token) {
            if let day = dateOrdinal(t, at: i + 1) {
                return .edit(i + 1, day.end, t[i + 1].lead + day.text + t[day.end].trail)
            }
            if let date = dayAndYear(t, at: i + 1) { return date }
        }
        if token.word == "the", token.open, let day = dateOrdinal(t, at: i + 1), after(t, day.end) == "of",
           months.contains(after(t, day.end, 2)) {
            return .edit(i + 1, day.end, t[i + 1].lead + day.text)
        }
        if token.word == "minus" || token.word == "negative", token.open, !followsNumber(t, i) {
            if case let .edit(first, last, written) = number(t, at: i + 1, forced: true), first == i + 1 {
                return .edit(i, last, token.lead + "-" + written)
            }
            return .none
        }
        if token.word == "point" { return leadingPoint(t, at: i) }
        if token.word == "q", token.open, let quarter = numberWord(t, i + 1), quarter.kind == .digit,
           (1...4).contains(quarter.value) {
            return .edit(i, i + 1, token.lead + "Q\(quarter.value)" + t[i + 1].trail)
        }
        if let written = compound(token) { return .edit(i, i, written) }
        if let outcome = slashed(t, at: i) { return outcome }
        if let outcome = largeOrdinal(t, at: i) { return outcome }
        if let time = bareTime(t, at: i) { return .edit(i, time.end, token.lead + time.text + t[time.end].trail) }
        if let outcome = stacked(t, at: i) { return outcome }
        if let outcome = tollFree(t, at: i) { return outcome }
        if let outcome = digitRun(t, at: i) { return outcome }
        return number(t, at: i, forced: false)
    }

    private static func dayAndYear(_ t: [Token], at i: Int) -> Outcome? {
        guard let day = oneOrTwoDigits(t, at: i), (1...31).contains(day.value), t[day.end].open,
              let found = year(t, at: day.end + 1) else { return nil }
        return .edit(i, found.end, t[i].lead + "\(day.value), \(found.value)" + t[found.end].trail)
    }

    private static func leadingPoint(_ t: [Token], at i: Int) -> Outcome {
        guard t[i].open, !followsNumber(t, i), !notDecimalLeads.contains(before(t, i)) else { return .none }
        var end = i
        var digits = ""
        while end + 1 < t.count, t[end].open, let digit = spokenDigit(t[end + 1]) {
            digits += String(digit)
            end += 1
        }
        guard !digits.isEmpty else { return .none }
        let next = after(t, end)
        if next == "percent" { return .edit(i, end + 1, t[i].lead + "0." + digits + "%" + t[end + 1].trail) }
        guard units.contains(next) || ["miles", "inches", "seconds"].contains(next) else { return .none }
        return .edit(i, end, t[i].lead + "0." + digits)
    }

    private static func compound(_ token: Token) -> String? {
        let parts = hyphenated(token.core)
        guard parts.count >= 2, token.startsSentence || !token.core.contains(where: \.isUppercase),
              let first = number(of: parts[0].lowercased()), !first.isScale, first.value >= 2 else { return nil }
        var value = first.value
        var used = 1
        if first.kind == .tens, let unit = digitWords[parts[1]], unit > 0 {
            value += unit
            used = 2
        }
        guard used < parts.count, compoundUnits.contains(parts[used]) else { return nil }
        if parts[used] == "second", first.kind == .tens, used == 1 { return nil }
        return token.lead + "\(value)-" + parts[used...].joined(separator: "-") + token.trail
    }

    private static func slashed(_ t: [Token], at i: Int) -> Outcome? {
        guard !followsNumber(t, i) else { return nil }
        let text: String
        let end: Int
        if let day = oneOrTwoDigits(t, at: i), day.value == 24, after(t, day.end) == "seven" {
            text = "24/7"
            end = day.end + 1
        } else if t[i].word == "fifty", after(t, i) == "fifty" {
            text = "50/50"
            end = i + 1
        } else if t[i].word == "twenty", after(t, i) == "twenty", ["vision", "hindsight"].contains(after(t, i, 2)) {
            text = "20/20"
            end = i + 1
        } else {
            return nil
        }
        if t[end].open, end + 1 < t.count,
           isNumeric(t[end + 1]) || compoundUnits.contains(t[end + 1].word) || isCountNoun(t, end + 1) { return nil }
        return .edit(i, end, t[i].lead + text + t[end].trail)
    }

    private static func largeOrdinal(_ t: [Token], at i: Int) -> Outcome? {
        let word = t[i].word
        let lead = before(t, i)
        let value: Int
        var end = i
        var seconds = false
        if let single = ordinals[word] {
            guard (10..<100).contains(single), lead != "a", lead != "an", !followsNumber(t, i) else { return nil }
            value = single
        } else {
            let parts = hyphenated(word)
            let tens: Int
            let last: String
            if parts.count == 2, let found = tensWords[parts[0]] {
                tens = found
                last = parts[1]
            } else if let found = tensWords[word], t[i].open, i + 1 < t.count, !t[i + 1].protected {
                tens = found
                last = t[i + 1].word
                end = i + 1
            } else {
                return nil
            }
            guard let unit = ordinals[last], unit < 10 else { return nil }
            let ofMonth = after(t, end) == "of" && months.contains(after(t, end, 2))
            guard ordinalLeads.contains(lead) || ofMonth else { return nil }
            value = tens + unit
            seconds = unit == 2
        }
        if seconds, !ordinalNouns.contains(after(t, end)), lead != "the" || t[end].open { return nil }
        if isName(t, from: i, to: end) { return .skip(end) }
        return .edit(i, end, t[i].lead + "\(value)" + suffix(value) + t[end].trail)
    }

    private static func bareTime(_ t: [Token], at i: Int) -> Written? {
        guard let time = clockParts(t, at: i) else { return nil }
        let lead = before(t, i)
        if timeLeads.contains(lead) {
            if priceVerbs.contains(before(t, i, 2)) { return nil }
        } else {
            guard ["to", "and", "or"].contains(lead), followsHour(t, i) else { return nil }
        }
        if t[time.end].open, time.end + 1 < t.count, !timeFollowers.contains(t[time.end + 1].word) { return nil }
        return Written(text: time.text, end: time.end)
    }

    private static func splitTime(_ t: [Token], at i: Int) -> Outcome? {
        guard let hour = writtenNumber(t, i), (1...12).contains(hour), t[i].open, t[i].lead.isEmpty,
              let minutes = writtenNumber(t, i + 1), minutes < 60, t[i + 1].core.count == 2, t[i + 1].lead.isEmpty else {
            return nil
        }
        let end = i + 1
        let closed = !t[end].open || end + 1 == t.count
        if closed || !isMeridiem(t[end + 1]) {
            guard timeLeads.contains(before(t, i)), !priceVerbs.contains(before(t, i, 2)) else { return nil }
            guard closed || timeFollowers.contains(t[end + 1].word) else { return nil }
        }
        return .edit(i, end, t[i].core + ":" + t[end].core + t[end].trail)
    }

    private static func writtenNumber(_ t: [Token], _ k: Int) -> Int? {
        guard k < t.count, !t[k].protected, (1...2).contains(t[k].core.count),
              t[k].core.allSatisfy({ $0.isASCII && $0.isNumber }) else { return nil }
        return Int(t[k].core)
    }

    private static func followsHour(_ t: [Token], _ i: Int) -> Bool {
        if timeLeads.contains(before(t, i, 3)), let hour = numberWord(t, i - 2), (1...12).contains(hour.value) { return true }
        return (0..<max(0, i - 2)).contains { bareTime(t, at: $0)?.end == i - 2 }
    }

    private static func stacked(_ t: [Token], at i: Int) -> Outcome? {
        guard let count = numberWord(t, i), count.isUnit, t[i].open, !followsNumber(t, i),
              let size = oneOrTwoDigits(t, at: i + 1), size.value > 0,
              compoundUnits.contains(after(t, size.end)), t[size.end + 1].open, isPlural(t, size.end + 2) else { return nil }
        return .edit(i + 1, size.end, t[i + 1].lead + "\(size.value)")
    }

    private static func oneOrTwoDigits(_ t: [Token], at k: Int) -> Span? {
        guard let first = numberWord(t, k), !first.isScale else { return nil }
        if first.kind == .tens, t[k].open, let unit = numberWord(t, k + 1), unit.isUnit {
            return Span(value: first.value + unit.value, end: k + 1)
        }
        return Span(value: first.value, end: k)
    }

    private static func leadsScale(_ t: [Token], _ i: Int) -> Bool {
        t[i].word == "a" && t[i].open && i + 2 < t.count && t[i + 1].open && !t[i + 1].protected
            && !t[i + 1].hasDigit && ["hundred", "thousand"].contains(t[i + 1].word)
    }

    private static func startsUpper(_ token: Token) -> Bool { token.core.first?.isUppercase == true }

    private static func isCapitalised(_ token: Token) -> Bool {
        startsUpper(token) && token.core.contains(where: \.isLowercase)
    }

    private static func isName(_ t: [Token], from i: Int, to end: Int) -> Bool {
        guard startsUpper(t[i]), end + 1 < t.count, startsUpper(t[end + 1]) else { return false }
        if t[i].startsSentence {
            guard i < end, t[(i + 1)...end].contains(where: isCapitalised) else { return false }
        }
        return !isPronounI(t[end + 1].word)
    }

    private static func isPronounI(_ word: String) -> Bool {
        word == "i" || word.hasPrefix("i'") || word.hasPrefix("i’")
    }

    private static func isSingleName(_ t: [Token], from i: Int, to end: Int) -> Bool {
        guard isCapitalised(t[i]), t[i].lead.isEmpty else { return false }
        if !t[i].startsSentence {
            let label = before(t, i)
            return !labels.contains(label) && !codeLabels.contains(label) && !echoedLabels.contains(label) && label != "war"
        }
        guard t[end].open, end + 1 < t.count, isCapitalised(t[end + 1]), !isPronounI(t[end + 1].word) else { return false }
        return t[end + 1].word.hasSuffix("s") || !t[end + 1].open || !isPlural(t, end + 2)
    }

    private static func dateOrdinal(_ t: [Token], at j: Int) -> Written? {
        guard j < t.count, !t[j].hasDigit, !t[j].protected else { return nil }
        let word = t[j].word
        let value: Int
        var end = j
        if let single = ordinals[word] {
            value = single
        } else {
            let parts = hyphenated(word)
            let tens: Int
            let last: String
            if let found = tensWords[word], t[j].open, j + 1 < t.count, !t[j + 1].hasDigit, !t[j + 1].protected {
                tens = found
                last = t[j + 1].word
                end = j + 1
            } else if parts.count == 2, let found = tensWords[parts[0]] {
                tens = found
                last = parts[1]
            } else {
                return nil
            }
            guard let unit = ordinals[last], unit < 10 else { return nil }
            value = tens + unit
        }
        guard (1...31).contains(value) else { return nil }
        return Written(text: "\(value)" + suffix(value), end: end)
    }

    private static func suffix(_ value: Int) -> String {
        if (11...13).contains(value % 100) { return "th" }
        switch value % 10 {
        case 1: return "st"
        case 2: return "nd"
        case 3: return "rd"
        default: return "th"
        }
    }

    private static func joins(_ token: Token) -> Bool { token.open || token.trail == "," }

    private static func tollFree(_ t: [Token], at i: Int) -> Outcome? {
        let start = t[i].word == "one" && joins(t[i]) ? i + 1 : i
        guard !followsNumber(t, i), let eight = numberWord(t, start), eight.value == 8,
              after(t, start) == "hundred", numberWord(t, start + 1) != nil else { return nil }
        var digits = ""
        var end = start + 1
        while end + 1 < t.count, joins(t[end]), let digit = spokenDigit(t[end + 1]) {
            digits += String(digit)
            end += 1
        }
        guard digits.count == 7 else { return nil }
        let area = start > i ? "1-800" : "800"
        let number = [area, String(digits.prefix(3)), String(digits.dropFirst(3))].joined(separator: "-")
        return .edit(i, end, t[i].lead + number + t[end].trail)
    }

    private static func digitRun(_ t: [Token], at i: Int) -> Outcome? {
        let leadingOh = t[i].word == "oh"
        if leadingOh, t[i].startsSentence || t[i].core != "oh" || !t[i].open { return nil }
        if !leadingOh, before(t, i) == "oh" { return .skip(clusterEnd(t, from: i)) }
        guard let first = spokenDigit(t[i]), !followsNumber(t, i) else { return nil }
        var digits = String(first)
        var groups: [Int] = []
        var group = 1
        var end = i
        while end + 1 < t.count, joins(t[end]), let next = spokenDigit(t[end + 1]) {
            if !t[end].open {
                groups.append(group)
                group = 0
            }
            digits += String(next)
            group += 1
            end += 1
        }
        groups.append(group)
        guard digits.count >= (codeLabels.contains(before(t, i)) ? 2 : 3) else { return nil }
        if leadingOh, groups.count > 1 { return nil }
        if t[end].open, end + 1 < t.count {
            if isMeridiem(t[end + 1]) { return nil }
            if isNumeric(t[end + 1]) { return .skip(end) }
        }
        guard let text = grouped(digits: digits, groups: groups) else { return nil }
        return .edit(i, end, t[i].lead + text + t[end].trail)
    }

    private static func grouped(digits: String, groups: [Int]) -> String? {
        let all = Array(digits)
        func part(_ range: Range<Int>) -> String { String(all[range]) }
        if all.count == 10, groups == [10] || groups == [3, 3, 4] {
            return [part(0..<3), part(3..<6), part(6..<10)].joined(separator: "-")
        }
        if all.count == 11, all[0] == "1", groups == [11] || groups == [1, 3, 3, 4] || groups == [4, 3, 4] {
            return ["1", part(1..<4), part(4..<7), part(7..<11)].joined(separator: "-")
        }
        if groups == [3, 4] { return [part(0..<3), part(3..<7)].joined(separator: "-") }
        return groups.count == 1 ? digits : nil
    }

    private struct Cardinal {
        var value: Int
        var end: Int
        var words: Int
        var isYear = false
        var hasScale = false
        var bigScale: (value: Int, word: String)?
        var bigScales = 0
        var ambiguous = false
        var single: Int?
    }

    private enum Last { case none, unit, teen, tens, hundred, big, and }

    private static func year(_ t: [Token], at i: Int) -> Cardinal? {
        guard i + 1 < t.count, t[i].open, !t[i].protected else { return nil }
        let century: Int
        switch t[i].word {
        case "nineteen": century = 19
        case "twenty": century = 20
        case "sixteen" where yearLeads.contains(before(t, i)): century = 16
        case "seventeen" where yearLeads.contains(before(t, i)): century = 17
        case "eighteen" where yearLeads.contains(before(t, i)): century = 18
        default: return nil
        }
        let rest: Span
        if let next = numberWord(t, i + 1), next.isTwoDigits, let found = oneOrTwoDigits(t, at: i + 1) {
            rest = found
        } else if after(t, i) == "oh", t[i + 1].open, let unit = numberWord(t, i + 2), unit.isUnit {
            rest = Span(value: unit.value, end: i + 2)
        } else {
            return nil
        }
        if century < 19, t[rest.end].open, rest.end + 1 < t.count,
           compoundUnits.contains(t[rest.end + 1].word) || isCountNoun(t, rest.end + 1) { return nil }
        return Cardinal(value: century * 100 + rest.value, end: rest.end, words: rest.end - i + 1, isYear: true)
    }

    private static func cardinal(_ t: [Token], at i: Int) -> Cardinal? {
        guard i < t.count, isNumberish(t[i]) || leadsScale(t, i) else { return nil }
        guard var parsed = year(t, at: i) ?? scan(t, at: i) else { return nil }
        if t[parsed.end].open, parsed.end + 1 < t.count, isNumberish(t[parsed.end + 1]) { parsed.ambiguous = true }
        if followsNumber(t, i), !t[i - 1].hasDigit { parsed.ambiguous = true }
        if i >= 2, t[i - 1].open, t[i - 2].open, !t[i - 2].hasDigit, !t[i - 2].protected {
            let link = t[i - 1].word
            let first = t[i - 2].word
            if link == "and", first == "hundred" || bigWords[first] != nil, !endsBetween(t, i - 2) { parsed.ambiguous = true }
            if link == "point", number(of: first) != nil { parsed.ambiguous = true }
        }
        return parsed
    }

    private static func splitsBetween(_ t: [Token], from start: Int, and: Int) -> Bool {
        guard before(t, start) == "between" else { return false }
        var k = and + 1
        while k < t.count, isNumberish(t[k]), t[k].open { k += 1 }
        return k >= t.count || t[k].word != "and"
    }

    private static func endsBetween(_ t: [Token], _ last: Int) -> Bool {
        var start = last
        while start > 0, t[start - 1].open, isNumberish(t[start - 1]) { start -= 1 }
        return before(t, start) == "between"
    }

    private static func scan(_ t: [Token], at i: Int) -> Cardinal? {
        let fromA = leadsScale(t, i)
        let adding: Set<Last> = [.none, .hundred, .big, .and]
        let small: Set<Last> = [.unit, .teen, .tens]
        var total = 0
        var current = fromA ? 1 : 0
        var last = fromA ? Last.unit : Last.none
        var words = fromA ? 1 : 0
        var end = i
        var hasScale = false
        var lastBig: (value: Int, word: String)?
        var bigScales = 0
        var ambiguous = false
        var j = fromA ? i + 1 : i
        while j < t.count {
            let token = t[j]
            if token.word == "and", last == .hundred || last == .big, token.open, let joined = numberWord(t, j + 1),
               !joined.isScale, joined.value > 0, !splitsBetween(t, from: i, and: j) {
                last = .and
                j += 1
                continue
            }
            guard let found = numberWord(t, j) else { break }
            let zero = found.kind == .digit && found.value == 0
            let fits: Bool
            switch found.kind {
            case .digit:
                fits = zero ? words == 0 : adding.contains(last) || last == .tens
            case .hundred:
                fits = small.contains(last) && (1...99).contains(current)
            case .big:
                let descends = lastBig.map { found.value < $0.value } ?? true
                fits = (small.contains(last) || last == .hundred) && current > 0 && descends
            case .teen, .tens, .tensUnit:
                fits = adding.contains(last)
            }
            guard fits else {
                ambiguous = words > 0
                break
            }
            switch found.kind {
            case .hundred:
                current *= 100
                last = .hundred
                hasScale = true
            case .big:
                total += current * found.value
                current = 0
                last = .big
                hasScale = true
                lastBig = (found.value, token.word)
                bigScales += 1
            case .tens:
                current += found.value
                last = .tens
            case .teen:
                current += found.value
                last = .teen
            case .digit, .tensUnit:
                current += found.value
                last = .unit
            }
            words += 1
            end = j
            j += 1
            if zero || !token.open { break }
        }
        guard words > 0, !fromA || end > i + 1 else { return nil }
        var parsed = Cardinal(value: total + current, end: end, words: words, hasScale: hasScale)
        parsed.bigScale = last == .big ? lastBig : nil
        parsed.bigScales = bigScales
        parsed.ambiguous = ambiguous
        if words == 1, let only = number(of: t[i].word), only.kind == .digit { parsed.single = only.value }
        return parsed
    }

    private static func clusterEnd(_ t: [Token], from i: Int) -> Int {
        var j = i
        while j + 1 < t.count, t[j].open, isNumberish(t[j + 1]) || t[j + 1].word == "point" { j += 1 }
        return j
    }

    private static func written(_ number: Cardinal) -> String {
        if number.isYear { return String(number.value) }
        if let big = number.bigScale, number.bigScales == 1, big.value >= 1_000_000, number.value % big.value == 0 {
            return "\(number.value / big.value) \(big.word)"
        }
        return grouped(number.value)
    }

    private static func grouped(_ value: Int) -> String {
        let plain = String(value)
        guard value >= 10_000 else { return plain }
        var result = ""
        for (offset, character) in plain.reversed().enumerated() {
            if offset > 0, offset % 3 == 0 { result.append(",") }
            result.append(character)
        }
        return String(result.reversed())
    }

    private static func decimal(_ t: [Token], after number: Cardinal, from i: Int) -> (text: String, end: Int, ambiguous: Bool)? {
        guard !number.isYear, number.bigScale == nil, after(t, number.end) == "point",
              !after(t, number.end, 2).isEmpty else { return nil }
        if number.value == 1, number.words == 1, notDecimalLeads.contains(before(t, i)) { return nil }
        var text = String(number.value)
        var end = number.end
        var points = 0
        var j = number.end + 1
        while j + 1 < t.count, t[end].open, t[j].word == "point", t[j].open {
            var digits = ""
            var k = j + 1
            if let next = numberWord(t, k), next.isTwoDigits, let pair = oneOrTwoDigits(t, at: k) {
                digits = String(pair.value)
                end = pair.end
                k = pair.end + 1
            } else {
                while k < t.count, let digit = spokenDigit(t[k]) {
                    digits += String(digit)
                    end = k
                    k += 1
                    if !t[end].open { break }
                }
            }
            guard !digits.isEmpty else { break }
            text += "." + digits
            points += 1
            j = k
        }
        guard points > 0 else { return nil }
        if points == 1, let big = bigWords[after(t, end)], big >= 1_000_000 {
            text += " " + t[end + 1].word
            end += 1
        }
        let ambiguous = t[end].open && end + 1 < t.count && isNumberish(t[end + 1])
        return (text, end, ambiguous)
    }

    private static func number(_ t: [Token], at i: Int, forced: Bool) -> Outcome {
        guard i < t.count, isNumberish(t[i]) || leadsScale(t, i) else { return .none }
        if let time = clockTime(t, at: i) { return time }
        guard let number = cardinal(t, at: i) else { return .none }
        if number.ambiguous { return .skip(clusterEnd(t, from: i)) }
        var text = t[i].lead + written(number)
        var end = number.end
        var isDecimal = false
        if let point = decimal(t, after: number, from: i) {
            if point.ambiguous { return .skip(clusterEnd(t, from: point.end)) }
            text = t[i].lead + point.text
            end = point.end
            isDecimal = true
        }
        let trail = t[end].trail
        let next = end + 1
        let open = t[end].open && next < t.count
        if open, t[next].hasDigit { return .skip(end) }
        if i > 0, t[i - 1].open, t[i - 1].hasDigit { return .skip(end) }
        let single = isDecimal ? nil : number.single
        let plain = !isDecimal && !number.isYear && !number.hasScale
        if !forced {
            if isName(t, from: i, to: end) || (single != nil && isSingleName(t, from: i, to: end)) { return .skip(end) }
            if plain, isClockPhrase(t, i) { return .skip(end) }
            if open, plain, !pronounLeads.contains(before(t, i)), let second = ratioSecond(t, after: end),
               Self.number(t, at: second, forced: false).isEdit(at: second) {
                return .edit(i, end, text)
            }
            if plain, number.value <= 11, ["foot", "feet"].contains(before(t, i)), !before(t, i, 2).isEmpty,
               t[i - 2].hasDigit || isHeight(t, at: i - 2) {
                return .edit(i, end, text + trail)
            }
        }
        if open {
            let word = t[next].word
            if word == "percent" { return .edit(i, next, text + "%" + t[next].trail) }
            if word == "per", after(t, end, 2) == "cent" { return .edit(i, next + 1, text + "%" + t[next + 1].trail) }
            if word == "dollar" || word == "dollars" {
                let amount = String(text.dropFirst(t[i].lead.count))
                return money(t, at: i, amount: amount, isDecimal: isDecimal, dollars: next)
            }
            if plain, number.value < 1000, word == "k" || t[next].core == "D" {
                return .edit(i, next, text + t[next].core.uppercased() + t[next].trail)
            }
            let isSeconds = word == "second" && (single ?? 0) >= 2
            if isOrdinal(word), !isSeconds { return .skip(next) }
            if plain, (1...12).contains(number.value), isMeridiem(t[next]) || word == "o'clock" || word == "o’clock" {
                return .edit(i, end, text)
            }
            if !forced, plain, number.value < 100, let outcome = range(t, number, at: i, text: text) {
                return outcome
            }
            let isHalves = fractions.contains(word) && !(word == "quarters" && single == 2)
            if isHalves || decades.contains(word) { return .skip(end) }
            if word == "and", fractions.contains(after(t, end, 3)), after(t, end, 2) == "a" || numericAfter(t, end, 2) {
                return .skip(end)
            }
        }
        guard !forced, let value = single else { return .edit(i, end, text + trail) }
        let isNumeral: Bool
        switch value {
        case 0: isNumeral = zeroIsNumeral(t, i)
        case 1: isNumeral = oneIsNumeral(t, i)
        default: isNumeral = !keepsWord(t, i, value)
        }
        return isNumeral ? Outcome.edit(i, end, text + trail) : Outcome.skip(end)
    }

    private static func isClockPhrase(_ t: [Token], _ i: Int) -> Bool {
        let from = before(t, i, 2)
        switch before(t, i) {
        case "past": return from == "quarter" || from == "half" || numericBefore(t, i, 2)
        case "to", "till", "after": return from == "quarter"
        default: return false
        }
    }

    private static func keepsWord(_ t: [Token], _ i: Int, _ value: Int) -> Bool {
        let lead = before(t, i)
        let next = after(t, i)
        if lead == "no" { return true }
        if determiners.contains(lead), !nounFollows(t, i) {
            let isShare = before(t, i, 2) == "of" && numericBefore(t, i, 3)
            if !isShare { return true }
        }
        if possessives.contains(lead), next == "cents" { return true }
        if lead == "or", !numericBefore(t, i, 2), ["a", "an", "one", "another"].contains(before(t, i, 3)) { return true }
        if value == 2, lead == "in" || lead == "into", next.isEmpty { return true }
        if next == "by", after(t, i, 2) == t[i].word { return true }
        return lead == "by" && before(t, i, 2) == t[i].word
    }

    private static func nounFollows(_ t: [Token], _ i: Int) -> Bool {
        for ahead in 1...3 {
            let word = after(t, i, ahead)
            if word.isEmpty || t[i + ahead].hasDigit || nounStops.contains(word) { return false }
            if ahead == 1, units.contains(word) || compoundUnits.contains(word) || word == "quarters" || word == "times" {
                return true
            }
            if isPlural(t, i + ahead) { return true }
        }
        return false
    }

    private static func continuesLabel(_ t: [Token], _ i: Int) -> Bool {
        let next = after(t, i)
        if next.isEmpty { return true }
        guard labelFollowers.contains(next) else { return false }
        let beyond = after(t, i, 2)
        if next == "of" { return !onePeople.contains(beyond) }
        return !((next == "has" || next == "needs") && beyond == "to")
    }

    private static func isLabelled(_ t: [Token], _ i: Int) -> Bool {
        let label = before(t, i)
        guard !label.isEmpty else { return false }
        if labels.contains(label), continuesLabel(t, i) { return true }
        if pluralLabels.contains(label) {
            let linked = ["and", "or", "to", "through"].contains(after(t, i)) && numericAfter(t, i, 2)
            return linked || commaNumber(t, i)
        }
        guard labels.contains(label) || echoedLabels.contains(label) else { return false }
        return (1..<t.count).contains { k in
            k != i && t[k - 1].open && t[k - 1].word == label && isNumeric(t[k])
        }
    }

    private static func commaNumber(_ t: [Token], _ i: Int) -> Bool {
        t[i].trail == "," && i + 1 < t.count && isNumeric(t[i + 1])
    }

    private static func isLinked(_ t: [Token], _ i: Int) -> Bool {
        let lead = before(t, i)
        let next = after(t, i)
        let word = t[i].word
        let first = before(t, i, 2)
        if numericBefore(t, i, 2) {
            if operators.contains(lead) || lead == "equals" || (lead == "by" && first != word) { return true }
            if lead == "is" || lead == "makes", operators.contains(before(t, i, 3)), numericBefore(t, i, 4) { return true }
            let links = ["to", "through", "or"].contains(lead) || (lead == "and" && before(t, i, 3) == "between")
            if links, first != word, next != "of", continuesLabel(t, i) { return true }
        }
        if numericAfter(t, i, 2) {
            if operators.contains(next) || (next == "by" && after(t, i, 2) != word) { return true }
            let links = ["to", "through", "or"].contains(next) || (next == "and" && lead == "between")
            if links, t[i + 2].hasDigit, !pronounLeads.contains(lead) { return true }
        }
        if !t[i].open || i + 1 == t.count, i > 0, t[i - 1].trail == ",", isNumeric(t[i - 1]) { return true }
        return commaNumber(t, i) && !pronounLeads.contains(lead)
    }

    private static func oneIsNumeral(_ t: [Token], _ i: Int) -> Bool {
        let lead = before(t, i)
        let next = after(t, i)
        if oneUnits.contains(next) || (next == "minute" && minuteLeads.contains(lead)) { return true }
        if lead == "at", clockDays.contains(next) { return true }
        if isLabelled(t, i) || isLinked(t, i) || countsWithOthers(t, i) { return true }
        if next == "and", numericAfter(t, i, 2), ["", "are", "were"].contains(after(t, i, 3)), !pronounLeads.contains(lead) {
            return true
        }
        guard t[i].startsSentence, t[i].trail == "," || t[i].trail == ":" else { return false }
        return ((i + 1)..<t.count).contains { k in
            (t[k].word == "two" || t[k].word == "2") && t[k].trail == t[i].trail
                && (t[k].startsSentence || t[k - 1].trail == ",")
        }
    }

    private static func countsWithOthers(_ t: [Token], _ i: Int) -> Bool {
        countsOneThing(t, i) && (seriesAfter(t, i) || seriesBefore(t, i) || sameNounCounted(t, i))
    }

    private static func countsOneThing(_ t: [Token], _ i: Int) -> Bool {
        guard t[i].word == "one", !t[i].hasDigit, !t[i].protected, !followsNumber(t, i) else { return false }
        let lead = before(t, i)
        if lead == "no" || lead == "not" || (lead != "only" && pronounLeads.contains(lead)) { return false }
        if possessives.contains(lead) || labels.contains(lead) || echoedLabels.contains(lead) { return false }
        let noun = after(t, i)
        guard !noun.isEmpty, !isNumeric(t[i + 1]), !isPlural(t, i + 1) else { return false }
        if nounStops.contains(noun) || notAfterOne.contains(noun) || fractions.contains(noun) || notPlural.contains(noun) {
            return false
        }
        if noun.contains("'") || noun.contains("’") { return false }
        if noun.hasSuffix("ly"), noun != "family" { return false }
        if noun.count > 4, noun.hasSuffix("ed"), !noun.hasSuffix("eed") { return false }
        return !(1...3).contains { looseNouns.contains(after(t, i, $0)) }
    }

    private static func isSeriesWord(_ t: [Token], _ k: Int) -> Bool {
        !isNumeric(t[k]) && !t[k].core.isEmpty && (t[k].word == "of" || !nounStops.contains(t[k].word))
    }

    private static func itemEnd(_ t: [Token], from first: Int) -> Int? {
        var k = first
        while k < t.count, k < first + 5 {
            guard isSeriesWord(t, k) else { return nil }
            if !t[k].open || k + 1 == t.count { return k }
            if seriesLinks.contains(t[k + 1].word) || afterBullet(t, k + 1) > k + 1 { return k }
            k += 1
        }
        return nil
    }

    private static func afterBullet(_ t: [Token], _ k: Int) -> Int {
        var cue = k
        if cue + 1 < t.count, ["next", "new", "another", "last"].contains(t[cue].word), t[cue].open { cue += 1 }
        guard cue < t.count, t[cue].word == "bullet" else { return k }
        return t[cue].open && cue + 1 < t.count && t[cue + 1].word == "point" ? cue + 2 : cue + 1
    }

    private static func beforeBullet(_ t: [Token], _ k: Int) -> Int {
        for size in 1...3 where k - size + 1 >= 0 {
            guard afterBullet(t, k - size + 1) == k + 1 else { continue }
            if size == 3 || k - size < 0 || afterBullet(t, k - size) != k + 1 { return k - size }
        }
        return k
    }

    private static func countEnd(_ t: [Token], _ k: Int) -> Int? {
        if t[k].protected || followsNumber(t, k) { return nil }
        if t[k].hasDigit {
            let isPlain = t[k].lead.isEmpty && t[k].core != "1" && t[k].core.allSatisfy { $0.isASCII && $0.isNumber }
            return isPlain ? k : nil
        }
        guard let count = cardinal(t, at: k), !count.ambiguous, count.value >= 2,
              number(t, at: k, forced: false).isEdit(at: k) else { return nil }
        return count.end
    }

    private static func countedNoun(_ t: [Token], after end: Int) -> Int? {
        for ahead in 1...3 {
            let word = after(t, end, ahead)
            guard !word.isEmpty, isSeriesWord(t, end + ahead) else { return nil }
            if units.contains(word) || isPlural(t, end + ahead) || isPluralName(t[end + ahead]) { return end + ahead }
        }
        return nil
    }

    private static func isPluralName(_ token: Token) -> Bool {
        isCapitalised(token) && token.core.allSatisfy(\.isLetter) && token.word.hasSuffix("s") && !token.word.hasSuffix("ss")
    }

    private static func isSizeOnly(_ t: [Token], after end: Int, to last: Int) -> Bool {
        last > end && ((end + 1)...last).allSatisfy { bridges.contains(t[$0].word) }
    }

    private static func singular(_ word: String) -> String {
        if let single = irregularSingulars[word] { return single }
        if word.hasSuffix("ies"), word.count > 4 { return String(word.dropLast(3)) + "y" }
        if ["sses", "shes", "ches", "xes", "zes"].contains(where: { word.hasSuffix($0) }) { return String(word.dropLast(2)) }
        return word.hasSuffix("s") ? String(word.dropLast()) : word
    }

    private static func pairs(_ t: [Token], one: Int, noun: Int?, bare: Bool) -> Bool {
        let oneSpans = spanNouns.contains(t[one + 1].word)
        let otherSpans = noun.map { spanNouns.contains(singular(t[$0].word)) } ?? false
        return oneSpans == otherSpans || (otherSpans && !bare)
    }

    private static func seriesAfter(_ t: [Token], _ i: Int) -> Bool {
        var start = i
        while let last = itemEnd(t, from: start + 1), last + 1 < t.count {
            var next = afterBullet(t, last + 1)
            var linked = next > last + 1
            if !linked, !joins(t[last]) { return false }
            if next + 1 < t.count, seriesLinks.contains(t[next].word), t[next].open {
                linked = true
                next += 1
            }
            guard next < t.count else { return false }
            if let end = countEnd(t, next) {
                let noun = countedNoun(t, after: end)
                let close = itemEnd(t, from: end + 1)
                if noun == nil {
                    guard let close, isSizeOnly(t, after: end, to: close) else { return false }
                }
                if !linked {
                    guard let close, !openingLeads.contains(before(t, i)) else { return false }
                    if let noun, noun != close, after(t, noun) != "of" { return false }
                }
                return pairs(t, one: i, noun: noun, bare: !linked)
            }
            guard seriesArticles.contains(t[next].word) || countsOneThing(t, next) else { return false }
            start = next
        }
        return false
    }

    private static func seriesBefore(_ t: [Token], _ i: Int) -> Bool {
        var start = i
        while start > 1 {
            var last = beforeBullet(t, start - 1)
            let bullet = last < start - 1
            var linked = bullet
            if last > 0, seriesLinks.contains(t[last].word), t[last].open {
                linked = true
                last -= 1
            }
            guard last >= 1, bullet || t[last].trail == "," || (linked && t[last].open) else { return false }
            var found: Int?
            var k = last - 1
            while k >= 0, k >= last - 5, t[k].open {
                if let end = countEnd(t, k), itemEnd(t, from: end + 1) == last {
                    let noun = countedNoun(t, after: end)
                    if noun == nil, !isSizeOnly(t, after: end, to: last) { return false }
                    return (linked || !openingLeads.contains(before(t, k))) && pairs(t, one: i, noun: noun, bare: !linked)
                }
                if seriesArticles.contains(t[k].word) || countsOneThing(t, k), itemEnd(t, from: k + 1) == last {
                    found = k
                    break
                }
                k -= 1
            }
            guard let found else { return false }
            start = found
        }
        return false
    }

    private static func sameNounCounted(_ t: [Token], _ i: Int) -> Bool {
        var nouns: Set<String> = []
        for ahead in 1...3 {
            let word = after(t, i, ahead)
            guard !word.isEmpty, isSeriesWord(t, i + ahead), word != "of" else { break }
            if !spanNouns.contains(word), !bridges.contains(word) { nouns.insert(word) }
        }
        guard !nouns.isEmpty else { return false }
        var k = i
        while !t[k].startsSentence { k -= 1 }
        while k < t.count, k <= i || !t[k].startsSentence {
            if k != i, isNumeric(t[k]), let end = countEnd(t, k), let noun = countedNoun(t, after: end),
               nouns.contains(singular(t[noun].word)) { return true }
            k += 1
        }
        return false
    }

    private static func zeroIsNumeral(_ t: [Token], _ i: Int) -> Bool {
        let next = after(t, i)
        if !next.isEmpty, isCountNoun(t, i + 1) { return true }
        if isLabelled(t, i) || isLinked(t, i) { return true }
        return zeroLeads.contains(before(t, i)) && (next.isEmpty || zeroFollowers.contains(next))
    }

    private static func ratioSecond(_ t: [Token], after end: Int) -> Int? {
        let skipped = after(t, end) == "times" ? 1 : 0
        let ahead: Int
        if after(t, end) == "in" {
            ahead = 2
        } else if after(t, end, skipped + 1) == "out", after(t, end, skipped + 2) == "of" {
            ahead = skipped + 3
        } else {
            return nil
        }
        guard !after(t, end, ahead).isEmpty, isNumberish(t[end + ahead]) else { return nil }
        if ahead == 2, let second = cardinal(t, at: end + 2), timeNouns.contains(after(t, second.end)) { return nil }
        return end + ahead
    }

    private static func isHeight(_ t: [Token], at k: Int) -> Bool {
        guard let feet = cardinal(t, at: k), !feet.ambiguous, feet.end == k, let value = feet.single else { return false }
        return value >= 2
    }

    private static func range(_ t: [Token], _ first: Cardinal, at i: Int, text: String) -> Outcome? {
        let end = first.end
        let link = end + 1
        let word = t[link].word
        let lead = before(t, i)
        let between = word == "and" && lead == "between"
        guard ["to", "through", "or", "past"].contains(word) || between, t[link].open,
              let second = cardinal(t, at: link + 1), !second.ambiguous else { return nil }
        var secondEnd = second.end
        var secondPlain = !second.isYear && !second.hasScale && second.value < 100
        if let point = decimal(t, after: second, from: link + 1) {
            secondEnd = point.end
            secondPlain = false
        }
        if word == "past" { return .skip(secondEnd) }
        guard secondPlain else {
            let scale = t[secondEnd].word == "hundred" ? 100 : bigWords[t[secondEnd].word] ?? 0
            let shares = scale > 0 && (word == "or" || (first.value >= 2 && second.value / scale > first.value))
            return shares ? Outcome.skip(secondEnd) : Outcome.edit(i, end, text)
        }
        if first.single == 1, second.value == 1 || (pronounLeads.contains(lead) && lead != "the") { return .skip(secondEnd) }
        if second.single == 1, !continuesLabel(t, secondEnd) { return nil }
        let measured = t[secondEnd].open && secondEnd + 1 < t.count
            && (isCountNoun(t, secondEnd + 1) || rangeNouns.contains(t[secondEnd + 1].word))
        let descends = first.value > second.value && second.value <= 12
        if word == "to", descends, !measured, [5, 10, 20, 25].contains(first.value) { return .skip(secondEnd) }
        return .edit(i, end, text)
    }

    private static func clockParts(_ t: [Token], at i: Int) -> Written? {
        guard let hour = numberWord(t, i), (1...12).contains(hour.value), t[i].open, !followsNumber(t, i) else { return nil }
        let minutes: Span
        if let next = numberWord(t, i + 1), next.isTwoDigits, let found = oneOrTwoDigits(t, at: i + 1), found.value < 60 {
            minutes = found
        } else if after(t, i) == "oh", t[i + 1].open, let unit = numberWord(t, i + 2), unit.isUnit {
            minutes = Span(value: unit.value, end: i + 2)
        } else {
            return nil
        }
        return Written(text: "\(hour.value):" + (minutes.value < 10 ? "0" : "") + "\(minutes.value)", end: minutes.end)
    }

    private static func clockTime(_ t: [Token], at i: Int) -> Outcome? {
        guard let time = clockParts(t, at: i), t[time.end].open, time.end + 1 < t.count,
              isMeridiem(t[time.end + 1]) else { return nil }
        return .edit(i, time.end, t[i].lead + time.text)
    }

    private static func isMeridiem(_ token: Token) -> Bool {
        let plain = token.word.replacingOccurrences(of: ".", with: "")
        return !token.hasDigit && (plain == "am" || plain == "pm")
    }

    private static func money(_ t: [Token], at i: Int, amount: String, isDecimal: Bool, dollars: Int) -> Outcome {
        var written = amount
        var end = dollars
        if isDecimal, let dot = written.firstIndex(of: "."), written.distance(from: dot, to: written.endIndex) == 2 {
            written += "0"
        }
        if !isDecimal, !written.contains(" "), t[dollars].open {
            var j = dollars + 1
            if after(t, dollars) == "and", t[j].open { j += 1 }
            if let cents = cardinal(t, at: j), !cents.ambiguous, !cents.isYear, !cents.hasScale,
               (1...99).contains(cents.value), ["cents", "cent"].contains(after(t, cents.end)) {
                written += "." + (cents.value < 10 ? "0" : "") + "\(cents.value)"
                end = cents.end + 1
            }
        }
        return .edit(i, end, t[i].lead + "$" + written + t[end].trail)
    }

    private static func isCountNoun(_ t: [Token], _ k: Int) -> Bool {
        guard k < t.count, !t[k].hasDigit, !t[k].core.isEmpty else { return false }
        let word = t[k].word
        if units.contains(word) { return true }
        return bridges.contains(word) && t[k].open ? isPlural(t, k + 1) : isPlural(t, k)
    }

    private static func isPlural(_ t: [Token], _ k: Int) -> Bool {
        guard k < t.count, t[k].core.first?.isLowercase == true, t[k].core.allSatisfy(\.isLetter) else { return false }
        let word = t[k].word
        if irregularPlurals.contains(word) { return true }
        guard word.count >= 3, word.hasSuffix("s"), !notPlural.contains(word), !fractions.contains(word),
              !decades.contains(word) else { return false }
        return !["ss", "us", "is"].contains { word.hasSuffix($0) }
    }
}
