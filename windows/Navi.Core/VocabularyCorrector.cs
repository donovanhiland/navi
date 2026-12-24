using System.Buffers;
using System.Text;

namespace Navi.Core;

public readonly record struct VocabularySwap(string Heard, string Typed);

public sealed class VocabularyCorrector
{
    private const int LongestSpan = 4;
    private const int ShortestGuess = 5;
    private const double MinimumSimilarity = 0.5;

    private static readonly SearchValues<char> PauseMarks = SearchValues.Create(".,!?;:…—–\"”»)]}");
    private static readonly SearchValues<char> SymbolsBefore = SearchValues.Create("@#/\\_.$~");
    private static readonly SearchValues<char> SymbolsAfter = SearchValues.Create("@#/\\_=+$%");

    private static readonly HashSet<string> SmallWords =
    [
        "a", "all", "am", "an", "and", "any", "are", "as", "at", "be", "but", "by", "can", "did", "do", "for", "from", "get", "go", "had", "has",
        "have", "he", "her", "him", "his", "how", "i", "if", "in", "is", "it", "its", "just", "let", "me", "my", "no", "not", "now", "of", "off",
        "on", "one", "or", "our", "out", "own", "she", "so", "some", "than", "that", "the", "them", "then", "they", "this", "to", "too", "up",
        "us", "was", "we", "were", "what", "when", "who", "will", "with", "you", "your",
    ];

    private readonly Dictionary<string, Entry> byLetters = [];
    private readonly Dictionary<string, Entry> byAlias = [];
    private readonly List<Entry> guessable = [];
    private readonly IWordList dictionary;

    public VocabularyCorrector(Vocabulary vocabulary, IWordList dictionary)
    {
        ArgumentNullException.ThrowIfNull(vocabulary);
        this.dictionary = dictionary ?? throw new ArgumentNullException(nameof(dictionary));
        foreach (var term in vocabulary.Added.Concat(vocabulary.Learned))
        {
            var letters = Letters(term.Text);
            if (letters.Length < Vocabulary.MinTermLength) continue;
            var entry = new Entry(term.Text, letters, SoundKey.Of(letters), term.Source == VocabularySource.Learned, term.Text.Contains(' ', StringComparison.Ordinal));
            if (!byLetters.TryAdd(letters, entry)) continue;
            foreach (var alias in term.SoundsLike.Select(Letters).Where(a => a.Length >= Vocabulary.MinTermLength)) byAlias.TryAdd(alias, entry);
            if (!entry.IsPhrase && letters.Length >= ShortestGuess && letters.All(char.IsLetter)) guessable.Add(entry);
        }
    }

    public string Correct(string text) => Correct(text, out _);

    public string Correct(string text, out IReadOnlyList<VocabularySwap> swaps)
    {
        ArgumentNullException.ThrowIfNull(text);
        swaps = [];
        if (byLetters.Count == 0 || text.Length == 0) return text;
        var words = Split(text);
        List<VocabularySwap>? made = null;
        var result = new StringBuilder(text.Length + 16);
        var copied = 0;
        for (var i = 0; i < words.Count;)
        {
            if (Find(words, i) is not { } found)
            {
                i++;
                continue;
            }
            var start = words[i].Start;
            var end = words[i + found.Count - 1].End;
            var heard = text[start..end];
            if (heard != found.Typed)
            {
                result.Append(text, copied, start - copied).Append(found.Typed);
                copied = end;
                (made ??= []).Add(new VocabularySwap(heard, found.Typed));
            }
            i += found.Count;
        }
        if (made is null) return text;
        swaps = made;
        return result.Append(text, copied, text.Length - copied).ToString();
    }

    private Found? Find(List<Word> words, int at)
    {
        for (var count = Math.Min(LongestSpan, words.Count - at); count >= 1; count--)
        {
            if (Span(words, at, count) is { } span && Respell(span) is { } typed) return new Found(count, typed);
        }
        for (var count = 1; count <= 2; count++)
        {
            if (Span(words, at, count) is { } span && Guess(span) is { } typed) return new Found(count, typed);
        }
        return null;
    }

    private string? Respell(Heard heard)
    {
        var last = heard.Words[^1];
        if (byLetters.TryGetValue(heard.FullLetters, out var whole) && whole.Text.AsSpan().IndexOfAny('\'', '’') >= 0) return whole.Text;
        if (heard.HasContraction) return null;
        if (byAlias.TryGetValue(heard.Letters, out var alias)) return alias.Text + last.Possessive;
        var plural = false;
        if (!byLetters.TryGetValue(heard.Letters, out var term))
        {
            plural = last.Possessive.Length == 0 && heard.Letters.EndsWith('s') && byLetters.TryGetValue(heard.Letters[..^1], out term) && TakesPlural(term.Letters);
            if (!plural) return null;
        }
        var typed = term!.Text + (plural ? "s" : last.Possessive);
        if (string.Join(' ', heard.Words.Select(w => w.Core + w.Possessive)) == typed) return typed;
        if (heard.Words.Count == 1 && string.Equals(last.Core, term.Text, StringComparison.OrdinalIgnoreCase) && !term.Text.Any(char.IsUpper)) return null;
        if (heard.Words.Any(w => !IsWord(w))) return typed;
        if (heard.Words.Count == 1 || term.IsPhrase || plural) return null;
        var small = heard.Words.Count(w => SmallWords.Contains(w.Letters));
        if (small == heard.Words.Count || (term.IsLearned && small > 0)) return null;
        if (WordLearner.HasSpecialSpelling(term.Text)) return term.IsLearned ? null : typed;
        return dictionary.Look(term.Text) == WordKind.Unknown ? typed : null;
    }

