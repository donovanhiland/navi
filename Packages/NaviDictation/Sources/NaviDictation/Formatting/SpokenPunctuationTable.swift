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

extension SpokenPunctuation {
    enum Pair: Equatable {
        case paren
        case quote
    }

    enum Mark {
        case attach(String)
        case lineEnd(String, String)
        case open(String)
        case close(Pair)
        case toggleQuote(toggles: Bool)
        case join(String)
        case prefix(String)
        case spaced(String)
        case emoticon(String)
    }

    enum Family: Hashable {
        case comma, period, question, exclamation, colon, semicolon, ellipsis, dash, hyphen
        case apostrophe, at, hashtag, dollar, quote, paren, smiley
    }

    struct Command {
        let words: [String]
        let mark: Mark
        let family: Family
        let strict: Bool
        let needsFollowing: Bool
    }

    struct Table {
        let commands: [Command]
        let blockers: Set<String>
        let prepositions: Set<String>
        let numbers: Set<String>
        let prepositionsEndSentences: Bool
        let familyBlockers: [Family: Set<String>]
        let followers: Set<String>
        let familyFollowers: [Family: Set<String>]
        let followerPrefixes: [String]
        let starters: Set<String>
        let starterPrefixes: [String]
        let quotes: (open: Character, close: Character)
        let capitalizesSentences: Bool
        let adjectivesBeforeNouns: Bool
        let possessives: Bool

        init(
            commands: [(String, Mark, Family, Placement)],
            blockers: [String],
            numbers: [String],
            prepositions: [String],
            prepositionsEndSentences: Bool = false,
            familyBlockers: [Family: [String]] = [:],
            followers: [String],
            familyFollowers: [Family: [String]] = [:],
            followerPrefixes: [String] = [],
            starters: [String],
            starterPrefixes: [String] = [],
            quotes: (open: Character, close: Character),
            capitalizesSentences: Bool = true,
            adjectivesBeforeNouns: Bool = false,
            possessives: Bool = false
        ) {
            let fold = SpokenPunctuation.fold
            self.commands = commands
                .map { phrase, mark, family, placement in
                    Command(
                        words: fold(phrase).split(whereSeparator: { $0 == " " || $0 == "-" }).map(String.init),
                        mark: mark,
                        family: family,
                        strict: placement == .strict || placement == .strictFollowing,
                        needsFollowing: placement == .following || placement == .strictFollowing
                    )
                }
                .sorted { $0.words.count > $1.words.count }
            self.blockers = Set(blockers.map(fold))
            self.prepositions = Set(prepositions.map(fold))
            self.numbers = Set(numbers.map(fold))
            self.prepositionsEndSentences = prepositionsEndSentences
            self.familyBlockers = familyBlockers.mapValues { Set($0.map(fold)) }
            self.followers = Set(followers.map(fold))
            self.familyFollowers = familyFollowers.mapValues { Set($0.map(fold)) }
            self.followerPrefixes = followerPrefixes.map(fold)
            self.starters = Set(starters.map(fold))
            self.starterPrefixes = starterPrefixes.map(fold)
            self.quotes = quotes
            self.capitalizesSentences = capitalizesSentences
            self.adjectivesBeforeNouns = adjectivesBeforeNouns
            self.possessives = possessives
        }

    }

    enum Placement {
        case lenient, strict, following, strictFollowing
    }

