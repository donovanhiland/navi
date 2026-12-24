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

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Navi.Core;

public static partial class SpokenNumbers
{
    public static string Digits(string text, IReadOnlyList<string>? protectedTerms = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        text = GluedDollar().Replace(text, "$1 $$$2");
        var t = Tokenize(text);
        Protect(t, protectedTerms ?? []);
        var result = new StringBuilder();
        var cursor = 0;
        var index = 0;
        while (index < t.Count)
        {
            var outcome = Match(t, index);
            if (outcome.Text is { } written)
            {
                result.Append(text, cursor, t[outcome.First].Start - cursor).Append(written);
                cursor = t[outcome.Last].End;
                index = outcome.Last + 1;
            }
            else
            {
                index = Math.Max(outcome.Last, index) + 1;
            }
        }
        return cursor == 0 ? text : result.Append(text, cursor, text.Length - cursor).ToString();
    }

    [GeneratedRegex("([a-z])\\$([0-9])")]
    private static partial Regex GluedDollar();

    private sealed class Token
    {
        public required int Start { get; init; }
        public required int End { get; init; }
        public required string Lead { get; init; }
        public required string Core { get; init; }
        public required string Trail { get; init; }
        public required string Word { get; init; }
        public required bool HasDigit { get; init; }
        public required bool StartsSentence { get; init; }
        public bool Protected { get; set; }
        public bool Open => Trail.Length == 0;
    }

    private static List<Token> Tokenize(string text)
    {
        var tokens = new List<Token>();
        var index = 0;
        while (index < text.Length)
        {
            if (char.IsWhiteSpace(text[index]))
            {
                index++;
                continue;
            }
            var end = index;
            while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;
            var first = index;
            while (first < end && !char.IsLetter(text[first]) && !char.IsNumber(text[first])) first++;
            var last = end;
            while (last > first && !char.IsLetter(text[last - 1]) && !char.IsNumber(text[last - 1])) last--;
            var core = text[first..last];
            tokens.Add(new Token
            {
                Start = index,
                End = end,
                Lead = text[index..first],
                Core = core,
                Trail = text[last..end],
                Word = Lower(core),
                HasDigit = text.AsSpan(index, end - index).IndexOfAnyInRange('0', '9') >= 0 || text[index..end].Any(char.IsNumber),
                StartsSentence = StartsSentence(text, tokens, index),
            });
            index = end;
        }
        return tokens;
    }

    private static bool StartsSentence(string text, List<Token> tokens, int index)
    {
        if (tokens.Count == 0) return true;
        var previous = tokens[^1];
        if (text.AsSpan(previous.End, index - previous.End).IndexOfAny('\n', '\r') >= 0) return true;
        return previous.Trail.Length > 0 && ".!?…:".Contains(previous.Trail[^1], StringComparison.Ordinal);
    }

#pragma warning disable CA1308
    private static string Lower(string text) => text.ToLowerInvariant();
#pragma warning restore CA1308

    private static List<string> Words(string text)
    {
        var words = new List<string>();
        var current = new StringBuilder();
        foreach (var c in Lower(text))
        {
            if (char.IsLetter(c) || char.IsNumber(c))
            {
                current.Append(c);
            }
            else if (current.Length > 0)
            {
                words.Add(current.ToString());
                current.Clear();
            }
        }
        if (current.Length > 0) words.Add(current.ToString());
        return words;
    }

    private static void Protect(List<Token> t, IReadOnlyList<string> terms)
    {
        var flat = new List<(string Word, int Token)>();
        for (var i = 0; i < t.Count; i++)
        {
            foreach (var word in Words(t[i].Core)) flat.Add((word, i));
        }
        foreach (var term in terms)
        {
            var wanted = Words(term);
            if (!wanted.Any(w => KindOf(w) is not null || Ordinals.ContainsKey(w) || w == "oh")) continue;
            for (var start = 0; start + wanted.Count <= flat.Count; start++)
            {
                if (!wanted.Select((w, k) => flat[start + k].Word == w).All(same => same)) continue;
                for (var k = 0; k < wanted.Count; k++) t[flat[start + k].Token].Protected = true;
            }
        }
        foreach (var idiom in Idioms)
        {
            for (var start = 0; start + idiom.Length <= t.Count; start++)
            {
                if (!idiom.Select((w, k) => t[start + k].Word == w && (k + 1 == idiom.Length || t[start + k].Open)).All(same => same)) continue;
                for (var k = 0; k < idiom.Length; k++) t[start + k].Protected = true;
            }
        }
    }

    private readonly record struct Outcome(int First, int Last, string? Text)
    {
        public static readonly Outcome None = new(-1, -1, null);
        public static Outcome Skip(int last) => new(-1, last, null);
        public static Outcome Edit(int first, int last, string text) => new(first, last, text);
        public bool IsEditAt(int index) => Text is not null && First == index;
    }

    private enum Kind { Digit, Teen, Tens, TensUnit, Hundred, Big }

    private static HashSet<string> Set(string words) => [.. words.Split(' ', StringSplitOptions.RemoveEmptyEntries)];

