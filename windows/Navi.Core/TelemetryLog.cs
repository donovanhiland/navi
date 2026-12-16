using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Navi.Core;

public static partial class TelemetryEvents
{
    public const string Launch = "launch";
    public const string Clip = "clip";
    public const string Image = "image";
    public const string File = "file";
    public const string Screenshot = "screenshot";
    public const string Recording = "recording";
    public const string Dictation = "dictation";

    public static string For(CaptureKind kind) => kind switch
    {
        CaptureKind.Text => Clip,
        CaptureKind.Image => Image,
        CaptureKind.File => File,
        CaptureKind.Screenshot => Screenshot,
        CaptureKind.Recording => Recording,
        CaptureKind.Dictation => Dictation,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static bool IsValid(string name) => name is not null && EventPattern().IsMatch(name);

    [GeneratedRegex("^[a-z][a-z0-9._-]{0,39}$")]
    private static partial Regex EventPattern();
}

public sealed record TelemetryClient(string Platform, string Channel, string Version, string Os);

public sealed partial class TelemetryLog
{
    public const string FileName = "telemetry.json";
    public const int KeepDays = 60;
    public const int ReportDays = 7;
    public const int ReportWindowDays = 30;
    public const int MaxCount = 100_000;
    public const int MaxNameLength = 60;
    public const int MaxEventsPerDay = 32;

    private readonly Lock gate = new();
    private readonly ILogger logger;
    private readonly SortedDictionary<string, Dictionary<string, int>> days = new(StringComparer.Ordinal);

    public TelemetryLog(string directory, ILogger<TelemetryLog>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Path = System.IO.Path.Combine(directory, FileName);
        this.logger = logger ?? NullLogger<TelemetryLog>.Instance;
        if (!Load())
        {
            InstallId = Guid.NewGuid();
            Save();
        }
    }

    public string Path { get; }

    public Guid InstallId { get; private set; }

    public bool Dirty { get; private set; }

    public long Revision { get; private set; }

    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Days
    {
        get
        {
            lock (gate)
            {
                return days.ToDictionary(d => d.Key, d => (IReadOnlyDictionary<string, int>)new Dictionary<string, int>(d.Value), StringComparer.Ordinal);
            }
        }
    }

    public static string DayKey(DateTime localNow) => localNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string? CleanName(string? name)
    {
        if (name is null) return null;
        var builder = new StringBuilder(name.Length);
        foreach (var c in name) if (!char.IsControl(c)) builder.Append(c);
        var trimmed = builder.ToString().Trim();
        if (trimmed.Length == 0) return null;
        var runes = trimmed.EnumerateRunes().Take(MaxNameLength);
        return string.Concat(runes.Select(r => r.ToString()));
    }

    public void Record(string eventName, DateTime localNow)
    {
        if (!TelemetryEvents.IsValid(eventName)) throw new ArgumentException($"Not a valid event name: {eventName}", nameof(eventName));
        lock (gate)
        {
            var key = DayKey(localNow);
            if (!days.TryGetValue(key, out var counts)) days[key] = counts = new Dictionary<string, int>(StringComparer.Ordinal);
            counts[eventName] = Math.Min(MaxCount, counts.GetValueOrDefault(eventName) + 1);
            Prune(localNow);
            Dirty = true;
            Revision++;
            Save();
        }
    }

    public void MarkDirty()
    {
        lock (gate)
        {
            Dirty = true;
            Revision++;
            Save();
        }
    }

    public void MarkSent()
    {
        lock (gate)
        {
            Dirty = false;
            Save();
        }
    }

    public bool MarkSent(long sentRevision)
    {
        lock (gate)
        {
            if (Revision != sentRevision) return false;
            Dirty = false;
            Save();
            return true;
        }
    }

    public string Report(string? name, TelemetryClient client, DateTime localNow)
    {
        ArgumentNullException.ThrowIfNull(client);
        lock (gate)
        {
            Prune(localNow);
            var earliest = DayKey(localNow.Date.AddDays(-ReportWindowDays));
            var chosen = days
                .Where(d => string.CompareOrdinal(d.Key, earliest) >= 0 && d.Value.Values.Any(v => v > 0))
                .TakeLast(ReportDays)
                .ToList();
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteString("install", HistoryJson.IdString(InstallId));
                var clean = CleanName(name);
                if (clean is null) writer.WriteNull("name");
                else writer.WriteString("name", clean);
                writer.WriteString("platform", client.Platform);
                writer.WriteString("channel", client.Channel);
                writer.WriteString("version", client.Version);
                writer.WriteString("os", client.Os);
                writer.WriteStartArray("days");
                foreach (var (day, counts) in chosen)
                {
                    writer.WriteStartObject();
                    writer.WriteString("day", day);
                    writer.WriteStartObject("counts");
                    foreach (var (evt, count) in counts.Where(c => c.Value > 0).Take(MaxEventsPerDay)) writer.WriteNumber(evt, count);
                    writer.WriteEndObject();
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }
    }

    public string ForgetBody()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("install", HistoryJson.IdString(InstallId));
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private void Prune(DateTime localNow)
    {
        var oldest = DayKey(localNow.Date.AddDays(-KeepDays));
        foreach (var key in days.Keys.Where(k => string.CompareOrdinal(k, oldest) < 0).ToList()) days.Remove(key);
    }

    private bool Load()
    {
        if (!System.IO.File.Exists(Path)) return false;
        try
        {
            using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(Path));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("installId", out var id)
                || id.ValueKind != JsonValueKind.String
                || !Guid.TryParse(id.GetString(), out var installId))
            {
                throw new JsonException("telemetry.json has no install ID.");
            }
            InstallId = installId;
            Dirty = root.TryGetProperty("dirty", out var dirty) && dirty.ValueKind == JsonValueKind.True;
            if (root.TryGetProperty("days", out var stored) && stored.ValueKind == JsonValueKind.Object)
            {
                foreach (var day in stored.EnumerateObject())
                {
                    if (!DateOnly.TryParseExact(day.Name, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) continue;
                    if (day.Value.ValueKind != JsonValueKind.Object) continue;
                    var counts = new Dictionary<string, int>(StringComparer.Ordinal);
                    foreach (var count in day.Value.EnumerateObject())
                    {
                        if (TelemetryEvents.IsValid(count.Name) && count.Value.ValueKind == JsonValueKind.Number && count.Value.TryGetInt32(out var n) && n > 0)
                        {
                            counts[count.Name] = Math.Min(MaxCount, n);
                        }
                    }
                    if (counts.Count > 0) days[day.Name] = counts;
                }
            }
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            LogLoadFailed(logger, Path, error);
            days.Clear();
            Dirty = false;
            return false;
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                writer.WriteString("installId", HistoryJson.IdString(InstallId));
                writer.WriteBoolean("dirty", Dirty);
                writer.WriteStartObject("days");
                foreach (var (day, counts) in days)
                {
                    writer.WriteStartObject(day);
                    foreach (var (evt, count) in counts) writer.WriteNumber(evt, count);
                    writer.WriteEndObject();
                }
                writer.WriteEndObject();
                writer.WriteEndObject();
            }
            var temp = Path + ".tmp";
            System.IO.File.WriteAllBytes(temp, stream.ToArray());
            System.IO.File.Move(temp, Path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            LogSaveFailed(logger, Path, error);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not read usage log {Path}")]
    private static partial void LogLoadFailed(ILogger logger, string path, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not save usage log {Path}")]
    private static partial void LogSaveFailed(ILogger logger, string path, Exception error);
}