    static let english = Table(
        commands: [
            ("question mark", .attach("?"), .question, .strict),
            ("exclamation point", .attach("!"), .exclamation, .strict),
            ("exclamation mark", .attach("!"), .exclamation, .strict),
            ("full stop", .attach("."), .period, .lenient),
            ("period", .attach("."), .period, .strict),
            ("comma", .attach(","), .comma, .lenient),
            ("semicolon", .attach(";"), .semicolon, .lenient),
            ("semi colon", .attach(";"), .semicolon, .lenient),
            ("colon", .attach(":"), .colon, .following),
            ("ellipsis", .attach("…"), .ellipsis, .lenient),
            ("dot dot dot", .attach("…"), .ellipsis, .lenient),
            ("em dash", .join("—"), .dash, .strict),
            ("dash", .spaced("–"), .dash, .lenient),
            ("hyphen", .join("-"), .hyphen, .lenient),
            ("apostrophe", .join("'"), .apostrophe, .lenient),
            ("hashtag", .prefix("#"), .hashtag, .lenient),
            ("dollar sign", .prefix("$"), .dollar, .lenient),
            ("open quote", .open("“"), .quote, .lenient),
            ("open quotes", .open("“"), .quote, .lenient),
            ("begin quote", .open("“"), .quote, .lenient),
            ("close quote", .close(.quote), .quote, .lenient),
            ("close quotes", .close(.quote), .quote, .lenient),
            ("end quote", .close(.quote), .quote, .lenient),
            ("end quotes", .close(.quote), .quote, .lenient),
            ("unquote", .close(.quote), .quote, .lenient),
            ("quote", .toggleQuote(toggles: false), .quote, .lenient),
            ("open paren", .open("("), .paren, .lenient),
            ("open parenthesis", .open("("), .paren, .lenient),
            ("open parentheses", .open("("), .paren, .lenient),
            ("close paren", .close(.paren), .paren, .lenient),
            ("close parenthesis", .close(.paren), .paren, .lenient),
            ("close parentheses", .close(.paren), .paren, .lenient),
            ("smiley face", .emoticon(":-)"), .smiley, .strict),
            ("smiley", .emoticon(":-)"), .smiley, .strict),
            ("frowny face", .emoticon(":-("), .smiley, .strict),
            ("frowny", .emoticon(":-("), .smiley, .strict),
            ("winky face", .emoticon(";-)"), .smiley, .strict),
            ("winky", .emoticon(";-)"), .smiley, .strict),
        ],
        blockers: [
            "a", "an", "the", "this", "that", "these", "those", "my", "your", "his", "her", "its", "our", "their",
            "no", "every", "each", "any", "some", "another", "what", "which", "whose", "one", "of", "big", "huge", "giant", "little", "small",
            "large", "tiny", "red", "black", "blue", "green", "white", "yellow", "gold", "golden", "silver", "bold",
            "bright", "extra", "missing", "stray", "misplaced", "single", "double", "triple", "final", "last",
            "first", "second", "third", "next", "same", "whole", "entire", "upside", "inverted", "mad", "quick",
            "em", "en", "more", "fewer", "less",
        ],
        numbers: ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"],
        prepositions: ["in", "on", "at", "to", "for", "with", "by", "from", "about", "into", "than", "like", "without", "per"],
        prepositionsEndSentences: true,
        familyBlockers: [
            .comma: ["oxford", "serial", "decimal"],
            .period: [
                "trial", "grace", "time", "free", "waiting", "cooling", "notice", "billing", "school", "class",
                "study", "rest", "transition", "transitional", "warranty", "introductory", "honeymoon", "probation",
                "probationary", "historical", "victorian", "jurassic", "cretaceous", "triassic", "renaissance",
                "colonial", "medieval", "early", "late", "given", "certain", "limited", "specific", "extended",
                "brief", "reporting", "accounting", "fiscal", "lunch", "recovery", "adjustment", "settling",
                "initial", "current", "previous", "short", "long", "missed", "heavy", "light", "fourth", "fifth",
                "sixth", "seventh", "eighth", "dry", "rainy", "wet", "holiday", "summer", "winter", "spring",
                "fall", "lockdown", "quiet", "busy", "difficult", "hard", "tough", "rough", "happy", "sad",
                "best", "worst", "considerable", "wondrous", "tertiary", "reasonable", "significant", "prolonged",
                "lengthy", "interim", "blackout", "pay", "retention", "enrollment", "vesting", "incubation", "gestation",
                "refund", "evaluation",
            ],
            .colon: ["sigmoid", "transverse", "descending", "ascending", "inflamed", "spastic", "irritable", "healthy"],
            .dash: [
                "desperate", "frantic", "yard", "metre", "meter", "hundred", "fifty", "mile", "i", "you", "we",
                "they", "he", "she", "i'll", "we'll", "you'll", "they'll", "i'd", "will", "must", "gotta", "gonna",
                "can", "could", "should", "would", "might", "let's", "and",
            ],
            .hashtag: [
                "i", "you", "we", "they", "he", "she", "will", "can", "can't", "don't", "do", "didn't", "would",
                "should", "could", "must", "never", "always", "just", "popular", "trending", "viral", "new", "own",
                "official", "branded",
            ],
        ],
        followers: ["of", "is", "was", "are", "were", "isn't", "wasn't", "aren't", "weren't", "has", "hasn't", "had"],
        familyFollowers: [
            .comma: ["after", "before", "between", "in", "inside", "instead", "splice", "splices", "separated", "delimited", "key", "button", "placement", "rule", "rules", "usage", "sign", "symbol"],
            .period: [
                "after", "before", "in", "during", "when", "where", "for", "piece", "pieces", "drama", "dramas", "costume",
                "costumes", "cramps", "cramp", "pain", "pains", "tracker", "app", "poverty", "products", "product",
                "underwear", "blood", "end", "ends", "ended", "starts", "started", "begins", "began", "lasts", "lasted",
                "correct", "accurate", "film", "films", "features", "furniture", "room", "rooms", "key", "button",
                "sign", "symbol", "to",
            ],
            .question: ["tattoo", "tattoos", "key", "keys", "button", "sign", "symbol", "symbols", "icon", "emoji", "shape", "shaped", "necklace", "over", "hanging", "hangs", "hung", "on", "in", "after", "at"],
            .exclamation: ["tattoo", "tattoos", "key", "keys", "button", "sign", "symbol", "symbols", "icon", "emoji", "shape", "on", "in", "after", "at"],
            .colon: [
                "cancer", "cancers", "surgery", "health", "cleanse", "cleansing", "polyps", "polyp", "screening",
                "screenings", "exam", "problems", "problem", "issues", "wall", "lining", "tumor", "tumour", "disease",
                "inflammation", "function", "symbol", "sign", "key", "character", "in", "after", "between", "and", "or",
            ],
            .semicolon: ["in", "after", "between", "key", "sign", "symbol", "usage"],
            .ellipsis: ["in", "after", "key", "sign", "symbol", "usage"],
            .dash: [
                "for", "to", "cam", "cams", "board", "button", "light", "lights", "through", "across", "into", "out",
                "off", "away", "over", "around", "home", "back", "past", "down", "up", "in", "on", "mat", "by", "at",
            ],
            .hyphen: ["in", "after", "between", "key", "sign", "symbol", "usage"],
            .apostrophe: ["in", "after", "key", "sign", "symbol", "usage"],
            .at: ["key", "symbol"],
            .hashtag: ["on", "in", "for", "and", "or", "to"],
            .dollar: ["on", "in", "for", "and", "or", "key", "symbol"],
            .smiley: ["emoji", "emojis", "icon", "sticker", "stickers", "faces", "ball", "balls"],
        ],
        starters: [
            "i", "i'm", "i'll", "i've", "i'd", "you", "you're", "you'll", "we", "we're", "we'll", "he", "he's",
            "she", "she's", "they", "they're", "it", "it's", "that's", "there", "there's", "here", "here's", "this",
            "so", "and", "but", "or", "then", "because", "also", "plus", "thanks", "thank", "please", "see", "let",
            "let's", "talk", "call", "hope", "love", "cheers", "ok", "okay", "yes", "yeah", "no", "hi", "hey",
            "hello", "sorry", "maybe", "anyway", "what", "what's", "why", "how", "when", "where", "who", "if",
            "sure", "best", "regards", "just", "can", "could", "would", "will", "do", "did", "don't", "didn't",
            "not", "great", "cool", "talk", "speak", "bye", "goodbye", "kind", "warm",
        ],
        quotes: ("“", "”"),
        possessives: true
    )
}
