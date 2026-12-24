namespace Navi.Core;

internal static class SpokenDomains
{
    private const int EmailCueReach = 6;

    private static readonly HashSet<string> Suffixes =
    [
        "com", "org", "net", "io", "dev", "app", "ai", "co", "uk", "us", "ca", "edu", "gov", "me", "info", "biz",
        "txt", "md", "json", "swift", "js", "ts", "tsx", "jsx", "py", "rb", "rs", "kt", "java",
        "cpp", "html", "css", "scss", "yml", "yaml", "toml", "plist", "xml", "csv", "sql", "sh", "zsh", "php",
        "png", "jpg", "jpeg", "gif", "svg", "pdf", "mp4", "mov", "mp3", "wav", "zip", "env", "lock", "log",
    ];

    private static readonly HashSet<string> EmailSuffixes = ["com", "org", "net", "io", "dev", "app", "ai", "co", "edu", "gov", "me", "info", "us", "uk", "ca"];
    private static readonly HashSet<string> EmailCues = ["email", "e-mail", "mail", "address", "emails", "addresses"];
    private static readonly HashSet<string> NotNames =
    [
        "the", "a", "an", "this", "that", "these", "those", "my", "your", "our", "their", "his", "her", "its",
        "in", "on", "of", "to", "at", "by", "for", "from", "with", "and", "or", "but", "polka", "red", "blue",
        "black", "white", "green", "little", "small", "big", "tiny", "one", "each", "every", "same", "next",
        "me", "us", "you", "him", "them", "it", "team", "everyone", "everybody", "someone", "people", "logs",
        "server", "site", "website", "page", "office", "home", "work",
    ];

    public static string Join(string text) => Emails(Dots(text));

    private static string Dots(string text)
    {
        if (!text.Contains("dot", StringComparison.OrdinalIgnoreCase)) return text;
        var words = TextWord.Split(text);
        var edits = new List<TextEdit>();
        var index = 1;
        while (index + 1 < words.Count)
        {
            if (SpokenSymbols.Bare(words[index].Text) != "dot" || Trailing(words[index]).Length > 0 || Trailing(words[index - 1]).Length > 0
                || !IsLabel(words[index - 1].Text) || NotNames.Contains(SpokenSymbols.Bare(words[index - 1].Text))
                || !Suffixes.Contains(SpokenSymbols.Bare(words[index + 1].Text)) || !Core(words[index + 1]).All(IsLabelCharacter))
            {
                index++;
                continue;
            }
            var joined = words[index - 1].Text + "." + Lower(Core(words[index + 1]));
            var last = index + 1;
            while (last + 2 < words.Count && Trailing(words[last]).Length == 0 && SpokenSymbols.Bare(words[last + 1].Text) == "dot"
                && Trailing(words[last + 1]).Length == 0 && Suffixes.Contains(SpokenSymbols.Bare(words[last + 2].Text)))
            {
                joined += "." + Lower(Core(words[last + 2]));
                last += 2;
            }
            joined += Trailing(words[last]);
            edits.Add(new TextEdit(words[index - 1].Start, words[last].End, joined));
            index = last + 2;
        }
        return TextEdit.Apply(edits, text);
    }

    private static string Emails(string text)
    {
        var words = TextWord.Split(text);
        var edits = new List<TextEdit>();
        var cue = -1;
        var editedThrough = -1;
        for (var index = 0; index < words.Count; index++)
        {
            var word = words[index];
            if (EmailCues.Contains(SpokenSymbols.Bare(word.Text))) cue = index;
            if (word.Text[^1] is '.' or '!' or '?' && !IsDomain(Core(word))) cue = -1;
            if (cue < 0 || index - cue > EmailCueReach || Lower(word.Text) != "at" || index < 1 || index - 1 <= editedThrough
                || index + 1 >= words.Count || !IsLocalPart(words[index - 1].Text) || NotNames.Contains(SpokenSymbols.Bare(words[index - 1].Text))) continue;
            var next = words[index + 1];
            if (!IsDomain(Core(next)) || !EmailSuffixes.Contains(Lower(Core(next).Split('.')[^1]))) continue;
            edits.Add(new TextEdit(words[index - 1].Start, next.End, Lower(words[index - 1].Text + "@" + Core(next)) + Trailing(next)));
            editedThrough = index + 1;
        }
        return TextEdit.Apply(edits, text);
    }

    private static string Trailing(TextWord word) => word.Text[Core(word).Length..];

    private static string Core(TextWord word)
    {
        var end = word.Text.Length;
        while (end > 0 && !char.IsLetterOrDigit(word.Text[end - 1])) end--;
        return word.Text[..end];
    }

    private static bool IsLabelCharacter(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';

    private static bool IsLabel(string text) => text.Length > 0 && text[^1] != '.' && text.All(c => IsLabelCharacter(c) || c == '.');

    private static bool IsLocalPart(string text) =>
        text.Length > 0 && char.IsAsciiLetterOrDigit(text[0]) && char.IsAsciiLetterOrDigit(text[^1])
        && text.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '+');

    private static bool IsDomain(string text)
    {
        var labels = text.Split('.');
        return labels.Length >= 2 && labels[^1].Length >= 2 && labels[^1].All(char.IsLetter) && labels.All(l => l.Length > 0 && l.All(IsLabelCharacter));
    }

#pragma warning disable CA1308
    private static string Lower(string text) => text.ToLowerInvariant();
#pragma warning restore CA1308
}

internal readonly record struct TextWord(string Text, int Start, int End)
{
    public static List<TextWord> Split(string text)
    {
        var words = new List<TextWord>();
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && !char.IsWhiteSpace(text[i]))
            {
                if (start < 0) start = i;
                continue;
            }
            if (start >= 0) words.Add(new TextWord(text[start..i], start, i));
            start = -1;
        }
        return words;
    }
}

internal readonly record struct TextEdit(int Start, int End, string Replacement)
{
    public static string Apply(List<TextEdit> edits, string text)
    {
        if (edits.Count == 0) return text;
        var result = new System.Text.StringBuilder();
        var cursor = 0;
        foreach (var edit in edits)
        {
            if (edit.Start < cursor) continue;
            result.Append(text, cursor, edit.Start - cursor).Append(edit.Replacement);
            cursor = edit.End;
        }
        return result.Append(text, cursor, text.Length - cursor).ToString();
    }
}
