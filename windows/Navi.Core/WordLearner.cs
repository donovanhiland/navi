using System.Buffers;

namespace Navi.Core;

public readonly record struct WordSighting(string Text, int Count);

public enum WordKind
{
    Unknown,
    Name,
    Word,
}

public interface IWordList
{
    WordKind Look(string word);

    bool LooksLikeTypo(string word);

    void Warm()
    {
    }
}

public static class WordLearner
{
    public const int RulesVersion = 2;
    private const int MaximumAcronymLength = 6;
    private const int MinimumSightings = 2;
    private const int MinimumLength = 4;
    private const int MaximumLength = 24;
    private const int MaximumTextLength = 20_000;
    private const string SentenceEnders = ".!?";

    private static readonly string[] CodeMarkers = ["{", "}", "</", "();", "==", "=>", "->", "#include", "import "];
    private static readonly SearchValues<char> ChunkMarkers = SearchValues.Create("@/\\_=<>|`$#~*+");
    private static readonly char[] EdgePunctuation = [.. ".,;:!?\"'()[]“”‘’«»…"];
    private static readonly char[] ClosingMarks = [.. "\"')]”’"];
    private static readonly HashSet<string> CodePrefixes = ["as", "at", "by", "do", "go", "id", "if", "in", "is", "my", "no", "of", "on", "or", "to", "up"];

    public static IReadOnlyList<WordSighting> Sightings(IEnumerable<string> texts, IWordList dictionary, CancellationToken cancel = default) =>
        [.. RepeatedWords(texts, cancel).Where(s => !cancel.IsCancellationRequested && IsWorthLearning(s.Text, dictionary))];

    public static bool IsWorthLearning(string word, IWordList dictionary)
    {
        ArgumentNullException.ThrowIfNull(word);
        ArgumentNullException.ThrowIfNull(dictionary);
        if (WordIn(word) != word || !IsCandidate(word, atSentenceStart: false)) return false;
        if (dictionary.Look(word) != WordKind.Unknown) return false;
        if (word.Contains('-', StringComparison.Ordinal) && word.Split('-').All(part => dictionary.Look(part) != WordKind.Unknown)) return false;
        return HasSpecialSpelling(word) || !dictionary.LooksLikeTypo(word);
    }

    public static bool HasSpecialSpelling(string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        return word.Skip(1).Any(char.IsUpper);
    }

    public static bool IsOneEditAway(string left, string right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        if (right.AsSpan().IndexOfAny(' ', '-') >= 0) return false;
        var first = LettersOnly(left);
        var second = LettersOnly(right);
        if (Math.Abs(first.Length - second.Length) > 1) return false;
        var start = first.AsSpan().CommonPrefixLength(second);
        var a = first.AsSpan(start);
        var b = second.AsSpan(start);
        if (a.Length == b.Length && a.Length >= 2 && a[0] == b[1] && a[1] == b[0] && a[2..].SequenceEqual(b[2..])) return true;
        var skipA = a.Length >= b.Length ? Math.Min(1, a.Length) : 0;
        var skipB = b.Length >= a.Length ? Math.Min(1, b.Length) : 0;
        return a[skipA..].SequenceEqual(b[skipB..]);
    }

