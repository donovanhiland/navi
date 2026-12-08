using System.Runtime.InteropServices;
using Navi.Core;

namespace Navi.App;

public static unsafe partial class WindowShot
{
    private const uint RenderFullContent = 2;

    public static Frame? TryGrab(IntPtr window, PixelRect visible)
    {
        if (!Native.GetWindowRect(window, out var outer)) return null;
        var width = outer.Right - outer.Left;
        var height = outer.Bottom - outer.Top;
        if (width <= 0 || height <= 0 || width > 16384 || height > 16384) return null;
        using var whole = Frame.Blank(width, height);
        if (!PrintWindow(window, whole.Dc, RenderFullContent)) return null;
        Native.GdiFlush();
        var x = visible.X - outer.Left;
        var y = visible.Y - outer.Top;
        if (x < 0 || y < 0 || x + visible.Width > width || y + visible.Height > height) return null;
        if (LooksBlank(whole, x, y, visible.Width, visible.Height)) return null;
        var shot = Frame.Blank(visible.Width, visible.Height);
        Native.BitBlt(shot.Dc, 0, 0, visible.Width, visible.Height, whole.Dc, x, y, Native.SrcCopy);
        Native.GdiFlush();
        return shot;
    }

    private static bool LooksBlank(Frame frame, int x, int y, int width, int height)
    {
        var first = Pixel(frame, x + (width / 2), y + (height / 2));
        for (var i = 1; i < 16; i++)
        {
            for (var j = 1; j < 16; j++)
            {
                if (Pixel(frame, x + (width * i / 16), y + (height * j / 16)) != first) return false;
            }
        }
        return true;
    }

    private static uint Pixel(Frame frame, int x, int y) =>
        *(uint*)((byte*)frame.Bits + ((long)y * frame.Stride) + (x * 4L)) & 0xFFFFFF;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
}
