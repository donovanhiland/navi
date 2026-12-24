using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Navi.Core;

public static class HistoryJson
{
    public static readonly DateTimeOffset AppleReferenceDate = new(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static double ToAppleSeconds(DateTimeOffset date) => (date - AppleReferenceDate).TotalSeconds;

    public static DateTimeOffset FromAppleSeconds(double seconds) => AppleReferenceDate.AddTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond));

    public static string Encode(IEnumerable<CaptureItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartArray();
            foreach (var item in items) HistoryEncoder.WriteItem(writer, item);
            writer.WriteEndArray();
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public static IReadOnlyList<CaptureItem> Decode(string json)
    {
        var records = JsonSerializer.Deserialize<List<HistoryRecord?>>(json, Serializer.Options)
            ?? throw new JsonException("history.json holds no list.");
        return records.Select(x => FromRecord(x ?? throw new JsonException("history.json holds an empty item."))).ToList();
    }

    public static IReadOnlyList<CaptureItem> Decode(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (HistoryReader.TryRead(data) is { } items) return items;
        using var text = new StreamReader(new MemoryStream(data), Encoding.UTF8);
        return Decode(text.ReadToEnd());
    }

    public static string KindName(CaptureKind kind) => kind switch
    {
        CaptureKind.Text => "text",
        CaptureKind.Image => "image",
        CaptureKind.Screenshot => "screenshot",
        CaptureKind.Recording => "recording",
        CaptureKind.Dictation => "dictation",
        CaptureKind.File => "file",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown capture kind."),
    };

    public static CaptureKind ParseKind(string name) => name switch
    {
        "text" => CaptureKind.Text,
        "image" => CaptureKind.Image,
        "screenshot" => CaptureKind.Screenshot,
        "recording" => CaptureKind.Recording,
        "dictation" => CaptureKind.Dictation,
        "file" => CaptureKind.File,
        _ => throw new JsonException($"Unknown capture kind \"{name}\"."),
    };

    public static string IdString(Guid id) => id.ToString("D", CultureInfo.InvariantCulture).ToUpperInvariant();

    private static CaptureItem FromRecord(HistoryRecord record)
    {
        if (string.IsNullOrEmpty(record.Id) || !Guid.TryParse(record.Id, out var id))
        {
            throw new JsonException($"Item has a bad id \"{record.Id}\".");
        }
        if (record.Kind is null) throw new JsonException($"Item {record.Id} has no kind.");
        if (record.CreatedAt is not { } created) throw new JsonException($"Item {record.Id} has no createdAt.");
        if (record.Pinned is not { } pinned) throw new JsonException($"Item {record.Id} has no pinned.");
        if (record.ContentHash is null) throw new JsonException($"Item {record.Id} has no contentHash.");
        var createdAt = FromAppleSeconds(created);
        return new CaptureItem(
            id,
            ParseKind(record.Kind),
            createdAt,
            record.LastUsedAt is { } used ? FromAppleSeconds(used) : createdAt,
            record.CopyCount ?? 1,
            pinned,
            record.Text,
            record.FileName,
            record.SourceApp,
            record.SourceBundleId,
            record.ContentHash);
    }

    private static class Serializer
    {
        public static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    }

    private sealed record HistoryRecord(
        string? Id,
        string? Kind,
        double? CreatedAt,
        double? LastUsedAt,
        int? CopyCount,
        bool? Pinned,
        string? Text,
        string? FileName,
        string? SourceApp,
        [property: JsonPropertyName("sourceBundleID")] string? SourceBundleId,
        string? ContentHash);
}
