using System.Buffers.Binary;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Navi.Core;

namespace Navi.App;

public sealed class HistoryThumbnails
{
    public const long MemoryLimit = 48L << 20;
    private const int MaxWidth = 440;
    private const int MaxHeight = 320;
    private const int MinWidth = 128;
    private static readonly int ParallelLoads = Math.Clamp(Environment.ProcessorCount / 2, 2, 8);

    private readonly Inbox inbox;
    private readonly Dispatcher dispatcher;
    private readonly Lock gate = new();
    private readonly Lock saving = new();
    private readonly Dictionary<Guid, Entry> entries = [];
    private readonly HashSet<Guid> loading = [];
    private readonly HashSet<Guid> failed = [];
    private readonly HashSet<Guid> checkedPreviews = [];
    private readonly Queue<CaptureItem> waiting = new();
    private readonly Queue<(CaptureItem Item, Loaded Loaded)> unsaved = new();
    private bool savingQueued;
    private int loaders;
    private long bytes;
    private long clock;

    public HistoryThumbnails(Inbox inbox)
    {
        this.inbox = inbox ?? throw new ArgumentNullException(nameof(inbox));
        dispatcher = Dispatcher.CurrentDispatcher;
    }

    public event EventHandler<Guid>? Ready;

    public long Bytes
    {
        get
        {
            lock (gate) return bytes;
        }
    }

    public BitmapSource? Get(CaptureItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        lock (gate)
        {
            if (entries.TryGetValue(item.Id, out var entry))
            {
                entry.Used = ++clock;
                return entry.Image;
            }
            if (item.FileName is null || failed.Contains(item.Id) || !loading.Add(item.Id)) return null;
            waiting.Enqueue(item);
            if (loaders >= ParallelLoads) return null;
            loaders++;
        }
        ThreadPool.QueueUserWorkItem(_ => LoadWaiting());
        return null;
    }

    public void Remember(Guid id, BitmapSource image)
    {
        ArgumentNullException.ThrowIfNull(image);
        Keep(id, image);
        var item = inbox.Items.FirstOrDefault(x => x.Id == id);
        if (item is not null) Task.Run(() => SaveRemembered(item, image));
    }

    public void Forget(Guid id)
    {
        lock (gate)
        {
            failed.Remove(id);
            if (entries.Remove(id, out var entry)) bytes -= entry.Bytes;
        }
    }

    public void RetryFailed()
    {
        lock (gate) failed.Clear();
    }

    public void Prefetch(IReadOnlyList<CaptureItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var recent = items.Take(HistoryPicker.MaxRows).Where(IsPicture).ToList();
        var older = items.Where(IsPicture).Take(HistoryPicker.MaxRows).Except(recent).ToList();
        lock (gate)
        {
            recent.RemoveAll(x => entries.ContainsKey(x.Id) || failed.Contains(x.Id));
            older.RemoveAll(x => entries.ContainsKey(x.Id) || failed.Contains(x.Id) || !checkedPreviews.Add(x.Id));
        }
        if (recent.Count == 0 && older.Count == 0) return;
        new Thread(() =>
        {
            foreach (var item in recent)
            {
                if (Claim(item)) Finish(item, Read(item));
            }
            foreach (var item in older) MakePreview(item);
        })
        { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Navi thumbnails" }.Start();
    }

    private bool Claim(CaptureItem item)
    {
        lock (gate) return !entries.ContainsKey(item.Id) && !failed.Contains(item.Id) && loading.Add(item.Id);
    }

    private static bool IsPicture(CaptureItem item) => item.Text is null && item.FileName is not null;

    private static bool IsVideo(string path) => path.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase);

    private void SaveRemembered(CaptureItem item, BitmapSource image)
    {
        try
        {
            var flat = Flatten(image);
            lock (saving)
            {
                if (!Swap(item.Id, image, flat) || inbox.FilePath(item) is not { } path || !File.Exists(path)) return;
                SavePreview(flat, path, inbox.PreviewPath(item.Id), File.GetLastWriteTimeUtc(path));
            }
        }
#pragma warning disable CA1031
        catch (Exception error)
#pragma warning restore CA1031
        {
            ErrorLog.Write(error);
        }
    }

    private bool Swap(Guid id, BitmapSource old, BitmapSource next)
    {
        lock (gate)
        {
            if (!entries.TryGetValue(id, out var entry) || !ReferenceEquals(entry.Image, old)) return false;
            Keep(id, next);
            return true;
        }
    }

    private void LoadWaiting()
    {
        while (true)
        {
            CaptureItem? item;
            lock (gate)
            {
                if (!waiting.TryDequeue(out item))
                {
                    loaders--;
                    return;
                }
            }
            Finish(item, Read(item));
        }
    }

