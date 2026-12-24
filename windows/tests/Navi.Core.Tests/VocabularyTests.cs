using Navi.Core;

namespace Navi.Core.Tests;

public sealed class VocabularyTests : IDisposable
{
    private static readonly DateTimeOffset Day = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
    private static readonly WordList Words = new(["quillmark", "northbeam", "supabase", "superbase"]);
    private readonly string folder = Directory.CreateTempSubdirectory("navi-vocabulary").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void AddingTrimsAndKeepsOneOfEach()
    {
        var list = Vocabulary.Empty.Adding("  Navi   Dev ", Day).Adding("navi dev", Day).Adding("ab", Day);
        Assert.Equal(["navi dev"], list.Terms.Select(t => t.Text));
        Assert.Same(list, list.Adding("navi dev", Day));
        Assert.Equal(Vocabulary.MaxTermLength, Vocabulary.Empty.Adding(new string('x', 100), Day).Terms[0].Text.Length);
    }

    [Fact]
    public void ARemovedLearnedWordIsNeverLearnedAgainUntilItIsAdded()
    {
        var list = Vocabulary.Empty.Learning([new("Quillmark", 2)], Day);
        var removed = list.Removing(list.Terms[0].Id);
        Assert.Empty(removed.Learning([new("quillmark", 9)], Day).Terms);
        var back = removed.Adding("Quillmark", Day);
        Assert.Equal(["Quillmark"], back.Added.Select(t => t.Text));
        Assert.Empty(back.Forgotten);
    }

    [Fact]
    public void AnAddedWordThatIsAlsoInTheHistoryStaysRemoved()
    {
        var seen = Vocabulary.Empty.Adding("Quillmark", Day).Learning([new("Quillmark", 3)], Day);
        Assert.Equal(VocabularySource.Added, seen.Terms[0].Source);
        Assert.Empty(seen.Removing(seen.Terms[0].Id).Learning([new("Quillmark", 3)], Day).Terms);
        var unseen = Vocabulary.Empty.Adding("Quillmark", Day);
        Assert.Empty(unseen.Removing(unseen.Terms[0].Id).Forgotten);
    }

    [Fact]
    public void LearnedWordsAreCappedOldestFirst()
    {
        var list = Vocabulary.Empty.Adding("Northbeam", Day);
        for (var i = 0; i < Vocabulary.LearnedLimit + 10; i++) list = list.Learning([new($"Term{i:0000}", 2)], Day.AddSeconds(i));
        Assert.Equal(Vocabulary.LearnedLimit, list.Learned.Count());
        Assert.DoesNotContain(list.Learned, t => t.Text == "Term0009");
        Assert.Contains(list.Learned, t => t.Text == "Term0010");
        Assert.Single(list.Added);
    }

    [Theory]
    [InlineData("um we moved three apps to superbase at level three.", "We moved 3 apps to Supabase at level three.")]
    [InlineData("first, call quillmark. second, email level three.", "1. Call Quillmark\n2. Email level three")]
    [InlineData("is superbase down question mark", "Is Supabase down?")]
    public void ListWordsAreFixedFirstAndThenLeftAloneByFormatting(string heard, string typed)
    {
        var store = new VocabularyStore(folder, Words);
        foreach (var word in new[] { "Supabase", "Quillmark", "Level Three" }) store.Add(word);
        var spelled = DictationText.Clean(store.Correct(heard, out _));
        Assert.Equal(typed, DictationFormatter.Format(spelled, new DictationFormatting { ProtectedTerms = store.ProtectedTerms }), ignoreCase: false);
    }

