using System.Globalization;
using System.Text.Json;

namespace Navi.Core;

public sealed record UsagePerson(
    string? Name,
    string Platform,
    string Channel,
    string Version,
    string Os,
    DateTimeOffset? FirstSeen,
    DateTimeOffset? LastSeen,
    int ActiveDays,
    IReadOnlyDictionary<string, long> Counts);

public sealed record UsageSummary(DateTimeOffset? GeneratedAt, int ActiveWeek, int ActiveMonth, IReadOnlyList<UsagePerson> People)
{
    public static UsageSummary Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("Usage must be an object.");
        var people = new List<UsagePerson>();
        if (root.TryGetProperty("people", out var list))
        {
            if (list.ValueKind != JsonValueKind.Array) throw new JsonException("people must be a list.");
            foreach (var person in list.EnumerateArray())
            {
                if (person.ValueKind != JsonValueKind.Object) throw new JsonException("Each person must be an object.");
                people.Add(new UsagePerson(
                    Text(person, "name"),
                    Text(person, "platform") ?? string.Empty,
                    Text(person, "channel") ?? string.Empty,
                    Text(person, "version") ?? string.Empty,
                    Text(person, "os") ?? string.Empty,
                    Date(person, "firstSeen"),
                    Date(person, "lastSeen"),
                    (int)Number(person, "activeDays"),
                    Counts(person)));
            }
        }
        return new UsageSummary(Date(root, "generatedAt"), (int)Number(root, "activeWeek"), (int)Number(root, "activeMonth"), people);
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var n) ? n : 0;

    private static DateTimeOffset? Date(JsonElement element, string name) =>
        Text(element, name) is { } text && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : null;

    private static Dictionary<string, long> Counts(JsonElement person)
    {
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        if (!person.TryGetProperty("counts", out var value) || value.ValueKind != JsonValueKind.Object) return counts;
        foreach (var count in value.EnumerateObject())
        {
            if (count.Value.ValueKind == JsonValueKind.Number && count.Value.TryGetInt64(out var n)) counts[count.Name] = n;
        }
        return counts;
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

    public static string DisplayName(string? name) => string.IsNullOrWhiteSpace(name) ? "Anonymous" : name;

    public static string Platform(string platform) => platform switch
    {
        "mac" => "Mac",
        "windows" => "Windows",
        _ => platform,
    };

    public static string Version(UsagePerson person)
    {
        ArgumentNullException.ThrowIfNull(person);
        return person.Channel == "dev" ? $"{person.Version} (Dev)" : person.Version;
    }

    public static string LastSeen(DateTimeOffset? lastSeen, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (lastSeen is not { } seen) return "Never";
        var days = (TimeZoneInfo.ConvertTime(now, zone).Date - TimeZoneInfo.ConvertTime(seen, zone).Date).Days;
        return days switch
        {
            <= 0 => "Today",
            1 => "Yesterday",
            _ => $"{days.ToString(CultureInfo.InvariantCulture)} days ago",
        };
    }

    public static string ActiveDays(int days) => $"{days.ToString(CultureInfo.InvariantCulture)} of 30";

    public static string FeatureLabel(string eventName) => eventName switch
    {
        TelemetryEvents.Launch => "Launches",
        TelemetryEvents.Clip => "Clips",
        TelemetryEvents.Image => "Images",
        TelemetryEvents.File => "Files",
        TelemetryEvents.Screenshot => "Screenshots",
        TelemetryEvents.Recording => "Recordings",
        TelemetryEvents.Dictation => "Dictation",
        _ => eventName,
    };

    public static string TopFeatures(IReadOnlyDictionary<string, long> counts, int max = 3)
    {
        ArgumentNullException.ThrowIfNull(counts);
        var top = counts
            .Where(c => c.Key != TelemetryEvents.Launch && c.Value > 0)
            .OrderByDescending(c => c.Value)
            .ThenBy(c => c.Key, StringComparer.Ordinal)
            .Take(max)
            .Select(c => $"{FeatureLabel(c.Key)} {c.Value.ToString(CultureInfo.InvariantCulture)}")
            .ToList();
        return top.Count == 0 ? "None yet" : string.Join(Separator, top);
    }
}
