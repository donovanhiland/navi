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

namespace Navi.Core;

internal static partial class SpokenPunctuation
{
    private enum Family
    {
        Comma, Period, Question, Exclamation, Colon, Semicolon, Ellipsis, Dash, Hyphen,
        Apostrophe, At, Hashtag, Dollar, Quote, Paren, Smiley,
    }

    private enum MarkKind
    {
        Attach, Open, CloseQuote, CloseParen, ToggleQuote, Join, Prefix, Spaced, Emoticon,
    }

    private sealed record Command(string[] Words, MarkKind Kind, string Mark, Family Family, bool Strict, bool NeedsFollowing);

    private static Command Make(string phrase, MarkKind kind, string mark, Family family, bool strict, bool needsFollowing) =>
        new(phrase.Split(' '), kind, mark, family, strict, needsFollowing);

    private static readonly Command[] Commands = new[]
    {
        Make("question mark", MarkKind.Attach, "?", Family.Question, true, false),
        Make("exclamation point", MarkKind.Attach, "!", Family.Exclamation, true, false),
        Make("exclamation mark", MarkKind.Attach, "!", Family.Exclamation, true, false),
        Make("full stop", MarkKind.Attach, ".", Family.Period, false, false),
        Make("period", MarkKind.Attach, ".", Family.Period, true, false),
        Make("comma", MarkKind.Attach, ",", Family.Comma, false, false),
        Make("semicolon", MarkKind.Attach, ";", Family.Semicolon, false, false),
        Make("semi colon", MarkKind.Attach, ";", Family.Semicolon, false, false),
        Make("colon", MarkKind.Attach, ":", Family.Colon, false, true),
        Make("ellipsis", MarkKind.Attach, "…", Family.Ellipsis, false, false),
        Make("dot dot dot", MarkKind.Attach, "…", Family.Ellipsis, false, false),
        Make("em dash", MarkKind.Join, "—", Family.Dash, true, false),
        Make("dash", MarkKind.Spaced, "–", Family.Dash, false, false),
        Make("hyphen", MarkKind.Join, "-", Family.Hyphen, false, false),
        Make("apostrophe", MarkKind.Join, "'", Family.Apostrophe, false, false),
        Make("hashtag", MarkKind.Prefix, "#", Family.Hashtag, false, false),
        Make("dollar sign", MarkKind.Prefix, "$", Family.Dollar, false, false),
        Make("open quote", MarkKind.Open, "“", Family.Quote, false, false),
        Make("open quotes", MarkKind.Open, "“", Family.Quote, false, false),
        Make("begin quote", MarkKind.Open, "“", Family.Quote, false, false),
        Make("close quote", MarkKind.CloseQuote, "", Family.Quote, false, false),
        Make("close quotes", MarkKind.CloseQuote, "", Family.Quote, false, false),
        Make("end quote", MarkKind.CloseQuote, "", Family.Quote, false, false),
        Make("end quotes", MarkKind.CloseQuote, "", Family.Quote, false, false),
        Make("unquote", MarkKind.CloseQuote, "", Family.Quote, false, false),
        Make("quote", MarkKind.ToggleQuote, "", Family.Quote, false, false),
        Make("open paren", MarkKind.Open, "(", Family.Paren, false, false),
        Make("open parenthesis", MarkKind.Open, "(", Family.Paren, false, false),
        Make("open parentheses", MarkKind.Open, "(", Family.Paren, false, false),
        Make("close paren", MarkKind.CloseParen, "", Family.Paren, false, false),
        Make("close parenthesis", MarkKind.CloseParen, "", Family.Paren, false, false),
        Make("close parentheses", MarkKind.CloseParen, "", Family.Paren, false, false),
        Make("smiley face", MarkKind.Emoticon, ":-)", Family.Smiley, true, false),
        Make("smiley", MarkKind.Emoticon, ":-)", Family.Smiley, true, false),
        Make("frowny face", MarkKind.Emoticon, ":-(", Family.Smiley, true, false),
        Make("frowny", MarkKind.Emoticon, ":-(", Family.Smiley, true, false),
        Make("winky face", MarkKind.Emoticon, ";-)", Family.Smiley, true, false),
        Make("winky", MarkKind.Emoticon, ";-)", Family.Smiley, true, false),
    }.OrderByDescending(c => c.Words.Length).ToArray();

    private static readonly HashSet<string> Blockers =
    [
        "a", "an", "the", "this", "that", "these", "those", "my", "your", "his", "her", "its", "our", "their",
        "no", "every", "each", "any", "some", "another", "what", "which", "whose", "one", "of", "big", "huge", "giant", "little", "small",
        "large", "tiny", "red", "black", "blue", "green", "white", "yellow", "gold", "golden", "silver", "bold",
        "bright", "extra", "missing", "stray", "misplaced", "single", "double", "triple", "final", "last",
        "first", "second", "third", "next", "same", "whole", "entire", "upside", "inverted", "mad", "quick",
        "em", "en", "more", "fewer", "less",
    ];

