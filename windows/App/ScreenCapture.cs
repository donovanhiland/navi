using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using Navi.Core;
using Forms = System.Windows.Forms;

namespace Navi.App;

public static class ScreenCapture
{
    public static PixelRect VirtualScreen => ToPixelRect(Forms.SystemInformation.VirtualScreen);

    public static PixelRect DisplayUnderMouse => ToPixelRect(Forms.Screen.FromPoint(Forms.Cursor.Position).Bounds);

    public static Bitmap Grab(PixelRect rect)
    {
        var bitmap = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        var target = graphics.GetHdc();
        var screen = Native.GetDC(IntPtr.Zero);
        try
        {
            if (!Native.BitBlt(target, 0, 0, rect.Width, rect.Height, screen, rect.X, rect.Y, Native.SrcCopy | Native.CaptureBlt))
            {
                ErrorLog.Write($"BitBlt failed with error {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()}");
            }
        }
        finally
        {
            _ = Native.ReleaseDC(IntPtr.Zero, screen);
            graphics.ReleaseHdc(target);
        }
        return bitmap;
    }

    public static Bitmap Crop(Bitmap source, PixelRect rect)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.Clone(new Rectangle(rect.X, rect.Y, rect.Width, rect.Height), PixelFormat.Format32bppArgb);
    }

    public static byte[] Png(Bitmap bitmap)
    {
        ArgumentNullException.ThrowIfNull(bitmap);
        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    public static void CopyToClipboard(Bitmap bitmap, byte[] png)
    {
        var data = new Forms.DataObject();
        data.SetImage(bitmap);
        data.SetData("PNG", false, new MemoryStream(png));
        try
        {
            Forms.Clipboard.SetDataObject(data, copy: true, retryTimes: 5, retryDelay: 100);
        }
        catch (System.Runtime.InteropServices.ExternalException error)
        {
            ErrorLog.Write($"Could not copy the shot: {error.Message}");
        }
    }

    private static PixelRect ToPixelRect(Rectangle r) => new(r.X, r.Y, r.Width, r.Height);
}
