using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Navi.Core;
using Forms = System.Windows.Forms;

namespace Navi.App;

public sealed class HistoryPicker : Window
{
    public const int MaxRows = 60;
    private const int RowBatch = 8;
    private const int PreviewTextLimit = 1200;
    private const int Offscreen = -32000;
    private const int GwlExStyle = -20;
    private const int ExToolWindow = 0x00000080;
    private static readonly TimeSpan ParkDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan FocusCheck = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan GraceAfterOpen = TimeSpan.FromMilliseconds(400);
    private const double SheetWidth = 400;
    private const double PreviewWidth = 240;
    private const double ListHeight = 300;

    private static readonly Brush SearchFill = Frozen(new SolidColorBrush(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush Placeholder = Frozen(new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)));

    private readonly Inbox inbox;
    private readonly HistoryThumbnails thumbnails;
    private readonly Action<CaptureItem, IntPtr> paste;
    private readonly TextBox search = new();
    private readonly TextBlock hint = new() { Text = "Type to search", IsHitTestVisible = false };
    private readonly StackPanel chips = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 10, 6) };
    private readonly StackPanel rows = new();
    private readonly ScrollViewer scroller;
    private readonly Border preview;
    private readonly Image previewImage = new() { MaxHeight = 160, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock previewText = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = NaviTheme.Text, MaxHeight = 220 };
    private readonly TextBlock previewMeta = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Placeholder, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock emptyLabel = new() { Foreground = Placeholder, Margin = new Thickness(15, 4, 10, 6), Visibility = Visibility.Collapsed };
    private readonly List<HistoryRow> views = [];
    private readonly DispatcherTimer parkTimer;
    private readonly DispatcherTimer focusTimer;
    private System.Drawing.Point anchor;
    private IReadOnlyList<CaptureItem> shown = [];
    private HistoryScope scope = HistoryScope.All;
    private IntPtr returnTo;
    private IntPtr handle;
    private long placedAt;
    private int selected;
    private int bound;
    private int previewed = -1;
    private bool stale = true;
    private bool resetting;
    private bool refreshQueued;
    private bool previewQueued;
    private bool restQueued;
    private bool ended;

    public HistoryPicker(Inbox inbox, HistoryThumbnails thumbnails, Action<CaptureItem, IntPtr> paste)
    {
        this.inbox = inbox ?? throw new ArgumentNullException(nameof(inbox));
        this.paste = paste ?? throw new ArgumentNullException(nameof(paste));
        this.thumbnails = thumbnails ?? throw new ArgumentNullException(nameof(thumbnails));
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Offscreen;
        Top = Offscreen;
        ShowActivated = false;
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
            if (resetting) return;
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
            Child = new StackPanel { Children = { previewImage, previewText, previewMeta } },
        };
        rows.Children.Add(emptyLabel);
        Content = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14), Children = { sheet, preview } };
        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => Dispatcher.BeginInvoke(new Action(OnDeactivated));
        SourceInitialized += (_, _) =>
        {
            handle = new WindowInteropHelper(this).Handle;
            Native.HideFromCapture(handle);
            Native.SetWindowLong(handle, GwlExStyle, Native.GetWindowLong(handle, GwlExStyle) | ExToolWindow);
        };
        parkTimer = new DispatcherTimer(DispatcherPriority.ApplicationIdle, Dispatcher) { Interval = ParkDelay };
        parkTimer.Tick += (_, _) => Park();
        focusTimer = new DispatcherTimer(DispatcherPriority.Input, Dispatcher) { Interval = FocusCheck };
        focusTimer.Tick += (_, _) => CheckFocus();
        inbox.Changed += OnInboxChanged;
        thumbnails.Ready += OnThumbnail;
        BuildChips();
    }

    public bool IsOpen { get; private set; }

    public void Park()
    {
        parkTimer.Stop();
        if (IsOpen || ended) return;
        Reset();
        if (stale) Refresh();
        BindRest();
        ShowPreview();
        if (!IsVisible) Show();
    }

    public void Open(System.Drawing.Point at, IntPtr returnTo)
    {
        if (IsOpen || ended) return;
        parkTimer.Stop();
        this.returnTo = returnTo;
        anchor = at;
        placedAt = 0;
        thumbnails.RetryFailed();
        Reset();
        if (stale) Refresh();
        else ShowThumbnails();
        ShowPreview();
        IsOpen = true;
        if (!IsVisible) Show();
        UpdateLayout();
        Place();
        focusTimer.Start();
    }

    public void Dismiss()
    {
        if (!IsOpen) return;
        IsOpen = false;
        focusTimer.Stop();
        Native.MoveWindow(handle, Offscreen, Offscreen);
        Hide();
        parkTimer.Start();
    }

    public void Cancel()
    {
        if (!IsOpen) return;
        Dismiss();
        if (returnTo != IntPtr.Zero) Native.BringToFront(returnTo);
    }

    protected override void OnClosed(EventArgs e)
    {
        ended = true;
        IsOpen = false;
        focusTimer.Stop();
        parkTimer.Stop();
        inbox.Changed -= OnInboxChanged;
        thumbnails.Ready -= OnThumbnail;
        base.OnClosed(e);
    }

    private void OnInboxChanged(object? sender, EventArgs e)
    {
        stale = true;
        if (refreshQueued) return;
        refreshQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            refreshQueued = false;
            if (ended || IsOpen || !stale) return;
            Refresh();
        });
    }

    private void Reset()
    {
        if (search.Text.Length == 0 && scope == HistoryScope.All && selected == 0)
        {
            scroller.ScrollToTop();
            return;
        }
        resetting = true;
        search.Clear();
        resetting = false;
        selected = 0;
        stale = true;
        if (scope == HistoryScope.All) return;
        scope = HistoryScope.All;
        ColorChips();
    }

    private static DropShadowEffect Shadow() =>
        new() { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = 0.55, Color = Colors.Black };

    private static SolidColorBrush Frozen(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private void CheckFocus()
    {
        var front = Native.ForegroundWindow();
        if (front != IntPtr.Zero && front != handle) OnDeactivated();
    }

    private void OnDeactivated()
    {
        if (!IsOpen) return;
        if (placedAt == 0 || System.Diagnostics.Stopwatch.GetElapsedTime(placedAt) < GraceAfterOpen)
        {
            Native.BringToFront(handle);
            search.Focus();
            return;
        }
        Dismiss();
    }

    private void Place()
    {
        var before = VisualTreeHelper.GetDpi(this).DpiScaleX;
        MoveToAnchor();
        if (VisualTreeHelper.GetDpi(this).DpiScaleX != before) MoveToAnchor();
        Activate();
        Native.BringToFront(handle);
        search.Focus();
        Keyboard.Focus(search);
        placedAt = System.Diagnostics.Stopwatch.GetTimestamp();
    }

    private void MoveToAnchor()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var width = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
        var height = (int)Math.Ceiling((ListHeight + 140) * dpi.DpiScaleY);
        var shadow = (int)(14 * dpi.DpiScaleX);
        var area = Forms.Screen.FromPoint(anchor).WorkingArea;
        var x = Math.Clamp(anchor.X - (int)(40 * dpi.DpiScaleX) - shadow, area.Left - shadow, Math.Max(area.Left - shadow, area.Right - width + shadow));
        var y = Math.Clamp(anchor.Y - (int)(40 * dpi.DpiScaleY) - shadow, area.Top - shadow, Math.Max(area.Top - shadow, area.Bottom - height + shadow));
        Native.MoveWindow(handle, x, y);
    }

    private void BuildChips()
    {
        foreach (var each in HistoryView.Scopes)
        {
            var chip = new Border
            {
                Margin = new Thickness(0, 0, 6, 0),
                Padding = new Thickness(9, 2, 9, 3),
                CornerRadius = new CornerRadius(9),
                Cursor = Cursors.Hand,
                Child = new TextBlock { Text = HistoryView.ScopeTitle(each), FontSize = NaviTheme.SmallFontSize },
            };
            chip.MouseLeftButtonUp += (_, _) => SetScope(each);
            chips.Children.Add(chip);
        }
        ColorChips();
    }

    private void ColorChips()
    {
        for (var i = 0; i < chips.Children.Count; i++)
        {
            var on = HistoryView.Scopes[i] == scope;
            var chip = (Border)chips.Children[i];
            chip.Background = on ? NaviTheme.Accent : NaviTheme.ButtonFill;
            ((TextBlock)chip.Child).Foreground = on ? Brushes.White : NaviTheme.Text;
        }
    }

    private void SetScope(HistoryScope next)
    {
        scope = next;
        selected = 0;
        ColorChips();
        Refresh();
    }

    private void Refresh()
    {
        stale = false;
        shown = HistoryView.Filter(inbox.Items, search.Text, scope, MaxRows);
        selected = Math.Clamp(selected, 0, Math.Max(0, shown.Count - 1));
        emptyLabel.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (shown.Count == 0) emptyLabel.Text = inbox.Items.Count == 0 ? "Copy something to see it here" : "No matches";
        bound = 0;
        BindTo(Math.Max(RowsInView(), selected + 1));
        if (selected == 0) scroller.ScrollToTop();
        if (bound < shown.Count) QueueRest();
        else HideFrom(bound);
        previewed = -1;
        QueuePreview();
    }

    private int RowsInView()
    {
        var height = 0.0;
        var count = 0;
        while (count < shown.Count && height < ListHeight) height += HistoryRow.HeightOf(shown[count++]);
        return count;
    }

    private void BindTo(int count)
    {
        count = Math.Min(count, shown.Count);
        for (; bound < count; bound++)
        {
            if (bound == views.Count) views.Add(MakeRow(bound));
            views[bound].Bind(shown[bound], bound == selected);
            views[bound].ShowThumbnail(thumbnails);
        }
    }

    private void BindRest()
    {
        if (bound >= shown.Count) return;
        BindTo(shown.Count);
        HideFrom(bound);
    }

    private void QueueRest()
    {
        if (restQueued) return;
        restQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            restQueued = false;
            if (bound >= shown.Count) return;
            BindTo(bound + RowBatch);
            if (bound < shown.Count) QueueRest();
            else HideFrom(bound);
        });
    }

    private void HideFrom(int index)
    {
        for (var i = index; i < views.Count; i++) views[i].Release();
    }

    private HistoryRow MakeRow(int index)
    {
        var row = new HistoryRow(index);
        row.MouseEnter += (_, _) => Select(index);
        row.MouseLeftButtonUp += (_, _) =>
        {
            if (index < shown.Count) Paste(shown[index]);
        };
        rows.Children.Add(row);
        return row;
    }

    private void Select(int index)
    {
        if (index == selected || index < 0 || index >= shown.Count) return;
        BindTo(index + 1);
        if (bound == shown.Count) HideFrom(bound);
        views[selected].Highlight(false);
        selected = index;
        views[selected].Highlight(true);
        views[selected].BringIntoView();
        QueuePreview();
    }

    private void ShowThumbnails()
    {
        for (var i = 0; i < bound; i++) views[i].ShowThumbnail(thumbnails);
        previewed = -1;
    }

    private void OnThumbnail(object? sender, Guid id)
    {
        for (var i = 0; i < bound; i++)
        {
            if (shown[i].Id == id) views[i].ShowThumbnail(thumbnails);
        }
        if (selected >= shown.Count || shown[selected].Id != id) return;
        previewed = -1;
        ShowPreview();
    }

    private void QueuePreview()
    {
        if (previewQueued) return;
        previewQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, ShowPreview);
    }

    private void ShowPreview()
    {
        previewQueued = false;
        if (shown.Count == 0)
        {
            previewImage.Source = null;
            preview.Visibility = Visibility.Collapsed;
            return;
        }
        preview.Visibility = Visibility.Visible;
        if (previewed == selected) return;
        previewed = selected;
        var item = shown[selected];
        var isImage = item.Text is null && item.FileName is not null;
        previewImage.Visibility = isImage ? Visibility.Visible : Visibility.Collapsed;
        previewText.Visibility = isImage ? Visibility.Collapsed : Visibility.Visible;
        previewImage.Source = isImage ? thumbnails.Get(item) : null;
        var text = isImage ? "" : item.Text ?? "";
        previewText.Text = text.Length > PreviewTextLimit ? string.Concat(text.AsSpan(0, PreviewTextLimit), "…") : text;
        var meta = HistoryView.KindTitle(item);
        if (!string.IsNullOrEmpty(item.SourceApp)) meta += $" from {item.SourceApp}";
        previewMeta.Text = $"{meta} · Enter pastes · Alt+P pins · Alt+Backspace deletes";
    }

    private void Paste(CaptureItem item)
    {
        Dismiss();
        paste(item, returnTo);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        switch (key)
        {
            case Key.Escape:
                Cancel();
                break;
            case Key.Down:
                Select(selected + 1);
                break;
            case Key.Up:
                Select(selected - 1);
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
                    var removed = shown[selected].Id;
                    inbox.Remove(removed);
                    thumbnails.Forget(removed);
                    Refresh();
                }
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}