    private string? Guess(Heard heard)
    {
        if (heard.HasContraction || heard.Letters.Length < ShortestGuess || !heard.Letters.All(char.IsLetter)) return null;
        if (heard.Words.Any(w => WordLearner.HasSpecialSpelling(w.Core) || byLetters.ContainsKey(w.Letters))) return null;
        if (heard.Words.Count > 1 && heard.Words.Any(w => SmallWords.Contains(w.Letters))) return null;
        var last = heard.Words[^1];
        var match = BestSound(heard.Letters, exactly: heard.Words.Count > 1);
        var suffix = last.Possessive;
        if (match is null && last.Possessive.Length == 0 && heard.Letters.EndsWith('s'))
        {
            match = BestSound(heard.Letters[..^1], exactly: heard.Words.Count > 1);
            if (match is null || !TakesPlural(match.Letters)) return null;
            suffix = "s";
        }
        if (match is null) return null;
        return heard.Words.Any(w => Kind(w) == WordKind.Unknown) ? match.Text + suffix : null;
    }

    private Entry? BestSound(string heard, bool exactly)
    {
        Entry? close = null;
        Entry? same = null;
        var closeCount = 0;
        var sameCount = 0;
        var sound = SoundKey.Of(heard);
        foreach (var term in guessable)
        {
            if (term.Sound != sound && (exactly || !SoundKey.IsClose(sound, term.Sound, term.Letters.Length))) continue;
            if (Similarity(heard, term.Letters) < MinimumSimilarity) continue;
            closeCount++;
            close = term;
            if (term.Sound != sound) continue;
            sameCount++;
            same = term;
        }
        return sameCount == 1 ? same : sameCount == 0 && closeCount == 1 ? close : null;
    }

    private bool IsWord(Word word) => word.Letters.Any(char.IsDigit) || Kind(word) == WordKind.Word;

    private WordKind Kind(Word word)
    {
        if (!word.Core.Contains('-', StringComparison.Ordinal)) return dictionary.Look(word.Core);
        return word.Core.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(dictionary.Look).Min();
    }

    private static bool TakesPlural(string letters) => !letters.EndsWith('s') && !letters.EndsWith('x') && !letters.EndsWith('z') && !letters.EndsWith("ch", StringComparison.Ordinal) && !letters.EndsWith("sh", StringComparison.Ordinal);

    private static Heard? Span(List<Word> words, int at, int count)
    {
        if (at + count > words.Count) return null;
        for (var i = at; i < at + count; i++)
        {
            if (!words[i].IsPlain) return null;
            if (i < at + count - 1 && words[i].StopsAfter) return null;
            if (i > at && words[i].StopsBefore) return null;
        }
        return new Heard(words.GetRange(at, count));
    }

    private static List<Word> Split(string text)
    {
        var words = new List<Word>();
        var at = 0;
        while (at < text.Length)
        {
            while (at < text.Length && char.IsWhiteSpace(text[at])) at++;
            var start = at;
            while (at < text.Length && !char.IsWhiteSpace(text[at])) at++;
            if (at > start) words.Add(Word.From(text, start, at));
        }
        return words;
    }

    private static string Letters(string text) => new([.. text.ToLowerInvariant().Where(char.IsLetterOrDigit)]);

    private static double Similarity(string a, string b)
    {
        var row = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) row[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            var corner = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var above = row[j];
                row[j] = Math.Min(Math.Min(above, row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1));
                corner = above;
            }
        }
        return 1 - ((double)row[^1] / Math.Max(a.Length, b.Length));
    }

    private sealed record Entry(string Text, string Letters, string Sound, bool IsLearned, bool IsPhrase);

    private sealed record Found(int Count, string Typed);

    private sealed record Heard(List<Word> Words)
    {
        public string Letters { get; } = string.Concat(Words.Select(w => w.Letters));

        public string FullLetters => string.Concat(Words.SkipLast(1).Select(w => w.Letters)) + Words[^1].Letters + (Words[^1].Possessive.Length > 0 ? "s" : "");

        public bool HasContraction => Words.Any(w => w.Core.AsSpan().IndexOfAny('\'', '’') >= 0) || Words.SkipLast(1).Any(w => w.Possessive.Length > 0);
    }

    private sealed record Word(int Start, int End, string Core, string Possessive, string Letters, bool IsPlain, bool StopsBefore, bool StopsAfter)
    {
        public static Word From(string text, int start, int end)
        {
            var first = start;
            var last = end;
            while (first < last && !char.IsLetterOrDigit(text[first])) first++;
            while (last > first && !char.IsLetterOrDigit(text[last - 1])) last--;
            var before = text.AsSpan(start, first - start);
            var after = text.AsSpan(last, end - last);
            var core = text[first..last];
            var possessive = core.EndsWith("'s", StringComparison.OrdinalIgnoreCase) || core.EndsWith("’s", StringComparison.OrdinalIgnoreCase) ? core[^2..] : "";
            core = core[..^possessive.Length];
            var isPlain = core.Length > 0
                && core.All(c => char.IsLetterOrDigit(c) || c is '-' or '\'' or '’')
                && before.IndexOfAny(SymbolsBefore) < 0
                && after.IndexOfAny(SymbolsAfter) < 0;
            return new Word(first, last, core, possessive, VocabularyCorrector.Letters(core), isPlain, before.Length > 0, after.IndexOfAny(PauseMarks) >= 0);
        }
    }
}
