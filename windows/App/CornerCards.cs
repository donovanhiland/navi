using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Navi.Core;
using Forms = System.Windows.Forms;

namespace Navi.App;

public sealed record CardShot(Task<byte[]> Png, BitmapSource Thumbnail, DateTimeOffset CreatedAt, PixelRect Display, string? VideoPath = null, TimeSpan? Duration = null)
{
    public Guid? InboxId { get; set; }
}

public sealed class CardActions
{
    public required Action<CornerCard> Copy { get; init; }

    public required Action<CornerCard> Save { get; init; }

    public required Action<CornerCard> ShowInExplorer { get; init; }

    public required Action<CornerCard> Pin { get; init; }

    public required Action<CornerCard> CopyText { get; init; }

    public required Action<CornerCard> Annotate { get; init; }

    public required Action<CornerCard> Background { get; init; }
}

public sealed class CornerCards
{
    public const double Width = 220;
    public const double Height = 140;
    private const double Margin = 16;
    private const double Gap = 10;

    private readonly List<CornerCard> cards = [];
    private CornerCard? spare;
    private readonly CardActions actions;

    public CornerCards(CardActions actions)
    {
        this.actions = actions ?? throw new ArgumentNullException(nameof(actions));
    }

    public bool HasCards => cards.Count > 0;

    public void Warm()
    {
        if (spare is not null) return;
        spare = new CornerCard(actions, this);
        spare.Park();
    }

    public CornerCard Show(CardShot shot)
    {
        var card = spare ?? new CornerCard(actions, this);
        spare = null;
        card.Load(shot);
        cards.Add(card);
        card.SlideIn(Slot(card));
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, Warm);
        return card;
    }

    public void Close(CornerCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (!cards.Remove(card)) return;
        card.SlideOut();
        Layout();
    }

    public void CloseAll()
    {
        foreach (var card in cards.ToList()) Close(card);
    }

    private void Layout()
    {
        foreach (var card in cards) card.MoveTo(Slot(card));
    }

    private (System.Drawing.Rectangle Area, int Index) Slot(CornerCard card)
    {
        var area = Forms.Screen.FromRectangle(new System.Drawing.Rectangle(card.Shot.Display.X, card.Shot.Display.Y, card.Shot.Display.Width, card.Shot.Display.Height)).WorkingArea;
        var index = cards.TakeWhile(c => c != card).Count(c => Forms.Screen.FromRectangle(new System.Drawing.Rectangle(c.Shot.Display.X, c.Shot.Display.Y, c.Shot.Display.Width, c.Shot.Display.Height)).WorkingArea == area);
        return (area, index);
    }

    internal static System.Drawing.Point Origin(System.Drawing.Rectangle area, int index, double scale) =>
        new(
            area.Left + (int)Math.Round(Margin * scale),
            area.Bottom - (int)Math.Round((Margin + Height + (index * (Height + Gap))) * scale));
}

public sealed class CornerCard : Window
{
    private const int GwlExStyle = -20;
    private const int ExNoActivate = 0x08000000;
    private const int ExToolWindow = 0x00000080;
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;
    private const double Shadow = 14;
    private const int KeyCopy = 1;
    private const int KeySave = 2;
    private const int KeyClose = 3;
    private const int KeyPin = 4;
    private const int KeyEdit = 5;

