using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Navi.Core;
using Forms = System.Windows.Forms;

namespace Navi.App;

public sealed class HistoryPicker : Window
{
    private const int MaxRows = 60;
    private const int ThumbnailWidth = 440;
    private static readonly TimeSpan GraceAfterOpen = TimeSpan.FromMilliseconds(400);
    private const double SheetWidth = 400;
    private const double PreviewWidth = 240;
    private const double ListHeight = 300;

    private static readonly ConcurrentDictionary<Guid, BitmapSource> Thumbnails = new();
    private static readonly Brush SearchFill = Frozen(new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush TagFill = Frozen(new SolidColorBrush(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush MiniFill = Frozen(new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33)));
    private static readonly Brush Amber = Frozen(new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)));
    private static readonly Brush Placeholder = Frozen(new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)));

    private readonly Inbox inbox;
    private readonly Action<CaptureItem> paste;
    private readonly TextBox search = new();
    private readonly TextBlock hint = new() { Text = "Type to search", IsHitTestVisible = false };
    private readonly StackPanel chips = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 10, 6) };
    private readonly StackPanel rows = new();
    private readonly ScrollViewer scroller;
    private readonly Border preview;
    private readonly System.Drawing.Point anchor;
    private List<CaptureItem> shown = [];
    private HistoryScope scope = HistoryScope.All;
    private readonly HashSet<Guid> loading = [];
    private readonly IntPtr returnTo;
    private long placedAt;
    private int selected;
    private bool closing;

    public HistoryPicker(Inbox inbox, System.Drawing.Point anchor, IntPtr returnTo, Action<CaptureItem> paste)
    {
        this.returnTo = returnTo;
        this.inbox = inbox ?? throw new ArgumentNullException(nameof(inbox));
        this.paste = paste ?? throw new ArgumentNullException(nameof(paste));
        this.anchor = anchor;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -10000;
        Top = -10000;
        Opacity = 0;
        Title = "Navi History";
        FontFamily = NaviTheme.Font;
        FontSize = NaviTheme.FontSize;
        Foreground = NaviTheme.Text;

        search.Background = Brushes.Transparent;
        search.BorderThickness = new Thickness(0);
        search.Foreground = Brushes.White;
        search.CaretBrush = Brushes.White;
        search.FontSize = 13;
        search.Padding = new Thickness(6, 3, 6, 3);
        search.TextChanged += (_, _) =>
        {
            hint.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            selected = 0;
            Refresh();
        };
        hint.Foreground = Placeholder;
        hint.Margin = new Thickness(9, 3, 0, 0);
        var searchBox = new Border
        {
            Background = SearchFill,
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(10, 8, 10, 8),
            Child = new Grid { Children = { search, hint } },
        };
        scroller = new ScrollViewer
        {
            MaxHeight = ListHeight,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = rows,
        };
        var sheet = new Border
        {
            Width = SheetWidth,
            Background = NaviTheme.Surface,
            BorderBrush = NaviTheme.SurfaceEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(NaviTheme.PanelRadius),
            Padding = new Thickness(0, 0, 0, 6),
            Effect = Shadow(),
            Child = new StackPanel { Children = { searchBox, chips, scroller } },
        };
        preview = new Border
        {
            Width = PreviewWidth,
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Background = NaviTheme.Surface,
            BorderBrush = NaviTheme.SurfaceEdge,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(NaviTheme.PanelRadius),
            Padding = new Thickness(10),
            Effect = Shadow(),
        };
        Content = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14), Children = { sheet, preview } };
        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => Dispatcher.BeginInvoke(new Action(OnDeactivated));
        ContentRendered += (_, _) => Place();
        SourceInitialized += (_, _) => Native.HideFromCapture(new WindowInteropHelper(this).Handle);
        BuildChips();
        Refresh();
    }

    public static void Forget(Guid id) => Thumbnails.TryRemove(id, out _);

    protected override void OnClosed(EventArgs e)
    {
        closing = true;
        base.OnClosed(e);
    }

    private static DropShadowEffect Shadow() =>
        new() { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = 0.55, Color = Colors.Black };

    private static SolidColorBrush Frozen(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private void OnDeactivated()
    {
        if (closing) return;
        if (placedAt == 0 || System.Diagnostics.Stopwatch.GetElapsedTime(placedAt) < GraceAfterOpen)
        {
            Native.BringToFront(new WindowInteropHelper(this).Handle);
            search.Focus();
            return;
        }
        Close();
    }

    private void Place()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var dpi = VisualTreeHelper.GetDpi(this);
        var width = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
        var height = (int)Math.Ceiling((ListHeight + 140) * dpi.DpiScaleY);
        var shadow = (int)(14 * dpi.DpiScaleX);
        var area = Forms.Screen.FromPoint(anchor).WorkingArea;
        var x = Math.Clamp(anchor.X - (int)(40 * dpi.DpiScaleX) - shadow, area.Left - shadow, Math.Max(area.Left - shadow, area.Right - width + shadow));
        var y = Math.Clamp(anchor.Y - (int)(40 * dpi.DpiScaleY) - shadow, area.Top - shadow, Math.Max(area.Top - shadow, area.Bottom - height + shadow));
        Native.MoveWindow(handle, x, y);
        Opacity = 1;
        Activate();
        Native.BringToFront(handle);
        search.Focus();
        Keyboard.Focus(search);
        placedAt = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    private void BuildChips()
    {
        chips.Children.Clear();
        foreach (var each in HistoryView.Scopes)
        {
            var on = each == scope;
            var chip = new Border
            {
                Margin = new Thickness(0, 0, 6, 0),
                Padding = new Thickness(9, 2, 9, 3),
                CornerRadius = new CornerRadius(9),
                Background = on ? NaviTheme.Accent : NaviTheme.ButtonFill,
                Cursor = Cursors.Hand,
                Child = new TextBlock { Text = HistoryView.ScopeTitle(each), FontSize = NaviTheme.SmallFontSize, Foreground = on ? Brushes.White : NaviTheme.Text },
            };
            var target = each;
            chip.MouseLeftButtonUp += (_, _) => SetScope(target);
            chips.Children.Add(chip);
        }
    }

    private void SetScope(HistoryScope next)
    {
        scope = next;
        selected = 0;
        BuildChips();
        Refresh();
    }

    private void Refresh()
    {
        shown = HistoryView.Filter(inbox.Items, search.Text, scope).Take(MaxRows).ToList();
        selected = Math.Clamp(selected, 0, Math.Max(0, shown.Count - 1));
        rows.Children.Clear();
        if (shown.Count == 0)
        {
            rows.Children.Add(new TextBlock { Text = inbox.Items.Count == 0 ? "Copy something to see it here" : "No matches", Foreground = Placeholder, Margin = new Thickness(15, 4, 10, 6) });
        }
        for (var i = 0; i < shown.Count; i++) rows.Children.Add(Row(shown[i], i));
        ShowPreview();
    }

    private Border Row(CaptureItem item, int index)
    {
        var isImage = item.FileName is not null && item.Text is null;
        var on = index == selected;
        var line = new DockPanel { LastChildFill = true };
        if (index < 9)
        {
            var key = new TextBlock { Text = $"Ctrl+{index + 1}", FontSize = NaviTheme.SmallFontSize, Foreground = on ? Brushes.White : NaviTheme.Dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(key, Dock.Right);
            line.Children.Add(key);
        }
        if (item.Pinned)
        {
            var pin = new TextBlock { Text = "Pinned", FontSize = 11, Foreground = on ? Brushes.White : Amber, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(pin, Dock.Right);
            line.Children.Add(pin);
        }
        var tag = item.Kind switch
        {
            CaptureKind.Dictation => "Dictation",
            CaptureKind.Recording => "MP4",
            _ => null,
        };
        if (tag is not null)
        {
            var label = new Border { Background = TagFill, CornerRadius = new CornerRadius(3), Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = tag, FontSize = 10 } };
            DockPanel.SetDock(label, Dock.Right);
            line.Children.Add(label);
        }
        if (isImage)
        {
            var mini = new Border { Width = 64, Height = 38, CornerRadius = new CornerRadius(4), Background = MiniFill, Margin = new Thickness(0, 0, 8, 0), ClipToBounds = true, Child = new Image { Source = Thumbnail(item), Stretch = Stretch.UniformToFill } };
            DockPanel.SetDock(mini, Dock.Left);
            line.Children.Add(mini);
        }
        line.Children.Add(new TextBlock
        {
            Text = HistoryView.RowText(item),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = on ? Brushes.White : NaviTheme.Text,
        });
        var row = new Border
        {
            Height = isImage ? 46 : 26,
            Margin = new Thickness(5, 0, 5, 0),
            Padding = new Thickness(10, 0, 10, 0),
            CornerRadius = new CornerRadius(NaviTheme.RowRadius),
            Background = on ? NaviTheme.Accent : Brushes.Transparent,
            Cursor = Cursors.Hand,
            Child = line,
        };
        row.MouseEnter += (_, _) =>
        {
            if (selected == index) return;
            selected = index;
            Restyle();
        };
        row.MouseLeftButtonUp += (_, _) => Paste(item);
        return row;
    }

    private void Restyle()
    {
        rows.Children.Clear();
        for (var i = 0; i < shown.Count; i++) rows.Children.Add(Row(shown[i], i));
        if (rows.Children.Count > selected && rows.Children[selected] is FrameworkElement current) current.BringIntoView();
        ShowPreview();
    }

    private void ShowPreview()
    {
        if (shown.Count == 0)
        {
            preview.Visibility = Visibility.Collapsed;
            return;
        }
        preview.Visibility = Visibility.Visible;
        var item = shown[selected];
        var panel = new StackPanel();
        if (item.Text is null && item.FileName is not null)
        {
            panel.Children.Add(new Image { Source = Thumbnail(item), MaxHeight = 160, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left });
        }
        else
        {
            var text = item.Text ?? "";
            panel.Children.Add(new TextBlock { Text = text.Length > 1200 ? text[..1200] + "â€¦" : text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = NaviTheme.Text, MaxHeight = 220 });
        }
        var meta = HistoryView.KindTitle(item);
        if (!string.IsNullOrEmpty(item.SourceApp)) meta += $" from {item.SourceApp}";
        panel.Children.Add(new TextBlock
        {
            Text = $"{meta} Â· Enter pastes Â· Alt+P pins Â· Alt+Backspace deletes",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Foreground = Placeholder,
            Margin = new Thickness(0, 8, 0, 0),
        });
        preview.Child = panel;
    }

    public static void Remember(Guid id, BitmapSource thumbnail) => Thumbnails[id] = thumbnail;

    public static void Prefetch(Inbox inbox)
    {
        ArgumentNullException.ThrowIfNull(inbox);
        var wanted = inbox.Items.Take(MaxRows).Where(i => i.Text is null && i.FileName is not null && !Thumbnails.ContainsKey(i.Id))
            .Select(i => (i.Id, Path: inbox.FilePath(i))).ToList();
        if (wanted.Count == 0) return;
        var thread = new Thread(() =>
        {
            foreach (var (id, path) in wanted)
            {
                if (path is not null && Decode(path) is { } image) Thumbnails[id] = image;
            }
        })
        { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Navi thumbnails" };
        thread.Start();
    }

    private static BitmapImage? Decode(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = ThumbnailWidth;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception error) when (error is IOException or NotSupportedException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private BitmapSource? Thumbnail(CaptureItem item)
    {
        if (Thumbnails.TryGetValue(item.Id, out var cached)) return cached;
        var path = inbox.FilePath(item);
        if (path is null || !loading.Add(item.Id)) return null;
        Task.Run(() => Decode(path)).ContinueWith(task =>
        {
            if (task.Result is { } image) Thumbnails[item.Id] = image;
            if (!closing) Restyle();
        }, TaskScheduler.FromCurrentSynchronizationContext());
        return null;
    }

    private void Paste(CaptureItem item)
    {
        closing = true;
        Close();
        paste(item);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        switch (key)
        {
            case Key.Escape:
                closing = true;
                Close();
                if (returnTo != IntPtr.Zero) Native.BringToFront(returnTo);
                break;
            case Key.Down:
                if (shown.Count > 0) selected = Math.Min(shown.Count - 1, selected + 1);
                Restyle();
                break;
            case Key.Up:
                selected = Math.Max(0, selected - 1);
                Restyle();
                break;
            case Key.Enter:
                if (shown.Count > 0) Paste(shown[selected]);
                break;
            case Key.Tab:
                var index = HistoryView.Scopes.ToList().IndexOf(scope);
                var step = mods.HasFlag(ModifierKeys.Shift) ? -1 : 1;
                SetScope(HistoryView.Scopes[(index + step + HistoryView.Scopes.Count) % HistoryView.Scopes.Count]);
                break;
            case >= Key.D1 and <= Key.D9 when mods == ModifierKeys.Control:
                var n = key - Key.D1;
                if (n < shown.Count) Paste(shown[n]);
                break;
            case Key.P when mods == ModifierKeys.Alt:
                if (shown.Count > 0)
                {
                    inbox.TogglePin(shown[selected].Id);
                    Refresh();
                }
                break;
            case Key.Back when mods == (ModifierKeys.Alt | ModifierKeys.Control):
                inbox.ClearUnpinned();
                Refresh();
                break;
            case Key.Back when mods == ModifierKeys.Alt:
                if (shown.Count > 0)
                {
                    Forget(shown[selected].Id);
                    inbox.Remove(shown[selected].Id);
                    Refresh();
                }
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}
