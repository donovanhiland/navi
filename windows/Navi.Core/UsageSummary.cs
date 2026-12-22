using System.Globalization;
using System.Text.Json;

namespace Navi.Core;

public sealed record UsageFeature(string Event, long Count);

public sealed record UsageSummary(int ActiveWeek, int ActiveMonth, IReadOnlyList<UsageFeature> Features)
{
    public static UsageSummary Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("Usage must be an object.");
        return new UsageSummary((int)Number(root, "activeWeek"), (int)Number(root, "activeMonth"), ReadFeatures(root));
    }

    private static long Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var n) ? n : 0;

    private static List<UsageFeature> ReadFeatures(JsonElement root)
    {
        if (!root.TryGetProperty("counts", out var counts)) return [];
        if (counts.ValueKind != JsonValueKind.Object) throw new JsonException("counts must be an object.");
        return counts.EnumerateObject()
            .Select(c => new UsageFeature(c.Name, Number(counts, c.Name)))
            .Where(f => f.Count > 0)
            .OrderByDescending(f => f.Count)
            .ThenBy(f => f.Event, StringComparer.Ordinal)
            .ToList();
    }
}

public static class UsageText
{
    public const string Separator = " · ";

    public static string Headline(UsageSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return $"{People(summary.ActiveWeek)} this week{Separator}{summary.ActiveMonth.ToString(CultureInfo.InvariantCulture)} this month";
    }

    public static string People(int count) =>
        count == 1 ? "1 person" : $"{count.ToString(CultureInfo.InvariantCulture)} people";

    public static string FeatureLabel(string eventName) => eventName switch
    {
        TelemetryEvents.Launch => "Opens",
        TelemetryEvents.Clip => "Clips",
        TelemetryEvents.Image => "Images",
        TelemetryEvents.File => "Files",
        TelemetryEvents.Screenshot => "Screenshots",
        TelemetryEvents.Recording => "Recordings",
        TelemetryEvents.Dictation => "Dictations",
        _ => eventName,
    };
}
