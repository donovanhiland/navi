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
          "people": [
            { "name": "Alex", "platform": "mac", "channel": "release", "version": "0.2.12", "os": "26.1",
              "firstSeen": "2026-11-20T10:00:00.000Z", "lastSeen": "2026-12-15T17:00:00.000Z", "activeDays": 14,
              "counts": { "launch": 20, "screenshot": 40, "dictation": 12, "clip": 9, "image": 1 } },
            { "name": null, "platform": "windows", "channel": "dev", "version": "0.1.0", "os": "10.0.26100",
              "firstSeen": "2026-12-01T10:00:00.000Z", "lastSeen": "2026-12-12T09:00:00.000Z", "activeDays": 2,
              "counts": {} }
          ]
        }
        """;

    [Fact]
    public void ParsesTheServerSummary()
    {
        var summary = UsageSummary.Parse(Sample);
        Assert.Equal(7, summary.ActiveWeek);
        Assert.Equal(12, summary.ActiveMonth);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 18, 0, 0, TimeSpan.Zero), summary.GeneratedAt);
        Assert.Equal(2, summary.People.Count);
        var alex = summary.People[0];
        Assert.Equal("Alex", alex.Name);
        Assert.Equal("mac", alex.Platform);
        Assert.Equal(14, alex.ActiveDays);
        Assert.Equal(40, alex.Counts["screenshot"]);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 17, 0, 0, TimeSpan.Zero), alex.LastSeen);
        Assert.Null(summary.People[1].Name);
        Assert.Empty(summary.People[1].Counts);
    }

    [Fact]
    public void EmptyServerHasNobody()
    {
        var summary = UsageSummary.Parse("""{ "generatedAt": "2026-12-15T18:00:00.000Z", "activeWeek": 0, "activeMonth": 0, "people": [] }""");
        Assert.Empty(summary.People);
        Assert.Equal("0 people this week · 0 this month", UsageText.Headline(summary));
    }

    [Fact]
    public void BadJsonThrows()
    {
        Assert.ThrowsAny<JsonException>(() => UsageSummary.Parse("<html>"));
        Assert.ThrowsAny<JsonException>(() => UsageSummary.Parse("[]"));
        Assert.ThrowsAny<JsonException>(() => UsageSummary.Parse("""{ "people": 3 }"""));
    }

    [Fact]
    public void HeadlineCountsPeople()
    {
        Assert.Equal("7 people this week · 12 this month", UsageText.Headline(UsageSummary.Parse(Sample)));
        Assert.Equal("1 person this week · 1 this month", UsageText.Headline(new UsageSummary(null, 1, 1, [])));
    }

    [Fact]
    public void TopFeaturesLeaveOutLaunches()
    {
        var alex = UsageSummary.Parse(Sample).People[0];
        Assert.Equal("Screenshots 40 · Dictation 12 · Clips 9", UsageText.TopFeatures(alex.Counts));
        Assert.Equal("Screenshots 40", UsageText.TopFeatures(alex.Counts, max: 1));
        Assert.Equal("None yet", UsageText.TopFeatures(new Dictionary<string, long> { ["launch"] = 3 }));
        Assert.Equal("gif.export 2", UsageText.TopFeatures(new Dictionary<string, long> { ["gif.export"] = 2 }));
    }

    [Theory]
    [InlineData("2026-12-15T01:00:00Z", "Today")]
    [InlineData("2026-12-14T23:00:00Z", "Yesterday")]
    [InlineData("2026-12-12T09:00:00Z", "3 days ago")]
    public void LastSeenCountsCalendarDays(string seen, string expected)
    {
        var now = new DateTimeOffset(2026, 12, 15, 18, 0, 0, TimeSpan.Zero);
        Assert.Equal(expected, UsageText.LastSeen(DateTimeOffset.Parse(seen, System.Globalization.CultureInfo.InvariantCulture), now, TimeZoneInfo.Utc));
    }

    [Fact]
    public void NamesAndPlatformsReadPlainly()
    {
        Assert.Equal("Anonymous", UsageText.DisplayName(null));
        Assert.Equal("Anonymous", UsageText.DisplayName(" "));
        Assert.Equal("Alex", UsageText.DisplayName("Alex"));
        Assert.Equal("Mac", UsageText.Platform("mac"));
        Assert.Equal("Windows", UsageText.Platform("windows"));
        Assert.Equal("0.1.0 (Dev)", UsageText.Version(UsageSummary.Parse(Sample).People[1]));
        Assert.Equal("14 of 30", UsageText.ActiveDays(14));
    }
}
