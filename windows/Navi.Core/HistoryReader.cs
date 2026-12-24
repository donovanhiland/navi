using System.Text.Json;

namespace Navi.Core;

internal static class HistoryReader
{
    private const int PieceBytes = 512 * 1024;

    public static CaptureItem[]? TryRead(byte[] data)
    {
        var start = data.AsSpan().StartsWith("\uFEFF"u8) ? 3 : 0;
        var end = data.Length;
        while (start < end && IsSpace(data[start])) start++;
        while (end > start && IsSpace(data[end - 1])) end--;
        if (end - start < 2 || data[start] != '[' || data[end - 1] != ']') return null;
        start++;
        end--;
        while (start < end && IsSpace(data[start])) start++;
        while (end > start && IsSpace(data[end - 1])) end--;
        if (start == end) return [];

        var ranges = Split(data, start, end);
        if (ranges.Count == 1) return Parse(data.AsSpan(start, end - start))?.ToArray();
        var pieces = new List<CaptureItem>?[ranges.Count];
        Parallel.For(0, ranges.Count, i => pieces[i] = Parse(data.AsSpan(ranges[i].Start, ranges[i].Length)));
        var items = new CaptureItem[pieces.Sum(x => x?.Count ?? 0)];
        var at = 0;
        foreach (var piece in pieces)
        {
            if (piece is null) return null;
            piece.CopyTo(items, at);
            at += piece.Count;
        }
        return items;
    }

    private static List<(int Start, int Length)> Split(byte[] data, int start, int end)
    {
        var ranges = new List<(int Start, int Length)>();
        var count = Math.Clamp((end - start) / PieceBytes, 1, Environment.ProcessorCount * 2);
        var size = (end - start) / count;
        var from = start;
        for (var piece = 1; piece < count; piece++)
        {
            var search = Math.Max(from, start + (piece * size));
            var found = data.AsSpan(search, end - search).IndexOf("},{\""u8);
            if (found < 0) break;
            var close = search + found + 1;
            ranges.Add((from, close - from));
            from = close + 1;
        }
        ranges.Add((from, end - from));
        return ranges;
    }

    private static List<CaptureItem>? Parse(ReadOnlySpan<byte> piece)
    {
        try
        {
            var opening = new Utf8JsonReader("["u8, isFinalBlock: false, default);
            opening.Read();
            var reader = new Utf8JsonReader(piece, isFinalBlock: false, opening.CurrentState);
            var items = new List<CaptureItem>(Math.Max(piece.Length / 1500, 4));
            var consumed = 0L;
            while (reader.Read())
            {
                if (reader.TokenType != JsonTokenType.StartObject || ReadItem(ref reader) is not { } item) return null;
                items.Add(item);
                consumed = reader.BytesConsumed;
            }
            return consumed == piece.Length ? items : null;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException or OverflowException)
        {
            return null;
        }
    }

