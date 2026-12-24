using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Navi.History.Bench;

internal static unsafe partial class HiddenDesktop
{
    private const string Name = "NaviHistoryBench";
    private const uint DesktopAccess = 0x01FF;
    private const int UseStdHandles = 0x100;

    public static int Run(IEnumerable<string> args)
    {
        var desktop = CreateDesktop(Name, null, IntPtr.Zero, 0, DesktopAccess, IntPtr.Zero);
        if (desktop == IntPtr.Zero) throw new Win32Exception();
        try
        {
            var command = string.Join(' ', args.Prepend(Environment.ProcessPath!).Select(x => $"\"{x}\"")) + '\0';
            fixed (char* name = Name)
            fixed (char* line = command.ToCharArray())
            {
                var startup = new StartupInfo { Size = sizeof(StartupInfo), Desktop = (IntPtr)name, Flags = UseStdHandles, Input = GetStdHandle(-10), Output = GetStdHandle(-11), Error = GetStdHandle(-12) };
                if (!CreateProcess(null, line, IntPtr.Zero, IntPtr.Zero, true, 0, IntPtr.Zero, null, &startup, out var created)) throw new Win32Exception();
                _ = WaitForSingleObject(created.Process, uint.MaxValue);
                GetExitCodeProcess(created.Process, out var code);
                CloseHandle(created.Process);
                CloseHandle(created.Thread);
                return code;
            }
        }
        finally
        {
            CloseDesktop(desktop);
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "CreateDesktopW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial IntPtr CreateDesktop(string name, string? device, IntPtr mode, uint flags, uint access, IntPtr security);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseDesktop(IntPtr desktop);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GetStdHandle(int which);

    [LibraryImport("kernel32.dll")]
    private static partial uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetExitCodeProcess(IntPtr process, out int code);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateProcessW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateProcess(string? application, char* command, IntPtr process, IntPtr thread, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint flags, IntPtr environment, string? directory, StartupInfo* startup, out ProcessInfo created);

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public IntPtr Reserved;
        public IntPtr Desktop;
        public IntPtr Title;
        public int X;
        public int Y;
        public int Width;
        public int Height;
        public int Columns;
        public int Rows;
        public int Fill;
        public int Flags;
        public short Show;
        public short ReservedCount;
        public IntPtr ReservedBytes;
        public IntPtr Input;
        public IntPtr Output;
        public IntPtr Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public IntPtr Process;
        public IntPtr Thread;
        public int ProcessId;
        public int ThreadId;
    }
}
