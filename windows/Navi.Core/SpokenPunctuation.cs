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

using System.Globalization;
using System.Text;

namespace Navi.Core;

internal static partial class SpokenPunctuation
{
    private const string PauseMarks = ",.;:!?…";
    private const string Openers = "([“«„¿¡\"‘";
    private const string Closers = ")]”»“\"’";
    private static readonly HashSet<string> Contractions = ["s", "t", "d", "m", "ll", "re", "ve"];

    public static string Format(string text) => text.Length == 0 ? text : new Writer(SpokenToken.Split(text)).Write();

    private sealed class Writer(List<SpokenToken> tokens)
    {
        private readonly StringBuilder output = new();
        private bool capitalizeNext;
        private bool lowercaseNext;

        public string Write()
        {
            var index = 0;
            while (index < tokens.Count)
            {
                if (tokens[index].IsWord && CommandAt(index) is var (command, end))
                {
                    if (Allows(command, index, end))
                    {
                        index = Apply(command, end);
                    }
                    else
                    {
                        for (; index < end; index++) Emit(tokens[index]);
                    }
                    continue;
                }
                Emit(tokens[index]);
                index++;
            }
            return output.ToString();
        }

        private void Emit(SpokenToken token)
        {
            if (!token.IsWord)
            {
                output.Append(token.Text);
                return;
            }
            if (lowercaseNext && Contractions.Contains(token.Folded)) output.Append(token.Folded);
            else if (capitalizeNext && char.IsLower(token.Text[0]) && !token.Text.Skip(1).Any(char.IsUpper)) output.Append(char.ToUpperInvariant(token.Text[0])).Append(token.Text, 1, token.Text.Length - 1);
            else output.Append(token.Text);
            capitalizeNext = false;
            lowercaseNext = false;
        }

        private (Command Command, int End)? CommandAt(int index)
        {
            foreach (var command in Commands)
            {
                if (PhraseEnd(command.Words, index) is { } end) return (command, end);
            }
            return null;
        }

        private int? PhraseEnd(string[] words, int index)
        {
            var position = index;
            for (var number = 0; number < words.Length; number++)
            {
                if (number > 0)
                {
                    if (position >= tokens.Count || tokens[position].IsWord) return null;
                    var separator = tokens[position].Text;
                    if (separator.Length > 3 || !separator.All(c => c is ' ' or '-' or ',') || separator.Count(c => c == ',') > 1) return null;
                    position++;
                }
                if (position >= tokens.Count || !tokens[position].IsWord || tokens[position].Folded != words[number]) return null;
                position++;
            }
            return position;
        }

        private int Count(char character)
        {
            var count = 0;
            for (var i = 0; i < output.Length; i++) if (output[i] == character) count++;
            return count;
        }

        private bool ParenIsOpen => Count('(') > Count(')');

        private bool QuoteIsOpen => Count('“') > Count('”') || Count('"') % 2 == 1;

        private bool ClosingQuoteAfter(int end)
        {
            var index = end;
            var wordsBetween = false;
            while (index < tokens.Count)
            {
                if (tokens[index].Text.Contains('\n', StringComparison.Ordinal)) return false;
                if (tokens[index].IsWord && CommandAt(index) is var (found, commandEnd))
                {
                    if (found.Kind == MarkKind.CloseQuote) return wordsBetween;
                    if (found.Kind == MarkKind.ToggleQuote) return false;
                    index = commandEnd;
                    wordsBetween = true;
                    continue;
                }
                wordsBetween = wordsBetween || tokens[index].IsWord;
                index++;
            }
            return false;
        }

        private bool Allows(Command command, int index, int end)
        {
            var before = index >= 1 ? tokens[index - 1].Text : "";
            var after = end < tokens.Count ? tokens[end].Text : "";
            var previous = index >= 2 && !before.Contains('\n', StringComparison.Ordinal) ? tokens[index - 2] : null;
            var next = end + 1 < tokens.Count && !after.Contains('\n', StringComparison.Ordinal) ? tokens[end + 1] : null;
            var nextDirect = next is not null && after.All(c => c is ' ' or '\t');
            var family = command.Family;

            if (after.Length > 0 && after[0] is '-' or '/') return false;
            if (family != Family.Hyphen && before.Length > 0 && before[^1] is '-' or '/') return false;

            if (char.IsUpper(tokens[index].Text[0]) && previous is not null)
            {
                if (family == Family.Dash && !before.Any(c => c is '.' or '!' or '?')) return false;
                if (family == Family.Smiley && char.IsUpper(previous.Text[0])) return false;
            }

            var opens = false;
            var closes = false;
            switch (command.Kind)
            {
                case MarkKind.Open or MarkKind.Prefix:
                    opens = true;
                    break;
                case MarkKind.ToggleQuote:
                    opens = !QuoteIsOpen;
                    closes = !opens;
                    if (opens && (next is null || !ClosingQuoteAfter(end))) return false;
                    break;
                case MarkKind.CloseQuote or MarkKind.CloseParen:
                    if (!(command.Kind == MarkKind.CloseQuote ? QuoteIsOpen : ParenIsOpen)) return false;
                    closes = true;
                    break;
            }

            if (!opens)
            {
                if (previous is null) return false;
                if (!closes && IsNounPhrase(previous, family)) return false;
            }
            else if (command.Kind == MarkKind.Prefix && previous is not null && IsNounPhrase(previous, family))
            {
                return false;
            }

            if (command.Kind == MarkKind.Open)
            {
                if (previous is not null && Blockers.Contains(previous.Folded)) return false;
                if (nextDirect && Followers.Contains(next!.Folded)) return false;
                return next is not null;
            }
            if (command.Kind == MarkKind.ToggleQuote && opens) return true;

            if (family is Family.Comma or Family.Period or Family.Colon && previous is not null && nextDirect && IsNumber(previous) && IsNumber(next!)) return false;
            if (nextDirect && (Followers.Contains(next!.Folded) || (FamilyFollowers.TryGetValue(family, out var followers) && followers.Contains(next.Folded)))) return false;

            if (command.Kind == MarkKind.Join && (!before.All(c => c is ' ' or '\t' || (family == Family.Hyphen && c == '-')) || !nextDirect)) return false;
            if (command.Kind == MarkKind.Prefix && !nextDirect) return false;
            if (command.NeedsFollowing && next is null) return false;
            if (!command.Strict || next is null) return true;

            var pause = after.FirstOrDefault(c => c is not (' ' or '\t'));
            return (pause != default && (PauseMarks.Contains(pause, StringComparison.Ordinal) || Closers.Contains(pause, StringComparison.Ordinal)))
                || (nextDirect && (Starters.Contains(next.Folded) || char.IsUpper(next.Text[0])))
                || CommandAt(end + 1) is not null;
        }