    private static CaptureItem? ReadItem(ref Utf8JsonReader reader)
    {
        Guid? id = null;
        CaptureKind? kind = null;
        double? createdAt = null;
        double? lastUsedAt = null;
        var copyCount = 1;
        bool? pinned = null;
        string? text = null;
        string? fileName = null;
        string? sourceApp = null;
        string? sourceBundleId = null;
        string? contentHash = null;
        var seen = 0;
        while (true)
        {
            if (!reader.Read()) return null;
            if (reader.TokenType == JsonTokenType.EndObject) break;
            var field = FieldOf(ref reader);
            if (!reader.Read()) return null;
            if (field == Field.Unknown)
            {
                if (!reader.TrySkip()) return null;
                continue;
            }
            var bit = 1 << (int)field;
            if ((seen & bit) != 0) return null;
            seen |= bit;
            switch (field)
            {
                case Field.Id:
                    if (reader.TokenType != JsonTokenType.String || !reader.TryGetGuid(out var guid)) return null;
                    id = guid;
                    break;
                case Field.Kind:
                    if (reader.TokenType != JsonTokenType.String) return null;
                    kind = KindOf(ref reader);
                    if (kind is null) return null;
                    break;
                case Field.CreatedAt:
                    if (reader.TokenType != JsonTokenType.Number) return null;
                    createdAt = reader.GetDouble();
                    break;
                case Field.LastUsedAt:
                    if (reader.TokenType == JsonTokenType.Null) break;
                    if (reader.TokenType != JsonTokenType.Number) return null;
                    lastUsedAt = reader.GetDouble();
                    break;
                case Field.CopyCount:
                    if (reader.TokenType == JsonTokenType.Null) break;
                    if (reader.TokenType != JsonTokenType.Number || !reader.TryGetInt32(out copyCount)) return null;
                    break;
                case Field.Pinned:
                    if (reader.TokenType is not (JsonTokenType.True or JsonTokenType.False)) return null;
                    pinned = reader.GetBoolean();
                    break;
                case Field.Text:
                    text = reader.GetString();
                    break;
                case Field.FileName:
                    fileName = reader.GetString();
                    break;
                case Field.SourceApp:
                    sourceApp = reader.GetString();
                    break;
                case Field.SourceBundleId:
                    sourceBundleId = reader.GetString();
                    break;
                case Field.ContentHash:
                    contentHash = reader.GetString();
                    break;
            }
        }
        if (id is not { } itemId || kind is not { } itemKind || createdAt is not { } created || pinned is not { } isPinned || contentHash is null) return null;
        var createdDate = HistoryJson.FromAppleSeconds(created);
        var usedDate = lastUsedAt is { } used ? HistoryJson.FromAppleSeconds(used) : createdDate;
        return new CaptureItem(itemId, itemKind, createdDate, usedDate, copyCount, isPinned, text, fileName, sourceApp, sourceBundleId, contentHash);
    }

    private static Field FieldOf(ref Utf8JsonReader reader)
    {
        if (reader.ValueTextEquals("id"u8)) return Field.Id;
        if (reader.ValueTextEquals("kind"u8)) return Field.Kind;
        if (reader.ValueTextEquals("createdAt"u8)) return Field.CreatedAt;
        if (reader.ValueTextEquals("lastUsedAt"u8)) return Field.LastUsedAt;
        if (reader.ValueTextEquals("copyCount"u8)) return Field.CopyCount;
        if (reader.ValueTextEquals("pinned"u8)) return Field.Pinned;
        if (reader.ValueTextEquals("text"u8)) return Field.Text;
        if (reader.ValueTextEquals("fileName"u8)) return Field.FileName;
        if (reader.ValueTextEquals("sourceApp"u8)) return Field.SourceApp;
        if (reader.ValueTextEquals("sourceBundleID"u8)) return Field.SourceBundleId;
        return reader.ValueTextEquals("contentHash"u8) ? Field.ContentHash : Field.Unknown;
    }

    private static CaptureKind? KindOf(ref Utf8JsonReader reader)
    {
        if (reader.ValueTextEquals("text"u8)) return CaptureKind.Text;
        if (reader.ValueTextEquals("image"u8)) return CaptureKind.Image;
        if (reader.ValueTextEquals("screenshot"u8)) return CaptureKind.Screenshot;
        if (reader.ValueTextEquals("recording"u8)) return CaptureKind.Recording;
        if (reader.ValueTextEquals("dictation"u8)) return CaptureKind.Dictation;
        return reader.ValueTextEquals("file"u8) ? CaptureKind.File : null;
    }

    private static bool IsSpace(byte value) => value is 0x20 or 0x0A or 0x0D or 0x09;

    private enum Field
    {
        Id,
        Kind,
        CreatedAt,
        LastUsedAt,
        CopyCount,
        Pinned,
        Text,
        FileName,
        SourceApp,
        SourceBundleId,
        ContentHash,
        Unknown,
    }
}
