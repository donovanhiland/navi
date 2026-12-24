using System.Text.Json;
using System.Text.Json.Serialization;

namespace Navi.Core;

public enum VocabularySource
{
    Added,
    Learned,
}

public sealed record VocabularyTerm(Guid Id, string Text, IReadOnlyList<string> SoundsLike, VocabularySource Source, int Sightings, DateTimeOffset LastSeenAt)
{
    public string Key => Vocabulary.KeyOf(Text);
}

public sealed record Vocabulary(IReadOnlyList<VocabularyTerm> Terms, IReadOnlyList<string> Forgotten, int LearnedRules)
{
    public const int LearnedLimit = 200;
    public const int ForgottenLimit = 500;
    public const int MaxTermLength = 64;
    public const int MinTermLength = 3;

    public static Vocabulary Empty { get; } = new([], [], WordLearner.RulesVersion);

    public IEnumerable<VocabularyTerm> Added => Terms.Where(t => t.Source == VocabularySource.Added);

    public IEnumerable<VocabularyTerm> Learned => Ranked(Terms.Where(t => t.Source == VocabularySource.Learned), newestFirst: false);

    public static string KeyOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Trim().ToLowerInvariant();
    }

    public static string? Cleaned(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var words = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (words.Length < MinTermLength) return null;
        return words.Length <= MaxTermLength ? words : words[..MaxTermLength];
    }

    public Vocabulary Adding(string text, DateTimeOffset now)
    {
        if (Cleaned(text) is not { } word) return this;
        var key = KeyOf(word);
        var existing = Terms.FirstOrDefault(t => t.Key == key);
        if (existing is { Source: VocabularySource.Added } && existing.Text == word) return this;
        var term = new VocabularyTerm(existing?.Id ?? Guid.NewGuid(), word, existing?.SoundsLike ?? [], VocabularySource.Added, existing?.Sightings ?? 0, now);
        return this with { Terms = [.. Terms.Where(t => t.Key != key), term], Forgotten = [.. Forgotten.Where(f => f != key)] };
    }

    public Vocabulary Removing(Guid id)
    {
        if (Terms.FirstOrDefault(t => t.Id == id) is not { } term) return this;
        var wouldComeBack = term.Source == VocabularySource.Learned || term.Sightings > 0;
        return this with
        {
            Terms = [.. Terms.Where(t => t.Id != id)],
            Forgotten = wouldComeBack ? [.. Forgotten.Append(term.Key).TakeLast(ForgottenLimit)] : Forgotten,
        };
    }

    public Vocabulary Learning(IEnumerable<WordSighting> sightings, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(sightings);
        var terms = Terms.ToList();
        var places = new Dictionary<string, int>();
        for (var i = 0; i < terms.Count; i++) places.TryAdd(terms[i].Key, i);
        var blocked = Forgotten.ToHashSet();
        foreach (var (text, count) in sightings)
        {
            var key = KeyOf(text);
            if (blocked.Contains(key) || Cleaned(text) is null) continue;
            if (places.TryGetValue(key, out var at))
            {
                terms[at] = terms[at] with { Sightings = Math.Max(terms[at].Sightings, count), LastSeenAt = now };
            }
            else
            {
                places[key] = terms.Count;
                terms.Add(new VocabularyTerm(Guid.NewGuid(), text, [], VocabularySource.Learned, count, now));
            }
        }
        var kept = Ranked(terms.Where(t => t.Source == VocabularySource.Learned), newestFirst: true).Take(LearnedLimit).Select(t => t.Id).ToHashSet();
        return this with { Terms = [.. terms.Where(t => t.Source == VocabularySource.Added), .. terms.Where(t => kept.Contains(t.Id))] };
    }

    public Vocabulary DroppingLearned(IReadOnlySet<string> junk, int rules)
    {
        ArgumentNullException.ThrowIfNull(junk);
        return this with { Terms = [.. Terms.Where(t => t.Source == VocabularySource.Added || !junk.Contains(t.Key))], LearnedRules = rules };
    }

    private static IEnumerable<VocabularyTerm> Ranked(IEnumerable<VocabularyTerm> terms, bool newestFirst) =>
        terms.OrderByDescending(t => newestFirst ? t.LastSeenAt : default)
            .ThenByDescending(t => t.Sightings)
            .ThenByDescending(t => t.LastSeenAt)
            .ThenBy(t => t.Text, StringComparer.Ordinal);
}

public static class VocabularyJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        NewLine = "\n",
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Encode(Vocabulary vocabulary)
    {
        ArgumentNullException.ThrowIfNull(vocabulary);
        var terms = vocabulary.Terms.Select(t => new TermRecord(
            HistoryJson.IdString(t.Id), HistoryJson.ToAppleSeconds(t.LastSeenAt), t.Sightings, t.SoundsLike, t.Source == VocabularySource.Added ? "added" : "learned", t.Text));
        return JsonSerializer.Serialize(new FileRecord(vocabulary.Forgotten, vocabulary.LearnedRules, [.. terms]), Options);
    }

    public static Vocabulary Decode(string json)
    {
        var file = JsonSerializer.Deserialize<FileRecord>(json, Options) ?? throw new JsonException("vocabulary.json holds no list.");
        return new Vocabulary([.. (file.Terms ?? []).Select(ToTerm)], file.Forgotten ?? [], file.LearnedRules ?? 0);
    }

    private static VocabularyTerm ToTerm(TermRecord record) => new(
        Guid.TryParse(record.Id, out var id) ? id : Guid.NewGuid(),
        record.Text ?? throw new JsonException("A vocabulary word has no text."),
        record.SoundsLike ?? [],
        record.Source switch
        {
            null or "added" => VocabularySource.Added,
            "learned" => VocabularySource.Learned,
            _ => throw new JsonException($"Unknown vocabulary source \"{record.Source}\"."),
        },
        record.Sightings ?? 0,
        record.LastSeenAt is { } seen && seen > HistoryJson.ToAppleSeconds(DateTimeOffset.MinValue) ? HistoryJson.FromAppleSeconds(seen) : DateTimeOffset.MinValue);

    private sealed record FileRecord(IReadOnlyList<string>? Forgotten, int? LearnedRules, IReadOnlyList<TermRecord>? Terms);

    private sealed record TermRecord(string? Id, double? LastSeenAt, int? Sightings, IReadOnlyList<string>? SoundsLike, string? Source, string? Text);
}