    private static readonly Dictionary<string, long> DigitWords = new()
    {
        ["zero"] = 0,
        ["one"] = 1,
        ["two"] = 2,
        ["three"] = 3,
        ["four"] = 4,
        ["five"] = 5,
        ["six"] = 6,
        ["seven"] = 7,
        ["eight"] = 8,
        ["nine"] = 9,
    };
    private static readonly Dictionary<string, long> TeenWords = new()
    {
        ["ten"] = 10,
        ["eleven"] = 11,
        ["twelve"] = 12,
        ["thirteen"] = 13,
        ["fourteen"] = 14,
        ["fifteen"] = 15,
        ["sixteen"] = 16,
        ["seventeen"] = 17,
        ["eighteen"] = 18,
        ["nineteen"] = 19,
    };
    private static readonly Dictionary<string, long> TensWords = new()
    {
        ["twenty"] = 20,
        ["thirty"] = 30,
        ["forty"] = 40,
        ["fifty"] = 50,
        ["sixty"] = 60,
        ["seventy"] = 70,
        ["eighty"] = 80,
        ["ninety"] = 90,
    };
    private static readonly Dictionary<string, long> BigWords = new()
    {
        ["thousand"] = 1_000,
        ["million"] = 1_000_000,
        ["billion"] = 1_000_000_000,
        ["trillion"] = 1_000_000_000_000,
    };
    private static readonly Dictionary<string, long> Ordinals = new()
    {
        ["first"] = 1,
        ["second"] = 2,
        ["third"] = 3,
        ["fourth"] = 4,
        ["fifth"] = 5,
        ["sixth"] = 6,
        ["seventh"] = 7,
        ["eighth"] = 8,
        ["ninth"] = 9,
        ["tenth"] = 10,
        ["eleventh"] = 11,
        ["twelfth"] = 12,
        ["thirteenth"] = 13,
        ["fourteenth"] = 14,
        ["fifteenth"] = 15,
        ["sixteenth"] = 16,
        ["seventeenth"] = 17,
        ["eighteenth"] = 18,
        ["nineteenth"] = 19,
        ["twentieth"] = 20,
        ["thirtieth"] = 30,
        ["fortieth"] = 40,
        ["fiftieth"] = 50,
        ["sixtieth"] = 60,
        ["seventieth"] = 70,
        ["eightieth"] = 80,
        ["ninetieth"] = 90,
        ["hundredth"] = 100,
        ["thousandth"] = 1_000,
    };
    private static readonly string[][] Idioms =
    [
        .. new[]
        {
            "two birds with one stone", "two birds one stone", "two and two together", "two peas in a pod", "two left feet",
            "in two minds", "of two minds", "two thumbs up", "two wrongs", "two can play", "takes two to tango",
            "two of a kind", "three of a kind", "cloud nine", "high five", "whole nine yards", "seven seas",
            "seven deadly sins", "nine lives", "six feet under", "two way", "three way", "four way", "two faced",
            "two factor", "four letter word", "four letter words", "one two punch", "final four", "big four",
            "fantastic four", "eight ball", "three musketeers", "forty winks", "twenty questions", "two in one",
            "three in one", "four in one", "six degrees of separation", "eleventh hour",
            "six of one",
        }.Select(phrase => phrase.Split(' ')),
    ];
    private static readonly HashSet<string> Months = Set(
        "january february march april may june july august september october november december");
    private static readonly HashSet<string> Units = Set(
        "k km kg mph kph gb mb tb kb lb lbs oz ml mg cm mm ft mile foot inch kilo kilogram gram pound ounce degree liter "
        + "litre gallon meter metre kilometer kilometre");
    private static readonly HashSet<string> OneUnits = Set(
        "km kg mph gb mb tb kb lb oz mile inch kilo kilogram gram pound ounce degree liter litre gallon meter metre "
        + "kilometer kilometre hour gigabyte megabyte terabyte kilobyte");
    private static readonly HashSet<string> MinuteLeads = Set("takes took within every exactly about under least");
    private static readonly HashSet<string> CompoundUnits = Set(
        "second minute hour day week month year mile foot inch pound ounce gallon page person dollar percent star point "
        + "story bedroom step gigabyte gig megabyte terabyte meter metre liter litre watt volt amp gb tb mb kg km mm cm man");
    private static readonly HashSet<string> IrregularPlurals = Set("people children men women feet teeth mice geese cattle");
    private static readonly HashSet<string> Bridges = Set(
        "more other extra new old big small little different separate additional whole full main quick short long free good "
        + "great bad major minor key young large huge tiny");
    private static readonly HashSet<string> NotPlural = Set(
        "this his hers its yes less unless perhaps always towards besides whereas across plus minus thus was has does goes "
        + "gets says seems means makes equals times ours yours theirs sometimes lets afterwards nowadays looks sounds needs "
        + "wants takes comes works feels stays becomes remains keeps tells gives knows thinks");
    private static readonly HashSet<string> Fractions = Set(
        "half halves third thirds quarter quarters fourths fifths sixths sevenths eighths ninths tenths");
    private static readonly HashSet<string> Decades = Set(
        "twenties thirties forties fifties sixties seventies eighties nineties hundreds thousands millions billions dozen dozens");
    private static readonly HashSet<string> Possessives = Set("my your his her our their");
    private static readonly HashSet<string> Determiners = Set(
        "the you us we them those these other last first next all any my your his her our their");
    private static readonly HashSet<string> PronounLeads = Set(
        "this that the which another any each every no either some only good last");
    private static readonly HashSet<string> NounStops = Set(
        "of and or but are were is was will can could should would have had do did that who which to in on at for from with "
        + "by as than then so if when we i you he she it they not just also both really might may must came went left won "
        + "because while where");
    private static readonly HashSet<string> Labels = Set(
        "step version chapter phase option part section page level tier round question room item team week month year player "
        + "formula unit lesson episode season volume scene figure lane gate terminal platform channel milestone stage sprint "
        + "slide tab column row priority category building apartment suite");
    private static readonly HashSet<string> PluralLabels = Set(
        "steps versions chapters phases options parts sections pages levels tiers rounds questions rooms items teams weeks "
        + "months years players units lessons episodes seasons volumes figures gates channels stages sprints slides tabs numbers");
    private static readonly HashSet<string> EchoedLabels = Set("number day point plan test case group line type class table");
    private static readonly HashSet<string> CodeLabels = Set(
        "code pin route room extension gate flight bus channel area unit apartment building highway interstate suite zip exit");
    private static readonly HashSet<string> LabelFollowers = Set(
        "is was are and or to through in on at for from with then but so because before after again will failed passed today "
        + "tomorrow by if when we please now also of has needs ratio odds score lead vote split margin");
    private static readonly HashSet<string> OnePeople = Set("us them you these those");
    private static readonly HashSet<string> Operators = Set("plus minus times over");
    private static readonly HashSet<string> ZeroLeads = Set(
        "to is equals was from below above than at of returns are be");
    private static readonly HashSet<string> ZeroFollowers = Set("and to or for when if by because so but");
    private static readonly HashSet<string> TimeLeads = Set("at by until till before after from");
    private static readonly HashSet<string> PriceVerbs = Set(
        "sold priced valued selling bought listed trading capped grew up down increased reduced cut rose fell went dropped raised");
    private static readonly HashSet<string> TimeFollowers = Set(
        "and or but on in to until till for if so today tomorrow tonight sharp this every with because then when at is was "
        + "works eastern pacific central mountain est pst cst mst et pt ct utc gmt monday tuesday wednesday thursday friday "
        + "saturday sunday we i you he she they please instead");
    private static readonly HashSet<string> TimeNouns = Set("seconds minutes hours days weeks months years");
    private static readonly HashSet<string> OrdinalLeads = Set("the my our your his her their on this every until by");
    private static readonly HashSet<string> OrdinalNouns = Set(
        "floor century birthday street avenue anniversary of day week year edition annual amendment president");
    private static readonly HashSet<string> YearLeads = Set("in since year until circa");
    private static readonly HashSet<string> ClockDays = Set(
        "today tomorrow tonight sharp monday tuesday wednesday thursday friday saturday sunday");
    private static readonly HashSet<string> RangeNouns = Set("percent per dollars ratio odds score lead vote split margin");
    private static readonly HashSet<string> NotDecimalLeads = Set("at some that this any the one a which every");

    private static readonly HashSet<string> SeriesLinks = Set("and or but plus");
    private static readonly HashSet<string> SeriesArticles = Set("a an some");
    private static readonly HashSet<string> OpeningLeads = Set(
        "at on in for to from by with after before of if when the these those all once since during");
    private static readonly HashSet<string> LooseNouns = Set("thing way point time go hand side sense bit another");
    private static readonly HashSet<string> SpanNouns = Set(
        "second minute hour day night morning afternoon evening weekend week month year");
    private static readonly HashSet<string> NotAfterOne = Set(
        "got made said took gave lost kept ran broke died fell went still always never just only already even again too "
        + "either each per about like here there now today yesterday tomorrow tonight out up down back off away missing "
        + "come go if though although however maybe");
    private static readonly Dictionary<string, string> IrregularSingulars = new()
    {
        ["people"] = "person",
        ["children"] = "child",
        ["men"] = "man",
        ["women"] = "woman",
        ["feet"] = "foot",
        ["teeth"] = "tooth",
        ["mice"] = "mouse",
        ["geese"] = "goose",
    };

    private static (Kind Kind, long Value)? KindOf(string word)
    {
        if (DigitWords.TryGetValue(word, out var value)) return (Kind.Digit, value);
        if (TeenWords.TryGetValue(word, out value)) return (Kind.Teen, value);
        if (TensWords.TryGetValue(word, out value)) return (Kind.Tens, value);
        if (word == "hundred") return (Kind.Hundred, 100);
        if (BigWords.TryGetValue(word, out value)) return (Kind.Big, value);
        var parts = word.Split('-');
        if (parts.Length == 2 && TensWords.TryGetValue(parts[0], out var tens) && DigitWords.TryGetValue(parts[1], out var unit) && unit > 0)
        {
            return (Kind.TensUnit, tens + unit);
        }
        return null;
    }

    private static (Kind Kind, long Value)? KindAt(List<Token> t, int k) =>
        k >= 0 && k < t.Count && !t[k].HasDigit && !t[k].Protected ? KindOf(t[k].Word) : null;

    private static bool IsNumberish(Token token) => !token.HasDigit && !token.Protected && KindOf(token.Word) is not null;

    private static bool IsNumeric(Token token) => token.HasDigit || IsNumberish(token);

    private static bool IsOrdinal(string word)
    {
        if (Ordinals.ContainsKey(word)) return true;
        var parts = word.Split('-');
        return parts.Length == 2 && TensWords.ContainsKey(parts[0]) && Ordinals.ContainsKey(parts[1]);
    }

