using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Navi.Core;

public sealed partial class VocabularyStore
{
    private readonly Lock gate = new();
    private readonly ILogger logger;
    private VocabularyCorrector? corrector;
    private volatile Vocabulary current;

    public VocabularyStore(string directory, IWordList dictionary, ILogger<VocabularyStore>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Words = dictionary ?? throw new ArgumentNullException(nameof(dictionary));
        Path = System.IO.Path.Combine(directory, "vocabulary.json");
        this.logger = logger ?? NullLogger<VocabularyStore>.Instance;
        current = Load();
    }

    public event EventHandler? Changed;

    public string Path { get; }

    public IWordList Words { get; }

    public Vocabulary Current => current;

    public IReadOnlyList<string> ProtectedTerms => [.. current.Terms.Select(t => t.Text)];

    public bool Add(string text) => Update(v => v.Adding(text, DateTimeOffset.UtcNow));

    public bool Remove(Guid id) => Update(v => v.Removing(id));

    public void Learn(IEnumerable<string> texts, CancellationToken cancel = default)
    {
        var sightings = WordLearner.Sightings(texts, Words, cancel);
        if (cancel.IsCancellationRequested || sightings.Count == 0) return;
        Update(v => v.Learning(sightings, DateTimeOffset.UtcNow));
    }

    public void DropJunk()
    {
        if (current.LearnedRules >= WordLearner.RulesVersion) return;
        var junk = current.Learned.Where(t => !WordLearner.IsWorthLearning(t.Text, Words)).Select(t => t.Key).ToHashSet();
        Update(v => v.DroppingLearned(junk, WordLearner.RulesVersion));
    }

    public string Correct(string text) => Correct(text, out _);

    public string Correct(string text, out IReadOnlyList<VocabularySwap> swaps)
    {
        VocabularyCorrector ready;
        lock (gate) ready = corrector ??= new VocabularyCorrector(current, Words);
        return ready.Correct(text, out swaps);
    }

    private bool Update(Func<Vocabulary, Vocabulary> change)
    {
        lock (gate)
        {
            var next = change(current);
            if (ReferenceEquals(next, current)) return false;
            current = next;
            corrector = null;
            Save(next);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private Vocabulary Load()
    {
        if (!File.Exists(Path)) return Vocabulary.Empty;
        try
        {
            return VocabularyJson.Decode(File.ReadAllText(Path));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            LogLoadFailed(logger, Path, error);
            KeepUnreadable();
            return Vocabulary.Empty;
        }
    }

    private void KeepUnreadable()
    {
        try
        {
            File.Copy(Path, System.IO.Path.ChangeExtension(Path, "unreadable.json"), overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            LogSaveFailed(logger, Path, error);
        }
    }

    private void Save(Vocabulary next)
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            var temp = Path + ".tmp";
            File.WriteAllText(temp, VocabularyJson.Encode(next), new UTF8Encoding(false));
            File.Move(temp, Path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            LogSaveFailed(logger, Path, error);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not read the vocabulary {Path}")]
    private static partial void LogLoadFailed(ILogger logger, string path, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not save the vocabulary {Path}")]
    private static partial void LogSaveFailed(ILogger logger, string path, Exception error);
}
