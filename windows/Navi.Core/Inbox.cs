using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Navi.Core;

public sealed partial class Inbox
{
    public const int DefaultLimit = 200;
    private const int PooledTextLength = 256 * 1024;

    private readonly ILogger logger;
    private readonly HistoryWriter writer;
    private readonly ConcurrentDictionary<Guid, PendingFile> pendingFiles = [];
    private readonly Dictionary<Guid, long> sizes = [];
    private readonly Task<Dictionary<string, long>> sizesOnDisk;
    private readonly List<string> doomed = [];
    private CaptureItem[] items = [];
    private bool filesDirectoryReady;

    public Inbox(string directory, int limit = DefaultLimit, ILogger<Inbox>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        Directory = directory;
        Limit = limit;
        this.logger = logger ?? NullLogger<Inbox>.Instance;
        writer = new HistoryWriter(directory, this.logger, Settle);
        Load();
        sizesOnDisk = Task.Run(ReadSizes);
    }

    public event EventHandler? Changed;

    public event EventHandler<CaptureKind>? Added;

    public string Directory { get; }

    public int Limit { get; }

    public IReadOnlyList<CaptureItem> Items => items;

    private string HistoryPath => Path.Combine(Directory, "history.json");

    private string FilesDirectory => Path.Combine(Directory, "files");

    public void Flush() => writer.Flush();

    public CaptureItem? AddText(string text, CaptureKind kind = CaptureKind.Text, string? sourceApp = null, string? sourceBundleId = null, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (string.IsNullOrWhiteSpace(text)) return null;
        var at = now ?? DateTimeOffset.UtcNow;
        Settle();
        var hash = Hash(text);
        var existing = Bump(hash, kind, at);
        if (existing is not null) return Announce(existing);
        var item = new CaptureItem(Guid.NewGuid(), kind, at, at, 1, false, text, null, sourceApp, sourceBundleId, hash);
        Insert(item);
        return Announce(item);
    }