        private static bool IsNumber(SpokenToken token) => token.Folded.All(char.IsNumber) || Numbers.Contains(token.Folded);

        private static bool IsNounPhrase(SpokenToken previous, Family family)
        {
            var word = previous.Folded;
            if (Blockers.Contains(word) || (FamilyBlockers.TryGetValue(family, out var blockers) && blockers.Contains(word))) return true;
            if (Prepositions.Contains(word) && family is not (Family.Question or Family.Exclamation or Family.Period)) return true;
            return word.EndsWith("'s", StringComparison.Ordinal) && !Starters.Contains(word);
        }

        private int Apply(Command command, int end)
        {
            var after = end < tokens.Count ? tokens[end].Text : "";
            var resume = end < tokens.Count ? end + 1 : end;
            var wordAfter = end + 1 < tokens.Count;
            string Rest(string dropping) => after.TrimStart(dropping.ToCharArray());
            string Spaced(string rest) => rest.Length == 0 && wordAfter ? " " : rest;
            const string Marks = " \t" + PauseMarks;

            switch (command.Kind)
            {
                case MarkKind.Attach:
                    TrimEnd(Marks);
                    output.Append(command.Mark).Append(Spaced(Rest(Marks)));
                    capitalizeNext = command.Mark is "." or "?" or "!";
                    break;
                case MarkKind.Open:
                    OpenWith(command.Mark);
                    output.Append(Rest(Marks));
                    break;
                case MarkKind.CloseQuote or MarkKind.CloseParen:
                    CloseWith(command.Kind == MarkKind.CloseQuote);
                    output.Append(Spaced(after));
                    break;
                case MarkKind.ToggleQuote:
                    if (QuoteIsOpen)
                    {
                        CloseWith(quote: true);
                        output.Append(Spaced(after));
                    }
                    else
                    {
                        OpenWith("“");
                        output.Append(Rest(Marks));
                    }
                    break;
                case MarkKind.Join:
                    TrimEnd(command.Family == Family.Hyphen ? " \t-" : " \t");
                    output.Append(command.Mark).Append(Rest(" \t"));
                    lowercaseNext = command.Family == Family.Apostrophe;
                    break;
                case MarkKind.Prefix:
                    OpenWith(command.Mark);
                    output.Append(Rest(" \t"));
                    break;
                case MarkKind.Spaced:
                    TrimEnd(" \t,;:");
                    output.Append(' ').Append(command.Mark).Append(Spaced(Rest(" \t,;:")));
                    break;
                case MarkKind.Emoticon:
                    TrimEnd(" \t,");
                    output.Append(' ').Append(command.Mark).Append(Spaced(Rest(" \t,.")));
                    break;
            }
            return resume;
        }

        private void TrimEnd(string set)
        {
            while (output.Length > 0 && set.Contains(output[^1], StringComparison.Ordinal)) output.Length--;
        }

        private void OpenWith(string mark)
        {
            TrimEnd(" \t");
            if (output.Length > 0 && output[^1] != '\n' && !Openers.Contains(output[^1], StringComparison.Ordinal)) output.Append(' ');
            output.Append(mark);
        }

        private void CloseWith(bool quote)
        {
            var straight = quote && Count('"') % 2 == 1;
            TrimEnd(" \t,;:");
            output.Append(!quote ? ')' : straight ? '"' : '”');
        }
    }
}

internal sealed record SpokenToken(string Text, bool IsWord, string Folded)
{
    public static List<SpokenToken> Split(string text)
    {
        var tokens = new List<SpokenToken>();
        var start = 0;
        while (start < text.Length)
        {
            var isWord = IsWordCharacter(text[start]);
            var end = start + 1;
            while (end < text.Length && IsWordCharacter(text[end]) == isWord) end++;
            var piece = text[start..end];
            tokens.Add(new SpokenToken(piece, isWord, isWord ? Fold(piece) : piece));
            start = end;
        }
        return tokens;
    }

    public static string Fold(string text)
    {
        var folded = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            folded.Append(c == '’' ? '\'' : char.ToLowerInvariant(c));
        }
        return folded.ToString().Normalize(NormalizationForm.FormC);
    }

    private static bool IsWordCharacter(char c) => char.IsLetterOrDigit(c) || char.IsNumber(c) || c is '\'' or '’';
}
