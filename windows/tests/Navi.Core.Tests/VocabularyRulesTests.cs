using System.Text.Json;
using Navi.Core;

namespace Navi.Core.Tests;

public sealed class VocabularyRulesTests
{
    private static readonly RulesFixture Fixture = JsonSerializer.Deserialize<RulesFixture>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "shared-fixtures", "dictation", "vocabulary.json")), JsonSerializerOptions.Web)!;

    private static readonly WordList Words = new(Fixture.Unknown);

    [Fact]
    public void SharedSwapsComeOutTheSameAsOnTheMac()
    {
        foreach (var swap in Fixture.Swaps.Concat(Fixture.Neighbors))
        {
            var typed = Correct($"so {swap.Heard} then", swap.Term, learned: swap.Source == "learned");
            Assert.Equal($"so {swap.Typed ?? swap.Heard} then", typed);
        }
    }

    [Fact]
    public void SharedLearningCasesComeOutTheSameAsOnTheMac()
    {
        foreach (var test in Fixture.Learning)
        {
            var learned = WordLearner.Sightings(test.Texts, Words, TestContext.Current.CancellationToken).Select(s => s.Text).Order(StringComparer.Ordinal);
            Assert.True(test.Learned.Order(StringComparer.Ordinal).SequenceEqual(learned), $"{test.Name}: {string.Join(", ", learned)}");
        }
    }

    [Theory]
    [InlineData("We moved the database to Superbase last night.", "We moved the database to Supabase last night.")]
    [InlineData("We moved the database to Supa base last night.", "We moved the database to Supabase last night.")]
    [InlineData("I ordered a nookbox for the office.", "I ordered a NucBox for the office.")]
    [InlineData("Ask Donovan about the gymdisc invoice.", "Ask Donovan about the Gymdesk invoice.")]
    [InlineData("Zapir and Airdible are connected.", "Zapier and Airdible are connected.")]
    [InlineData("The graphina board shows errors.", "The Grafana board shows errors.")]
    [InlineData("VeloPack updates the Windows app.", "Velopack updates the Windows app.")]
    [InlineData("We should try open AI.", "We should try OpenAI.")]
    [InlineData("the supabase docs", "the Supabase docs")]
    [InlineData("Is “superbase” down?", "Is “Supabase” down?")]
    [InlineData("superbase, gymdisc, and nookbox", "Supabase, Gymdesk, and NucBox")]
    public void FixesWhatParakeetReallyWrites(string heard, string typed) => Assert.Equal(typed, Correct(heard, Added));

    [Theory]
    [InlineData("The super base layer keeps me warm.")]
    [InlineData("He built a superb base for the statue.")]
    [InlineData("I ordered a lookbox and a nutbox.")]
    [InlineData("I have no notion of what he meant.")]
    [InlineData("The prism splits the light.")]
    [InlineData("The parrot kept talking to the parakeet.")]
    [InlineData("The zipper is broken again.")]
    [InlineData("He read the graph on the wall.")]
    [InlineData("Nexus and Vertex are versatile.")]
    [InlineData("Email me at me@superbase.io or superbase.com/docs")]
    [InlineData("That runs on it and or off it.")]
    [InlineData("The Tesler meeting is on Wensday.")]
    [InlineData("Valerio met Kristian and Marcelo.")]
    [InlineData("She takes prednisone every day.")]
    [InlineData("super, base and gym. Disc")]
    [InlineData("")]
    [InlineData("   ")]
    public void LeavesWordsThatWereSaidAlone(string heard)
    {
        IReadOnlyList<string> list = ["Supabaze", "NucBox", "Notion", "Prisma", "Parakeet", "Zapier", "Grafana", "Vercel", "Onit", "Andor", "Tesla", "Valeria", "Kristina", "Marcela", "Prednisolone", "Gymdesk"];
        Assert.Equal(heard, Correct(heard, list));
    }

    [Fact]
    public void ANameTheDictionaryKnowsIsOnlyGivenItsCapital()
    {
        var names = new WordList(Fixture.Unknown, ["elina", "katherine", "donovan"]);
        var corrector = new VocabularyCorrector(AddedList("Elena", "Catherine", "Donovan", "Notion"), names);
        Assert.Equal("Elina and Katherine met Donovan, with no notion why", corrector.Correct("Elina and Katherine met donovan, with no notion why"));
    }

    [Fact]
    public void TwoWordsThatSoundAlikeAreNotGuessedBetween()
    {

        Assert.Equal("grafina", new VocabularyCorrector(AddedList("Grafana", "Grafuna"), new WordList(["grafina"])).Correct("grafina"));
    }

    [Fact]
    public void AWordOnTheListIsNeverTurnedIntoAnotherOne()
    {
        Assert.Equal("Condata and Comdata", Correct("Condata and Comdata", ["Comdata", "Condata"]));
    }

    [Fact]
    public void PhrasesAndSoundsLikeWork()
    {
        Assert.Equal("Open Navi Dev now", new VocabularyCorrector(AddedList("Navi Dev"), new WordList(["navidev"])).Correct("Open navidev now"));
        Assert.Equal("He kept on running", Correct("He kept on running", ["On Running"]));
        var term = new VocabularyTerm(Guid.NewGuid(), "Claude", ["cloud code"], VocabularySource.Added, 0, default);
        var corrector = new VocabularyCorrector(Vocabulary.Empty with { Terms = [term] }, Words);
        Assert.Equal("Ask Claude’s team about the cloud", corrector.Correct("Ask cloud code’s team about the cloud"));
    }

    [Fact]
    public void AnEmptyListAndAMissingDictionaryChangeNothing()
    {
        Assert.Equal("superbase", new VocabularyCorrector(Vocabulary.Empty, Words).Correct("superbase"));
        Assert.Equal("superbase and sign on", new VocabularyCorrector(Learned("Supabase", "SignOn"), new WordList([])).Correct("superbase and sign on"));
    }

    [Fact]
    public void TellsWhatItSwapped()
    {
        var corrector = new VocabularyCorrector(AddedList("Supabase"), Words);
        Assert.Equal("Use Supabase.", corrector.Correct("Use superbase.", out var swaps));
        Assert.Equal([new VocabularySwap("superbase", "Supabase")], swaps);
    }

    [Fact]
    public void OnlyWordsNearTheListAreLookedUp()
    {
        var words = new WordList(Fixture.Unknown);
        var text = string.Join(' ', Enumerable.Repeat("The quarterly report covers revenue, staffing and the new office lease.", 50));
        Assert.Equal(text, new VocabularyCorrector(AddedList(Added), words).Correct(text));
        Assert.Equal(0, words.Lookups);
    }

    private static readonly string[] Added = ["Supabase", "NucBox", "Gymdesk", "Zapier", "Grafana", "Velopack", "OpenAI", "Kubernetes", "Cloudflare"];

    private static string Correct(string text, string term, bool learned) =>
        new VocabularyCorrector(learned ? Learned(term) : AddedList(term), Words).Correct(text);

    private static string Correct(string text, IReadOnlyList<string> added) => new VocabularyCorrector(AddedList([.. added]), Words).Correct(text);

    private static Vocabulary AddedList(params string[] words) => words.Aggregate(Vocabulary.Empty, (v, w) => v.Adding(w, DateTimeOffset.UnixEpoch));

    private static Vocabulary Learned(params string[] words) => Vocabulary.Empty.Learning(words.Select(w => new WordSighting(w, 2)), DateTimeOffset.UnixEpoch);

    private sealed record SwapCase(string Heard, string Term, string Source, string? Typed);

    private sealed record LearningCase(string Name, string[] Texts, string[] Learned);

    private sealed record RulesFixture(string[] Unknown, SwapCase[] Swaps, SwapCase[] Neighbors, LearningCase[] Learning);
}

internal sealed class WordList(IEnumerable<string> unknown, IEnumerable<string>? names = null) : IWordList
{
    private readonly HashSet<string> unknown = [.. unknown];
    private readonly HashSet<string> names = [.. names ?? []];

    public int Lookups { get; private set; }

    public WordKind Look(string word)
    {
        Lookups++;
        var key = word.ToLowerInvariant();
        return names.Contains(key) ? WordKind.Name : unknown.Contains(key) ? WordKind.Unknown : WordKind.Word;
    }

    public bool LooksLikeTypo(string word) => false;
}
