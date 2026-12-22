using System.Text.Json;
using Navi.Core;

namespace Navi.Core.Tests;

public sealed class UsageSummaryTests
{
    private const string Sample = """
        {
          "generatedAt": "2026-12-15T18:00:00.000Z",
          "activeWeek": 7,
          "activeMonth": 12,
          "counts": { "clip": 9, "launch": 20, "dictation": 12, "screenshot": 40, "image": 12, "recording": 0 },
          "people": []
        }
        """;

    [Fact]
    public void ShowsTotalsMostUsedFirst()
    {
        var summary = UsageSummary.Parse(Sample);
        Assert.Equal("7 people this week · 12 this month", UsageText.Headline(summary));
        Assert.Equal(
            [new("screenshot", 40), new("launch", 20), new("dictation", 12), new("image", 12), new("clip", 9)],
            summary.Features);
    }

    [Fact]
    public void AServerWithoutTotalsShowsNoFeatures()
    {
        var summary = UsageSummary.Parse("""{ "activeWeek": 1, "activeMonth": 1, "people": [] }""");
        Assert.Empty(summary.Features);
        Assert.Equal("1 person this week · 1 this month", UsageText.Headline(summary));
    }

    [Fact]
    public void BadJsonThrows()
    {
        Assert.ThrowsAny<JsonException>(() => UsageSummary.Parse("<html>"));
        Assert.ThrowsAny<JsonException>(() => UsageSummary.Parse("[]"));
        Assert.ThrowsAny<JsonException>(() => UsageSummary.Parse("""{ "counts": 3 }"""));
    }

    [Fact]
    public void FeaturesReadPlainly()
    {
        Assert.Equal("Opens", UsageText.FeatureLabel("launch"));
        Assert.Equal("Dictations", UsageText.FeatureLabel("dictation"));
        Assert.Equal("gif.export", UsageText.FeatureLabel("gif.export"));
    }
}
