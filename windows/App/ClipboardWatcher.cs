using System.Runtime.InteropServices;
using System.Windows.Interop;
using Navi.Core;

namespace Navi.App;

public sealed unsafe partial class ClipboardWatcher : IDisposable
{
    private const int WmClipboardUpdate = 0x031D;
    private const uint CfUnicodeText = 13;
    private const uint CfDibV5 = 17;

    public static readonly uint OwnFormat = Native.RegisterClipboardFormat("Navi.Own");
    private static readonly uint PngFormat = Native.RegisterClipboardFormat("PNG");
    private static readonly uint ExcludeFormat = Native.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint IgnoreFormat = Native.RegisterClipboardFormat("Clipboard Viewer Ignore");
    private static readonly uint HistoryFormat = Native.RegisterClipboardFormat("CanIncludeInClipboardHistory");

    private readonly HwndSource window;
    private readonly Inbox inbox;
    private readonly Queue<PendingImage> pending = new();
    private uint lastSequence;

    public ClipboardWatcher(Inbox inbox)
    {
        this.inbox = inbox ?? throw new ArgumentNullException(nameof(inbox));
        window = new HwndSource(new HwndSourceParameters("Navi clipboard") { Width = 0, Height = 0, WindowStyle = 0 });
        window.AddHook(Hook);
        if (!AddClipboardFormatListener(window.Handle)) ErrorLog.Write($"Could not watch the clipboard (error {Marshal.GetLastPInvokeError()})");
    }

    public IntPtr Handle => window.Handle;

    public void Settle()
    {
        while (pending.TryDequeue(out var image)) Add(image);
    }