    private static readonly Brush CardBack = Frozen(new SolidColorBrush(Color.FromRgb(0x29, 0x29, 0x29)));
    private static readonly Brush CardEdge = Frozen(new SolidColorBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush HoverTint = Frozen(new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush PillFill = Frozen(new SolidColorBrush(Color.FromArgb(0xEB, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush CircleFill = Frozen(new SolidColorBrush(Color.FromArgb(0xD9, 0xFF, 0xFF, 0xFF)));

    private readonly CardActions actions;
    private readonly CornerCards stack;
    private readonly Grid hoverLayer;
    private readonly Image image;
    private readonly TextBlock durationLabel = new() { FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White };
    private readonly Border durationPill;
    private Button? pinButton;
    private MenuItem pinItem = null!;
    private MenuItem textItem = null!;
    private MenuItem editItem = null!;
    private MenuItem backgroundItem = null!;
    private Button? editButton;
    private readonly BlurEffect blur = new() { Radius = 0 };
    private readonly TextBlock copyLabel = new() { Text = "Copy" };
    private System.Drawing.Point? pressedAt;
    private string? dragFile;

    internal CornerCard(CardActions actions, CornerCards stack)
    {
        this.actions = actions;
        this.stack = stack;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Width = CornerCards.Width + (Shadow * 2);
        Height = CornerCards.Height + (Shadow * 2);
        Left = -10000;
        Top = -10000;
        FontFamily = NaviTheme.Font;
        Title = "Navi Card";

        var image = new Image { Stretch = Stretch.Uniform, Effect = blur };
        this.image = image;
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        hoverLayer = HoverLayer();
        hoverLayer.Opacity = 0;
        hoverLayer.IsHitTestVisible = false;
        var body = new Grid { Background = CardBack, ClipToBounds = true };
        body.Children.Add(image);
        durationPill = new Border { Background = new SolidColorBrush(Color.FromArgb(0xB3, 0, 0, 0)), CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed, Child = durationLabel };
        body.Children.Add(durationPill);
        body.Children.Add(hoverLayer);
        body.Clip = new RectangleGeometry(new Rect(0, 0, CornerCards.Width, CornerCards.Height), 10, 10);
        Content = new Border
        {
            Margin = new Thickness(Shadow),
            Width = CornerCards.Width,
            Height = CornerCards.Height,
            CornerRadius = new CornerRadius(10),
            Background = CardBack,
            Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 4, Direction = 270, Opacity = 0.5, Color = Colors.Black },
            Child = new Grid
            {
                Children =
                {
                    body,
                    new Border { CornerRadius = new CornerRadius(10), BorderBrush = CardEdge, BorderThickness = new Thickness(1), IsHitTestVisible = false },
                },
            },
        };
        MouseEnter += (_, _) => Hover(true);
        MouseLeave += (_, _) => Hover(false);
        PreviewMouseLeftButtonDown += (_, e) => pressedAt = Forms.Cursor.Position;
        PreviewMouseLeftButtonUp += (_, _) => pressedAt = null;
        PreviewMouseMove += OnDragMove;
        ContextMenu = Menu();
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(handle, GwlExStyle, Native.GetWindowLong(handle, GwlExStyle) | ExNoActivate | ExToolWindow);
            HwndSource.FromHwnd(handle)?.AddHook(NoActivate);
            Native.HideFromCapture(handle);
        };
    }

    public CardShot Shot { get; private set; } = null!;

    internal void Load(CardShot shot)
    {
        Shot = shot ?? throw new ArgumentNullException(nameof(shot));
        image.Source = shot.Thumbnail;
        durationLabel.Text = shot.Duration is { } time ? RecordBar.Duration(time) : "";
        durationPill.Visibility = shot.Duration is null ? Visibility.Collapsed : Visibility.Visible;
        if (pinButton is not null) pinButton.Visibility = shot.VideoPath is null ? Visibility.Visible : Visibility.Collapsed;
        pinItem.Visibility = shot.VideoPath is null ? Visibility.Visible : Visibility.Collapsed;
        textItem.Visibility = pinItem.Visibility;
        editItem.Visibility = pinItem.Visibility;
        backgroundItem.Visibility = pinItem.Visibility;
        if (editButton is not null) editButton.Visibility = pinItem.Visibility;
    }

    internal void Park()
    {
        Show();
        Native.MoveWindow(Handle, -32000, -32000);
    }

    public bool Hovered { get; private set; }

    public void ShowCopied() => copyLabel.Text = "Copied";

    internal void SlideIn((System.Drawing.Rectangle Area, int Index) slot)
    {
        Show();
        var target = Target(slot);
        var scale = Scale();
        var width = (int)Math.Round(Width * scale);
        Native.MoveWindow(Handle, target.X - width, target.Y);
        Animate(target.X - width, target.X + (int)(10 * scale), target.Y, TimeSpan.FromMilliseconds(240), () =>
            Animate(target.X + (int)(10 * scale), target.X, target.Y, TimeSpan.FromMilliseconds(120), null));
    }

    internal void MoveTo((System.Drawing.Rectangle Area, int Index) slot)
    {
        var target = Target(slot);
        Native.GetWindowRect(Handle, out var now);
        AnimateY(now.Left, now.Top, target.Y, TimeSpan.FromMilliseconds(200));
    }

    internal void SlideOut()
    {
        HoverKeys(false);
        Native.GetWindowRect(Handle, out var now);
        var width = now.Right - now.Left;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200));
        BeginAnimation(OpacityProperty, fade);
        Animate(now.Left, now.Left - width, now.Top, TimeSpan.FromMilliseconds(200), () =>
        {
            Close();
            if (dragFile is not null) TryDelete(Path.GetDirectoryName(dragFile)!);
        });
    }

    private static SolidColorBrush Frozen(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write($"Could not delete {folder}: {error.Message}");
        }
    }

