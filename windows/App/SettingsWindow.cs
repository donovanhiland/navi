using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Navi.Core;

namespace Navi.App;

public sealed class SettingsWindow : Window
{
    private static readonly string[] StyleLabels = ["Windows", "Mac-style"];
    private static readonly string[] TalkKeyLabels = ["Right Alt", "Right Ctrl"];

    private readonly SettingsStore store;
    private readonly Inbox inbox;
    private readonly Action checkForUpdates;
    private readonly StackPanel sidebar = new() { Margin = new Thickness(8, 12, 8, 8) };
    private readonly StackPanel page = new() { Margin = new Thickness(24, 16, 24, 24) };
    private readonly DispatcherTimer nameSave = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private SettingsPage current = SettingsPage.Capture;
    private NaviTextBox? nameBox;
    private bool cleared;

    public SettingsWindow(SettingsStore store, Inbox inbox, Action checkForUpdates)
    {
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.inbox = inbox ?? throw new ArgumentNullException(nameof(inbox));
        this.checkForUpdates = checkForUpdates ?? throw new ArgumentNullException(nameof(checkForUpdates));
        Title = "Navi Settings";
        Width = NaviTheme.SettingsWindowWidth;
        Height = NaviTheme.SettingsWindowHeight;
        MinWidth = NaviTheme.SettingsWindowWidth - 100;
        MinHeight = NaviTheme.SettingsWindowHeight - 80;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = NaviTheme.WindowBackground;
        Foreground = NaviTheme.Text;
        FontFamily = NaviTheme.Font;
        FontSize = NaviTheme.FontSize;
        Content = Layout();
        SourceInitialized += (_, _) => Native.UseDarkTitleBar(new WindowInteropHelper(this).Handle);
        Activated += (_, _) => Render();
        PreviewKeyDown += OnKey;
        store.Changed += OnSettingsChanged;
        Closed += (_, _) =>
        {
            SaveName();
            store.Changed -= OnSettingsChanged;
        };
        nameSave.Tick += (_, _) => SaveName();
        Render();
    }