    private static long? SpokenDigit(Token token)
    {
        if (token.HasDigit || token.Protected) return null;
        if (token.Word == "oh") return 0;
        return DigitWords.TryGetValue(token.Word, out var value) ? value : null;
    }

    private static string Before(List<Token> t, int i, int back = 1)
    {
        if (i - back < 0) return "";
        for (var k = i - back; k < i; k++)
        {
            if (!t[k].Open) return "";
        }
        return t[i - back].Word;
    }

    private static string After(List<Token> t, int end, int ahead = 1)
    {
        if (end + ahead >= t.Count) return "";
        for (var k = end; k < end + ahead; k++)
        {
            if (!t[k].Open) return "";
        }
        return t[end + ahead].Word;
    }

    private static bool NumericBefore(List<Token> t, int i, int back) => Before(t, i, back).Length > 0 && IsNumeric(t[i - back]);

    private static bool NumericAfter(List<Token> t, int end, int ahead) => After(t, end, ahead).Length > 0 && IsNumeric(t[end + ahead]);

    private static Outcome Match(List<Token> t, int i)
    {
        var token = t[i];
        if (SplitTime(t, i) is { } split) return split;
        if (token.HasDigit || token.Protected) return Outcome.None;
        if (Months.Contains(token.Word) && token.Open && (token.Word is not ("may" or "march") || char.IsUpper(token.Core[0])))
        {
            if (DateOrdinal(t, i + 1) is { } day) return Outcome.Edit(i + 1, day.End, t[i + 1].Lead + day.Text + t[day.End].Trail);
            if (DayAndYear(t, i + 1) is { } date) return date;
        }
        if (token.Word == "the" && token.Open && DateOrdinal(t, i + 1) is { } ofMonth && After(t, ofMonth.End) == "of"
            && Months.Contains(After(t, ofMonth.End, 2)))
        {
            return Outcome.Edit(i + 1, ofMonth.End, t[i + 1].Lead + ofMonth.Text);
        }
        if (token.Word is "minus" or "negative" && token.Open && !FollowsNumber(t, i))
        {
            var positive = Number(t, i + 1, forced: true);
            return positive.IsEditAt(i + 1) ? Outcome.Edit(i, positive.Last, token.Lead + "-" + positive.Text) : Outcome.None;
        }
        if (token.Word == "point") return LeadingPoint(t, i);
        if (token.Word == "q" && KindAt(t, i + 1) is { Kind: Kind.Digit, Value: >= 1 and <= 4 } quarter && token.Open)
        {
            return Outcome.Edit(i, i + 1, token.Lead + "Q" + Text(quarter.Value) + t[i + 1].Trail);
        }
        if (Compound(token) is { } compound) return Outcome.Edit(i, i, compound);
        if (Slashed(t, i) is { } slashed) return slashed;
        if (LargeOrdinal(t, i) is { } ordinal) return ordinal;
        if (BareTime(t, i) is { } time) return Outcome.Edit(i, time.End, token.Lead + time.Text + t[time.End].Trail);
        if (Stacked(t, i) is { } stacked) return stacked;
        return TollFree(t, i) ?? DigitRun(t, i) ?? Number(t, i, forced: false);
    }

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static Outcome? DayAndYear(List<Token> t, int i)
    {
        if (OneOrTwoDigits(t, i) is not { } day || day.Value is < 1 or > 31 || !t[day.End].Open || Year(t, day.End + 1) is not { } year) return null;
        return Outcome.Edit(i, year.End, t[i].Lead + Text(day.Value) + ", " + Text(year.Value) + t[year.End].Trail);
    }

    private static Outcome LeadingPoint(List<Token> t, int i)
    {
        if (!t[i].Open || FollowsNumber(t, i) || NotDecimalLeads.Contains(Before(t, i))) return Outcome.None;
        var end = i;
        var digits = "";
        while (end + 1 < t.Count && t[end].Open && SpokenDigit(t[end + 1]) is { } digit)
        {
            digits += Text(digit);
            end++;
        }
        var next = After(t, end);
        if (digits.Length == 0) return Outcome.None;
        if (next == "percent") return Outcome.Edit(i, end + 1, t[i].Lead + "0." + digits + "%" + t[end + 1].Trail);
        return Units.Contains(next) || next is "miles" or "inches" or "seconds" ? Outcome.Edit(i, end, t[i].Lead + "0." + digits) : Outcome.None;
    }

    private static string? Compound(Token token)
    {
        var parts = token.Core.Split('-');
        if (parts.Length < 2 || (!token.StartsSentence && token.Core.Any(char.IsUpper))) return null;
        var used = 1;
        if (KindOf(Lower(parts[0])) is not { } first || first.Kind is Kind.Hundred or Kind.Big || first.Value < 2) return null;
        var value = first.Value;
        if (first.Kind == Kind.Tens && DigitWords.TryGetValue(parts[1], out var unit) && unit > 0)
        {
            value += unit;
            used = 2;
        }
        if (used >= parts.Length || !CompoundUnits.Contains(parts[used])) return null;
        if (parts[used] == "second" && first.Kind == Kind.Tens && used == 1) return null;
        return token.Lead + Text(value) + "-" + string.Join('-', parts[used..]) + token.Trail;
    }

    private static Outcome? Slashed(List<Token> t, int i)
    {
        if (FollowsNumber(t, i)) return null;
        string text;
        int end;
        if (OneOrTwoDigits(t, i) is { Value: 24 } day && After(t, day.End) == "seven")
        {
            text = "24/7";
            end = day.End + 1;
        }
        else if (t[i].Word == "fifty" && After(t, i) == "fifty")
        {
            text = "50/50";
            end = i + 1;
        }
        else if (t[i].Word == "twenty" && After(t, i) == "twenty" && After(t, i, 2) is "vision" or "hindsight")
        {
            text = "20/20";
            end = i + 1;
        }
        else
        {
            return null;
        }
        if (t[end].Open && end + 1 < t.Count && (IsNumeric(t[end + 1]) || CompoundUnits.Contains(t[end + 1].Word) || IsCountNoun(t, end + 1))) return null;
        return Outcome.Edit(i, end, t[i].Lead + text + t[end].Trail);
    }

    private static Outcome? LargeOrdinal(List<Token> t, int i)
    {
        var word = t[i].Word;
        long value;
        var end = i;
        var before = Before(t, i);
        var seconds = false;
        if (Ordinals.TryGetValue(word, out var single))
        {
            if (single is < 10 or >= 100 || before is "a" or "an" || FollowsNumber(t, i)) return null;
            value = single;
        }
        else
        {
            string last;
            long tens;
            var parts = word.Split('-');
            if (parts.Length == 2 && TensWords.TryGetValue(parts[0], out tens))
            {
                last = parts[1];
            }
            else if (TensWords.TryGetValue(word, out tens) && t[i].Open && i + 1 < t.Count && !t[i + 1].Protected)
            {
                last = t[i + 1].Word;
                end = i + 1;
            }
            else
            {
                return null;
            }
            if (!Ordinals.TryGetValue(last, out var unit) || unit >= 10 || !(OrdinalLeads.Contains(before) || (After(t, end) == "of" && Months.Contains(After(t, end, 2))))) return null;
            value = tens + unit;
            seconds = unit == 2;
        }
        var next = After(t, end);
        if (seconds && !OrdinalNouns.Contains(next) && !(before == "the" && !t[end].Open)) return null;
        if (IsName(t, i, end)) return Outcome.Skip(end);
        return Outcome.Edit(i, end, t[i].Lead + Text(value) + Suffix(value) + t[end].Trail);
    }

