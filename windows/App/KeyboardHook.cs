using System.Runtime.InteropServices;
using System.Windows.Threading;
using Navi.Core;

namespace Navi.App;

public sealed class KeyboardHook : IDisposable
{
    private const uint InjectedFlag = 0x10;
    private const uint WmApply = 0x8001;

    private static KeyboardHook? active;

    private readonly Dispatcher dispatcher;
    private readonly HashSet<uint> swallowed = [];
    private readonly Thread thread;
    private readonly ManualResetEventSlim ready = new();
    private volatile List<(NaviAction Action, KeyModifiers Modifiers, uint VirtualKey)> keys = [];
    private uint threadId;
    private volatile uint talkKey;
    private volatile bool captureEscape;
    private bool talkHeld;
    private IntPtr handle;

    public KeyboardHook(Dispatcher dispatcher)
    {
        this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        thread = new Thread(Run) { IsBackground = true, Name = "Navi keyboard hook", Priority = ThreadPriority.Highest };
        thread.Start();
        ready.Wait();
    }

    public event EventHandler<NaviAction>? Pressed;

    public static long LastPressedAt { get; private set; }

    public event EventHandler<bool>? TalkKey;

    public event EventHandler? Escape;

    public bool CaptureEscape
    {
        get => captureEscape;
        set => captureEscape = value;
    }

    public void SetTalkKey(uint virtualKey)
    {
        talkKey = virtualKey;
        Native.PostThreadMessage(threadId, WmApply, IntPtr.Zero, IntPtr.Zero);
    }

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
        Native.PostThreadMessage(threadId, WmApply, IntPtr.Zero, IntPtr.Zero);
    }

    public void Dispose()
    {
        keys = [];
        Native.PostThreadMessage(threadId, Native.WmQuit, IntPtr.Zero, IntPtr.Zero);
        thread.Join(TimeSpan.FromSeconds(1));
        ready.Dispose();
    }

    private void Run()
    {
        threadId = Native.GetCurrentThreadId();
        Native.PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
        ready.Set();
        while (Native.GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            if (message.Message == WmApply) Apply();
        }
        Uninstall();
    }

    private void Apply()
    {
        swallowed.Clear();
        if (keys.Count == 0 && talkKey == 0) Uninstall();
        else Install();
    }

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
    private static unsafe IntPtr Callback(int code, IntPtr message, IntPtr data)
    {
        var hook = active;
        if (code >= 0 && hook is not null)
        {
            try
            {
                if (hook.Handle(message.ToInt32(), *(Native.KeyboardHookData*)data)) return 1;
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
        if (talkKey != 0 && vk == talkKey)
        {
            if (down && !talkHeld)
            {
                talkHeld = true;
                dispatcher.BeginInvoke(DispatcherPriority.Send, () => TalkKey?.Invoke(this, true));
            }
            else if (up)
            {
                talkHeld = false;
                dispatcher.BeginInvoke(DispatcherPriority.Send, () => TalkKey?.Invoke(this, false));
            }
            return true;
        }
        if (CaptureEscape && vk == 0x1B)
        {
            if (down) dispatcher.BeginInvoke(DispatcherPriority.Send, () => Escape?.Invoke(this, EventArgs.Empty));
            return true;
        }
        if (up && swallowed.Remove(vk)) return true;
        var current = keys;
        if (current.Count == 0) return false;
        var held = HeldModifiers();
        foreach (var (action, modifiers, key) in current)
        {
            if (key != vk || modifiers != held) continue;
            if (down)
            {
                if (!swallowed.Add(vk)) return true;
            }
            LastPressedAt = Timing.Now;
            if (held.HasFlag(KeyModifiers.Win)) Native.TapMaskKey();
            dispatcher.BeginInvoke(DispatcherPriority.Send, () => Pressed?.Invoke(this, action));
            return true;
        }
        return false;
    }
}
