using System.Runtime.InteropServices;

namespace Navi.App;

public static partial class DesktopIcons
{
    public static T WhileHidden<T>(bool hide, Func<bool, T> grab)
    {
        ArgumentNullException.ThrowIfNull(grab);
        var icons = hide ? Find() : IntPtr.Zero;
        if (icons == IntPtr.Zero || !IsWindowVisible(icons)) return grab(false);
        ShowWindow(icons, 0);
        try
        {
            for (var i = 0; i < 20 && IsWindowVisible(icons); i++) Thread.Sleep(5);
            _ = DwmFlush();
            _ = DwmFlush();
            Thread.Sleep(20);
            return grab(true);
        }
        finally
        {
            ShowWindow(icons, 5);
        }
    }

    private static IntPtr Find()
    {
        var view = FindWindowEx(FindWindow("Progman", null), IntPtr.Zero, "SHELLDLL_DefView", null);
        var worker = IntPtr.Zero;
        while (view == IntPtr.Zero)
        {
            worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null);
            if (worker == IntPtr.Zero) return IntPtr.Zero;
            view = FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
        }
        return FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
    }

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindow(string? className, string? title);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? className, string? title);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(IntPtr hWnd, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr hWnd);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmFlush();
}