    private static (string Text, int End)? BareTime(List<Token> t, int i)
    {
        if (ClockParts(t, i) is not { } time) return null;
        var before = Before(t, i);
        if (TimeLeads.Contains(before))
        {
            if (PriceVerbs.Contains(Before(t, i, 2))) return null;
        }
        else if (!(before is "to" or "and" or "or" or "until" && FollowsHour(t, i)))
        {
            return null;
        }
        if (t[time.End].Open && time.End + 1 < t.Count && !TimeFollowers.Contains(t[time.End + 1].Word)) return null;
        return (Text(time.Hour) + ":" + time.Minutes.ToString("00", CultureInfo.InvariantCulture), time.End);
    }

    private static Outcome? SplitTime(List<Token> t, int i)
    {
        if (WrittenNumber(t, i) is not (>= 1 and <= 12) || !t[i].Open || t[i].Lead.Length > 0) return null;
        if (WrittenNumber(t, i + 1) is not < 60 || t[i + 1].Core.Length != 2 || t[i + 1].Lead.Length > 0) return null;
        var end = i + 1;
        var closed = !t[end].Open || end + 1 == t.Count;
        if (closed || !IsMeridiem(t[end + 1]))
        {
            if (!TimeLeads.Contains(Before(t, i)) || PriceVerbs.Contains(Before(t, i, 2))) return null;
            if (!closed && !TimeFollowers.Contains(t[end + 1].Word)) return null;
        }
        return Outcome.Edit(i, end, t[i].Core + ":" + t[end].Core + t[end].Trail);
    }

    private static int? WrittenNumber(List<Token> t, int k) =>
        k < t.Count && !t[k].Protected && t[k].Core.Length is 1 or 2 && t[k].Core.All(char.IsAsciiDigit)
            ? int.Parse(t[k].Core, CultureInfo.InvariantCulture)
            : null;

    private static bool FollowsHour(List<Token> t, int i)
    {
        if (TimeLeads.Contains(Before(t, i, 3)) && KindAt(t, i - 2) is { Value: >= 1 and <= 12 }) return true;
        return Enumerable.Range(0, Math.Max(0, i - 2)).Any(k => BareTime(t, k)?.End == i - 2);
    }

    private static Outcome? Stacked(List<Token> t, int i)
    {
        if (KindAt(t, i) is not { Kind: Kind.Digit, Value: >= 1 } || !t[i].Open || FollowsNumber(t, i)) return null;
        if (OneOrTwoDigits(t, i + 1) is not { } size || size.Value == 0) return null;
        if (!CompoundUnits.Contains(After(t, size.End)) || !t[size.End + 1].Open || !IsPlural(t, size.End + 2)) return null;
        return Outcome.Edit(i + 1, size.End, t[i + 1].Lead + Text(size.Value));
    }

    private static (long Value, int End)? OneOrTwoDigits(List<Token> t, int k)
    {
        if (KindAt(t, k) is not { } first) return null;
        if (first.Kind is Kind.Hundred or Kind.Big) return null;
        if (first.Kind == Kind.Tens && t[k].Open && KindAt(t, k + 1) is { Kind: Kind.Digit, Value: > 0 } unit) return (first.Value + unit.Value, k + 1);
        return (first.Value, k);
    }

    private static bool LeadsScale(List<Token> t, int i) =>
        t[i].Word == "a" && t[i].Open && i + 2 < t.Count && t[i + 1].Open && !t[i + 1].Protected && !t[i + 1].HasDigit
        && t[i + 1].Word is "hundred" or "thousand";

    private static bool StartsUpper(Token token) => token.Core.Length > 0 && char.IsUpper(token.Core[0]);

    private static bool IsCapitalised(Token token) => StartsUpper(token) && token.Core.Any(char.IsLower);

    private static bool IsName(List<Token> t, int i, int end)
    {
        if (!StartsUpper(t[i]) || end + 1 >= t.Count || !StartsUpper(t[end + 1])) return false;
        if (t[i].StartsSentence && !(i < end && t.Skip(i + 1).Take(end - i).Any(IsCapitalised))) return false;
        return !IsPronounI(t[end + 1].Word);
    }

    private static bool IsPronounI(string word) =>
        word == "i" || word.StartsWith("i'", StringComparison.Ordinal) || word.StartsWith("i’", StringComparison.Ordinal);

    private static bool IsSingleName(List<Token> t, int i, int end)
    {
        if (!IsCapitalised(t[i]) || t[i].Lead.Length > 0) return false;
        var label = Before(t, i);
        if (!t[i].StartsSentence) return !Labels.Contains(label) && !CodeLabels.Contains(label) && !EchoedLabels.Contains(label) && label != "war";
        if (!t[end].Open || end + 1 >= t.Count || !IsCapitalised(t[end + 1]) || IsPronounI(t[end + 1].Word)) return false;
        return t[end + 1].Word.EndsWith('s') || !t[end + 1].Open || !IsPlural(t, end + 2);
    }

    private static bool FollowsNumber(List<Token> t, int i) => i > 0 && t[i - 1].Open && IsNumeric(t[i - 1]);

    private static (string Text, int End)? DateOrdinal(List<Token> t, int j)
    {
        if (j >= t.Count || t[j].HasDigit || t[j].Protected) return null;
        var end = j;
        if (!Ordinals.TryGetValue(t[j].Word, out var value))
        {
            var parts = t[j].Word.Split('-');
            string last;
            if (TensWords.TryGetValue(t[j].Word, out var tens) && t[j].Open && j + 1 < t.Count && !t[j + 1].HasDigit && !t[j + 1].Protected)
            {
                last = t[j + 1].Word;
                end = j + 1;
            }
            else if (parts.Length == 2 && TensWords.TryGetValue(parts[0], out tens))
            {
                last = parts[1];
            }
            else
            {
                return null;
            }
            if (!Ordinals.TryGetValue(last, out var unit) || unit >= 10) return null;
            value = tens + unit;
        }
        return value is >= 1 and <= 31 ? (Text(value) + Suffix(value), end) : null;
    }

    private static string Suffix(long value) => (value % 100 is >= 11 and <= 13, value % 10) switch
    {
        (true, _) => "th",
        (_, 1) => "st",
        (_, 2) => "nd",
        (_, 3) => "rd",
        _ => "th",
    };

    private static Outcome? TollFree(List<Token> t, int i)
    {
        var start = t[i].Word == "one" && t[i].Trail is "" or "," ? i + 1 : i;
        if (FollowsNumber(t, i) || KindAt(t, start) is not { Value: 8 } || After(t, start) != "hundred" || KindAt(t, start + 1) is null) return null;
        var digits = "";
        var end = start + 1;
        while (end + 1 < t.Count && t[end].Trail is "" or "," && SpokenDigit(t[end + 1]) is { } digit)
        {
            digits += Text(digit);
            end++;
        }
        if (digits.Length != 7) return null;
        return Outcome.Edit(i, end, t[i].Lead + (start > i ? "1-800-" : "800-") + digits[..3] + "-" + digits[3..] + t[end].Trail);
    }

    private static Outcome? DigitRun(List<Token> t, int i)
    {
        var leadingOh = t[i].Word == "oh";
        if (leadingOh && (t[i].StartsSentence || t[i].Core != "oh" || !t[i].Open)) return null;
        if (!leadingOh && Before(t, i) == "oh") return Outcome.Skip(ClusterEnd(t, i));
        if (SpokenDigit(t[i]) is not { } first || FollowsNumber(t, i)) return null;
        var digits = Text(first);
        var groups = new List<int>();
        var group = 1;
        var end = i;
        while (end + 1 < t.Count && SpokenDigit(t[end + 1]) is { } next && t[end].Trail is "" or ",")
        {
            if (!t[end].Open)
            {
                groups.Add(group);
                group = 0;
            }
            digits += Text(next);
            group++;
            end++;
        }
        groups.Add(group);
        if (digits.Length < (CodeLabels.Contains(Before(t, i)) ? 2 : 3)) return null;
        if (leadingOh && groups.Count > 1) return null;
        if (t[end].Open && end + 1 < t.Count)
        {
            if (IsMeridiem(t[end + 1])) return null;
            if (IsNumeric(t[end + 1])) return Outcome.Skip(end);
        }
        var shape = string.Join('-', groups);
        string? text = null;
        if (digits.Length == 10 && shape is "10" or "3-3-4") text = $"{digits[..3]}-{digits[3..6]}-{digits[6..]}";
        else if (digits.Length == 11 && digits[0] == '1' && shape is "11" or "1-3-3-4" or "4-3-4") text = $"1-{digits[1..4]}-{digits[4..7]}-{digits[7..]}";
        else if (shape == "3-4") text = $"{digits[..3]}-{digits[3..]}";
        else if (groups.Count == 1) text = digits;
        return text is null ? null : Outcome.Edit(i, end, t[i].Lead + text + t[end].Trail);
    }

