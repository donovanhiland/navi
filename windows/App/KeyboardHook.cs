using System.Runtime.InteropServices;
using System.Windows.Threading;
using Navi.Core;

namespace Navi.App;

public sealed class KeyboardHook : IDisposable
{
    private const uint InjectedFlag = 0x10;

    private static KeyboardHook? active;

    private readonly Dispatcher dispatcher;
    private readonly HashSet<uint> swallowed = [];
    private List<(NaviAction Action, KeyModifiers Modifiers, uint VirtualKey)> keys = [];
    private IntPtr handle;

    public KeyboardHook(Dispatcher dispatcher)
    {
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
    }

    public event EventHandler<NaviAction>? Pressed;

    public void Set(IEnumerable<(NaviAction Action, Shortcut Shortcut)> shortcuts)
    {
        ArgumentNullException.ThrowIfNull(shortcuts);
        var next = new List<(NaviAction, KeyModifiers, uint)>();
        foreach (var (action, shortcut) in shortcuts)
        {
            if (HotKeys.TryVirtualKey(shortcut.Key, out var vk)) next.Add((action, shortcut.Modifiers, vk));
            else ErrorLog.Write($"No virtual key for {shortcut.Display}");
        }
        keys = next;
        swallowed.Clear();
        if (keys.Count == 0) Uninstall();
        else Install();
    }

    public void Dispose() => Uninstall();

    private unsafe void Install()
    {
        if (handle != IntPtr.Zero) return;
        active = this;
        handle = Native.SetWindowsHookEx(Native.WhKeyboardLl, &Callback, Native.GetModuleHandle(null), 0);
        if (handle == IntPtr.Zero)
        {
            ErrorLog.Write($"Could not install the keyboard hook (error {Marshal.GetLastPInvokeError()})");
            active = null;
        }
    }

    private void Uninstall()
    {
        if (handle == IntPtr.Zero) return;
        Native.UnhookWindowsHookEx(handle);
        handle = IntPtr.Zero;
        if (active == this) active = null;
    }

    [UnmanagedCallersOnly]
    private static IntPtr Callback(int code, IntPtr message, IntPtr data)
    {
        var hook = active;
        if (code >= 0 && hook is not null)
        {
            try
            {
                var info = Marshal.PtrToStructure<Native.KeyboardHookData>(data);
                if (hook.Handle(message.ToInt32(), info)) return 1;
            }
#pragma warning disable CA1031
            catch (Exception error)
#pragma warning restore CA1031
            {
                ErrorLog.Write(error);
            }
        }
        return Native.CallNextHookEx(IntPtr.Zero, code, message, data);
    }

    private static KeyModifiers HeldModifiers() =>
        (Native.IsDown(Native.VkControl) ? KeyModifiers.Ctrl : KeyModifiers.None)
        | (Native.IsDown(Native.VkMenu) ? KeyModifiers.Alt : KeyModifiers.None)
        | (Native.IsDown(Native.VkShift) ? KeyModifiers.Shift : KeyModifiers.None)
        | (Native.IsDown(Native.VkLWin) || Native.IsDown(Native.VkRWin) ? KeyModifiers.Win : KeyModifiers.None);

    private bool Handle(int message, Native.KeyboardHookData info)
    {
        if (info.VirtualKey == Native.VkMask && (info.Flags & InjectedFlag) != 0) return false;
        var down = message is Native.WmKeyDown or Native.WmSysKeyDown;
        var up = message is Native.WmKeyUp or Native.WmSysKeyUp;
        if (!down && !up) return false;
        var vk = info.VirtualKey;
        if (up && swallowed.Remove(vk)) return true;
        var held = HeldModifiers();
        foreach (var (action, modifiers, key) in keys)
        {
            if (key != vk || modifiers != held) continue;
            if (down)
            {
                if (!swallowed.Add(vk)) return true;
            }
            if (held.HasFlag(KeyModifiers.Win)) Native.TapMaskKey();
            dispatcher.BeginInvoke(() => Pressed?.Invoke(this, action));
            return true;
        }
        return false;
    }
}
