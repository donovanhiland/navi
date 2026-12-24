using Microsoft.Extensions.Logging;

namespace Navi.Core;

internal sealed partial class HistoryWriter(string directory, ILogger logger, Action settle)
{
    private const int ChunkBytes = 256 * 1024;

    private readonly Lock gate = new();
    private readonly Lock disk = new();
    private readonly HistoryEncoder encoder = new();
    private readonly Dictionary<Guid, PendingFile> unresolved = [];
    private readonly List<string> doomed = [];
    private readonly List<Task> hashing = [];
    private CaptureItem[]? pending;
    private CaptureItem[] newest = [];
    private List<PendingFile> pendingFiles = [];
    private List<string> pendingDoomed = [];
    private bool drainQueued;
    private CaptureItem[]? unsaved;
    private byte[]? chunk;

    private string HistoryPath => Path.Combine(directory, "history.json");

    public void Write(CaptureItem[] items, PendingFile? file, List<string> deleting)
    {
        lock (gate)
        {
            pending = items;
            newest = items;
            pendingDoomed.AddRange(deleting);
            if (file is not null) pendingFiles.Add(file);
            if (file is { IsWrite: false }) hashing.Add(Task.Run(() => HashFromDisk(file)));
            QueueDrain();
        }
    }

    public void Flush()
    {
        Drain();
        Task[] waiting;
        lock (gate) waiting = [.. hashing];
        if (waiting.Length > 0)
        {
            Task.WaitAll(waiting);
            Drain();
        }
        lock (disk)
        {
            if (unsaved is { } items && Persist(items)) DeleteDoomed();
        }
    }

    private void QueueDrain()
    {
        if (drainQueued) return;
        drainQueued = true;
        ThreadPool.UnsafeQueueUserWorkItem(static writer => writer.Drain(), this, preferLocal: false);
    }

    private void HashFromDisk(PendingFile file)
    {
        try
        {
            file.HashFromDisk();
        }
#pragma warning disable CA1031
        catch (Exception error)
#pragma warning restore CA1031
        {
            LogHashFailed(logger, file.Path, error);
        }
        lock (gate)
        {
            hashing.RemoveAll(x => x.IsCompleted);
            if (file.Hash is null) return;
            pending ??= newest;
            QueueDrain();
        }
    }

    private void Drain()
    {
        lock (disk)
        {
            while (true)
            {
                CaptureItem[] items;
                List<PendingFile> files;
                lock (gate)
                {
                    if (pending is null)
                    {
                        drainQueued = false;
                        return;
                    }
                    items = pending;
                    files = pendingFiles;
                    doomed.AddRange(pendingDoomed);
                    pending = null;
                    pendingFiles = [];
                    pendingDoomed = [];
                }
                unsaved = items;
#pragma warning disable CA1031
                try
                {
                    foreach (var file in files) Finish(file);
                    if (Persist(items)) DeleteDoomed();
                }
                catch (Exception error)
                {
                    LogSaveFailed(logger, HistoryPath, error);
                }
#pragma warning restore CA1031
            }
        }
    }

    private void Finish(PendingFile file)
    {
        unresolved[file.Id] = file;
        if (!file.IsWrite) return;
        file.Finish();
        if (!file.Failed) return;
        LogFileWriteFailed(logger, file.Path, file.Error);
        file.Owner?.Post(static state => ((Action)state!)(), settle);
    }

    private bool Persist(CaptureItem[] items)
    {
        var temp = HistoryPath + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            var pieces = encoder.Encode(Resolve(items));
            WritePieces(temp, pieces);
            File.Move(temp, HistoryPath, overwrite: true);
            unsaved = null;
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            LogSaveFailed(logger, HistoryPath, error);
            return false;
        }
    }

    private IReadOnlyList<CaptureItem> Resolve(CaptureItem[] items)
    {
        if (unresolved.Count == 0) return items;
        var resolved = new List<CaptureItem>(items.Length);
        var waiting = new HashSet<Guid>();
        foreach (var item in items)
        {
            if (item.ContentHash.Length > 0 || !unresolved.TryGetValue(item.Id, out var file))
            {
                resolved.Add(item);
                continue;
            }
            waiting.Add(item.Id);
            if (!file.Failed) resolved.Add(file.Hash is { } hash ? item with { ContentHash = hash } : item);
        }
        foreach (var id in unresolved.Keys.Where(x => !waiting.Contains(x)).ToList()) unresolved.Remove(id);
        return resolved;
    }

    private void WritePieces(string path, List<byte[]> pieces)
    {
        chunk ??= new byte[ChunkBytes];
        using var handle = File.OpenHandle(path, FileMode.Create, FileAccess.Write, FileShare.None);
        var offset = 0L;
        var used = 0;
        chunk[used++] = (byte)'[';
        for (var i = 0; i < pieces.Count; i++)
        {
            var piece = pieces[i];
            if (used + piece.Length + 2 > chunk.Length)
            {
                RandomAccess.Write(handle, chunk.AsSpan(0, used), offset);
                offset += used;
                used = 0;
            }
            if (i > 0) chunk[used++] = (byte)',';
            if (piece.Length + 2 > chunk.Length)
            {
                if (used > 0) RandomAccess.Write(handle, chunk.AsSpan(0, used), offset);
                offset += used;
                used = 0;
                RandomAccess.Write(handle, piece, offset);
                offset += piece.Length;
                continue;
            }
            piece.CopyTo(chunk, used);
            used += piece.Length;
        }
        chunk[used++] = (byte)']';
        RandomAccess.Write(handle, chunk.AsSpan(0, used), offset);
    }

    private void DeleteDoomed()
    {
        foreach (var path in doomed)
        {
            try
            {
                if (path.EndsWith(".navi", StringComparison.Ordinal) && Directory.Exists(path)) Directory.Delete(path, recursive: true);
                else if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                LogDeleteFailed(logger, path, error);
            }
        }
        doomed.Clear();
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not write capture file {Path}")]
    private static partial void LogFileWriteFailed(ILogger logger, string path, Exception? error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not hash capture file {Path}")]
    private static partial void LogHashFailed(ILogger logger, string path, Exception error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete {Path}")]
    private static partial void LogDeleteFailed(ILogger logger, string path, Exception error);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not save history {Path}")]
    private static partial void LogSaveFailed(ILogger logger, string path, Exception error);
}