    private sealed class CardinalNumber
    {
        public long Value { get; init; }
        public int End { get; init; }
        public int Words { get; init; }
        public bool IsYear { get; init; }
        public bool HasScale { get; init; }
        public (long Value, string Word)? BigScale { get; init; }
        public int BigScales { get; init; }
        public bool Ambiguous { get; set; }
        public long? Single { get; init; }
    }

    private enum Part { None, Unit, Teen, Tens, Hundred, Big, And }

    private static CardinalNumber? Year(List<Token> t, int i)
    {
        if (i + 1 >= t.Count || !t[i].Open || t[i].Protected) return null;
        long century;
        switch (t[i].Word)
        {
            case "nineteen": century = 19; break;
            case "twenty": century = 20; break;
            case "sixteen" or "seventeen" or "eighteen" when YearLeads.Contains(Before(t, i)): century = TeenWords[t[i].Word]; break;
            default: return null;
        }
        (long Value, int End)? rest = null;
        if (KindAt(t, i + 1) is { Kind: Kind.Teen or Kind.Tens or Kind.TensUnit }) rest = OneOrTwoDigits(t, i + 1);
        else if (After(t, i) == "oh" && t[i + 1].Open && KindAt(t, i + 2) is { Kind: Kind.Digit, Value: > 0 } unit) rest = (unit.Value, i + 2);
        if (rest is not { } found) return null;
        if (century < 19 && t[found.End].Open && found.End + 1 < t.Count
            && (CompoundUnits.Contains(t[found.End + 1].Word) || IsCountNoun(t, found.End + 1))) return null;
        return new CardinalNumber { Value = (century * 100) + found.Value, End = found.End, Words = found.End - i + 1, IsYear = true };
    }

    private static CardinalNumber? Cardinal(List<Token> t, int i)
    {
        if (i >= t.Count || !(IsNumberish(t[i]) || LeadsScale(t, i))) return null;
        var parsed = Year(t, i) ?? Scan(t, i);
        if (parsed is null) return null;
        if (t[parsed.End].Open && parsed.End + 1 < t.Count && IsNumberish(t[parsed.End + 1])) parsed.Ambiguous = true;
        if (FollowsNumber(t, i) && !t[i - 1].HasDigit) parsed.Ambiguous = true;
        if (i >= 2 && t[i - 1].Open && t[i - 2].Open && !t[i - 2].HasDigit && !t[i - 2].Protected
            && ((t[i - 1].Word == "and" && (t[i - 2].Word == "hundred" || BigWords.ContainsKey(t[i - 2].Word)) && !EndsBetween(t, i - 2))
                || (t[i - 1].Word == "point" && KindOf(t[i - 2].Word) is not null)))
        {
            parsed.Ambiguous = true;
        }
        return parsed;
    }

    private static bool SplitsBetween(List<Token> t, int start, int and)
    {
        if (Before(t, start) != "between") return false;
        var k = and + 1;
        while (k < t.Count && IsNumberish(t[k]) && t[k].Open) k++;
        return k >= t.Count || t[k].Word != "and";
    }

    private static bool EndsBetween(List<Token> t, int last)
    {
        var start = last;
        while (start > 0 && t[start - 1].Open && IsNumberish(t[start - 1])) start--;
        return Before(t, start) == "between";
    }

    private static CardinalNumber? Scan(List<Token> t, int i)
    {
        var fromA = LeadsScale(t, i);
        long total = 0;
        long current = fromA ? 1 : 0;
        var last = fromA ? Part.Unit : Part.None;
        var words = fromA ? 1 : 0;
        var end = i;
        var hasScale = false;
        (long Value, string Word)? lastBig = null;
        var bigScales = 0;
        var ambiguous = false;
        for (var j = fromA ? i + 1 : i; j < t.Count; j++)
        {
            var token = t[j];
            if (token.Word == "and" && last is Part.Hundred or Part.Big && token.Open && KindAt(t, j + 1) is { } joined
                && joined.Kind is not (Kind.Hundred or Kind.Big) && joined.Value > 0 && !SplitsBetween(t, i, j))
            {
                last = Part.And;
                continue;
            }
            if (KindAt(t, j) is not { } found) break;
            var adds = last is Part.None or Part.Hundred or Part.Big or Part.And;
            var zero = found is { Kind: Kind.Digit, Value: 0 };
            var fits = found.Kind switch
            {
                Kind.Digit => zero ? words == 0 : adds || last == Part.Tens,
                Kind.Hundred => last is Part.Unit or Part.Teen or Part.Tens && current is >= 1 and <= 99,
                Kind.Big => last is Part.Unit or Part.Teen or Part.Tens or Part.Hundred && current > 0
                    && (lastBig is not { } big || found.Value < big.Value),
                _ => adds,
            };
            if (!fits)
            {
                ambiguous = words > 0;
                break;
            }
            if (found.Kind == Kind.Hundred)
            {
                current *= 100;
                last = Part.Hundred;
                hasScale = true;
            }
            else if (found.Kind == Kind.Big)
            {
                total += current * found.Value;
                current = 0;
                last = Part.Big;
                hasScale = true;
                lastBig = (found.Value, token.Word);
                bigScales++;
            }
            else
            {
                current += found.Value;
                last = found.Kind switch { Kind.Tens => Part.Tens, Kind.Teen => Part.Teen, _ => Part.Unit };
            }
            words++;
            end = j;
            if (zero || !token.Open) break;
        }
        if (words == 0 || (fromA && end <= i + 1)) return null;
        return new CardinalNumber
        {
            Value = total + current,
            End = end,
            Words = words,
            HasScale = hasScale,
            BigScale = last == Part.Big ? lastBig : null,
            BigScales = bigScales,
            Ambiguous = ambiguous,
            Single = words == 1 && KindOf(t[i].Word) is { Kind: Kind.Digit } digit ? digit.Value : null,
        };
    }

    private static int ClusterEnd(List<Token> t, int i)
    {
        var j = i;
        while (j + 1 < t.Count && t[j].Open && (IsNumberish(t[j + 1]) || t[j + 1].Word == "point")) j++;
        return j;
    }

    private static string Written(CardinalNumber number)
    {
        if (number.IsYear) return Text(number.Value);
        if (number.BigScale is { Value: >= 1_000_000 } big && number.BigScales == 1 && number.Value % big.Value == 0)
        {
            return $"{Text(number.Value / big.Value)} {big.Word}";
        }
        return number.Value < 10_000 ? Text(number.Value) : number.Value.ToString("N0", CultureInfo.InvariantCulture);
    }

