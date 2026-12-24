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

namespace Navi.Core;

internal static partial class SpokenLists
{
    private enum Placement
    {
        Anywhere,
        ClauseStart,
        Marked,
    }

    private static readonly (string[] Phrase, string Breaks)[] Breaks =
    [
        (["new", "paragraph"], "\n\n"), (["new", "line"], "\n"), (["line", "break"], "\n"),
    ];

    private static readonly HashSet<string> Determiners =
    [
        "a", "an", "the", "this", "that", "these", "those", "my", "your", "his", "her", "its", "our", "their",
        "one", "another", "every", "each", "any", "some", "no", "to", "of", "in", "on", "with", "for", "at",
        "by", "from", "silver", "magic", "rubber", "plastic", "stray", "whole", "entire",
    ];

    private static readonly HashSet<string> BreakFollowers =
    [
        "of", "items", "item", "is", "was", "are", "were", "has", "had", "will", "would", "that", "which",
        "for", "from", "cook", "cooks", "worker", "workers", "manager", "managers", "up", "breaks",
    ];

    private static readonly HashSet<string> Greetings = ["dear", "hi", "hello", "hey"];
    private static readonly HashSet<string> SignOffs = ["thanks", "thank", "best", "regards", "kind", "warm", "cheers", "sincerely", "yours", "respectfully", "love"];
    private static readonly HashSet<string> Connectors = ["and", "then", "also", "plus"];
    private static readonly HashSet<string> Alternatives = ["or"];

    private static readonly string[][] OrdinalWords =
    [
        ["first", "firstly"], ["second", "secondly"], ["third", "thirdly"], ["fourth", "fourthly"], ["fifth", "fifthly"],
        ["sixth"], ["seventh"], ["eighth"], ["ninth"], ["tenth"],
    ];

    private static readonly Dictionary<string, int> Ordinals = Numbered(OrdinalWords);

    private static readonly HashSet<string> DigitOrdinalSuffixes = ["st", "nd", "rd", "th"];

    private static readonly HashSet<string> OrdinalFollowers =
    [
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
    ];

    private static readonly string[] OfAll = ["of", "all"];

    private static readonly (string[] Phrase, bool NeedsMark)[] Finals =
    [
        (["last", "but", "not", "least"], false), (["finally"], false), (["lastly"], false), (["last"], true),
    ];

    private static readonly Dictionary<string, int> Cardinals =
        Numbered([["one"], ["two"], ["three"], ["four"], ["five"], ["six"], ["seven"], ["eight"], ["nine"], ["ten"]]);

    private static Dictionary<string, int> Numbered(string[][] words) =>
        words.SelectMany((same, i) => same.Select(word => (word, i + 1))).ToDictionary();

    private static readonly HashSet<string> Keywords = ["number", "step", "item", "point"];

    private static readonly HashSet<string> KeywordFollowers =
    [
        "is", "was", "are", "were", "has", "had", "of", "and", "or", "to", "in", "on", "will", "would", "should", "can",
        "for", "takes", "took", "needs", "says", "said", "percent", "priority", "reason", "fan", "fans", "pick", "choice",
        "seed", "spot", "song", "hit", "rule", "thing", "most", "best", "goal", "concern", "issue", "problem", "pencil", "pencils",
    ];

    private static readonly (string[] Phrase, Placement Placement)[] Bullets =
    [
        (["next", "bullet", "point"], Placement.Anywhere), (["new", "bullet", "point"], Placement.ClauseStart),
        (["another", "bullet", "point"], Placement.ClauseStart), (["first", "bullet", "point"], Placement.Marked),
        (["second", "bullet", "point"], Placement.Marked), (["third", "bullet", "point"], Placement.Marked),
        (["last", "bullet", "point"], Placement.Marked), (["final", "bullet", "point"], Placement.Marked),
        (["bullet", "point"], Placement.Anywhere), (["next", "bullet"], Placement.Anywhere),
        (["new", "bullet"], Placement.ClauseStart), (["another", "bullet"], Placement.ClauseStart),
        (["first", "bullet"], Placement.Marked), (["second", "bullet"], Placement.Marked),
        (["third", "bullet"], Placement.Marked), (["last", "bullet"], Placement.Marked),
        (["final", "bullet"], Placement.Marked), (["next", "item"], Placement.Anywhere),
        (["bullet"], Placement.Anywhere), (["dash"], Placement.ClauseStart),
    ];

    private static readonly HashSet<string> BulletBlockers = ["after", "before", "per", "first", "second", "third", "last", "final", "previous"];

    private static readonly HashSet<string> BulletFollowers =
    [
        "points", "proof", "proofs", "train", "trains", "wound", "wounds", "hole", "holes", "journal",
        "journals", "casing", "casings", "shell", "shells", "ant", "ants", "is", "was", "hit", "hits",
        "went", "flew", "of", "in", "list", "lists", "are", "were", "about", "after", "by", "for", "from", "to", "at",
        "with", "and", "or", "that", "will", "would", "should", "can", "needs", "says", "vest", "vests", "style", "styles",
        "format", "character", "characters", "symbol", "symbols", "number", "numbers", "has", "had", "cam", "cams", "board",
    ];

    private static readonly string[][] ListEnds =
    [
        ["end", "of", "bullet", "points"], ["end", "of", "bullets"], ["end", "of", "list"], ["end", "the", "list"],
        ["end", "bullet", "points"], ["end", "bullets"], ["end", "list"],
    ];

    private static readonly HashSet<string> ListEndBlockers = ["back", "front", "high", "low", "dead", "year", "month", "week", "week's", "and", "or"];

    private static readonly HashSet<string> ListEndFollowers = ["of", "item", "items", "is", "was", "are", "were"];

    private static readonly HashSet<string> Abbreviations =
    [
        "mr", "mrs", "ms", "dr", "st", "jr", "sr", "prof", "vs", "etc", "inc", "ltd", "approx", "sra", "dra", "ud", "uds",
    ];
}