    public void Open(SettingsPage? at)
    {
        if (at is { } chosen) current = chosen;
        Render();
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    private Grid Layout()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NaviTheme.SettingsSidebarWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var side = new Border { Background = NaviTheme.Sidebar, Child = sidebar };
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = page };
        Grid.SetColumn(scroll, 1);
        grid.Children.Add(side);
        grid.Children.Add(scroll);
        return grid;
    }

    private void OnSettingsChanged(object? sender, NaviSettings settings) => Dispatcher.BeginInvoke(() =>
    {
        if (nameBox is { IsKeyboardFocusWithin: true }) return;
        Render();
    });

    private void OnKey(object sender, KeyEventArgs e)
    {
        var ctrlW = e.Key == Key.W && Keyboard.Modifiers == ModifierKeys.Control;
        if (e.Key != Key.Escape && !ctrlW) return;
        e.Handled = true;
        Close();
    }

    private void Render()
    {
        if (nameBox is not null) SaveName();
        nameBox = null;
        RenderSidebar();
        page.Children.Clear();
        page.Children.Add(new TextBlock
        {
            Text = SettingsPages.Title(current),
            FontSize = NaviTheme.PageTitleSize,
            FontWeight = FontWeights.Medium,
            Margin = new Thickness(4, 0, 0, 16),
        });
        switch (current)
        {
            case SettingsPage.Capture: CapturePage(); break;
            case SettingsPage.TalkToType: TalkToTypePage(); break;
            case SettingsPage.History: HistoryPage(); break;
            case SettingsPage.General: GeneralPage(); break;
            case SettingsPage.Permissions: PermissionsPage(); break;
            case SettingsPage.About: AboutPage(); break;
            default: throw new InvalidOperationException($"No page for {current}");
        }
    }

    private void RenderSidebar()
    {
        sidebar.Children.Clear();
        var micMissing = !MicrophoneAccess.IsAllowed();
        foreach (var item in SettingsPages.All)
        {
            sidebar.Children.Add(SidebarRow(item, showsBadge: item == SettingsPage.Permissions && micMissing));
        }
    }

    private Border SidebarRow(SettingsPage item, bool showsBadge)
    {
        var selected = item == current;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock { Text = Glyph(item), FontFamily = NaviTheme.Icons, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Foreground = NaviTheme.Dim });
        var title = new TextBlock { Text = SettingsPages.Title(item), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(title, 1);
        grid.Children.Add(title);
        if (showsBadge)
        {
            var badge = new Ellipse { Width = 7, Height = 7, Fill = NaviTheme.Warning, VerticalAlignment = VerticalAlignment.Center, ToolTip = "A permission is off" };
            Grid.SetColumn(badge, 2);
            grid.Children.Add(badge);
        }
        var row = new Border
        {
            CornerRadius = new CornerRadius(NaviTheme.RowRadius),
            Padding = new Thickness(10, 7, 10, 7),
            Margin = new Thickness(0, 0, 0, 2),
            Background = selected ? NaviTheme.ButtonFill : Brushes.Transparent,
            Child = grid,
        };
        AutomationName(row, SettingsPages.Title(item));
        row.MouseEnter += (_, _) => { if (!selected) row.Background = NaviTheme.RowHover; };
        row.MouseLeave += (_, _) => { if (!selected) row.Background = Brushes.Transparent; };
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            current = item;
            Render();
        };
        return row;
    }

    private static string Glyph(SettingsPage item) => item switch
    {
        SettingsPage.Capture => "",
        SettingsPage.TalkToType => "",
        SettingsPage.History => "",
        SettingsPage.General => "",
        SettingsPage.Permissions => "",
        SettingsPage.About => "",
        _ => string.Empty,
    };

    private void CapturePage()
    {
        var s = store.Current;
        Group("Keys",
            Toggle("Use PrtSc and Win+Shift+S", "Navi takes the Windows screenshot keys while it runs", s.BorrowScreenshotKeys, x => x with { BorrowScreenshotKeys = !x.BorrowScreenshotKeys }),
            Segments("Shortcut Style", StyleLabels, (int)s.ShortcutStyle, x => x with { ShortcutStyle = Next(x.ShortcutStyle) }));
        Group("After a shot",
            Toggle("Copy to Clipboard", null, s.CopyToClipboard, x => x with { CopyToClipboard = !x.CopyToClipboard }),
            Toggle("Mark Up Before Copying", "Area shots open the markup tools in place", s.EditAfterCapture, x => x with { EditAfterCapture = !x.EditAfterCapture }));
        Group("While capturing",
            Toggle("Hide Desktop Icons", "Leaves desktop icons out of shots; they hide for a moment while Navi takes the shot", s.HideDesktopIcons, x => x with { HideDesktopIcons = !x.HideDesktopIcons }));
        var folder = CaptureFiles.SaveFolder(s.SaveFolder, ScreenCapture.ScreenshotsFolder(), Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        if (s.SaveFolder is not null)
        {
            var reset = PanelRows.SmallButton("Reset");
            reset.Margin = new Thickness(0, 0, 6, 0);
            reset.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                store.Update(x => x with { SaveFolder = null });
            };
            buttons.Children.Add(reset);
        }
        buttons.Children.Add(PanelRows.SmallButton("Change…"));
        Group("Saving",
            Row("Save Folder", folder, buttons, ChooseSaveFolder));
        Group("Recording",
            Toggle("Record Computer Audio", "Sound playing on this PC goes into recordings", s.RecordComputerAudio, x => x with { RecordComputerAudio = !x.RecordComputerAudio }),
            Toggle("Record Microphone", "Also the Mic button in the record bar", s.RecordMicrophone, x => x with { RecordMicrophone = !x.RecordMicrophone }),
            Toggle("Show Clicks in Recordings", "A ring where you click", s.RecordShowClicks, x => x with { RecordShowClicks = !x.RecordShowClicks }));
    }

    private void TalkToTypePage()
    {
        var s = store.Current;
        Group(null,
            Toggle($"Hold {TalkKeyLabels[(int)s.TalkKey]} to Talk", "Let go and Navi types what you said", s.TalkToType, x => x with { TalkToType = !x.TalkToType }),
            Segments("Talk Key", TalkKeyLabels, (int)s.TalkKey, x => x with { TalkKey = Next(x.TalkKey) }));
        if (!SettingsPages.ShowsTalkToTypeOptions(s)) return;
        Group("Options",
            Toggle("Tap Key to Start and Stop", "One tap locks; the next press types", s.TapToStartAndStop, x => x with { TapToStartAndStop = !x.TapToStartAndStop }),
            Toggle("Show Words While Talking", "Live words in the pill", s.ShowWordsWhileTalking, x => x with { ShowWordsWhileTalking = !x.ShowWordsWhileTalking }),
            Toggle("Keep Microphone Ready", "Faster start; the microphone stays on", s.KeepMicrophoneReady, x => x with { KeepMicrophoneReady = !x.KeepMicrophoneReady }),
            Toggle("Better Cleanup", "1 GB download", s.BetterCleanup, x => x with { BetterCleanup = !x.BetterCleanup }));
    }

    private void HistoryPage()
    {
        var s = store.Current;
        var change = PanelRows.SmallButton("Change…");
        change.Opacity = 0.5;
        change.ToolTip = "Changing the history key is not built yet";
        var shortcut = new StackPanel { Orientation = Orientation.Horizontal };
        shortcut.Children.Add(PanelRows.Shortcut(KeyMap.Get(s.ShortcutStyle, NaviAction.OpenHistory).Display));
        shortcut.Children.Add(change);
        Group(null,
            Row("Open History", null, shortcut, onClick: null),
            Row("Clear History", "Pinned items stay", PanelRows.SmallButton(cleared ? "Cleared" : "Clear"), ClearHistory));
    }

    private void GeneralPage()
    {
        var s = store.Current;
        Group(null,
            Toggle("Start with Windows", null, s.StartWithWindows, x => x with { StartWithWindows = !x.StartWithWindows }));
    }

    private void PermissionsPage()
    {
        var mic = MicrophoneAccess.IsAllowed();
        var status = PanelRows.Shortcut(mic ? "Allowed" : "Off");
        status.Foreground = mic ? NaviTheme.Good : NaviTheme.Warning;
        Group(null, Row("Microphone", "Talk to type", status, MicrophoneAccess.OpenSettings));
        page.Children.Add(Note("Screen capture, paste, and the keyboard need no permission on Windows."));
    }

    private void AboutPage()
    {
        var s = store.Current;
        Group(null,
            Row("Version", null, PanelRows.Shortcut(AppVersion()), onClick: null),
            Row("Updates", null, PanelRows.SmallButton("Check Now"), checkForUpdates));
        var name = new NaviTextBox(s.UsageName, "Optional") { Width = 200, MaxLength = TelemetryLog.MaxNameLength };
        name.TextChanged += (_, _) =>
        {
            nameSave.Stop();
            nameSave.Start();
        };
        name.LostKeyboardFocus += (_, _) => SaveName();
        name.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            SaveName();
            Keyboard.ClearFocus();
        };
        nameBox = name;
        Group("Usage",
            Toggle("Share Usage", UsageSharing.Detail, s.ShareUsage, x => x with { ShareUsage = !x.ShareUsage, AskedAboutUsage = true }),
            Row("Name", "Shown with your usage. Leave it empty to show as Anonymous.", name, onClick: null));
    }

    private void SaveName()
    {
        nameSave.Stop();
        if (nameBox is null) return;
        var name = TelemetryLog.CleanName(nameBox.Text);
        if (name == store.Current.UsageName) return;
        store.Update(x => x with { UsageName = name });
    }

    internal static string AppVersion()
    {
        var info = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;
        var plus = info.IndexOf('+', StringComparison.Ordinal);
        return plus < 0 ? info : info[..plus];
    }

    private void Group(string? header, params UIElement[] rows)
    {
        if (header is not null)
        {
            page.Children.Add(new TextBlock { Text = header, FontWeight = FontWeights.Medium, Foreground = NaviTheme.SectionTitle, Margin = new Thickness(4, 4, 0, 6) });
        }
        var stack = new StackPanel();
        for (var i = 0; i < rows.Length; i++)
        {
            if (i > 0) stack.Children.Add(new Border { Height = 1, Background = NaviTheme.Divider, Margin = new Thickness(12, 0, 12, 0) });
            stack.Children.Add(rows[i]);
        }
        page.Children.Add(new Border
        {
            Background = NaviTheme.Group,
            BorderBrush = NaviTheme.SurfaceEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(NaviTheme.GroupRadius),
            Margin = new Thickness(0, 0, 0, 18),
            Child = stack,
        });
    }

    private static TextBlock Note(string text) => new()
    {
        Text = text,
        Foreground = NaviTheme.SectionTitle,
        FontSize = NaviTheme.SmallFontSize,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(4, -10, 0, 0),
    };

    private static Border Row(string title, string? detail, UIElement? right, Action? onClick)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title });
        if (detail is not null)
        {
            text.Children.Add(new TextBlock { Text = detail, Foreground = NaviTheme.Dim, FontSize = NaviTheme.SmallFontSize, TextWrapping = TextWrapping.Wrap });
        }
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(text);
        if (right is not null)
        {
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);
        }
        var row = new Border
        {
            MinHeight = 44,
            Padding = new Thickness(12, 8, 12, 8),
            CornerRadius = new CornerRadius(NaviTheme.GroupRadius),
            Background = Brushes.Transparent,
            Child = grid,
        };
        AutomationName(row, title);
        if (onClick is null) return row;
        row.MouseEnter += (_, _) => row.Background = NaviTheme.RowHover;
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
        return row;
    }

    private Border Toggle(string title, string? detail, bool isOn, Func<NaviSettings, NaviSettings> flip)
    {
        var sw = new NaviSwitch(isOn);
        return Row(title, detail, sw, () =>
        {
            sw.Apply(!isOn);
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(160) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                store.Update(flip);
            };
            timer.Start();
        });
    }

    private Border Segments(string title, IReadOnlyList<string> labels, int selected, Func<NaviSettings, NaviSettings> next) =>
        Row(title, null, new NaviSegments(labels, selected), () => store.Update(next));

    private static void AutomationName(FrameworkElement element, string name) =>
        System.Windows.Automation.AutomationProperties.SetName(element, name);

    private static ShortcutStyle Next(ShortcutStyle style) => style == ShortcutStyle.Windows ? ShortcutStyle.MacStyle : ShortcutStyle.Windows;

    private static TalkKey Next(TalkKey key) => key == TalkKey.RightAlt ? TalkKey.RightCtrl : TalkKey.RightAlt;

    private void ChooseSaveFolder()
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "Where Save puts shots and recordings",
            UseDescriptionForTitle = true,
            SelectedPath = store.Current.SaveFolder ?? ScreenCapture.ScreenshotsFolder() ?? string.Empty,
        };
        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK) store.Update(x => x with { SaveFolder = dialog.SelectedPath });
    }

    private void ClearHistory()
    {
        inbox.ClearUnpinned();
        cleared = true;
        Render();
    }
}
