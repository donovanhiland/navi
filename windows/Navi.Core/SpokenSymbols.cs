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


using System.Globalization;

namespace Navi.Core;

internal static class SpokenSymbols
{
    private const string OpeningMarks = "¿¡\"“«(„";
    private const string ClosingMarks = ",.;:!?…\"”»)";

    private static readonly HashSet<string> NotHandles = ["language", "in", "up", "out", "on", "off"];

    private static readonly string[] CountWords =
    [
        "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen",
        "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty",
    ];

    private readonly record struct Marker(int End, bool Ambiguous);

    private sealed record Domain(List<string> Labels, int End, string Trailing);

    private readonly record struct Count(int Value, string Trailing);

    public static string Bare(string word) => Lower(word.TrimStart(OpeningMarks.ToCharArray()).TrimEnd(ClosingMarks.ToCharArray()));

    public static string Symbols(string text)
    {
        if (!text.Contains("at", StringComparison.OrdinalIgnoreCase)) return text;
        var tokens = SplittingGluedDomains(TextWord.Split(text), text);
        var edits = new List<TextEdit>();
        var editedThrough = -1;
        var index = 0;
        while (index < tokens.Count)
        {
            if (SymbolMarker(tokens, index) is not { } marker)
            {
                index++;
                continue;
            }
            var next = marker.End + 1;
            var follower = next < tokens.Count ? Bare(tokens[next].Text) : "";
            if (marker.Ambiguous && follower == "of")
            {
                index = next;
                continue;
            }
            if (AddressDomain(tokens, next) is { } domain)
            {
                var start = index;
                var local = new List<string>();
                if (index - 1 > editedThrough && index >= 1 && IsLocalPart(tokens[index - 1].Text))
                {
                    local.Add(tokens[index - 1].Text);
                    start = index - 1;
                    while (start >= 2 && start - 2 > editedThrough && Lower(tokens[start - 1].Text) == "dot" && IsLocalPart(tokens[start - 2].Text))
                    {
                        local.Insert(0, tokens[start - 2].Text);
                        start -= 2;
                    }
                }
                var address = Lower(string.Join('.', local) + "@" + string.Join('.', domain.Labels));
                edits.Add(new TextEdit(tokens[start].Start, tokens[domain.End].End, address + domain.Trailing));
                editedThrough = domain.End;
                index = domain.End + 1;
                continue;
            }
            if (!marker.Ambiguous && !NotHandles.Contains(follower))
            {
                var last = tokens[marker.End].Text;
                edits.Add(new TextEdit(tokens[index].Start, tokens[marker.End].End, "@" + last[Core(last).Length..]));
            }
            index = marker.End + 1;
        }
        return TextEdit.Apply(edits, text);
    }

    public static string Counts(string text)
    {
        var tokens = TextWord.Split(text);
        var edits = new List<TextEdit>();
        var index = 0;
        while (index < tokens.Count)
        {
            if (JoinedCount(tokens, index) is { } digits)
            {
                edits.Add(new TextEdit(tokens[index].Start, tokens[index].End, digits));
                index++;
                continue;
            }
            var count = new List<Count>();
            while (index + count.Count < tokens.Count && CountNumber(tokens[index + count.Count].Text) is { } number && number.Value == count.Count + 1)
            {
                count.Add(number);
                if (number.Trailing is not ("" or ",")) break;
            }
            var previous = index > 0 ? Bare(tokens[index - 1].Text) : "";
            var followsNumber = CountNumber(previous) is not null || previous == "zero" || (previous.Length > 0 && previous.All(char.IsNumber));
            if (count.Count < 3 || followsNumber)
            {
                index++;
                continue;
            }
            var last = index + count.Count - 1;
            var written = string.Join(", ", count.Select(c => c.Value.ToString(CultureInfo.InvariantCulture))) + count[^1].Trailing;
            edits.Add(new TextEdit(tokens[index].Start, tokens[last].End, written));
            index = last + 1;
        }
        return TextEdit.Apply(edits, text);
    }

    private static string Core(string word) => word.TrimEnd(ClosingMarks.ToCharArray());

