using System.Numerics;
using System.Runtime.InteropServices;
using Navi.Core;
using Forms = System.Windows.Forms;

namespace Navi.App;

public sealed unsafe class Frame : IDisposable
{
    private readonly IntPtr bitmap;
    private readonly IntPtr previous;

    private Frame(int width, int height)
    {
        Width = width;
        Height = height;
        Stride = width * 4;
        var info = new Native.BitmapInfoHeader
        {
            Size = (uint)sizeof(Native.BitmapInfoHeader),
            Width = width,
            Height = -height,
            Planes = 1,
            BitCount = 32,
        };
        bitmap = Native.CreateDIBSection(IntPtr.Zero, info, 0, out var bits, IntPtr.Zero, 0);
        if (bitmap == IntPtr.Zero) throw new InvalidOperationException($"Could not make a {width}×{height} frame (error {Marshal.GetLastPInvokeError()})");
        Bits = bits;
        Dc = Native.CreateCompatibleDC(IntPtr.Zero);
        previous = Native.SelectObject(Dc, bitmap);
    }

    public int Width { get; }

    public int Height { get; }

    public int Stride { get; }

    public IntPtr Bits { get; }

    public IntPtr Dc { get; }

    public static Frame Grab(PixelRect rect, bool fresh = false)
    {
        var frame = new Frame(rect.Width, rect.Height);
        frame.Fill(rect, fresh);
        return frame;
    }

    public static Frame Blank(int width, int height) => new(width, height);

    public void Fill(PixelRect rect, bool fresh = false)
    {
        if (fresh || !ScreenGrabber.TryGrab(rect, this)) BitBltFrom(rect);
    }

    public static Frame GrabWithGdi(PixelRect rect)
    {
        var frame = new Frame(rect.Width, rect.Height);
        frame.BitBltFrom(rect);
        return frame;
    }

    private void BitBltFrom(PixelRect rect)
    {
        var frame = this;
        var screen = Native.GetDC(IntPtr.Zero);
        try
        {
            if (!Native.BitBlt(frame.Dc, 0, 0, rect.Width, rect.Height, screen, rect.X, rect.Y, Native.SrcCopy | Native.CaptureBlt))
            {
                ErrorLog.Write($"BitBlt failed with error {Marshal.GetLastPInvokeError()}");
            }
            Native.GdiFlush();
        }
        finally
        {
            _ = Native.ReleaseDC(IntPtr.Zero, screen);
        }
    }

    public Frame Dimmed(int keep)
    {
        var dim = new Frame(Width, Height);
        var source = (byte*)Bits;
        var target = (byte*)dim.Bits;
        var length = (long)Stride * Height;
        var chunk = 1L << 20;
        var count = (int)((length + chunk - 1) / chunk);
        Parallel.For(0, count, i =>
        {
            var start = i * chunk;
            var n = (int)Math.Min(chunk, length - start);
            Scale(new ReadOnlySpan<byte>(source + start, n), new Span<byte>(target + start, n), (ushort)keep);
        });
        return dim;
    }

    public byte[] Png(PixelRect rect) =>
        PngEncoder.EncodeBgra(Bits + ((nint)rect.Y * Stride) + (rect.X * 4), rect.Width, rect.Height, Stride);

    public (byte[] Pixels, int Width, int Height) Thumbnail(PixelRect rect, int maxWidth, int maxHeight)
    {
        var factor = Math.Min(1.0, Math.Min((double)maxWidth / rect.Width, (double)maxHeight / rect.Height));
        var width = Math.Max(1, (int)(rect.Width * factor));
        var height = Math.Max(1, (int)(rect.Height * factor));
        var output = new byte[width * height * 4];
        var bits = (byte*)Bits;
        var stride = Stride;
        Parallel.For(0, height, y =>
        {
            var y0 = rect.Y + (int)((long)y * rect.Height / height);
            var y1 = Math.Max(y0 + 1, rect.Y + (int)((long)(y + 1) * rect.Height / height));
            for (var x = 0; x < width; x++)
            {
                var x0 = rect.X + (int)((long)x * rect.Width / width);
                var x1 = Math.Max(x0 + 1, rect.X + (int)((long)(x + 1) * rect.Width / width));
                int b = 0, g = 0, r = 0, n = 0;
                for (var sy = y0; sy < y1; sy++)
                {
                    var row = bits + ((long)sy * stride);
                    for (var sx = x0; sx < x1; sx++)
                    {
                        var p = row + (sx * 4);
                        b += p[0];
                        g += p[1];
                        r += p[2];
                        n++;
                    }
                }
                var o = ((y * width) + x) * 4;
                output[o] = (byte)(b / n);
                output[o + 1] = (byte)(g / n);
                output[o + 2] = (byte)(r / n);
                output[o + 3] = 255;
            }
        });
        return (output, width, height);
    }