    private IntPtr NoActivate(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WmHotKey)
        {
            handled = true;
            switch (wParam.ToInt32())
            {
                case KeyCopy:
                    actions.Copy(this);
                    break;
                case KeySave:
                    actions.Save(this);
                    break;
                case KeyClose:
                    stack.Close(this);
                    break;
                case KeyEdit:
                    if (Shot.VideoPath is null) actions.Annotate(this);
                    break;
                case KeyPin:
                    if (Shot.VideoPath is null) actions.Pin(this);
                    break;
                default:
                    break;
            }
            return IntPtr.Zero;
        }
        if (msg != WmMouseActivate) return IntPtr.Zero;
        handled = true;
        return MaNoActivate;
    }

    private void HoverKeys(bool on)
    {
        var handle = Handle;
        if (handle == IntPtr.Zero) return;
        if (on)
        {
            Native.RegisterHotKey(handle, KeyCopy, Native.ModControl | Native.ModNoRepeat, 0x43);
            Native.RegisterHotKey(handle, KeySave, Native.ModControl | Native.ModNoRepeat, 0x53);
            Native.RegisterHotKey(handle, KeyClose, Native.ModControl | Native.ModNoRepeat, 0x57);
            Native.RegisterHotKey(handle, KeyPin, Native.ModControl | Native.ModNoRepeat, 0x50);
            Native.RegisterHotKey(handle, KeyEdit, Native.ModControl | Native.ModNoRepeat, 0x45);
        }
        else
        {
            Native.UnregisterHotKey(handle, KeyCopy);
            Native.UnregisterHotKey(handle, KeySave);
            Native.UnregisterHotKey(handle, KeyClose);
            Native.UnregisterHotKey(handle, KeyPin);
            Native.UnregisterHotKey(handle, KeyEdit);
        }
    }

    private IntPtr Handle => new WindowInteropHelper(this).Handle;

    private double Scale() => VisualTreeHelper.GetDpi(this).DpiScaleX;

    private System.Drawing.Point Target((System.Drawing.Rectangle Area, int Index) slot)
    {
        var scale = Scale();
        var origin = CornerCards.Origin(slot.Area, slot.Index, scale);
        var shadow = (int)Math.Round(Shadow * scale);
        return new System.Drawing.Point(origin.X - shadow, origin.Y - shadow);
    }

    private void Animate(int fromX, int toX, int y, TimeSpan duration, Action? done)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        void Step(object? sender, EventArgs e)
        {
            var t = Math.Min(1, clock.Elapsed.TotalMilliseconds / duration.TotalMilliseconds);
            var eased = 1 - Math.Pow(1 - t, 3);
            Native.MoveWindow(Handle, (int)Math.Round(fromX + ((toX - fromX) * eased)), y);
            if (t < 1) return;
            CompositionTarget.Rendering -= Step;
            done?.Invoke();
        }
        CompositionTarget.Rendering += Step;
    }

    private void AnimateY(int x, int fromY, int toY, TimeSpan duration)
    {
        if (fromY == toY) return;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        void Step(object? sender, EventArgs e)
        {
            var t = Math.Min(1, clock.Elapsed.TotalMilliseconds / duration.TotalMilliseconds);
            var eased = 1 - Math.Pow(1 - t, 3);
            Native.MoveWindow(Handle, x, (int)Math.Round(fromY + ((toY - fromY) * eased)));
            if (t >= 1) CompositionTarget.Rendering -= Step;
        }
        CompositionTarget.Rendering += Step;
    }

    private void Hover(bool on)
    {
        Hovered = on;
        HoverKeys(on);
        var time = TimeSpan.FromMilliseconds(150);
        hoverLayer.IsHitTestVisible = on;
        hoverLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, time));
        blur.BeginAnimation(BlurEffect.RadiusProperty, new DoubleAnimation(on ? 8 : 0, time));
        if (!on) copyLabel.Text = "Copy";
    }

    private Grid HoverLayer()
    {
        var layer = new Grid { Background = HoverTint };
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        middle.Children.Add(Pill(copyLabel, () => actions.Copy(this)));
        middle.Children.Add(Pill(new TextBlock { Text = "Save" }, () => actions.Save(this), top: 6));
        layer.Children.Add(middle);
        pinButton = Circle("", "Pin to screen (Ctrl+P)", HorizontalAlignment.Left, VerticalAlignment.Top, () => actions.Pin(this));
        layer.Children.Add(pinButton);
        layer.Children.Add(Circle("", "Close (Ctrl+W)", HorizontalAlignment.Right, VerticalAlignment.Top, () => stack.Close(this)));
        layer.Children.Add(Circle("", "Show in Explorer", HorizontalAlignment.Right, VerticalAlignment.Bottom, () => actions.ShowInExplorer(this)));
        editButton = Circle("\uE70F", "Annotate (Ctrl+E)", HorizontalAlignment.Left, VerticalAlignment.Bottom, () => actions.Annotate(this));
        layer.Children.Add(editButton);
        return layer;
    }

    private static Button Pill(TextBlock label, Action click, double top = 0)
    {
        label.FontSize = 13;
        label.FontWeight = FontWeights.SemiBold;
        label.Foreground = Brushes.Black;
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.VerticalAlignment = VerticalAlignment.Center;
        var button = new Button
        {
            Margin = new Thickness(0, top, 0, 0),
            Cursor = Cursors.Hand,
            Template = ButtonLook(new Border { Width = 84, Height = 26, CornerRadius = new CornerRadius(13), Background = PillFill }),
            Content = label,
        };
        button.Click += (_, _) => click();
        return button;
    }

    private static Button Circle(string glyph, string tip, HorizontalAlignment h, VerticalAlignment v, Action click)
    {
        var button = new Button
        {
            Margin = new Thickness(6),
            HorizontalAlignment = h,
            VerticalAlignment = v,
            Cursor = Cursors.Hand,
            ToolTip = tip,
            Template = ButtonLook(new Border { Width = 26, Height = 26, CornerRadius = new CornerRadius(13), Background = CircleFill }),
            Content = new TextBlock
            {
                Text = glyph,
                FontFamily = NaviTheme.Icons,
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.Black,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        button.Click += (_, _) => click();
        return button;
    }

    private static ControlTemplate ButtonLook(Border look)
    {
        var factory = new FrameworkElementFactory(typeof(Border));
        factory.SetValue(Border.WidthProperty, look.Width);
        factory.SetValue(Border.HeightProperty, look.Height);
        factory.SetValue(Border.CornerRadiusProperty, look.CornerRadius);
        factory.SetValue(Border.BackgroundProperty, look.Background);
        factory.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        return new ControlTemplate(typeof(Button)) { VisualTree = factory };
    }

    private ContextMenu Menu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item("Copy", () => actions.Copy(this)));
        editItem = Item("Annotate", () => actions.Annotate(this));
        menu.Items.Add(editItem);
        menu.Items.Add(Item("Save", () => actions.Save(this)));
        pinItem = Item("Pin to Screen", () => actions.Pin(this));
        menu.Items.Add(pinItem);
        textItem = Item("Copy Text", () => actions.CopyText(this));
        menu.Items.Add(textItem);
        backgroundItem = Item("Background…", () => actions.Background(this));
        menu.Items.Add(backgroundItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Show in Explorer", () => actions.ShowInExplorer(this)));
        menu.Items.Add(Item("Close", () => stack.Close(this)));
        menu.Items.Add(Item("Close All Cards", stack.CloseAll));
        return menu;
    }

    private static MenuItem Item(string header, Action click)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => click();
        return item;
    }

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if (pressedAt is not { } from || e.LeftButton != MouseButtonState.Pressed) return;
        var now = Forms.Cursor.Position;
        if (Math.Abs(now.X - from.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(now.Y - from.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        if (e.OriginalSource is DependencyObject source && FindButton(source)) return;
        pressedAt = null;
        var file = DragFile();
        if (file is null) return;
        var data = new DataObject(DataFormats.FileDrop, new[] { file });
        DragDrop.DoDragDrop(this, data, DragDropEffects.Copy);
    }

    private static bool FindButton(DependencyObject source)
    {
        for (var node = source; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is Button) return true;
            if (node is CornerCard) return false;
        }
        return false;
    }

    private string? DragFile()
    {
        if (Shot.VideoPath is not null) return File.Exists(Shot.VideoPath) ? Shot.VideoPath : null;
        if (dragFile is not null && File.Exists(dragFile)) return dragFile;
        try
        {
            var folder = Path.Combine(Path.GetTempPath(), "Navi", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, CaptureFiles.FileName(Shot.CreatedAt.ToLocalTime(), "png"));
            File.WriteAllBytes(path, Shot.Png.Result);
            dragFile = path;
            return path;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            ErrorLog.Write($"Could not make the drag file: {error.Message}");
            return null;
        }
    }
}