    public CaptureItem? AddFile(byte[] data, string fileExtension, CaptureKind kind, string? sourceApp = null, string? sourceBundleId = null, bool deduplicate = true, DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileExtension);
        var at = now ?? DateTimeOffset.UtcNow;
        Settle();
        if (deduplicate)
        {
            var existing = FindFile(data, kind);
            if (existing is not null) return Announce(Bump(existing, at));
        }
        var id = Guid.NewGuid();
        var name = $"{HistoryJson.IdString(id)}.{fileExtension}";
        var path = Path.Combine(FilesDirectory, name);
        try
        {
            EnsureFilesDirectory();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            LogFileWriteFailed(logger, name, error);
            return null;
        }
        var file = new PendingFile(id, kind, path, data, SynchronizationContext.Current);
        pendingFiles[id] = file;
        sizes[id] = data.LongLength;
        var item = new CaptureItem(id, kind, at, at, 1, false, null, name, sourceApp, sourceBundleId, "");
        Insert(item, file);
        return Announce(item);
    }

    public CaptureItem? MoveFileIn(string sourcePath, string fileExtension, CaptureKind kind, string? sourceApp = null, DateTimeOffset? now = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileExtension);
        var at = now ?? DateTimeOffset.UtcNow;
        var id = Guid.NewGuid();
        var name = $"{HistoryJson.IdString(id)}.{fileExtension}";
        var path = Path.Combine(FilesDirectory, name);
        Settle();
        try
        {
            EnsureFilesDirectory();
            File.Move(sourcePath, path, overwrite: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            LogFileWriteFailed(logger, name, error);
            return null;
        }
        var file = new PendingFile(id, kind, path, null, null);
        pendingFiles[id] = file;
        var item = new CaptureItem(id, kind, at, at, 1, false, null, name, sourceApp, null, "");
        Insert(item, file);
        return Announce(item);
    }

    public bool UpdateFile(Guid id, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Settle();
        var item = Find(id);
        var path = item is null ? null : FilePath(item);
        if (item is null || path is null) return false;
        try
        {
            WriteAtomic(path, data);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            LogFileWriteFailed(logger, path, error);
            return false;
        }
        pendingFiles.TryRemove(id, out _);
        sizes[id] = data.LongLength;
        Replace(item, item with { ContentHash = Hash(data) });
        return true;
    }

    public void Touch(Guid id, DateTimeOffset? now = null)
    {
        Settle();
        var item = Find(id);
        if (item is null) return;
        Replace(item, item with { LastUsedAt = now ?? DateTimeOffset.UtcNow });
    }

    public void TogglePin(Guid id)
    {
        Settle();
        var item = Find(id);
        if (item is null) return;
        Commit(Trim(Moved(item, item with { Pinned = !item.Pinned })));
    }

    public void Remove(Guid id)
    {
        Settle();
        var item = Find(id);
        if (item is null) return;
        Discard(item);
        Commit(Array.FindAll(items, x => x.Id != id));
    }

    public void ClearUnpinned()
    {
        Settle();
        foreach (var item in items.Where(x => !x.Pinned)) Discard(item);
        Commit(Array.FindAll(items, x => x.Pinned));
    }

    public IReadOnlyList<CaptureItem> Search(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var trimmed = query.Trim();
        if (trimmed.Length == 0) return items;
        return items.Where(x => Contains(x.Text, trimmed) || Contains(x.SourceApp, trimmed)).ToList();
    }

    public byte[]? FileData(Guid id)
    {
        var item = Find(id);
        var path = item is null ? null : FilePath(item);
        if (path is null || !File.Exists(path)) return null;
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            LogFileReadFailed(logger, path, error);
            return null;
        }
    }

    public string? FilePath(CaptureItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.FileName is null) return null;
        if (pendingFiles.TryGetValue(item.Id, out var file)) file.EnsureWritten();
        return Path.Combine(FilesDirectory, item.FileName);
    }

    public string PreviewPath(Guid id) => Path.Combine(FilesDirectory, $"{HistoryJson.IdString(id)}.preview.png");

    public string MarkupPath(Guid id) => Path.Combine(FilesDirectory, $"{HistoryJson.IdString(id)}.navi");

    internal static string Hash(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private static bool Contains(string? text, string query) =>
        text is not null && CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, query, CompareOptions.IgnoreCase) >= 0;

    private static string Hash(string text)
    {
        if (text.Length > PooledTextLength) return Hash(Encoding.UTF8.GetBytes(text));
        var bytes = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(text.Length));
        try
        {
            var count = Encoding.UTF8.GetBytes(text, bytes);
            return Convert.ToHexStringLower(SHA256.HashData(bytes.AsSpan(0, count)));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(bytes);
        }
    }

    private static int Compare(CaptureItem left, CaptureItem right) =>
        left.Pinned != right.Pinned ? (left.Pinned ? -1 : 1) : right.LastUsedAt.CompareTo(left.LastUsedAt);

    private static CaptureItem[] Sorted(IReadOnlyList<CaptureItem> list)
    {
        var sorted = list as CaptureItem[] ?? [.. list];
        for (var i = 1; i < sorted.Length; i++)
        {
            if (Compare(sorted[i - 1], sorted[i]) > 0) return [.. sorted.OrderByDescending(x => x.Pinned).ThenByDescending(x => x.LastUsedAt)];
        }
        return sorted;
    }

    private static void WriteAtomic(string path, byte[] data)
    {
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, data);
        File.Move(temp, path, overwrite: true);
    }

    private CaptureItem Announce(CaptureItem item)
    {
        Added?.Invoke(this, item.Kind);
        return item;
    }

    private CaptureItem? Find(Guid id)
    {
        foreach (var item in items)
        {
            if (item.Id == id) return item;
        }
        return null;
    }

    private CaptureItem? Bump(string hash, CaptureKind kind, DateTimeOffset now)
    {
        var existing = Find(hash, kind);
        return existing is null ? null : Bump(existing, now);
    }

    private CaptureItem Bump(CaptureItem existing, DateTimeOffset now)
    {
        var bumped = existing with { LastUsedAt = now, CopyCount = existing.CopyCount + 1 };
        Replace(existing, bumped);
        return bumped;
    }

    private CaptureItem? Find(string hash, CaptureKind kind)
    {
        foreach (var item in items)
        {
            if (item.Kind == kind && item.ContentHash == hash) return item;
        }
        return null;
    }

    private CaptureItem? FindFile(byte[] data, CaptureKind kind)
    {
        string? computed = null;
        foreach (var item in items)
        {
            if (item.Kind != kind || (SizeOf(item) is { } size && size != data.LongLength)) continue;
            if (pendingFiles.TryGetValue(item.Id, out var file) && item.ContentHash.Length == 0)
            {
                if (file.Holds(data, () => computed ??= Hash(data))) return item;
                continue;
            }
            computed ??= Hash(data);
            if (item.ContentHash == computed) return item;
        }
        return null;
    }

    private long? SizeOf(CaptureItem item)
    {
        if (sizes.TryGetValue(item.Id, out var size)) return size;
        return item.FileName is not null && sizesOnDisk.IsCompletedSuccessfully && sizesOnDisk.Result.TryGetValue(item.FileName, out size) ? size : null;
    }

    private Dictionary<string, long> ReadSizes()
    {
        var found = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var files = new DirectoryInfo(FilesDirectory);
            if (files.Exists) foreach (var file in files.EnumerateFiles()) found[file.Name] = file.Length;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            LogFileReadFailed(logger, FilesDirectory, error);
            found.Clear();
        }
        return found;
    }

    private void EnsureFilesDirectory()
    {
        if (filesDirectoryReady) return;
        System.IO.Directory.CreateDirectory(FilesDirectory);
        filesDirectoryReady = true;
    }

    private void Insert(CaptureItem item, PendingFile? file = null)
    {
        var at = UpperBound(items, item);
        var next = new CaptureItem[items.Length + 1];
        Array.Copy(items, next, at);
        next[at] = item;
        Array.Copy(items, at, next, at + 1, items.Length - at);
        Commit(Trim(next), file);
    }

    private void Replace(CaptureItem old, CaptureItem item) => Commit(Moved(old, item));

    private CaptureItem[] Moved(CaptureItem old, CaptureItem item)
    {
        var from = Array.FindIndex(items, x => ReferenceEquals(x, old));
        var others = new CaptureItem[items.Length - 1];
        Array.Copy(items, others, from);
        Array.Copy(items, from + 1, others, from, others.Length - from);
        var to = Math.Clamp(from, LowerBound(others, item), UpperBound(others, item));
        var next = new CaptureItem[items.Length];
        Array.Copy(others, next, to);
        next[to] = item;
        Array.Copy(others, to, next, to + 1, others.Length - to);
        return next;
    }

    private static int LowerBound(CaptureItem[] sorted, CaptureItem item) => Bound(sorted, x => Compare(x, item) < 0);

    private static int UpperBound(CaptureItem[] sorted, CaptureItem item) => Bound(sorted, x => Compare(x, item) <= 0);

    private static int Bound(CaptureItem[] sorted, Func<CaptureItem, bool> before)
    {
        var low = 0;
        var high = sorted.Length;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (before(sorted[middle])) low = middle + 1;
            else high = middle;
        }
        return low;
    }

    private CaptureItem[] Trim(CaptureItem[] sorted)
    {
        var kept = Bound(sorted, x => x.Pinned) + (long)Limit;
        if (sorted.Length <= kept) return sorted;
        foreach (var item in sorted.AsSpan((int)kept)) Discard(item);
        return sorted[..(int)kept];
    }

    private void Settle()
    {
        if (pendingFiles.IsEmpty) return;
        List<Guid>? lost = null;
        CaptureItem[]? next = null;
        foreach (var (id, file) in pendingFiles)
        {
            if (file.Failed)
            {
                (lost ??= []).Add(id);
            }
            else if (file.Hash is { } hash)
            {
                next ??= [.. items];
                var at = Array.FindIndex(next, x => x.Id == id);
                if (at >= 0) next[at] = next[at] with { ContentHash = hash };
                pendingFiles.TryRemove(id, out _);
            }
        }
        if (next is not null) items = next;
        if (lost is null) return;
        foreach (var item in items.Where(x => lost.Contains(x.Id))) Discard(item);
        Commit(Array.FindAll(items, x => !lost.Contains(x.Id)));
    }

    private void Commit(CaptureItem[] next, PendingFile? file = null)
    {
        items = next;
        writer.Write(next, file, doomed);
        doomed.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Discard(CaptureItem item)
    {
        doomed.Add(MarkupPath(item.Id));
        doomed.Add(PreviewPath(item.Id));
        if (item.FileName is not null) doomed.Add(Path.Combine(FilesDirectory, item.FileName));
        pendingFiles.TryRemove(item.Id, out _);
        sizes.Remove(item.Id);
    }

    private void Load()
    {
        if (!File.Exists(HistoryPath)) return;
        try
        {
            items = Sorted(HistoryJson.Decode(File.ReadAllBytes(HistoryPath)));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            LogLoadFailed(logger, HistoryPath, error);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not write capture file {Path}")]
    private static partial void LogFileWriteFailed(ILogger logger, string path, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not read capture file {Path}")]
    private static partial void LogFileReadFailed(ILogger logger, string path, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not read history {Path}")]
    private static partial void LogLoadFailed(ILogger logger, string path, Exception error);
}