    public void Dispose()
    {
        Settle();
        RemoveClipboardFormatListener(window.Handle);
        window.RemoveHook(Hook);
        window.Dispose();
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmClipboardUpdate) return IntPtr.Zero;
        handled = true;
        var sequence = Native.GetClipboardSequenceNumber();
        if (sequence == lastSequence) return IntPtr.Zero;
        lastSequence = sequence;
        try
        {
            Read();
        }
#pragma warning disable CA1031
        catch (Exception error)
#pragma warning restore CA1031
        {
            ErrorLog.Write(error);
        }
        return IntPtr.Zero;
    }

    private void Read()
    {
        if (IsClipboardFormatAvailable(OwnFormat) || IsClipboardFormatAvailable(ExcludeFormat) || IsClipboardFormatAvailable(IgnoreFormat)) return;
        var app = SourceApp();
        string? text = null;
        byte[]? png = null;
        byte[]? dib = null;
        if (!Open()) return;
        try
        {
            if (IsClipboardFormatAvailable(HistoryFormat) && ReadDword(HistoryFormat) == 0) return;
            if (IsClipboardFormatAvailable(CfUnicodeText)) text = ReadText();
            else if (IsClipboardFormatAvailable(PngFormat)) png = ReadBytes(PngFormat);
            else if (IsClipboardFormatAvailable(Native.CfDib) || IsClipboardFormatAvailable(CfDibV5)) dib = ReadBytes(Native.CfDib);
        }
        finally
        {
            Native.CloseClipboard();
        }
        if (text is not null)
        {
            inbox.AddText(text, CaptureKind.Text, app);
            return;
        }
        if (png is { Length: > 0 }) inbox.AddFile(png, "png", CaptureKind.Image, app);
        if (dib is null) return;
        var image = new PendingImage(Task.Run(() => Encode(dib)), app, DateTimeOffset.UtcNow);
        pending.Enqueue(image);
        image.Png.ContinueWith(_ => window.Dispatcher.BeginInvoke(AddFinished), TaskScheduler.Default);
    }

    private void AddFinished()
    {
        while (pending.TryPeek(out var image) && image.Png.IsCompleted) Add(pending.Dequeue());
    }

    private void Add(PendingImage image)
    {
        try
        {
            if (image.Png.GetAwaiter().GetResult() is { Length: > 0 } png) inbox.AddFile(png, "png", CaptureKind.Image, image.App, now: image.At);
        }
#pragma warning disable CA1031
        catch (Exception error)
#pragma warning restore CA1031
        {
            ErrorLog.Write(error);
        }
    }

    private static byte[]? Encode(byte[] dib)
    {
        if (Decode(dib) is not { } image) return null;
        fixed (byte* pixels = image.Pixels) return PngEncoder.EncodeBgra((nint)pixels, image.Width, image.Height, image.Width * 4);
    }

    private static bool Open()
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (Native.OpenClipboard(IntPtr.Zero)) return true;
            Thread.Sleep(15);
        }
        return false;
    }

    private static string? SourceApp()
    {
        var owner = GetClipboardOwner();
        if (owner == IntPtr.Zero) owner = GetForegroundWindow();
        if (owner == IntPtr.Zero) return null;
        _ = GetWindowThreadProcessId(owner, out var pid);
        return pid == 0 || pid == Environment.ProcessId ? null : WindowList.AppName(pid);
    }

    private static uint ReadDword(uint format)
    {
        var handle = GetClipboardData(format);
        if (handle == IntPtr.Zero || GlobalSize(handle) < 4) return 1;
        var pointer = GlobalLock(handle);
        if (pointer == IntPtr.Zero) return 1;
        try
        {
            return *(uint*)pointer;
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    private static string? ReadText()
    {
        var handle = GetClipboardData(CfUnicodeText);
        if (handle == IntPtr.Zero) return null;
        var pointer = GlobalLock(handle);
        if (pointer == IntPtr.Zero) return null;
        try
        {
            var max = (int)Math.Min((long)GlobalSize(handle) / 2, 50_000_000);
            var chars = new ReadOnlySpan<char>((void*)pointer, max);
            var end = chars.IndexOf('\0');
            return new string(end < 0 ? chars : chars[..end]);
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    private static byte[]? ReadBytes(uint format)
    {
        var handle = GetClipboardData(format);
        if (handle == IntPtr.Zero) return null;
        var pointer = GlobalLock(handle);
        if (pointer == IntPtr.Zero) return null;
        try
        {
            return new ReadOnlySpan<byte>((void*)pointer, (int)GlobalSize(handle)).ToArray();
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    private static (byte[] Pixels, int Width, int Height)? Decode(byte[] dib)
    {
        if (dib.Length < sizeof(Native.BitmapInfoHeader)) return null;
        fixed (byte* pointer = dib)
        {
            var size = (long)dib.Length;
            var header = *(Native.BitmapInfoHeader*)pointer;
            var width = header.Width;
            var height = Math.Abs(header.Height);
            var bottomUp = header.Height > 0;
            if (width <= 0 || height <= 0 || width > 32768 || height > 32768) return null;
            if (header.BitCount is not (24 or 32) || header.Compression is not (0 or 3)) return null;
            var masks = header.Compression == 3 && header.Size == 40 ? 12 : 0;
            var palette = header.ClrUsed * 4;
            var bits = pointer + header.Size + masks + palette;
            var stride = ((width * header.BitCount) + 31) / 32 * 4;
            if (header.Size + masks + palette + ((long)stride * height) > size) return null;
            var pixels = new byte[width * height * 4];
            var opaque = header.BitCount == 24 || AllAlphaZero(bits, stride, width, height);
            for (var y = 0; y < height; y++)
            {
                var row = bits + ((long)(bottomUp ? height - 1 - y : y) * stride);
                for (var x = 0; x < width; x++)
                {
                    var o = ((y * width) + x) * 4;
                    var p = row + (x * (header.BitCount / 8));
                    pixels[o] = p[0];
                    pixels[o + 1] = p[1];
                    pixels[o + 2] = p[2];
                    pixels[o + 3] = opaque ? (byte)255 : p[3];
                }
            }
            return (pixels, width, height);
        }
    }

    private static bool AllAlphaZero(byte* bits, int stride, int width, int height)
    {
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                if (bits[((long)y * stride) + (x * 4) + 3] != 0) return false;
            }
        }
        return true;
    }

    private sealed record PendingImage(Task<byte[]?> Png, string? App, DateTimeOffset At);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AddClipboardFormatListener(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RemoveClipboardFormatListener(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsClipboardFormatAvailable(uint format);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetClipboardData(uint format);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetClipboardOwner();

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr hwnd, out int processId);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GlobalLock(IntPtr memory);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(IntPtr memory);

    [LibraryImport("kernel32.dll")]
    private static partial nuint GlobalSize(IntPtr memory);
}
