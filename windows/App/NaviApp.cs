using System.Windows;
using Navi.Core;
using Forms = System.Windows.Forms;

namespace Navi.App;

public sealed class NaviApp : IDisposable
{
    private static readonly HashSet<MenuCommand> Built =
        [MenuCommand.CaptureArea, MenuCommand.CaptureFullscreen, MenuCommand.Settings, MenuCommand.Quit];

    private static readonly HashSet<NaviAction> BuiltKeys =
        [NaviAction.CaptureArea, NaviAction.CaptureFullscreen, NaviAction.MenuAtMouse];

    private static readonly TimeSpan MenuFade = TimeSpan.FromMilliseconds(150);

    private readonly Application application;
    private readonly SettingsStore settings;
    private readonly Inbox inbox;
    private readonly Updater updater;
    private TrayIcon? tray;
    private HotKeys? hotKeys;
    private KeyboardHook? keyboardHook;
    private NaviPopup? open;
    private SettingsWindow? settingsWindow;
    private AreaOverlay? overlay;

    public NaviApp(Application application)
    {
        this.application = application ?? throw new ArgumentNullException(nameof(application));
        var directory = NaviPaths.DataDirectory(Program.IsDev);
        settings = new SettingsStore(directory);
        inbox = new Inbox(directory);
        updater = new Updater(application.Shutdown);
    }

    public void Start()
    {
        tray = new TrayIcon(NaviPaths.AppName(Program.IsDev));
        tray.Clicked += (_, at) => Toggle(() => ShowMenu(at));
        hotKeys = new HotKeys();
        hotKeys.Pressed += (_, action) => OnHotKey(action);
        keyboardHook = new KeyboardHook(application.Dispatcher);
        keyboardHook.Pressed += (_, action) => OnHotKey(action);
        RegisterHotKeys();
        StartupRegistration.Apply(settings.Current.StartWithWindows);
        settings.Changed += OnSettingsChanged;
        updater.Start();
    }

    public void Dispose()
    {
        settings.Changed -= OnSettingsChanged;
        updater.Dispose();
        open?.Close();
        settingsWindow?.Close();
        overlay?.Close();
        keyboardHook?.Dispose();
        hotKeys?.Dispose();
        tray?.Dispose();
    }

    private void OnSettingsChanged(object? sender, NaviSettings next)
    {
        StartupRegistration.Apply(next.StartWithWindows);
        RegisterHotKeys();
    }

    private void RegisterHotKeys()
    {
        if (hotKeys is null || keyboardHook is null) return;
        hotKeys.UnregisterAll();
        var plan = HotKeyPlan.For(settings.Current, BuiltKeys);
        foreach (var key in plan.Where(k => k.Route == KeyRoute.HotKey)) hotKeys.Register(key.Action, key.Shortcut);
        keyboardHook.Set(plan.Where(k => k.Route == KeyRoute.Hook).Select(k => (k.Action, k.Shortcut)));
    }

    private void OnHotKey(NaviAction action)
    {
        switch (action)
        {
            case NaviAction.MenuAtMouse:
                Toggle(() => ShowMenu(Forms.Cursor.Position));
                break;
            case NaviAction.CaptureArea:
                open?.CloseAll();
                CaptureArea();
                break;
            case NaviAction.CaptureFullscreen:
                open?.CloseAll();
                CaptureFullscreen();
                break;
            default:
                break;
        }
    }

    private void CaptureArea()
    {
        if (overlay is not null) return;
        var screen = ScreenCapture.VirtualScreen;
        var frozen = ScreenCapture.Grab(screen);
        var next = new AreaOverlay(frozen, screen);
        next.Selected += (_, rect) =>
        {
            using var shot = ScreenCapture.Crop(frozen, rect);
            Keep(shot);
        };
        next.FormClosed += (_, _) =>
        {
            if (overlay == next) overlay = null;
            next.Dispose();
            frozen.Dispose();
        };
        overlay = next;
        next.Show();
    }

    private void CaptureFullscreen()
    {
        if (overlay is not null) return;
        using var shot = ScreenCapture.Grab(ScreenCapture.DisplayUnderMouse);
        Keep(shot);
    }

    private void Keep(System.Drawing.Bitmap shot)
    {
        var png = ScreenCapture.Png(shot);
        inbox.AddFile(png, "png", CaptureKind.Screenshot, deduplicate: false);
        if (settings.Current.CopyToClipboard) ScreenCapture.CopyToClipboard(shot, png);
    }

    private static void AfterMenuCloses(Action action)
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = MenuFade };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };
        timer.Start();
    }

    private void Toggle(Action show)
    {
        if (open is { IsVisible: true })
        {
            open.CloseAll();
            return;
        }
        show();
    }

    private void ShowMenu(System.Drawing.Point at)
    {
        var state = new MenuState(settings.Current.ShortcutStyle, IsRecording: false, HasPins: false);
        var menu = new MenuPanel(NaviMenuModel.Build(state), Built.Contains, Run);
        Present(menu, at);
    }

    private void ShowSettings(SettingsPage? page = null)
    {
        if (settingsWindow is null)
        {
            var window = new SettingsWindow(settings, inbox, updater.CheckNow);
            window.Closed += (_, _) => { if (settingsWindow == window) settingsWindow = null; };
            settingsWindow = window;
        }
        settingsWindow.Open(page);
    }

    private void Present(NaviPopup popup, System.Drawing.Point at)
    {
        open?.CloseAll();
        open = popup;
        popup.Closed += (_, _) => { if (open == popup) open = null; };
        popup.ShowAt(at, PopupAnchor.AboveLeft);
    }

    private void Run(MenuCommand command)
    {
        switch (command)
        {
            case MenuCommand.CaptureArea:
                AfterMenuCloses(CaptureArea);
                break;
            case MenuCommand.CaptureFullscreen:
                AfterMenuCloses(CaptureFullscreen);
                break;
            case MenuCommand.Settings:
                application.Dispatcher.BeginInvoke(() => ShowSettings());
                break;
            case MenuCommand.Quit:
                application.Shutdown();
                break;
            default:
                ErrorLog.Write($"{command} is not built yet on Windows");
                break;
        }
    }
}