    private static readonly HashSet<string> Numbers = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    private static readonly HashSet<string> Prepositions = ["in", "on", "at", "to", "for", "with", "by", "from", "about", "into", "than", "like", "without", "per"];

    private static readonly Dictionary<Family, HashSet<string>> FamilyBlockers = new()
    {
        [Family.Comma] = ["oxford", "serial", "decimal"],
        [Family.Period] = [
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
        [Family.Colon] = ["sigmoid", "transverse", "descending", "ascending", "inflamed", "spastic", "irritable", "healthy"],
        [Family.Dash] = [
            "desperate", "frantic", "yard", "metre", "meter", "hundred", "fifty", "mile", "i", "you", "we",
            "they", "he", "she", "i'll", "we'll", "you'll", "they'll", "i'd", "will", "must", "gotta", "gonna",
            "can", "could", "should", "would", "might", "let's", "and",
        ],
        [Family.Hashtag] = [
            "i", "you", "we", "they", "he", "she", "will", "can", "can't", "don't", "do", "didn't", "would",
            "should", "could", "must", "never", "always", "just", "popular", "trending", "viral", "new", "own",
            "official", "branded",
        ],
    };

    private static readonly HashSet<string> Followers = ["of", "is", "was", "are", "were", "isn't", "wasn't", "aren't", "weren't", "has", "hasn't", "had"];

    private static readonly Dictionary<Family, HashSet<string>> FamilyFollowers = new()
    {
        [Family.Comma] = ["after", "before", "between", "in", "inside", "instead", "splice", "splices", "separated", "delimited", "key", "button", "placement", "rule", "rules", "usage", "sign", "symbol"],
        [Family.Period] = [
            "after", "before", "in", "during", "when", "where", "for", "piece", "pieces", "drama", "dramas", "costume",
            "costumes", "cramps", "cramp", "pain", "pains", "tracker", "app", "poverty", "products", "product",
            "underwear", "blood", "end", "ends", "ended", "starts", "started", "begins", "began", "lasts", "lasted",
            "correct", "accurate", "film", "films", "features", "furniture", "room", "rooms", "key", "button",
            "sign", "symbol", "to",
        ],
        [Family.Question] = ["tattoo", "tattoos", "key", "keys", "button", "sign", "symbol", "symbols", "icon", "emoji", "shape", "shaped", "necklace", "over", "hanging", "hangs", "hung", "on", "in", "after", "at"],
        [Family.Exclamation] = ["tattoo", "tattoos", "key", "keys", "button", "sign", "symbol", "symbols", "icon", "emoji", "shape", "on", "in", "after", "at"],
        [Family.Colon] = [
            "cancer", "cancers", "surgery", "health", "cleanse", "cleansing", "polyps", "polyp", "screening",
            "screenings", "exam", "problems", "problem", "issues", "wall", "lining", "tumor", "tumour", "disease",
            "inflammation", "function", "symbol", "sign", "key", "character", "in", "after", "between", "and", "or",
        ],
        [Family.Semicolon] = ["in", "after", "between", "key", "sign", "symbol", "usage"],
        [Family.Ellipsis] = ["in", "after", "key", "sign", "symbol", "usage"],
        [Family.Dash] = [
            "for", "to", "cam", "cams", "board", "button", "light", "lights", "through", "across", "into", "out",
            "off", "away", "over", "around", "home", "back", "past", "down", "up", "in", "on", "mat", "by", "at",
        ],
        [Family.Hyphen] = ["in", "after", "between", "key", "sign", "symbol", "usage"],
        [Family.Apostrophe] = ["in", "after", "key", "sign", "symbol", "usage"],
        [Family.At] = ["key", "symbol"],
        [Family.Hashtag] = ["on", "in", "for", "and", "or", "to"],
        [Family.Dollar] = ["on", "in", "for", "and", "or", "key", "symbol"],
        [Family.Smiley] = ["emoji", "emojis", "icon", "sticker", "stickers", "faces", "ball", "balls"],
    };

    private static readonly HashSet<string> Starters =
    [
        "i", "i'm", "i'll", "i've", "i'd", "you", "you're", "you'll", "we", "we're", "we'll", "he", "he's",
        "she", "she's", "they", "they're", "it", "it's", "that's", "there", "there's", "here", "here's", "this",
        "so", "and", "but", "or", "then", "because", "also", "plus", "thanks", "thank", "please", "see", "let",
        "let's", "talk", "call", "hope", "love", "cheers", "ok", "okay", "yes", "yeah", "no", "hi", "hey",
        "hello", "sorry", "maybe", "anyway", "what", "what's", "why", "how", "when", "where", "who", "if",
        "sure", "best", "regards", "just", "can", "could", "would", "will", "do", "did", "don't", "didn't",
        "not", "great", "cool", "talk", "speak", "bye", "goodbye", "kind", "warm",
    ];
}