    public void CopyRows(PixelRect rect, Span<byte> target, bool bottomUp)
    {
        var rowBytes = rect.Width * 4;
        var mask = new Vector<uint>(0xFF000000);
        for (var y = 0; y < rect.Height; y++)
        {
            var source = new ReadOnlySpan<uint>((byte*)Bits + ((long)(rect.Y + y) * Stride) + (rect.X * 4), rect.Width);
            var row = bottomUp ? rect.Height - 1 - y : y;
            var output = MemoryMarshal.Cast<byte, uint>(target.Slice(row * rowBytes, rowBytes));
            var i = 0;
            for (; i <= source.Length - Vector<uint>.Count; i += Vector<uint>.Count)
            {
                (new Vector<uint>(source[i..]) | mask).CopyTo(output[i..]);
            }
            for (; i < source.Length; i++) output[i] = source[i] | 0xFF000000;
        }
    }

    public void Dispose()
    {
        Native.SelectObject(Dc, previous);
        Native.DeleteDC(Dc);
        Native.DeleteObject(bitmap);
    }

    private static void Scale(ReadOnlySpan<byte> source, Span<byte> target, ushort keep)
    {
        var factor = new Vector<ushort>(keep);
        var i = 0;
        for (; i <= source.Length - Vector<byte>.Count; i += Vector<byte>.Count)
        {
            Vector.Widen(new Vector<byte>(source[i..]), out var low, out var high);
            Vector.Narrow((low * factor) >> 8, (high * factor) >> 8).CopyTo(target[i..]);
        }
        for (; i < source.Length; i++) target[i] = (byte)((source[i] * keep) >> 8);
    }
}

public static class ScreenCapture
{
    public static PixelRect VirtualScreen => ToPixelRect(Forms.SystemInformation.VirtualScreen);

    public static PixelRect DisplayUnderMouse => ToPixelRect(Forms.Screen.FromPoint(Forms.Cursor.Position).Bounds);

    public static PixelRect DisplayOf(PixelRect rect) =>
        ToPixelRect(Forms.Screen.FromRectangle(new System.Drawing.Rectangle(rect.X, rect.Y, rect.Width, rect.Height)).Bounds);

    public static string? ScreenshotsFolder()
    {
        var id = new Guid("b7bede81-df94-4682-a7d8-57a52620b86f");
        return Native.KnownFolder(id);
    }

    private static PixelRect ToPixelRect(System.Drawing.Rectangle r) => new(r.X, r.Y, r.Width, r.Height);
}

public sealed class ClipboardShot
{
    private static readonly uint PngFormat = Native.RegisterClipboardFormat("PNG");

    private IntPtr dib;
    private IntPtr png;

    private ClipboardShot(IntPtr dib, IntPtr png)
    {
        this.dib = dib;
        this.png = png;
    }

    public static unsafe ClipboardShot Prepare(Frame frame, PixelRect rect)
    {
        ArgumentNullException.ThrowIfNull(frame);
        var header = sizeof(Native.BitmapInfoHeader);
        var pixels = rect.Width * rect.Height * 4;
        var dib = Native.GlobalBytes(header + pixels, target =>
        {
            var info = new Native.BitmapInfoHeader
            {
                Size = (uint)header,
                Width = rect.Width,
                Height = rect.Height,
                Planes = 1,
                BitCount = 32,
                SizeImage = (uint)pixels,
            };
            MemoryMarshal.Write(target, in info);
            frame.CopyRows(rect, target[header..], bottomUp: true);
        });
        return new ClipboardShot(dib, IntPtr.Zero);
    }