    private static List<TextWord> SplittingGluedDomains(List<TextWord> tokens, string text)
    {
        var result = new List<TextWord>();
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            var before = i > 0 ? Lower(tokens[i - 1].Text) : "";
            var prefix = before == "the" && i > 1 && Lower(tokens[i - 2].Text) == "at" && token.Text.StartsWith("rate", StringComparison.OrdinalIgnoreCase) ? 4
                : before == "at" && token.Text.StartsWith("sign", StringComparison.OrdinalIgnoreCase) ? 4 : 0;
            if (prefix == 0 || !IsDomain(token.Text[prefix..]))
            {
                result.Add(token);
                continue;
            }
            var cut = token.Start + prefix;
            result.Add(new TextWord(text[token.Start..cut], token.Start, cut));
            result.Add(new TextWord(text[cut..token.End], cut, token.End));
        }
        return result;
    }

    private static bool IsDomain(string word)
    {
        var labels = Core(word).Split('.');
        return labels.Length >= 2 && IsTopLevel(labels[^1]) && labels.All(IsDomainLabel);
    }

    private static bool IsTopLevel(string label) => label.Length >= 2 && label.All(char.IsLetter);

    private static Marker? SymbolMarker(List<TextWord> tokens, int index)
    {
        if (Bare(tokens[index].Text) == "at-sign") return new Marker(index, false);
        if (Lower(tokens[index].Text) != "at" || index + 1 >= tokens.Count) return null;
        if (Bare(tokens[index + 1].Text) == "sign") return new Marker(index + 1, false);
        if (Lower(tokens[index + 1].Text) == "the" && index + 2 < tokens.Count && Bare(tokens[index + 2].Text) == "rate") return new Marker(index + 2, true);
        return null;
    }

    private static Domain? AddressDomain(List<TextWord> tokens, int index)
    {
        var labels = new List<string>();
        var position = index;
        var trailing = "";
        while (position < tokens.Count)
        {
            var word = tokens[position].Text;
            var core = Core(word);
            var parts = core.Split('.');
            if (core.Length == 0 || !parts.All(IsDomainLabel)) return null;
            labels.AddRange(parts);
            trailing = word[core.Length..];
            if (trailing.Length > 0 || position + 2 >= tokens.Count || Lower(tokens[position + 1].Text) != "dot"
                || !IsDomainLabel(Core(tokens[position + 2].Text).Split('.')[0])) break;
            position += 2;
        }
        return labels.Count >= 2 && IsTopLevel(labels[^1]) ? new Domain(labels, position, trailing) : null;
    }

    private static bool IsDomainLabel(string label) =>
        label.Length is > 0 and <= 63 && label[0] != '-' && label[^1] != '-' && label.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    private static bool IsLocalPart(string word) =>
        word.Length > 0 && char.IsAsciiLetterOrDigit(word[0]) && char.IsAsciiLetterOrDigit(word[^1])
        && word.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '+');

    private static Count? CountNumber(string word)
    {
        var core = Core(word);
        var trailing = word[core.Length..];
        if (Array.IndexOf(CountWords, Lower(core)) is >= 0 and var place) return new Count(place + 1, trailing);
        if (core.Length is 0 or > 2 || core[0] == '0' || !core.All(char.IsAsciiDigit)) return null;
        return new Count(int.Parse(core, CultureInfo.InvariantCulture), trailing);
    }

    private static string? JoinedCount(List<TextWord> tokens, int index)
    {
        if (index == 0) return null;
        var before = tokens[index - 1].Text;
        if (Bare(before) is not ("test" or "testing") || before.TrimEnd('"', '”', '»', ')')[^1] is '.' or '!' or '?' or '…') return null;
        var core = Core(tokens[index].Text);
        var trailing = tokens[index].Text[core.Length..];
        if (core.Length < 3 || !"123456789".StartsWith(core, StringComparison.Ordinal) || (trailing.Length == 0 && index != tokens.Count - 1)) return null;
        return string.Join(", ", core.ToCharArray()) + trailing;
    }

#pragma warning disable CA1308
    private static string Lower(string text) => text.ToLowerInvariant();
#pragma warning restore CA1308
}
