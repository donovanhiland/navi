using System.Buffers;
using System.Text.Json;

namespace Navi.Core;

internal sealed class HistoryEncoder
{
    private static readonly JsonWriterOptions Options = new() { SkipValidation = true };
    private static readonly JsonEncodedText Id = JsonEncodedText.Encode("id");
    private static readonly JsonEncodedText Kind = JsonEncodedText.Encode("kind");
    private static readonly JsonEncodedText CreatedAt = JsonEncodedText.Encode("createdAt");
    private static readonly JsonEncodedText LastUsedAt = JsonEncodedText.Encode("lastUsedAt");
    private static readonly JsonEncodedText CopyCount = JsonEncodedText.Encode("copyCount");
    private static readonly JsonEncodedText Pinned = JsonEncodedText.Encode("pinned");
    private static readonly JsonEncodedText Text = JsonEncodedText.Encode("text");
    private static readonly JsonEncodedText FileName = JsonEncodedText.Encode("fileName");
    private static readonly JsonEncodedText SourceApp = JsonEncodedText.Encode("sourceApp");
    private static readonly JsonEncodedText SourceBundleId = JsonEncodedText.Encode("sourceBundleID");
    private static readonly JsonEncodedText ContentHash = JsonEncodedText.Encode("contentHash");

    private Dictionary<Guid, Entry> entries = [];

    public List<byte[]> Encode(IReadOnlyList<CaptureItem> items)
    {
        var next = new Dictionary<Guid, Entry>(items.Count);
        var pieces = new List<byte[]>(items.Count);
        ArrayBufferWriter<byte>? buffer = null;
        Utf8JsonWriter? writer = null;
        try
        {
            foreach (var item in items)
            {
                if (!entries.TryGetValue(item.Id, out var entry) || !Same(entry.Item, item))
                {
                    buffer ??= new ArrayBufferWriter<byte>(4096);
                    writer ??= new Utf8JsonWriter(buffer, Options);
                    buffer.ResetWrittenCount();
                    writer.Reset();
                    WriteItem(writer, item);
                    writer.Flush();
                    entry = new Entry(item, buffer.WrittenSpan.ToArray());
                }
                next[item.Id] = entry;
                pieces.Add(entry.Bytes);
            }
        }
        finally
        {
            writer?.Dispose();
        }
        entries = next;
        return pieces;
    }

    public static void WriteItem(Utf8JsonWriter writer, CaptureItem item)
    {
        writer.WriteStartObject();
        writer.WriteString(Id, HistoryJson.IdString(item.Id));
        writer.WriteString(Kind, HistoryJson.KindName(item.Kind));
        writer.WriteNumber(CreatedAt, HistoryJson.ToAppleSeconds(item.CreatedAt));
        writer.WriteNumber(LastUsedAt, HistoryJson.ToAppleSeconds(item.LastUsedAt));
        writer.WriteNumber(CopyCount, item.CopyCount);
        writer.WriteBoolean(Pinned, item.Pinned);
        if (item.Text is not null) writer.WriteString(Text, item.Text);
        if (item.FileName is not null) writer.WriteString(FileName, item.FileName);
        if (item.SourceApp is not null) writer.WriteString(SourceApp, item.SourceApp);
        if (item.SourceBundleId is not null) writer.WriteString(SourceBundleId, item.SourceBundleId);
        if (item.ContentHash is not null) writer.WriteString(ContentHash, item.ContentHash);
        writer.WriteEndObject();
    }

    private static bool Same(CaptureItem saved, CaptureItem item) =>
        ReferenceEquals(saved, item)
        || (ReferenceEquals(saved.Text, item.Text) && saved == item);

    private sealed record Entry(CaptureItem Item, byte[] Bytes);
}
