using System.Text.Json;
using Navi.Core;

namespace Navi.Core.Tests;

public sealed class TelemetryTests : IDisposable
{
    private static readonly string Fixture = Path.Combine(AppContext.BaseDirectory, "shared-fixtures", "telemetry", "report.json");
    private static readonly TelemetryClient Windows = new("windows", "release", "0.2.12", "10.0.26100");
    private readonly string directory = Path.Combine(Path.GetTempPath(), "NaviTelemetry-" + Guid.NewGuid().ToString("N"));
    private readonly DateTime today = new(2026, 12, 15, 12, 0, 0, DateTimeKind.Local);

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }

    private static JsonElement Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private static List<(string Day, Dictionary<string, int> Counts)> DaysOf(JsonElement report) =>
        report.GetProperty("days").EnumerateArray()
            .Select(d => (d.GetProperty("day").GetString()!, d.GetProperty("counts").EnumerateObject().ToDictionary(c => c.Name, c => c.Value.GetInt32())))
            .ToList();

    [Fact]
    public void MakesAnInstallIdOnceAndKeepsIt()
    {
        var first = new TelemetryLog(directory);
        Assert.NotEqual(Guid.Empty, first.InstallId);
        Assert.Equal(first.InstallId, new TelemetryLog(directory).InstallId);
        Assert.True(File.Exists(Path.Combine(directory, "telemetry.json")));
    }

    [Fact]
    public void CountsEachEventPerLocalDay()
    {
        var log = new TelemetryLog(directory);
        log.Record("launch", today);
        log.Record("screenshot", today);
        log.Record("screenshot", today.AddHours(-1));
        log.Record("clip", today.AddDays(-1));
        var reopened = new TelemetryLog(directory).Days;
        Assert.Equal(2, reopened["2026-12-15"]["screenshot"]);
        Assert.Equal(1, reopened["2026-12-15"]["launch"]);
        Assert.Equal(1, reopened["2026-12-14"]["clip"]);
    }

    [Fact]
    public void RejectsBadEventNames()
    {
        var log = new TelemetryLog(directory);
        Assert.Throws<ArgumentException>(() => log.Record("Screenshot", today));
        Assert.Throws<ArgumentException>(() => log.Record("1shot", today));
        Assert.Throws<ArgumentException>(() => log.Record(new string('a', 41), today));
    }

    [Fact]
    public void DropsDaysOlderThanSixty()
    {
        var log = new TelemetryLog(directory);
        log.Record("launch", today.AddDays(-61));
        log.Record("launch", today.AddDays(-60));
        log.Record("launch", today);
        Assert.Equal(["2026-10-16", "2026-12-15"], log.Days.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ReportHasTheLastSevenDaysWithCountsOldestFirst()
    {
        var log = new TelemetryLog(directory);
        for (var i = 0; i < 10; i++) log.Record("launch", today.AddDays(-2 * i));
        var report = Parse(log.Report("Sam", Windows, today));
        var days = DaysOf(report).Select(d => d.Day).ToList();
        Assert.Equal(["2026-12-03", "2026-12-05", "2026-12-07", "2026-12-09", "2026-12-11", "2026-12-13", "2026-12-15"], days);
    }

    [Fact]
    public void ReportLeavesOutDaysTheServerWouldRefuse()
    {
        var log = new TelemetryLog(directory);
        log.Record("launch", today.AddDays(-45));
        log.Record("launch", today.AddDays(-30));
        var days = DaysOf(Parse(log.Report(null, Windows, today))).Select(d => d.Day);
        Assert.Equal(["2026-11-15"], days);
    }

    [Fact]
    public void ReportCarriesTheClientFields()
    {
        var log = new TelemetryLog(directory);
        log.Record("dictation", today);
        var report = Parse(log.Report("  Sam  ", Windows, today));
        Assert.Equal(HistoryJson.IdString(log.InstallId), report.GetProperty("install").GetString());
        Assert.Equal(report.GetProperty("install").GetString()!.ToUpperInvariant(), report.GetProperty("install").GetString());
        Assert.Equal("Sam", report.GetProperty("name").GetString());
        Assert.Equal("windows", report.GetProperty("platform").GetString());
        Assert.Equal("release", report.GetProperty("channel").GetString());
        Assert.Equal("0.2.12", report.GetProperty("version").GetString());
        Assert.Equal("10.0.26100", report.GetProperty("os").GetString());
        Assert.Equal(
            ["install", "name", "platform", "channel", "version", "os", "days"],
            report.EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public void BlankNameIsSentAsNull()
    {
        var log = new TelemetryLog(directory);
        Assert.Equal(JsonValueKind.Null, Parse(log.Report("   ", Windows, today)).GetProperty("name").ValueKind);
        Assert.Equal(JsonValueKind.Null, Parse(log.Report(null, Windows, today)).GetProperty("name").ValueKind);
    }

    [Fact]
    public void NameIsCutToSixtyCharacters()
    {
        Assert.Equal(new string('x', 60), TelemetryLog.CleanName(new string('x', 80)));
        Assert.Equal("AB", TelemetryLog.CleanName("A\nB"));
    }

    [Fact]
    public void BuildsTheSharedFixtureReport()
    {
        var fixture = Parse(File.ReadAllText(Fixture));
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "telemetry.json"), $$"""{ "installId": "{{fixture.GetProperty("install").GetString()}}", "days": {} }""");
        var log = new TelemetryLog(directory);
        foreach (var (day, counts) in DaysOf(fixture))
        {
            var at = DateTime.ParseExact(day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture).AddHours(9);
            foreach (var (evt, count) in counts)
            {
                for (var i = 0; i < count; i++) log.Record(evt, at);
            }
        }
        var client = new TelemetryClient(
            fixture.GetProperty("platform").GetString()!,
            fixture.GetProperty("channel").GetString()!,
            fixture.GetProperty("version").GetString()!,
            fixture.GetProperty("os").GetString()!);
        var report = Parse(log.Report(fixture.GetProperty("name").GetString(), client, today));
        foreach (var field in new[] { "install", "name", "platform", "channel", "version", "os" })
        {
            Assert.Equal(fixture.GetProperty(field).GetString(), report.GetProperty(field).GetString());
        }
        var expected = DaysOf(fixture);
        var actual = DaysOf(report);
        Assert.Equal(expected.Select(d => d.Day), actual.Select(d => d.Day));
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].Counts.OrderBy(c => c.Key, StringComparer.Ordinal), actual[i].Counts.OrderBy(c => c.Key, StringComparer.Ordinal));
        }
    }

    [Fact]
    public void DirtyUntilSentAndAgainAfterANewEvent()
    {
        var log = new TelemetryLog(directory);
        Assert.False(log.Dirty);
        log.Record("launch", today);
        Assert.True(log.Dirty);
        Assert.True(new TelemetryLog(directory).Dirty);
        log.MarkSent();
        Assert.False(log.Dirty);
        Assert.False(new TelemetryLog(directory).Dirty);
        log.Record("clip", today);
        Assert.True(log.Dirty);
    }

    [Fact]
    public void AnEventDuringASendKeepsTheLogDirty()
    {
        var log = new TelemetryLog(directory);
        log.Record("launch", today);
        var sending = log.Revision;
        log.Record("clip", today);
        Assert.False(log.MarkSent(sending));
        Assert.True(log.Dirty);
        Assert.True(log.MarkSent(log.Revision));
        Assert.False(log.Dirty);
    }

    [Fact]
    public void BrokenFileStartsAFreshLog()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "telemetry.json"), "nope");
        var log = new TelemetryLog(directory);
        Assert.NotEqual(Guid.Empty, log.InstallId);
        Assert.Empty(log.Days);
        log.Record("launch", today);
        Assert.Equal(log.InstallId, new TelemetryLog(directory).InstallId);
    }

    [Fact]
    public void ForgetBodyNamesTheInstall()
    {
        var log = new TelemetryLog(directory);
        Assert.Equal(HistoryJson.IdString(log.InstallId), Parse(log.ForgetBody()).GetProperty("install").GetString());
    }

    [Theory]
    [InlineData(CaptureKind.Text, "clip")]
    [InlineData(CaptureKind.Image, "image")]
    [InlineData(CaptureKind.File, "file")]
    [InlineData(CaptureKind.Screenshot, "screenshot")]
    [InlineData(CaptureKind.Recording, "recording")]
    [InlineData(CaptureKind.Dictation, "dictation")]
    public void EachKindHasAnEvent(CaptureKind kind, string expected)
    {
        Assert.Equal(expected, TelemetryEvents.For(kind));
        Assert.True(TelemetryEvents.IsValid(expected));
    }

    [Fact]
    public void EveryKindHasAnEvent()
    {
        foreach (var kind in Enum.GetValues<CaptureKind>()) Assert.True(TelemetryEvents.IsValid(TelemetryEvents.For(kind)));
    }

    [Fact]
    public void InboxAnnouncesNewAndRepeatedItems()
    {
        var inbox = new Inbox(Path.Combine(directory, "history"));
        var added = new List<CaptureKind>();
        inbox.Added += (_, kind) => added.Add(kind);
        inbox.AddText("one");
        inbox.AddText("one");
        inbox.AddText("said", CaptureKind.Dictation);
        inbox.AddFile([1, 2, 3], "png", CaptureKind.Screenshot, deduplicate: false);
        var source = Path.Combine(directory, "clip.mp4");
        File.WriteAllBytes(source, [4, 5]);
        inbox.MoveFileIn(source, "mp4", CaptureKind.Recording);
        inbox.AddText("   ");
        inbox.Touch(inbox.Items[0].Id);
        Assert.Equal([CaptureKind.Text, CaptureKind.Text, CaptureKind.Dictation, CaptureKind.Screenshot, CaptureKind.Recording], added);
    }

    [Fact]
    public void OldSettingsFilesShareUsageByDefault()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "settings.json"), """{ "copyToClipboard": true, "talkKey": "rightCtrl" }""");
        var s = new SettingsStore(directory).Current;
        Assert.True(s.ShareUsage);
        Assert.Null(s.UsageName);
        Assert.False(s.AskedAboutUsage);
        Assert.Equal(TalkKey.RightCtrl, s.TalkKey);
    }

    [Fact]
    public void UsageSettingsAreKept()
    {
        new SettingsStore(directory).Update(s => s with { ShareUsage = false, UsageName = "Sam", AskedAboutUsage = true });
        var s = new SettingsStore(directory).Current;
        Assert.False(s.ShareUsage);
        Assert.Equal("Sam", s.UsageName);
        Assert.True(s.AskedAboutUsage);
    }
}
