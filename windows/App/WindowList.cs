using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Navi.Core;

namespace Navi.App;

public static unsafe partial class WindowList
{
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const long StyleChild = 0x40000000;
    private const long ExToolWindow = 0x00000080;
    private const long ExTransparent = 0x00000020;
    private const long ExLayered = 0x00080000;
    private const long ExNoActivate = 0x08000000;
    private const int DwmCloaked = 14;
    private const int DwmFrameBounds = 9;

    private static readonly ConcurrentDictionary<int, string> AppNames = new();
    private static List<IntPtr>? collecting;

    public static IReadOnlyList<OnScreenWindow> TopToBottom(PixelRect screen)
    {
        var own = Environment.ProcessId;
        var handles = new List<IntPtr>(256);
        collecting = handles;
        try
        {
            EnumWindows(&Collect, IntPtr.Zero);
        }
        finally
        {
            collecting = null;
        }
        var windows = new List<OnScreenWindow>();
        foreach (var handle in handles)
        {
            if (!Native.IsWindowVisible(handle) || IsIconic(handle)) continue;
            var style = (long)Native.GetWindowLong(handle, GwlStyle);
            var ex = (long)Native.GetWindowLong(handle, GwlExStyle);
            if ((style & StyleChild) != 0 || (ex & ExTransparent) != 0) continue;
            var className = ClassName(handle);
            var shell = className is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
            if (!shell && ((ex & ExToolWindow) != 0 || (ex & ExNoActivate) != 0)) continue;
            if (className is "Progman" or "WorkerW") continue;
            if (IsCloaked(handle)) continue;
            if ((ex & ExLayered) != 0 && IsInvisibleLayered(handle)) continue;
            _ = GetWindowThreadProcessId(handle, out var pid);
            if (pid == own) continue;
            if (!FrameBounds(handle, out var bounds)) continue;
            var clipped = Clip(bounds, screen);
            if (clipped.Width < 8 || clipped.Height < 8) continue;
            windows.Add(new OnScreenWindow(handle, clipped, pid, Title(handle)));
        }
        return windows;
    }

    public static string? CachedAppName(int processId) => AppNames.TryGetValue(processId, out var name) ? name : null;

    public static void Prefetch(IEnumerable<OnScreenWindow> windows)
    {
        var missing = windows.Select(w => w.ProcessId).Distinct().Where(pid => !AppNames.ContainsKey(pid)).ToList();
        if (missing.Count == 0) return;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            foreach (var pid in missing) AppName(pid);
        });
    }

    public static string AppName(int processId) => AppNames.GetOrAdd(processId, static pid =>
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            var path = process.MainModule?.FileName;
            if (path is not null)
            {
                var description = FileVersionInfo.GetVersionInfo(path).FileDescription;
                if (!string.IsNullOrWhiteSpace(description)) return description.Trim();
            }
            return process.ProcessName;
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return "Window";
        }
    });

    private static PixelRect Clip(PixelRect r, PixelRect screen)
    {
        var x = Math.Max(r.X, screen.X);
        var y = Math.Max(r.Y, screen.Y);
        var right = Math.Min(r.Right, screen.Right);
        var bottom = Math.Min(r.Bottom, screen.Bottom);
        return right <= x || bottom <= y ? default : new PixelRect(x, y, right - x, bottom - y);
    }

    [UnmanagedCallersOnly]
    private static int Collect(IntPtr handle, IntPtr state)
    {
        collecting?.Add(handle);
        return 1;
    }

    private static bool IsCloaked(IntPtr handle)
    {
        int cloaked;
        return DwmGetWindowAttribute(handle, DwmCloaked, &cloaked, sizeof(int)) >= 0 && cloaked != 0;
    }

    private static bool IsInvisibleLayered(IntPtr handle)
    {
        byte alpha;
        uint flags;
        return GetLayeredWindowAttributes(handle, IntPtr.Zero, &alpha, &flags) && (flags & 0x2) != 0 && alpha == 0;
    }

    private static bool FrameBounds(IntPtr handle, out PixelRect bounds)
    {
        Native.WindowRect rect;
        if (DwmGetWindowAttribute(handle, DwmFrameBounds, &rect, sizeof(Native.WindowRect)) < 0 && !Native.GetWindowRect(handle, out rect))
        {
            bounds = default;
            return false;
        }
        bounds = new PixelRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
        return !bounds.IsEmpty;
    }

    private static string ClassName(IntPtr handle)
    {
        var buffer = stackalloc char[128];
        var length = GetClassName(handle, buffer, 128);
        return new string(buffer, 0, Math.Max(0, length));
    }

    private static string Title(IntPtr handle)
    {
        var buffer = stackalloc char[256];
        var length = GetWindowText(handle, buffer, 256);
        return new string(buffer, 0, Math.Max(0, length));
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumWindows(delegate* unmanaged<IntPtr, IntPtr, int> callback, IntPtr state);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(IntPtr handle);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr handle, out int processId);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static partial int GetClassName(IntPtr handle, char* name, int length);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowTextW")]
    private static partial int GetWindowText(IntPtr handle, char* text, int length);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLayeredWindowAttributes(IntPtr handle, IntPtr key, byte* alpha, uint* flags);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(IntPtr handle, int attribute, void* value, int size);
}
