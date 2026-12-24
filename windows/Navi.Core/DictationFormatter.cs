using System.Text.RegularExpressions;

namespace Navi.Core;

public sealed record DictationFormatting
{
    public bool Numbers { get; init; } = true;
    public bool Lists { get; init; } = true;
    public bool Punctuation { get; init; } = true;
    public IReadOnlyList<string> ProtectedTerms { get; init; } = [];

    public static DictationFormatting All { get; } = new();
    public static DictationFormatting Off { get; } = new() { Numbers = false, Lists = false, Punctuation = false };
}

public static partial class DictationFormatter
{
    public static string Format(string text, DictationFormatting options)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(options);
        if (text.Length == 0) return text;
        var result = text;
        if (options.Punctuation) result = SpokenSymbols.Symbols(SpokenDomains.Join(result));
        if (options.Numbers) result = SpokenNumbers.Digits(SpokenSymbols.Counts(result), options.ProtectedTerms);
        if (options.Lists) result = SpokenLists.Format(result);
        if (options.Punctuation) result = SentencePolish.Format(SpokenPunctuation.Format(result));
        if (options.Lists) result = FollowingList.Format(result);
        return result == text ? text : Tidy(result);
    }

    public static string OneLine(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!text.Contains('\n', StringComparison.Ordinal)) return text;
        var output = "";
        var afterItem = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var bullet = line.StartsWith("- ", StringComparison.Ordinal);
            var item = bullet || NumberedItem().IsMatch(line);
            if (output.Length > 0)
            {
                if (afterItem && char.IsLetterOrDigit(output[^1])) output += item ? "," : ".";
                output += " ";
            }
            output += bullet ? line[2..] : line;
            afterItem = item;
        }
        return output;
    }

    internal static string Tidy(string text) => string.Join('\n', text.Split('\n').Select(TidyLine));

    private static string TidyLine(string line)
    {
        line = Blanks().Replace(line, " ");
        line = StopAfterMark().Replace(line, "$1");
        line = CommaBeforeMark().Replace(line, "$1");
        return CapitalizingStart(line.Trim(' ', '\t'));
    }

    private static string CapitalizingStart(string line)
    {
        var start = ItemMarker().Match(line).Length;
        return line[..start] + CapitalizingWord(line[start..]);
    }

    internal static string CapitalizingWord(string text)
    {
        if (text.Length == 0 || !char.IsLower(text[0])) return text;
        var end = 0;
        while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;
        var word = text[..end].TrimEnd('.', '?', '!', ',', ';', ':');
        if (word.Contains('@', StringComparison.Ordinal) || word.Contains('.', StringComparison.Ordinal) || word.Skip(1).Any(char.IsUpper)) return text;
        return char.ToUpperInvariant(text[0]) + text[1..];
    }

    [GeneratedRegex(@"^\d{1,2}\. ")]
    private static partial Regex NumberedItem();

    [GeneratedRegex(@"[ \t]+")]
    private static partial Regex Blanks();

    [GeneratedRegex(@"([?!])\.")]
    private static partial Regex StopAfterMark();

    [GeneratedRegex(@",([.?!])")]
    private static partial Regex CommaBeforeMark();

    [GeneratedRegex(@"^(?:[-*] |\d{1,2}\. )")]
    private static partial Regex ItemMarker();
}