    public static unsafe ClipboardShot FromPng(byte[] png)
    {
        ArgumentNullException.ThrowIfNull(png);
        using var stream = new System.IO.MemoryStream(png);
        var decoder = new System.Windows.Media.Imaging.PngBitmapDecoder(stream, System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        var source = new System.Windows.Media.Imaging.FormatConvertedBitmap(decoder.Frames[0], System.Windows.Media.PixelFormats.Bgra32, null, 0);
        var width = source.PixelWidth;
        var height = source.PixelHeight;
        var pixels = new byte[width * height * 4];
        source.CopyPixels(pixels, width * 4, 0);
        var header = sizeof(Native.BitmapInfoHeader);
        var dib = Native.GlobalBytes(header + pixels.Length, target =>
        {
            var info = new Native.BitmapInfoHeader { Size = (uint)header, Width = width, Height = height, Planes = 1, BitCount = 32, SizeImage = (uint)pixels.Length };
            MemoryMarshal.Write(target, in info);
            for (var y = 0; y < height; y++) pixels.AsSpan(y * width * 4, width * 4).CopyTo(target.Slice(header + ((height - 1 - y) * width * 4), width * 4));
        });
        return new ClipboardShot(dib, Native.GlobalBytes(png.Length, target => png.CopyTo(target)));
    }

    public uint Sequence { get; private set; }

    public static void AddPng(IntPtr owner, uint sequence, byte[] png)
    {
        ArgumentNullException.ThrowIfNull(png);
        if (Native.GetClipboardSequenceNumber() != sequence || !Open(owner)) return;
        var memory = Native.GlobalBytes(png.Length, target => png.CopyTo(target));
        try
        {
            if (Native.SetClipboardData(PngFormat, memory) != IntPtr.Zero) memory = IntPtr.Zero;
        }
        finally
        {
            Native.CloseClipboard();
            if (memory != IntPtr.Zero) Native.GlobalFree(memory);
        }
    }

    public void Set(IntPtr owner)
    {
        if (!Open(owner))
        {
            ErrorLog.Write($"Could not copy the shot: the clipboard is busy (error {Marshal.GetLastPInvokeError()})");
            Free();
            return;
        }
        try
        {
            Native.EmptyClipboard();
            if (dib != IntPtr.Zero && Native.SetClipboardData(Native.CfDib, dib) != IntPtr.Zero) dib = IntPtr.Zero;
            if (png != IntPtr.Zero && Native.SetClipboardData(PngFormat, png) != IntPtr.Zero) png = IntPtr.Zero;
            MarkOwn();
        }
        finally
        {
            Native.CloseClipboard();
            Sequence = Native.GetClipboardSequenceNumber();
            Free();
        }
    }

    public static void MarkOwn()
    {
        var marker = Native.GlobalBytes(1, target => target[0] = 1);
        if (Native.SetClipboardData(ClipboardWatcher.OwnFormat, marker) == IntPtr.Zero) Native.GlobalFree(marker);
    }

    public static void SetText(IntPtr owner, string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var bytes = (text.Length + 1) * 2;
        var memory = Native.GlobalBytes(bytes, target =>
        {
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(text.AsSpan()).CopyTo(target);
            target[^2] = 0;
            target[^1] = 0;
        });
        if (!Open(owner))
        {
            Native.GlobalFree(memory);
            return;
        }
        try
        {
            Native.EmptyClipboard();
            if (Native.SetClipboardData(13, memory) == IntPtr.Zero) Native.GlobalFree(memory);
            MarkOwn();
        }
        finally
        {
            Native.CloseClipboard();
        }
    }

    private static bool Open(IntPtr owner)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (Native.OpenClipboard(owner)) return true;
            Thread.Sleep(20);
        }
        return false;
    }

    private void Free()
    {
        if (dib != IntPtr.Zero) Native.GlobalFree(dib);
        if (png != IntPtr.Zero) Native.GlobalFree(png);
        dib = IntPtr.Zero;
        png = IntPtr.Zero;
    }
}