    internal static IReadOnlyList<WordSighting> RepeatedWords(IEnumerable<string> texts, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(texts);
        var counts = new Dictionary<string, int>();
        var lowercase = new Dictionary<string, int>();
        var spellings = new Dictionary<string, Dictionary<string, int>>();
        foreach (var text in texts.Where(t => !LooksLikeCode(t)))
        {
            if (cancel.IsCancellationRequested) return [];
            var (candidates, plain) = Scan(text);
            foreach (var word in plain) lowercase[word] = lowercase.GetValueOrDefault(word) + 1;
            foreach (var word in candidates)
            {
                var key = word.ToLowerInvariant();
                counts[key] = counts.GetValueOrDefault(key) + 1;
                if (!spellings.TryGetValue(key, out var seen)) spellings[key] = seen = [];
                seen[word] = seen.GetValueOrDefault(word) + 1;
            }
        }
        return [.. counts
            .Where(c => c.Value >= MinimumSightings)
            .Select(c => (c.Key, Sighting: new WordSighting(spellings[c.Key].OrderByDescending(s => s.Value).ThenBy(s => s.Key, StringComparer.Ordinal).First().Key, c.Value)))
            .Where(s => HasSpecialSpelling(s.Sighting.Text) || lowercase.GetValueOrDefault(s.Key) <= s.Sighting.Count)
            .Select(s => s.Sighting)
            .OrderByDescending(s => s.Count)
            .ThenBy(s => s.Text, StringComparer.Ordinal)];
    }

    internal static (HashSet<string> Candidates, HashSet<string> Lowercase) Scan(string text)
    {
        var candidates = new HashSet<string>();
        var lowercase = new HashSet<string>();
        if (text.Length > MaximumTextLength)
        {
            var end = MaximumTextLength;
            while (end > 0 && !char.IsWhiteSpace(text[end])) end--;
            text = text[..end];
        }
        foreach (var line in text.Split(['\n', '\r', '\u2028', '\u2029', '\u0085', '\v', '\f'], StringSplitOptions.RemoveEmptyEntries))
        {
            var atSentenceStart = true;
            foreach (var chunk in line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                if (WordIn(chunk) is { } word)
                {
                    if (IsCandidate(word, atSentenceStart)) candidates.Add(word);
                    else if (!word.Any(char.IsUpper)) lowercase.Add(word);
                }
                atSentenceStart = EndsSentence(chunk) || (atSentenceStart && !chunk.Any(char.IsLetter));
            }
        }
        return (candidates, lowercase);
    }

    private static bool LooksLikeCode(string text) => CodeMarkers.Any(m => text.Contains(m, StringComparison.Ordinal));

    private static bool EndsSentence(string chunk)
    {
        var trimmed = chunk.AsSpan().TrimEnd(ClosingMarks);
        return trimmed.Length > 0 && SentenceEnders.Contains(trimmed[^1], StringComparison.Ordinal);
    }

    private static string? WordIn(string chunk)
    {
        if (chunk.AsSpan().IndexOfAny(ChunkMarkers) >= 0) return null;
        var word = chunk.Trim(EdgePunctuation);
        if (word.EndsWith("'s", StringComparison.Ordinal) || word.EndsWith("’s", StringComparison.Ordinal)) word = word[..^2];
        if (word.Length is < MinimumLength or > MaximumLength) return null;
        if (!char.IsLetter(word[0]) || !word.All(c => char.IsLetter(c) || c == '-')) return null;
        if (word[^1] == '-' || word.Contains("--", StringComparison.Ordinal) || word.Count(char.IsLetter) < 3) return null;
        return word;
    }

    private static bool IsCandidate(string word, bool atSentenceStart)
    {
        var letters = word.Where(char.IsLetter).ToArray();
        if (letters.Length == 0) return false;
        var uppercase = letters.Count(char.IsUpper);
        if (uppercase == letters.Length) return letters.Length is >= MinimumLength and <= MaximumAcronymLength;
        var humps = 0;
        for (var i = 1; i < letters.Length; i++) if (char.IsLower(letters[i - 1]) && char.IsUpper(letters[i])) humps++;
        if (char.IsLower(letters[0]))
        {
            if (humps != 1) return false;
            var prefix = letters.TakeWhile(char.IsLower).Count();
            if (letters.Skip(prefix).All(char.IsUpper)) return true;
            return prefix <= 2 && !CodePrefixes.Contains(new string(letters, 0, prefix));
        }
        if (humps == 1) return true;
        return humps == 0 && !atSentenceStart && uppercase == 1;
    }

    private static string LettersOnly(string text) => new([.. text.ToLowerInvariant().Where(char.IsLetter)]);
}
