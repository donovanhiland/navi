using System.Runtime.InteropServices;

namespace Navi.App;

public sealed unsafe partial class ClipboardSnapshot
{
    private static readonly HashSet<uint> Handles = [2, 3, 9, 14, 0x80, 0x82, 0x83, 0x8E];
    private readonly List<(uint Format, byte[] Data)> items;

    private ClipboardSnapshot(List<(uint Format, byte[] Data)> items)
    {
        this.items = items;
    }

    public static ClipboardSnapshot? Take(IntPtr owner)
    {
        if (!Native.OpenClipboard(owner)) return null;
        var items = new List<(uint, byte[])>();
        try
        {
            uint format = 0;
            while ((format = EnumClipboardFormats(format)) != 0)
            {
                if (Handles.Contains(format) || format == ClipboardWatcher.OwnFormat) continue;
                var handle = GetClipboardData(format);
                if (handle == IntPtr.Zero) continue;
                var size = (long)GlobalSize(handle);
                if (size <= 0 || size > 256L * 1024 * 1024) continue;
                var pointer = GlobalLock(handle);
                if (pointer == IntPtr.Zero) continue;
                try
                {
                    items.Add((format, new ReadOnlySpan<byte>((void*)pointer, (int)size).ToArray()));
                }
                finally
                {
                    GlobalUnlock(handle);
                }
            }
        }
        finally
        {
            Native.CloseClipboard();
        }
        return items.Count == 0 ? null : new ClipboardSnapshot(items);
    }

    public void Restore(IntPtr owner)
    {
        if (!Native.OpenClipboard(owner)) return;
        try
        {
            Native.EmptyClipboard();
            foreach (var (format, data) in items)
            {
                var memory = Native.GlobalBytes(data.Length, target => data.CopyTo(target));
                if (memory != IntPtr.Zero && Native.SetClipboardData(format, memory) == IntPtr.Zero) Native.GlobalFree(memory);
            }
            ClipboardShot.MarkOwn();
        }
        finally
        {
            Native.CloseClipboard();
        }
    }

    [LibraryImport("user32.dll")]
    private static partial uint EnumClipboardFormats(uint format);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetClipboardData(uint format);

    [LibraryImport("kernel32.dll")]
    private static partial nuint GlobalSize(IntPtr memory);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GlobalLock(IntPtr memory);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(IntPtr memory);
}
