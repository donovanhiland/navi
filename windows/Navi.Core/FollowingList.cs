using System.Text.RegularExpressions;

namespace Navi.Core;

internal static partial class FollowingList
{
    private const int MostWordsInAnItem = 12;

    private static readonly HashSet<string> NotItems = ["which", "who", "because", "but", "so", "and", "or", "then", "if", "when", "that", "where", "while"];

    public static string Format(string text) => string.Join('\n', text.Split('\n').Select(FormatLine));

    private static string FormatLine(string line)
    {
        var cue = Cue().Match(line);
        if (!cue.Success) return line;
        var separator = cue.Groups[2].Value.Trim();
        var start = cue.Index + cue.Length;
        var lead = line[..cue.Groups[2].Index];
        if (separator != ":" && !WordBeforeCue().IsMatch(line[..cue.Index])) return line;

        var ending = SentenceEnd().Match(line, start);
        var end = ending.Success ? ending.Index : line.Length;
        if (ending.Success && ending.Value.StartsWith('?')) return line;
        if (Items(line[start..end]) is not { } items) return line;
        if (separator.Length == 0 && !Series.IsNoun(items[0])) return line;

        var numbered = cue.Value.Contains("steps", StringComparison.OrdinalIgnoreCase);
        var list = items.Select((item, i) => (numbered ? $"{i + 1}. " : "- ") + SpokenLists.CleanItem(item));
        var tail = ending.Success ? line[(end + ending.Length)..].Trim() : "";
        return lead + ":\n" + string.Join('\n', list) + (tail.Length > 0 ? "\n" + FormatLine(tail) : "");
    }

    private static List<string>? Items(string series)
    {
        if (series.IndexOfAny([':', ';', '“', '"', '(']) >= 0) return null;
        var items = CommaSpace().Split(series).ToList();
        var last = items[^1];
        if (LeadingAnd().Match(last) is { Success: true } and)
        {
            items[^1] = last[and.Length..];
        }
        else
        {
            var inner = InnerAnd().Matches(last);
            if (inner.Count != 1) return null;
            items[^1] = last[..inner[0].Index];
            items.Add(last[(inner[0].Index + inner[0].Length)..]);
        }
        if (items.Count < 3) return null;
        foreach (var item in items)
        {
            var words = item.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length is 0 or > MostWordsInAnItem || NotItems.Contains(SpokenToken.Fold(words[0]))) return null;
        }
        return items;
    }

    [GeneratedRegex(@"\b(the following(?: (?:\w+ )?(?:things|items|steps|tasks|topics|points|changes|features|ingredients|groceries|supplies|questions|people|files|reasons|options|bullets|bullet points))|the following(?=[:,.])|as follows(?=[:,.]))(: |, |\. | )", RegexOptions.IgnoreCase)]
    private static partial Regex Cue();

    [GeneratedRegex(@"\w[^.?!]*$")]
    private static partial Regex WordBeforeCue();

    [GeneratedRegex(@"[.?!](?=\s|$)")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@", ")]
    private static partial Regex CommaSpace();

    [GeneratedRegex(@"^(?:and|or) ", RegexOptions.IgnoreCase)]
    private static partial Regex LeadingAnd();

    [GeneratedRegex(@" (?:and|or) ", RegexOptions.IgnoreCase)]
    private static partial Regex InnerAnd();
}