    private Loaded? Read(CaptureItem item)
    {
        try
        {
            if (inbox.FilePath(item) is not { } path || !File.Exists(path)) return null;
            var stamp = File.GetLastWriteTimeUtc(path);
            if (ReadPreview(item.Id, path, stamp) is { } saved) return new Loaded(saved, null, stamp);
            if (IsVideo(path)) return null;
            var image = Decode(path, out var smaller);
            return new Loaded(image, smaller ? path : null, stamp);
        }
#pragma warning disable CA1031
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    private void Finish(CaptureItem item, Loaded? loaded)
    {
        lock (gate)
        {
            loading.Remove(item.Id);
            if (loaded is null) failed.Add(item.Id);
            else if (!entries.ContainsKey(item.Id)) Keep(item.Id, loaded.Image);
        }
        if (loaded is null) return;
        dispatcher.BeginInvoke(() => Ready?.Invoke(this, item.Id));
        if (loaded.SaveFrom is not null) SaveLater(item, loaded);
    }

    private void SaveLater(CaptureItem item, Loaded loaded)
    {
        lock (gate)
        {
            unsaved.Enqueue((item, loaded));
            if (savingQueued) return;
            savingQueued = true;
        }
        new Thread(SaveWaiting) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Navi thumbnail files" }.Start();
    }

    private void SaveWaiting()
    {
        while (true)
        {
            (CaptureItem Item, Loaded Loaded) next;
            lock (gate)
            {
                if (!unsaved.TryDequeue(out next))
                {
                    savingQueued = false;
                    return;
                }
            }
            lock (saving) SavePreview(next.Loaded.Image, next.Loaded.SaveFrom!, inbox.PreviewPath(next.Item.Id), next.Loaded.Stamp);
        }
    }

    private void MakePreview(CaptureItem item)
    {
        try
        {
            if (inbox.FilePath(item) is not { } path || IsVideo(path) || !File.Exists(path)) return;
            var stamp = File.GetLastWriteTimeUtc(path);
            var preview = inbox.PreviewPath(item.Id);
            if (File.Exists(preview) && File.GetLastWriteTimeUtc(preview) == stamp) return;
            var image = Decode(path, out var smaller);
            if (!smaller) return;
            lock (saving) SavePreview(image, path, preview, stamp);
        }
#pragma warning disable CA1031
        catch (Exception)
#pragma warning restore CA1031
        {
            lock (gate) failed.Add(item.Id);
        }
    }

    private void Keep(Guid id, BitmapSource image)
    {
        lock (gate)
        {
            failed.Remove(id);
            if (entries.Remove(id, out var old)) bytes -= old.Bytes;
            var entry = new Entry(image, (long)image.PixelWidth * image.PixelHeight * 4) { Used = ++clock };
            entries[id] = entry;
            bytes += entry.Bytes;
            while (bytes > MemoryLimit && entries.Count > 1)
            {
                var oldest = entries.MinBy(x => x.Value.Used);
                entries.Remove(oldest.Key);
                bytes -= oldest.Value.Bytes;
            }
        }
    }

    private BitmapImage? ReadPreview(Guid id, string path, DateTime stamp)
    {
        var preview = inbox.PreviewPath(id);
        if (!File.Exists(preview) || (!IsVideo(path) && File.GetLastWriteTimeUtc(preview) != stamp)) return null;
        try
        {
            return Decode(preview, out _);
        }
#pragma warning disable CA1031
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    private static BitmapImage Decode(string path, out bool smaller)
    {
        var data = File.ReadAllBytes(path);
        var width = TargetWidth(data);
        smaller = width > 0;
        using var stream = new MemoryStream(data);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        if (smaller) image.DecodePixelWidth = width;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static int TargetWidth(ReadOnlySpan<byte> data)
    {
        if (data.Length < 24 || !data[..8].SequenceEqual<byte>([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return MaxWidth;
        var width = BinaryPrimitives.ReadInt32BigEndian(data[16..]);
        var height = BinaryPrimitives.ReadInt32BigEndian(data[20..]);
        if (width <= 0 || height <= 0) return MaxWidth;
        var target = (int)Math.Min(MaxWidth, Math.Max(MinWidth, (long)MaxHeight * width / height));
        return target < width ? target : 0;
    }

    private static BitmapSource Flatten(BitmapSource image)
    {
        if (image is not TransformedBitmap) return image;
        var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var stride = converted.PixelWidth * 4;
        var pixels = new byte[stride * converted.PixelHeight];
        converted.CopyPixels(pixels, stride, 0);
        var flat = BitmapSource.Create(converted.PixelWidth, converted.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        flat.Freeze();
        return flat;
    }

    private static unsafe void SavePreview(BitmapSource image, string source, string preview, DateTime stamp)
    {
        var temp = preview + ".tmp";
        try
        {
            if (!File.Exists(source) || File.GetLastWriteTimeUtc(source) != stamp) return;
            var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            var stride = converted.PixelWidth * 4;
            var pixels = new byte[stride * converted.PixelHeight];
            converted.CopyPixels(pixels, stride, 0);
            byte[] png;
            fixed (byte* pointer = pixels) png = PngEncoder.EncodeBgra((nint)pointer, converted.PixelWidth, converted.PixelHeight, stride);
            File.WriteAllBytes(temp, png);
            File.SetLastWriteTimeUtc(temp, stamp);
            File.Move(temp, preview, overwrite: true);
            if (!File.Exists(source)) File.Delete(preview);
        }
#pragma warning disable CA1031
        catch (Exception error)
#pragma warning restore CA1031
        {
            ErrorLog.Write(error);
        }
    }

    private sealed record Loaded(BitmapSource Image, string? SaveFrom, DateTime Stamp);

    private sealed class Entry(BitmapSource image, long bytes)
    {
        public BitmapSource Image { get; } = image;

        public long Bytes { get; } = bytes;

        public long Used { get; set; }
    }
}