    [Fact]
    public void ReadsTheListTheMacWrites()
    {
        var list = VocabularyJson.Decode(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "shared-fixtures", "dictation", "vocabulary-list.json")));
        Assert.Equal(["Navi Dev", "Cloudflare"], list.Terms.Select(t => t.Text));
        Assert.Equal([VocabularySource.Added, VocabularySource.Learned], list.Terms.Select(t => t.Source));
        Assert.Equal(["navy"], list.Terms[0].SoundsLike);
        Assert.Equal(784_000_000.25, HistoryJson.ToAppleSeconds(list.Terms[0].LastSeenAt));
        Assert.Equal(4, list.Terms[1].Sightings);
        Assert.Equal(["quillmark"], list.Forgotten);
        Assert.Equal(1, list.LearnedRules);
        Assert.Equal(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "shared-fixtures", "dictation", "vocabulary-list-windows.json")).TrimEnd('\n'), VocabularyJson.Encode(list));
    }

    [Fact]
    public void OldFilesWithoutNewFieldsStillLoad()
    {
        var list = VocabularyJson.Decode("""{"terms":[{"text":"Navi"},{"text":"Far","lastSeenAt":-63114076800}]}""");
        Assert.Equal(VocabularySource.Added, list.Terms[0].Source);
        Assert.Equal(0, list.LearnedRules);
        Assert.Equal(list.Terms[0].LastSeenAt, VocabularyJson.Decode(VocabularyJson.Encode(list)).Terms[0].LastSeenAt);
    }

    [Fact]
    public void WordsSurviveARestartAndCorrectAtOnce()
    {
        var store = new VocabularyStore(folder, Words);
        Assert.Equal("superbase", store.Correct("superbase"));
        Assert.True(store.Add("Supabase"));
        Assert.False(store.Add("Supabase"));
        Assert.Equal("Supabase", store.Correct("superbase"));
        store.Learn(["ask Quillmark now", "and Quillmark again"], TestContext.Current.CancellationToken);
        var again = new VocabularyStore(folder, Words);
        Assert.Equal(["Supabase", "Quillmark"], again.ProtectedTerms);
        again.Remove(again.Current.Learned.Single().Id);
        again.Learn(["ask Quillmark now", "and Quillmark again"], TestContext.Current.CancellationToken);
        Assert.Equal(["Supabase"], new VocabularyStore(folder, Words).ProtectedTerms);
    }

    [Fact]
    public void LearningThatIsCancelledLeavesTheListAlone()
    {
        var store = new VocabularyStore(folder, Words);
        store.Learn(["ask Quillmark now", "and Quillmark again"], new CancellationToken(canceled: true));
        Assert.Empty(store.Current.Terms);
        Assert.False(File.Exists(store.Path));
    }

    [Fact]
    public void AnUnreadableFileIsKeptAside()
    {
        File.WriteAllText(Path.Combine(folder, "vocabulary.json"), "not json");
        Assert.Empty(new VocabularyStore(folder, Words).Current.Terms);
        Assert.Equal("not json", File.ReadAllText(Path.Combine(folder, "vocabulary.unreadable.json")));
    }

    [Fact]
    public void AListFromOlderRulesLosesItsJunkOnce()
    {
        File.WriteAllText(Path.Combine(folder, "vocabulary.json"), """
            {"learnedRules":1,"terms":[{"text":"onClick","source":"added"},{"text":"isReady","source":"learned","sightings":2},{"text":"Twenty-Five","source":"learned"},{"text":"Quillmark","source":"learned","sightings":2}]}
            """);
        var store = new VocabularyStore(folder, Words);
        store.DropJunk();
        Assert.Equal(["onClick", "Quillmark"], store.ProtectedTerms);
        Assert.Equal(WordLearner.RulesVersion, new VocabularyStore(folder, Words).Current.LearnedRules);
    }

    [Theory]
    [InlineData("Desription", "Description", true)]
    [InlineData("Maint", "Main", true)]
    [InlineData("Weve", "We've", true)]
    [InlineData("Freind", "Friend", true)]
    [InlineData("Gowder", "Powder", true)]
    [InlineData("Gymdesk", "Gym desk", false)]
    [InlineData("Supabase", "Superbness", false)]
    public void OneEditAway(string word, string guess, bool expected) => Assert.Equal(expected, WordLearner.IsOneEditAway(word, guess));

    [Fact]
    public void LongTextIsNotCutInTheMiddleOfAWord()
    {
        var text = "x" + string.Concat(Enumerable.Repeat(" abcd", 3998)) + " Quillmark";
        Assert.Empty(WordLearner.Scan(text).Candidates);
    }
}
