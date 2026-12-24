import Foundation

enum SentencePolish {
    private static let subject = "(?:i|you|we|they|he|she|it|this|that)"
    private static let auxiliary = "(?:is|are|do|does|did|can|will|would|should|could|was|were|have|has)"
    private static let mostWordsInAQuestion = 25

    private static let abbreviations: Set<String> = [
        "mr", "mrs", "ms", "dr", "st", "jr", "sr", "prof", "vs", "etc", "inc", "ltd", "approx", "dept", "est", "fig",
    ]

    private static let marks: [(pattern: String, replacement: String)] = [
        (#"[ \t]+([,.?!;])(?=\s|$)"#, "$1"),
        (#",(?: ?,)+"#, ","),
        (#"([\w)”"])\.\.(?=\s|$)"#, "$1."),
        (#"([\w)”"])\.([?!])"#, "$1$2"),
        (#"([?!])[.,](?=\s|$)"#, "$1"),
        (#",([.?!])(?=\s|$)"#, "$1"),
    ]

    private static let commas: [(pattern: String, replacement: String, anyCase: Bool)] = [
        (#"(^|[.?!] )(unfortunately|fortunately|meanwhile|therefore|furthermore|moreover|additionally|nevertheless|nonetheless|consequently|for example|for instance|in fact|in addition|in other words|on the other hand|in conclusion|to be honest|to be fair|first of all) (?!(?:for|enough|of|to|with|about|is|was|and|or|on|side)\b)(?=[\w"“\$#])"#, "$1$2, ", true),
        (#"(^|[.?!] )(however) (?=(?:the|there|there's|this|that's|it's|i'm|i've|i'd|we're|we've|they're|he's|she's|our|my|if|when|(?:i|we|they|he|she|it) (?:am|is|are|was|were|have|has|had|can|can't|cannot|could|couldn't|will|won't|would|wouldn't|should|shouldn't|do not|did not|didn't|don't|doesn't|isn't|wasn't|aren't|weren't|think|believe|still|also|really|never|might|must))\b(?!')(?![^.?!]*,))"#, "$1$2, ", true),
        (#"(^|[.?!] )(by the way) (?=(?:i|can|could|did|do|is|are|what|how|have|has|there's|thanks|if)\b(?![^.?!]*,))"#, "$1$2, ", true),
        (#"(^|[.?!] )(yes|yeah|yep|no|nope|okay|ok|well|sure) (?=(?:i|i'm|i'll|i've|i'd|we|we're|we'll|we've|it's|that's|he's|she's|they're|let's|you're|you can|that works|it is|it was)\b)"#, "$1$2, ", true),
        (#"(^|[.?!] )([Hh]i|[Hh]ey|[Hh]ello|[Gg]ood morning|[Gg]ood afternoon|[Gg]ood evening) ((?!(?:I|How|What|When|Where|Why|Who|Can|Could|Would|Will|Are|Is|Do|Did|This|That|It|We|You|Just|Thanks|The|My|So|If|Let|Please|Quick|Good)\b)[A-Z][a-z]+|there|everyone|everybody|all|team|guys|folks) (?=(?:I|I'm|I've|I'll|I'd|how|what|what's|when|where|why|just|quick|thanks|thank|please|let's|hope|it's|this is|we|we're|we've|we'll|(?:can|could|would|will|did|do|are|have|were) (?:you|we|I|they))\b)"#, "$1$2 $3, ", false),
    ]

    private static let questionOpener = #"^(?:(?:so|and|but|okay|ok|hey|hi|hello|well|also|yeah|yes|no|wait|sorry|please|quick question),? |(?:now|then), ){0,2}(?:(?:hi |hey |hello )?[\w'’]+, )?"#

    private static let questions: [String] = [
        #"^(?:can|could|would|will|can't|couldn't|wouldn't|won't) (?:i|you|we|they|he|she|it|this|there|anyone|someone|the|my|your|our|these|those)\b"#,
        #"^(?:do|did|don't|didn't) (?:we|they|i)\b|^(?:do|did|didn't) you\b|^(?:does|did|doesn't|didn't) (?:he|she|it|this|that|the|my|your|our|anyone|everyone)\b"#,
        #"^(?:is|are|was|isn't|aren't|wasn't|weren't) (?:you|we|they|he|she|it|this|that|these|those|anyone|everyone)\b|^were (?:you|we|they|these|those) (?!to\b)|^am i\b|^(?:is|are) (?:there|your)\b|^(?:was|were) there (?:a|an|any|anything|some)\b|^are the\b|^is the (?!best\b|worst\b|first\b|last\b|same\b|only\b|one\b|most\b|reason\b|case\b)"#,
        #"^(?:have|haven't) (?:you|we|they|i)\b|^(?:has|hasn't) (?:he|she|it|this|that|anyone|everyone|the|your|my|our)\b"#,
        #"^(?:should|shouldn't) (?:i|we|they|he|she|it)\b|^may i\b"#,
        #"^(?:what|where|when|why|how) (?:do|does|did|don't|doesn't|didn't|can|can't|could|should|would|will|have|has) \#(subject)\b"#,
        #"^who (?:do|does|did|can|could|should|would|will|have|has) (?:i|you|we|they|he|she)\b|^who (?:did|does) (?:it|this|that)$"#,
        #"^how (?:much|many|long|often|far|old|big|soon|fast|late|hard)(?: \w+){0,2} \#(auxiliary) (?:\#(subject)|there|the|your)\b"#,
        #"^(?:what|which) (?:time|day|date|year|color|colour|size|version|one|ones|way|file|page|team|city|part|number|name|price|plan|option) \#(auxiliary) (?:\#(subject)|there|the|your)\b"#,
        #"^(?:how about|what about|what if|how come|why not)\b"#,
        #", (?:(?:is|are|was|were|do|does|did|could|would|should|have|has)n't|won't|can't) (?:i|you|we|they|he|she|it|there|that)$|, don't you think$"#,
        #"^(?!.*\bleft, right$)(?:\S+ ){2,}\S+, right$"#,
    ]

    private static let openQuestion = #"^(?:what|who|where|when|why|how)(?:['’]s| is| are| was| were) (?!(?:once|needed|required|important|clear|certain|interesting|strange|true|known|more|worse|better|done)\b)|^(?:what|where|when|why|how) (?:do|does|did|can|could|should|would|will|have|has) (?:the|my|your|our|there|these|those|anyone|people)\b"#
    private static let secondVerb = #"^\S+(?: is| are| was| were)?\b.*(?: (?:is|are|was|were|isn't|aren't|wasn't|means|meant)\b|\w['’]s (?!(?:name|house|office|car|phone|birthday|email)\b))"#
    private static let newThought = #", (?:i|i'm|i'll|i'd|i've|we|we're|we'll|we'd|we've|he|she|they|they're|it|it's|that's|you|you're|you'll|but|so|because|if|otherwise|then|let's|just|tell|no|yes)\b"#
    private static let notAQuestion = #"^(?:do you know what,|what's up\b.*,)"#
    private static let agreement = #"\bso $"#
    private static let whWord = #"^(?:what|who|where|when|why|how|which)\b"#
    private static let nameOnly = #"^(?!hi |hey |hello )[\w'’]+, $"#
    private static let relative = #"^(?:who|which|where|when)\b"#

    static func format(_ text: String) -> String {
        text.split(separator: "\n", omittingEmptySubsequences: false)
            .map { formatLine(String($0)) }
            .joined(separator: "\n")
    }

    private static func formatLine(_ line: String) -> String {
        guard !line.isEmpty else { return line }
        var line = line
        for mark in marks {
            line = line.replacingOccurrences(of: mark.pattern, with: mark.replacement, options: .regularExpression)
        }
        line = Series.commas(in: line)
        for comma in commas {
            let options: String.CompareOptions = comma.anyCase ? [.regularExpression, .caseInsensitive] : .regularExpression
            line = line.replacingOccurrences(of: comma.pattern, with: comma.replacement, options: options)
        }
        return sentences(in: line).enumerated()
            .map { ended($0.offset == 0 ? $0.element : DictationFormatter.capitalizingWord($0.element)) }
            .joined()
    }

    private static func sentences(in line: String) -> [String] {
        var sentences: [String] = []
        var current = ""
        var closed = false
        for character in line {
            if character == " " {
                closed = closed || endsSentence(current)
            } else if closed {
                sentences.append(current)
                current = ""
                closed = false
            }
            current.append(character)
        }
        if !current.isEmpty { sentences.append(current) }
        return sentences
    }

    private static func endsSentence(_ text: String) -> Bool {
        guard let last = text.last else { return false }
        if last == "?" || last == "!" { return true }
        guard last == ".", !text.hasSuffix("..") else { return false }
        let tail = text.dropLast().split(separator: " ", omittingEmptySubsequences: false).last ?? ""
        let word = SpokenPunctuation.fold(String(tail.drop { "(“\"".contains($0) }))
        if word.contains("."), word.contains(where: \.isLetter),
           word.split(separator: ".", omittingEmptySubsequences: false).allSatisfy({ $0.count <= 1 }) {
            return false
        }
        if word.count == 1, word != "i", word.first?.isLetter == true { return false }
        return !abbreviations.contains(word)
    }

    private static func ended(_ sentence: String) -> String {
        var body = sentence
        while body.last == " " { body.removeLast() }
        let spaces = String(sentence.dropFirst(body.count))
        if body.hasSuffix("."), !body.hasSuffix("..") { body.removeLast() }
        guard let last = body.last, last.isLetter || last.isNumber, isQuestion(body) else { return sentence }
        return body + "?" + spaces
    }

    static func isQuestion(_ sentence: String) -> Bool {
        var text = sentence.replacingOccurrences(of: "’", with: "'")
        if text.hasPrefix("- ") { text.removeFirst(2) }
        guard !text.contains(where: { "“\":;".contains($0) }) else { return false }
        let opener = match(questionOpener, in: text).map { String(text[$0]) } ?? ""
        for start in [opener, ""] {
            let rest = String(text.dropFirst(start.count))
            let words = rest.split(separator: " ", omittingEmptySubsequences: false).count
            if !start.isEmpty {
                if matches(agreement, start), words <= 4, !matches(whWord, rest) { continue }
                if matches(nameOnly, start), matches(relative, rest) { continue }
            }
            guard words >= 2, words <= mostWordsInAQuestion, !matches(newThought, rest), !matches(notAQuestion, rest) else { continue }
            if questions.contains(where: { matches($0, rest) }) { return true }
            if let open = match(openQuestion, in: rest), !matches(secondVerb, "x " + String(rest[open.upperBound...])) { return true }
        }
        return false
    }

    private static func match(_ pattern: String, in text: String) -> Range<String.Index>? {
        text.range(of: pattern, options: [.regularExpression, .caseInsensitive])
    }

    private static func matches(_ pattern: String, _ text: String) -> Bool {
        match(pattern, in: text) != nil
    }
}