    private static (string Text, int End, bool Ambiguous)? Decimal(List<Token> t, CardinalNumber number, int i)
    {
        if (number.IsYear || number.BigScale is not null || After(t, number.End) != "point" || After(t, number.End, 2).Length == 0) return null;
        if (number.Value == 1 && number.Words == 1 && NotDecimalLeads.Contains(Before(t, i))) return null;
        var text = Text(number.Value);
        var end = number.End;
        var points = 0;
        var j = number.End + 1;
        while (j + 1 < t.Count && t[end].Open && t[j].Word == "point" && t[j].Open)
        {
            var digits = "";
            var k = j + 1;
            if (KindAt(t, k) is { Kind: Kind.Teen or Kind.Tens or Kind.TensUnit } && OneOrTwoDigits(t, k) is { } pair)
            {
                digits = Text(pair.Value);
                end = pair.End;
                k = pair.End + 1;
            }
            else
            {
                while (k < t.Count && SpokenDigit(t[k]) is { } digit)
                {
                    digits += Text(digit);
                    end = k;
                    k++;
                    if (!t[end].Open) break;
                }
            }
            if (digits.Length == 0) break;
            text += "." + digits;
            points++;
            j = k;
        }
        if (points == 0) return null;
        if (points == 1 && BigWords.TryGetValue(After(t, end), out var big) && big >= 1_000_000)
        {
            text += " " + t[end + 1].Word;
            end++;
        }
        return (text, end, t[end].Open && end + 1 < t.Count && IsNumberish(t[end + 1]));
    }

    private static Outcome Number(List<Token> t, int i, bool forced)
    {
        if (i >= t.Count || !(IsNumberish(t[i]) || LeadsScale(t, i))) return Outcome.None;
        if (ClockTime(t, i) is { } time) return time;
        if (Cardinal(t, i) is not { } number) return Outcome.None;
        if (number.Ambiguous) return Outcome.Skip(ClusterEnd(t, i));
        var text = Written(number);
        var end = number.End;
        var isDecimal = false;
        if (Decimal(t, number, i) is { } point)
        {
            if (point.Ambiguous) return Outcome.Skip(ClusterEnd(t, point.End));
            text = point.Text;
            end = point.End;
            isDecimal = true;
        }
        text = t[i].Lead + text;
        var trail = t[end].Trail;
        var next = end + 1;
        var open = t[end].Open && next < t.Count;
        if (open && t[next].HasDigit) return Outcome.Skip(end);
        if (i > 0 && t[i - 1].Open && t[i - 1].HasDigit) return Outcome.Skip(end);
        var single = isDecimal ? null : number.Single;
        if (!forced && (IsName(t, i, end) || (single is not null && IsSingleName(t, i, end)))) return Outcome.Skip(end);
        var plain = !isDecimal && !number.IsYear && !number.HasScale;
        if (!forced && plain && IsClockPhrase(t, i)) return Outcome.Skip(end);
        if (open && !forced && plain && !PronounLeads.Contains(Before(t, i)) && RatioSecond(t, end) is { } second
            && Number(t, second, forced: false).IsEditAt(second))
        {
            return Outcome.Edit(i, end, text);
        }
        if (!forced && plain && number.Value <= 11 && Before(t, i) is "foot" or "feet" && Before(t, i, 2).Length > 0
            && (t[i - 2].HasDigit || IsHeight(t, i - 2)))
        {
            return Outcome.Edit(i, end, text + trail);
        }
        if (open)
        {
            var word = t[next].Word;
            if (word == "percent") return Outcome.Edit(i, next, text + "%" + t[next].Trail);
            if (word == "per" && After(t, end, 2) == "cent") return Outcome.Edit(i, next + 1, text + "%" + t[next + 1].Trail);
            if (word is "dollar" or "dollars") return Money(t, i, text, isDecimal, next);
            if (plain && number.Value < 1000 && (word == "k" || t[next].Core == "D"))
            {
                return Outcome.Edit(i, next, text + t[next].Core.ToUpperInvariant() + t[next].Trail);
            }
            if (IsOrdinal(word) && !(word == "second" && single >= 2)) return Outcome.Skip(next);
            if (plain && number.Value is >= 1 and <= 12 && (IsMeridiem(t[next]) || word is "o'clock" or "o’clock")) return Outcome.Edit(i, end, text);
            if (!forced && plain && number.Value < 100 && Range(t, number, i, text) is { } range) return range;
            if ((Fractions.Contains(word) && !(word == "quarters" && single == 2)) || Decades.Contains(word)) return Outcome.Skip(end);
            if (word == "and" && Fractions.Contains(After(t, end, 3)) && (After(t, end, 2) == "a" || NumericAfter(t, end, 2))) return Outcome.Skip(end);
        }
        if (forced || single is not { } value) return Outcome.Edit(i, end, text + trail);
        var isNumeral = value switch
        {
            0 => ZeroIsNumeral(t, i),
            1 => OneIsNumeral(t, i),
            _ => !KeepsWord(t, i, value),
        };
        return isNumeral ? Outcome.Edit(i, end, text + trail) : Outcome.Skip(end);
    }

    private static bool IsClockPhrase(List<Token> t, int i)
    {
        var from = Before(t, i, 2);
        return Before(t, i) switch
        {
            "past" => from is "quarter" or "half" || NumericBefore(t, i, 2),
            "to" or "till" or "after" => from == "quarter",
            _ => false,
        };
    }

    private static bool KeepsWord(List<Token> t, int i, long value)
    {
        var before = Before(t, i);
        var next = After(t, i);
        if (before == "no") return true;
        if (Determiners.Contains(before) && !NounFollows(t, i) && !(Before(t, i, 2) == "of" && NumericBefore(t, i, 3))) return true;
        if (Possessives.Contains(before) && next == "cents") return true;
        if (before == "or" && !NumericBefore(t, i, 2) && Before(t, i, 3) is "a" or "an" or "one" or "another") return true;
        if (value == 2 && before is "in" or "into" && next.Length == 0) return true;
        if (next == "by" && After(t, i, 2) == t[i].Word) return true;
        return before == "by" && Before(t, i, 2) == t[i].Word;
    }

    private static bool NounFollows(List<Token> t, int i)
    {
        for (var ahead = 1; ahead <= 3; ahead++)
        {
            var word = After(t, i, ahead);
            if (word.Length == 0 || t[i + ahead].HasDigit || NounStops.Contains(word)) return false;
            if (ahead == 1 && (Units.Contains(word) || CompoundUnits.Contains(word) || word is "quarters" or "times")) return true;
            if (IsPlural(t, i + ahead)) return true;
        }
        return false;
    }

    private static bool ContinuesLabel(List<Token> t, int i)
    {
        var next = After(t, i);
        if (next.Length == 0) return true;
        var beyond = After(t, i, 2);
        return LabelFollowers.Contains(next) && !(next == "of" && OnePeople.Contains(beyond)) && !(next is "has" or "needs" && beyond == "to");
    }

    private static bool IsLabelled(List<Token> t, int i)
    {
        var label = Before(t, i);
        if (label.Length == 0) return false;
        if (Labels.Contains(label) && ContinuesLabel(t, i)) return true;
        if (PluralLabels.Contains(label))
        {
            return (After(t, i) is "and" or "or" or "to" or "through" && NumericAfter(t, i, 2)) || CommaNumber(t, i);
        }
        return (Labels.Contains(label) || EchoedLabels.Contains(label))
            && Enumerable.Range(1, t.Count - 1).Any(k => k != i && t[k - 1].Open && t[k - 1].Word == label && IsNumeric(t[k]));
    }

    private static bool CommaNumber(List<Token> t, int i) => t[i].Trail == "," && i + 1 < t.Count && IsNumeric(t[i + 1]);

    private static bool IsLinked(List<Token> t, int i)
    {
        var before = Before(t, i);
        var next = After(t, i);
        var word = t[i].Word;
        if ((Operators.Contains(before) || before is "equals" or "by") && NumericBefore(t, i, 2) && Before(t, i, 2) != (before == "by" ? word : "")) return true;
        if ((Operators.Contains(next) || next == "by") && NumericAfter(t, i, 2) && After(t, i, 2) != (next == "by" ? word : "")) return true;
        if (before is "is" or "makes" && NumericBefore(t, i, 2) && Operators.Contains(Before(t, i, 3)) && NumericBefore(t, i, 4)) return true;
        if (ContinuesLabel(t, i) && next != "of" && NumericBefore(t, i, 2) && Before(t, i, 2) != word
            && (before is "to" or "through" or "or" || (before == "and" && Before(t, i, 3) == "between"))) return true;
        if ((next is "to" or "through" or "or" || (next == "and" && before == "between")) && NumericAfter(t, i, 2) && t[i + 2].HasDigit
            && !PronounLeads.Contains(before)) return true;
        if (!t[i].Open || i + 1 == t.Count)
        {
            if (i > 0 && t[i - 1].Trail == "," && IsNumeric(t[i - 1])) return true;
        }
        return CommaNumber(t, i) && !PronounLeads.Contains(before);
    }

