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
    private const string ClauseBoundaries = ".,;:!?…—–\n(¿¡";
    private const string Bullet = "bullet";
    private const string Ordinal = "ordinal";
    private const string Cardinal = "cardinal";

    private readonly record struct Marker(string Family, int Value, int Start, int End);

    public static string Format(string text) => text.Length == 0 ? text : Listing(Breaking(text));

    private sealed class Words(List<SpokenToken> tokens)
    {
        public List<SpokenToken> Tokens { get; } = tokens;

        public bool IsWord(int index) => index >= 0 && index < Tokens.Count && Tokens[index].IsWord;

        public bool SpacesOnly(int index) => index >= 0 && index < Tokens.Count && !Tokens[index].IsWord && Tokens[index].Text.All(c => c is ' ' or '\t');

        public int? Phrase(string[] words, int index)
        {
            var position = index;
            for (var number = 0; number < words.Length; number++)
            {
                if (number > 0)
                {
                    if (!SpacesOnly(position)) return null;
                    position++;
                }
                if (!IsWord(position) || Tokens[position].Folded != words[number]) return null;
                position++;
            }
            return position;
        }

        public string? NextWord(int end) => SpacesOnly(end) && IsWord(end + 1) ? Tokens[end + 1].Folded : null;

        public string? PreviousWord(int index) => index >= 2 && SpacesOnly(index - 1) && IsWord(index - 2) ? Tokens[index - 2].Folded : null;

        public bool StartsClause(int index)
        {
            var position = index;
            while (position >= 2)
            {
                if (Tokens[position - 1].Text.Any(c => ClauseBoundaries.Contains(c, StringComparison.Ordinal))) return true;
                if (!Connectors.Contains(Tokens[position - 2].Folded)) return false;
                position -= 2;
            }
            return true;
        }

        public string Separator(int end) => end < Tokens.Count && !Tokens[end].IsWord ? Tokens[end].Text : "";

        public bool MarkFollows(int end)
        {
            var separator = Separator(end);
            return separator.Length > 0 && ",:.)".Contains(separator[0], StringComparison.Ordinal)
                && (separator.Length > 1 ? char.IsWhiteSpace(separator[1]) : end + 1 >= Tokens.Count);
        }

        public int? Number(int index)
        {
            if (!IsWord(index)) return null;
            var word = Tokens[index].Folded;
            if (Cardinals.TryGetValue(word, out var value)) return value;
            return word.Length <= 2 && word.All(char.IsAsciiDigit) && int.Parse(word, System.Globalization.CultureInfo.InvariantCulture) is >= 1 and <= 20 and var digits ? digits : null;
        }

        public string Joined(int start, int end) => string.Concat(Tokens.Skip(start).Take(end - start).Select(t => t.Text));
    }

    private static string Breaking(string text)
    {
        var words = new Words(SpokenToken.Split(text));
        var tokens = words.Tokens;
        var output = "";
        var index = 0;
        var sawWord = false;
        while (index < tokens.Count)
        {
            if (tokens[index].IsWord && sawWord && LineBreak(index, words) is var (breaks, end))
            {
                var trimmed = output.TrimEnd(' ', '\t', ',', ';');
                var hadComma = output[trimmed.Length..].Contains(',', StringComparison.Ordinal);
                output = trimmed + (KeepsComma(trimmed, hadComma) ? "," : "") + breaks;
                index = end;
                if (index < tokens.Count && !tokens[index].IsWord)
                {
                    output += tokens[index].Text.TrimStart(' ', '\t', ',', '.', ';', ':');
                    index++;
                }
                continue;
            }
            sawWord = sawWord || tokens[index].IsWord;
            output += tokens[index].Text;
            index++;
        }
        return output;
    }

    private static bool KeepsComma(string output, bool hadComma)
    {
        var line = output[(output.LastIndexOf('\n') + 1)..];
        var words = SpokenToken.Split(line).Where(t => t.IsWord).Select(t => t.Folded).ToArray();
        if (words.Length == 0 || !char.IsLetterOrDigit(line[^1])) return false;
        if (words.Length is 2 or 3 && Greetings.Contains(words[0])) return hadComma || words.Length == 2;
        return hadComma && words.Length <= 3 && SignOffs.Contains(words[0]);
    }

    private static (string Breaks, int End)? LineBreak(int index, Words words)
    {
        foreach (var (phrase, breaks) in Breaks)
        {
            if (words.Phrase(phrase, index) is not { } end) continue;
            if (words.PreviousWord(index) is { } previous && (Determiners.Contains(previous) || previous == "brand")) return null;
            if (words.NextWord(end) is { } next && BreakFollowers.Contains(next)) return null;
            return (breaks, end);
        }
        return null;
    }

    private static List<Marker> Markers(Words words)
    {
        var found = new List<Marker>();
        var index = 0;
        while (index < words.Tokens.Count)
        {
            if (words.IsWord(index) && MarkerAt(index, words) is { } marker)
            {
                found.Add(marker);
                index = marker.End;
            }
            else
            {
                index++;
            }
        }
        return found;
    }

    private static Marker? MarkerAt(int index, Words words)
    {
        var word = words.Tokens[index].Folded;
        foreach (var (phrase, needsMark) in Finals)
        {
            if (words.Phrase(phrase, index) is not { } end || !words.StartsClause(index)) continue;
            if (needsMark && !(words.Separator(end).StartsWith(',') || words.Separator(end).StartsWith(':'))) continue;
            return new Marker(Ordinal, 0, index, end);
        }
        if (Keywords.Contains(word) && words.SpacesOnly(index + 1) && words.Number(index + 2) is { } count && words.StartsClause(index))
        {
            return words.NextWord(index + 3) is { } after && KeywordFollowers.Contains(after) ? null : new Marker(word, count, index, index + 3);
        }
        foreach (var (phrase, placement) in Bullets)
        {
            if (words.Phrase(phrase, index) is not { } end) continue;
            return BulletAt(index, end, placement, words);
        }
        if (OrdinalValue(word) is { } ordinal && words.StartsClause(index))
        {
            if (words.SpacesOnly(index + 1) && words.Phrase(OfAll, index + 2) is { } end) return new Marker(Ordinal, ordinal, index, end);
            return words.NextWord(index + 1) is { } next && OrdinalFollowers.Contains(next) ? null : new Marker(Ordinal, ordinal, index, index + 1);
        }
        return words.Number(index) is { } value && words.StartsClause(index) && words.MarkFollows(index + 1) ? new Marker(Cardinal, value, index, index + 1) : null;
    }

    private static Marker? BulletAt(int index, int end, Placement placement, Words words)
    {
        var starts = words.StartsClause(index)
            || (placement == Placement.Anywhere && !(words.PreviousWord(index) is { } previous && (Determiners.Contains(previous) || BulletBlockers.Contains(previous))));
        if (!starts) return null;
        if (placement == Placement.Marked && !words.MarkFollows(end)) return null;
        if (words.NextWord(end) is { } next && BulletFollowers.Contains(next)) return null;
        if (words.SpacesOnly(end) && words.Number(end + 1) is not null)
        {
            var past = end + 2;
            if (words.MarkFollows(past)) return new Marker(Bullet, 1, index, past);
            if (words.NextWord(past) is not { } after || Connectors.Contains(after) || Alternatives.Contains(after) || BulletFollowers.Contains(after)) return null;
        }
        return new Marker(Bullet, 1, index, end);
    }

    private static List<List<Marker>> Runs(List<Marker> markers)
    {
        var runs = new List<List<Marker>>();
        for (var position = 0; position < markers.Count; position++)
        {
            var first = markers[position];
            if (first.Family == Bullet)
            {
                var bullets = markers.Skip(position).Where(m => m.Family == Bullet).ToList();
                if (bullets.Count >= 2) runs.Add(bullets);
                continue;
            }
            if (first.Value != 1) continue;
            var run = new List<Marker> { first };
            foreach (var marker in markers.Skip(position + 1).Where(m => m.Family == first.Family))
            {
                if (marker.Value == run.Count + 1)
                {
                    run.Add(marker);
                }
                else if (marker.Value == 0 && run.Count >= 2)
                {
                    run.Add(marker);
                    break;
                }
            }
            if (run.Count >= 2) runs.Add(run);
        }
        return runs;
    }

    private static string Listing(string text)
    {
        var words = new Words(SpokenToken.Split(text));
        foreach (var run in Runs(Markers(words)))
        {
            if (Format(run, words) is { } formatted) return formatted;
        }
        return text;
    }

    private static string? Format(List<Marker> run, Words words)
    {
        var tokens = words.Tokens;
        var itemsEnd = tokens.Count;
        var tailStart = tokens.Count;
        var tailBreak = "\n";
        var sawWord = false;
        for (var index = run[^1].End; index < tokens.Count; index++)
        {
            if (tokens[index].IsWord)
            {
                if (sawWord && ListEnd(index, words) is { } end)
                {
                    itemsEnd = index - 1;
                    tailStart = end + (words.IsWord(end) ? 0 : 1);
                    break;
                }
                sawWord = true;
                continue;
            }
            if (!sawWord || index + 1 >= tokens.Count) continue;
            var separator = tokens[index].Text;
            if (!separator.Contains('\n', StringComparison.Ordinal) && !EndsSentence(separator, tokens[index - 1].Folded)) continue;
            itemsEnd = index;
            tailStart = ListEnd(index + 1, words) is { } command ? command + 1 : index + 1;
            tailBreak = separator.Contains("\n\n", StringComparison.Ordinal) ? "\n\n" : "\n";
            break;
        }

        var items = new List<string>();
        for (var number = 0; number < run.Count; number++)
        {
            var end = number + 1 < run.Count ? run[number + 1].Start : itemsEnd;
            var raw = words.Joined(run[number].End, end);
            if (number + 1 == run.Count && itemsEnd < tokens.Count) raw += string.Concat(tokens[itemsEnd].Text.TakeWhile(c => !char.IsWhiteSpace(c)));
            var item = CleanItem(raw);
            if (item.Length == 0) return null;
            items.Add(item);
        }

        var output = Lead(words.Joined(0, run[0].Start));
        var bullets = run[0].Family == Bullet;
        output += string.Join('\n', items.Select((item, i) => bullets ? "- " + item : $"{i + 1}. {item}"));
        if (tailStart >= tokens.Count) return output;
        var tail = words.Joined(tailStart, tokens.Count).Trim();
        return tail.Length == 0 ? output : output + tailBreak + Listing(tail);
    }

    private static int? ListEnd(int index, Words words)
    {
        foreach (var phrase in ListEnds)
        {
            if (words.Phrase(phrase, index) is not { } end) continue;
            if (words.PreviousWord(index) is { } previous && (Determiners.Contains(previous) || ListEndBlockers.Contains(previous))) return null;
            return words.NextWord(end) is { } next && ListEndFollowers.Contains(next) ? null : end;
        }
        return null;
    }

    internal static string Lead(string text)
    {
        var trimmed = text.TrimEnd(' ', '\t');
        if (trimmed.EndsWith('\n')) return trimmed;
        var lead = StripTrailingConnectors(text.Trim());
        while (lead.Length > 0 && ",;-–—".Contains(lead[^1], StringComparison.Ordinal)) lead = lead[..^1].Trim(' ', '\t');
        if (lead.Length == 0) return "";
        return lead + (char.IsLetterOrDigit(lead[^1]) ? ":\n" : "\n");
    }

    private static bool EndsSentence(string separator, string after)
    {
        var mark = separator.IndexOfAny(['.', '!', '?', '…']);
        if (mark < 0 || mark + 1 >= separator.Length || !char.IsWhiteSpace(separator[mark + 1])) return false;
        return separator[mark] != '.' || !(Abbreviations.Contains(after) || (after.Length == 1 && char.IsLetter(after[0])));
    }

    internal static string CleanItem(string raw)
    {
        var item = raw.TrimStart(' ', '\t', '\n', ',', ':', '.', ';', ')', '-', '–', '—');
        string previous;
        do
        {
            previous = item;
            item = item.Trim();
            if (item.Length > 0 && !item.EndsWith("...", StringComparison.Ordinal) && item[^1] is ',' or ';' or ':' or '.') item = item[..^1];
            item = StripTrailingConnectors(item);
        }
        while (previous != item);
        return CapitalizingFirstWord(item);
    }

    private static string StripTrailingConnectors(string text)
    {
        while (true)
        {
            var space = text.LastIndexOfAny([' ', ',']);
            if (space < 0) return text;
            var last = SpokenToken.Fold(text[(space + 1)..]);
            if (!Connectors.Contains(last) && !Alternatives.Contains(last)) return text;
            text = text[..space].Trim(' ', '\t').TrimEnd(',');
        }
    }

    private static string CapitalizingFirstWord(string text)
    {
        for (var first = 0; first < text.Length; first++)
        {
            if (!char.IsLetterOrDigit(text[first])) continue;
            if (!char.IsLetter(text[first])) return text;
            var word = string.Concat(text.Skip(first).TakeWhile(c => !char.IsWhiteSpace(c)));
            if (word.Contains('@', StringComparison.Ordinal) || word.Skip(1).Any(char.IsUpper)) return text;
            return text[..first] + char.ToUpperInvariant(text[first]) + text[(first + 1)..];
        }
        return text;
    }

    private static int? OrdinalValue(string word)
    {
        if (Ordinals.TryGetValue(word, out var value)) return value;
        if (word.Length < 3 || !DigitOrdinalSuffixes.Contains(word[^2..])) return null;
        var digits = word[..^2];
        return digits.Length <= 2 && digits.All(char.IsAsciiDigit) && int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture) is >= 1 and <= 20 and var number ? number : null;
    }
}
