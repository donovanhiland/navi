using System.Runtime.InteropServices;
using Navi.Core;

namespace Navi.App;

internal static unsafe partial class PasteText
{
    private const int GwlStyle = -16;
    private const long EditMultiline = 0x4;

    public static string For(IntPtr window, string text)
    {
        if (!text.Contains('\n', StringComparison.Ordinal)) return text;
        return PasteLines.Joins(ClassName(window), FocusedField(window)) ? DictationFormatter.OneLine(text) : text.ReplaceLineEndings("\r\n");
    }

    private static PasteField FocusedField(IntPtr window)
    {
        var thread = GetWindowThreadProcessId(window, out _);
        var info = new GuiThreadInfo { Size = (uint)sizeof(GuiThreadInfo) };
        if (thread == 0 || !GetGUIThreadInfo(thread, ref info) || info.Focus == IntPtr.Zero) return new PasteField("", true);
        return new PasteField(ClassName(info.Focus), ((long)Native.GetWindowLong(info.Focus, GwlStyle) & EditMultiline) != 0);
    }

    private static string ClassName(IntPtr window)
    {
        var buffer = stackalloc char[256];
        var length = window == IntPtr.Zero ? 0 : GetClassName(window, buffer, 256);
        return new string(buffer, 0, length);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public uint Size;
        public uint Flags;
        public IntPtr Active;
        public IntPtr Focus;
        public IntPtr Capture;
        public IntPtr MenuOwner;
        public IntPtr MoveSize;
        public IntPtr Caret;
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static partial int GetClassName(IntPtr window, char* name, int capacity);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
}