    private static bool OneIsNumeral(List<Token> t, int i)
    {
        var next = After(t, i);
        if (OneUnits.Contains(next) || (next == "minute" && MinuteLeads.Contains(Before(t, i)))) return true;
        if (Before(t, i) == "at" && ClockDays.Contains(next)) return true;
        if (IsLabelled(t, i) || IsLinked(t, i) || CountsWithOthers(t, i)) return true;
        if (next == "and" && NumericAfter(t, i, 2) && After(t, i, 3) is "" or "are" or "were" && !PronounLeads.Contains(Before(t, i))) return true;
        return t[i].StartsSentence && t[i].Trail is "," or ":"
            && Enumerable.Range(i + 1, t.Count - i - 1).Any(k =>
                t[k].Word is "two" or "2" && t[k].Trail == t[i].Trail && (t[k].StartsSentence || t[k - 1].Trail == ","));
    }

    private static bool CountsWithOthers(List<Token> t, int i) =>
        CountsOneThing(t, i) && (SeriesAfter(t, i) || SeriesBefore(t, i) || SameNounCounted(t, i));

    private static bool CountsOneThing(List<Token> t, int i)
    {
        if (t[i].Word != "one" || t[i].HasDigit || t[i].Protected || FollowsNumber(t, i)) return false;
        var before = Before(t, i);
        if (before is "no" or "not" || (before != "only" && PronounLeads.Contains(before)) || Possessives.Contains(before)
            || Labels.Contains(before) || EchoedLabels.Contains(before)) return false;
        var noun = After(t, i);
        if (noun.Length == 0 || IsNumeric(t[i + 1]) || NounStops.Contains(noun) || NotAfterOne.Contains(noun) || Fractions.Contains(noun)
            || NotPlural.Contains(noun) || IsPlural(t, i + 1) || noun.Contains('\'') || noun.Contains('’')) return false;
        if (noun.EndsWith("ly", StringComparison.Ordinal) && noun != "family") return false;
        if (noun.Length > 4 && noun.EndsWith("ed", StringComparison.Ordinal) && !noun.EndsWith("eed", StringComparison.Ordinal)) return false;
        return !Enumerable.Range(1, 3).Any(ahead => LooseNouns.Contains(After(t, i, ahead)));
    }

    private static bool IsSeriesWord(List<Token> t, int k) =>
        !IsNumeric(t[k]) && t[k].Core.Length > 0 && (t[k].Word == "of" || !NounStops.Contains(t[k].Word));

    private static int? ItemEnd(List<Token> t, int first)
    {
        for (var k = first; k < t.Count && k < first + 5; k++)
        {
            if (!IsSeriesWord(t, k)) return null;
            if (!t[k].Open || k + 1 == t.Count || SeriesLinks.Contains(t[k + 1].Word) || AfterBullet(t, k + 1) > k + 1) return k;
        }
        return null;
    }

    private static int AfterBullet(List<Token> t, int k)
    {
        var cue = k;
        if (cue + 1 < t.Count && t[cue].Word is "next" or "new" or "another" or "last" && t[cue].Open) cue++;
        if (cue >= t.Count || t[cue].Word != "bullet") return k;
        return t[cue].Open && cue + 1 < t.Count && t[cue + 1].Word == "point" ? cue + 2 : cue + 1;
    }

    private static int BeforeBullet(List<Token> t, int k)
    {
        for (var size = 1; size <= 3 && k - size + 1 >= 0; size++)
        {
            if (AfterBullet(t, k - size + 1) == k + 1 && (size == 3 || k - size < 0 || AfterBullet(t, k - size) != k + 1)) return k - size;
        }
        return k;
    }

    private static int? CountEnd(List<Token> t, int k)
    {
        if (t[k].Protected || FollowsNumber(t, k)) return null;
        if (t[k].HasDigit) return t[k].Lead.Length == 0 && t[k].Core.All(char.IsAsciiDigit) && t[k].Core != "1" ? k : null;
        return Cardinal(t, k) is { Ambiguous: false, Value: >= 2 } number && Number(t, k, forced: false).IsEditAt(k) ? number.End : null;
    }

    private static int? CountedNoun(List<Token> t, int end)
    {
        for (var ahead = 1; ahead <= 3; ahead++)
        {
            var word = After(t, end, ahead);
            if (word.Length == 0 || !IsSeriesWord(t, end + ahead)) return null;
            if (Units.Contains(word) || IsPlural(t, end + ahead) || IsPluralName(t[end + ahead])) return end + ahead;
        }
        return null;
    }

    private static bool IsPluralName(Token token) =>
        IsCapitalised(token) && token.Core.All(char.IsLetter) && token.Word.EndsWith('s') && !token.Word.EndsWith("ss", StringComparison.Ordinal);

    private static bool IsSizeOnly(List<Token> t, int end, int last) =>
        last > end && Enumerable.Range(end + 1, last - end).All(k => Bridges.Contains(t[k].Word));

    private static string Singular(string word)
    {
        if (IrregularSingulars.TryGetValue(word, out var single)) return single;
        if (word.EndsWith("ies", StringComparison.Ordinal) && word.Length > 4) return word[..^3] + "y";
        string[] doubled = ["sses", "shes", "ches", "xes", "zes"];
        if (doubled.Any(ending => word.EndsWith(ending, StringComparison.Ordinal))) return word[..^2];
        return word.EndsWith('s') ? word[..^1] : word;
    }

    private static bool Pairs(List<Token> t, int one, int? noun, bool bare)
    {
        var oneSpans = SpanNouns.Contains(t[one + 1].Word);
        var otherSpans = noun is { } k && SpanNouns.Contains(Singular(t[k].Word));
        return oneSpans == otherSpans || (otherSpans && !bare);
    }

    private static bool SeriesAfter(List<Token> t, int i)
    {
        var start = i;
        while (ItemEnd(t, start + 1) is { } last && last + 1 < t.Count)
        {
            var next = last + 1;
            var bullet = AfterBullet(t, next);
            var linked = bullet > next;
            if (!linked && t[last].Trail is not ("" or ",")) return false;
            next = bullet;
            if (next + 1 < t.Count && SeriesLinks.Contains(t[next].Word) && t[next].Open)
            {
                linked = true;
                next++;
            }
            if (next >= t.Count) return false;
            if (CountEnd(t, next) is { } end)
            {
                var noun = CountedNoun(t, end);
                if (noun is null && !(ItemEnd(t, end + 1) is { } size && IsSizeOnly(t, end, size))) return false;
                if (!linked && (OpeningLeads.Contains(Before(t, i)) || ItemEnd(t, end + 1) is not { } close
                    || (noun is { } counted && counted != close && After(t, counted) != "of"))) return false;
                return Pairs(t, i, noun, !linked);
            }
            if (!SeriesArticles.Contains(t[next].Word) && !CountsOneThing(t, next)) return false;
            start = next;
        }
        return false;
    }

    private static bool SeriesBefore(List<Token> t, int i)
    {
        var start = i;
        while (start > 1)
        {
            var last = BeforeBullet(t, start - 1);
            var bullet = last < start - 1;
            var linked = bullet;
            if (last > 0 && SeriesLinks.Contains(t[last].Word) && t[last].Open)
            {
                linked = true;
                last--;
            }
            if (last < 1 || (!bullet && !(t[last].Trail == "," || (linked && t[last].Open)))) return false;
            var found = false;
            for (var k = last - 1; k >= 0 && k >= last - 5 && t[k].Open; k--)
            {
                if (CountEnd(t, k) is { } end && ItemEnd(t, end + 1) == last)
                {
                    var noun = CountedNoun(t, end);
                    if (noun is null && !IsSizeOnly(t, end, last)) return false;
                    return (linked || !OpeningLeads.Contains(Before(t, k))) && Pairs(t, i, noun, !linked);
                }
                if ((SeriesArticles.Contains(t[k].Word) || CountsOneThing(t, k)) && ItemEnd(t, k + 1) == last)
                {
                    start = k;
                    found = true;
                    break;
                }
            }
            if (!found) return false;
        }
        return false;
    }

    private static bool SameNounCounted(List<Token> t, int i)
    {
        var nouns = new HashSet<string>();
        for (var ahead = 1; ahead <= 3 && After(t, i, ahead) is { Length: > 0 } word && IsSeriesWord(t, i + ahead) && word != "of"; ahead++)
        {
            if (!SpanNouns.Contains(word) && !Bridges.Contains(word)) nouns.Add(word);
        }
        if (nouns.Count == 0) return false;
        var first = i;
        while (!t[first].StartsSentence) first--;
        for (var k = first; k < t.Count && (k <= i || !t[k].StartsSentence); k++)
        {
            if (k != i && IsNumeric(t[k]) && CountEnd(t, k) is { } end && CountedNoun(t, end) is { } noun && nouns.Contains(Singular(t[noun].Word))) return true;
        }
        return false;
    }

    private static bool ZeroIsNumeral(List<Token> t, int i)
    {
        var next = After(t, i);
        if (next.Length > 0 && IsCountNoun(t, i + 1)) return true;
        if (IsLabelled(t, i) || IsLinked(t, i)) return true;
        return ZeroLeads.Contains(Before(t, i)) && (next.Length == 0 || ZeroFollowers.Contains(next));
    }

    private static int? RatioSecond(List<Token> t, int end)
    {
        var skipped = After(t, end) == "times" ? 1 : 0;
        int ahead;
        if (After(t, end) == "in") ahead = 2;
        else if (After(t, end, skipped + 1) == "out" && After(t, end, skipped + 2) == "of") ahead = skipped + 3;
        else return null;
        if (After(t, end, ahead).Length == 0 && end + ahead >= t.Count) return null;
        if (After(t, end, ahead).Length == 0 || !IsNumberish(t[end + ahead])) return null;
        if (ahead == 2 && Cardinal(t, end + 2) is { } second && TimeNouns.Contains(After(t, second.End))) return null;
        return end + ahead;
    }

    private static bool IsHeight(List<Token> t, int k) => Cardinal(t, k) is { Ambiguous: false, Single: >= 2 } feet && feet.End == k;

    private static Outcome? Range(List<Token> t, CardinalNumber first, int i, string text)
    {
        var end = first.End;
        var link = end + 1;
        var word = t[link].Word;
        var between = word == "and" && Before(t, i) == "between";
        if (!(word is "to" or "through" or "or" or "past" || between) || !t[link].Open) return null;
        if (Cardinal(t, link + 1) is not { Ambiguous: false } second) return null;
        var secondEnd = second.End;
        var secondPlain = !second.IsYear && !second.HasScale && second.Value < 100;
        if (Decimal(t, second, link + 1) is { } point)
        {
            secondEnd = point.End;
            secondPlain = false;
        }
        if (word == "past") return Outcome.Skip(secondEnd);
        if (!secondPlain)
        {
            var scale = t[secondEnd].Word == "hundred" ? 100 : BigWords.GetValueOrDefault(t[secondEnd].Word);
            var shares = scale > 0 && (word == "or" || (first.Value >= 2 && second.Value / scale > first.Value));
            return shares ? Outcome.Skip(secondEnd) : Outcome.Edit(i, end, text);
        }
        if (first.Single == 1 && (second.Value == 1 || (PronounLeads.Contains(Before(t, i)) && Before(t, i) != "the"))) return Outcome.Skip(secondEnd);
        if (second.Single == 1 && !ContinuesLabel(t, secondEnd)) return null;
        var measured = t[secondEnd].Open && secondEnd + 1 < t.Count
            && (IsCountNoun(t, secondEnd + 1) || RangeNouns.Contains(t[secondEnd + 1].Word));
        var clock = word == "to" && first.Value is 5 or 10 or 20 or 25 && second.Value <= 12 && first.Value > second.Value;
        return clock && !measured ? Outcome.Skip(secondEnd) : Outcome.Edit(i, end, text);
    }

    private static (long Hour, long Minutes, int End)? ClockParts(List<Token> t, int i)
    {
        if (KindAt(t, i) is not { Value: >= 1 and <= 12 } hour || !t[i].Open || FollowsNumber(t, i)) return null;
        if (KindAt(t, i + 1) is { Kind: Kind.Teen or Kind.Tens or Kind.TensUnit } && OneOrTwoDigits(t, i + 1) is { Value: < 60 } minutes)
        {
            return (hour.Value, minutes.Value, minutes.End);
        }
        if (After(t, i) == "oh" && t[i + 1].Open && KindAt(t, i + 2) is { Kind: Kind.Digit, Value: > 0 } unit) return (hour.Value, unit.Value, i + 2);
        return null;
    }

    private static Outcome? ClockTime(List<Token> t, int i)
    {
        if (ClockParts(t, i) is not { } time || !t[time.End].Open || time.End + 1 >= t.Count || !IsMeridiem(t[time.End + 1])) return null;
        return Outcome.Edit(i, time.End, t[i].Lead + Text(time.Hour) + ":" + time.Minutes.ToString("00", CultureInfo.InvariantCulture));
    }

    private static bool IsMeridiem(Token token) => !token.HasDigit && token.Word.Replace(".", "", StringComparison.Ordinal) is "am" or "pm";

    private static Outcome Money(List<Token> t, int i, string amount, bool isDecimal, int dollars)
    {
        var lead = t[i].Lead;
        var written = amount[lead.Length..];
        var end = dollars;
        if (isDecimal && written.IndexOf('.', StringComparison.Ordinal) == written.Length - 2) written += "0";
        if (!isDecimal && !written.Contains(' ', StringComparison.Ordinal) && t[dollars].Open)
        {
            var j = dollars + 1;
            if (After(t, dollars) == "and" && t[j].Open) j++;
            if (Cardinal(t, j) is { Ambiguous: false, IsYear: false, HasScale: false, Value: >= 1 and <= 99 } cents
                && After(t, cents.End) is "cents" or "cent")
            {
                written += "." + cents.Value.ToString("00", CultureInfo.InvariantCulture);
                end = cents.End + 1;
            }
        }
        return Outcome.Edit(i, end, lead + "$" + written + t[end].Trail);
    }

    private static bool IsCountNoun(List<Token> t, int k)
    {
        if (k >= t.Count || t[k].HasDigit || t[k].Core.Length == 0) return false;
        if (Units.Contains(t[k].Word)) return true;
        return Bridges.Contains(t[k].Word) && t[k].Open ? IsPlural(t, k + 1) : IsPlural(t, k);
    }

    private static bool IsPlural(List<Token> t, int k)
    {
        if (k >= t.Count || t[k].Core.Length == 0 || !char.IsLower(t[k].Core[0]) || !t[k].Core.All(char.IsLetter)) return false;
        var word = t[k].Word;
        if (IrregularPlurals.Contains(word)) return true;
        if (word.Length < 3 || !word.EndsWith('s') || NotPlural.Contains(word) || Fractions.Contains(word) || Decades.Contains(word)) return false;
        return !(word.EndsWith("ss", StringComparison.Ordinal) || word.EndsWith("us", StringComparison.Ordinal) || word.EndsWith("is", StringComparison.Ordinal));
    }
}
