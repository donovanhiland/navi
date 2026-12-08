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

public sealed class RecordFrame : Window
{
    private const int GwlExStyle = -20;
    private const int ExTransparent = 0x20;
    private const int ExToolWindow = 0x80;
    private const int ExNoActivate = 0x08000000;

    private readonly Border border;
    private PixelRect area;

    public RecordFrame(PixelRect area)
    {
        this.area = area;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        IsHitTestVisible = false;
        Left = -10000;
        Top = -10000;
        Width = 10;
        Height = 10;
        Title = "Navi Record Frame";
        border = new Border { BorderThickness = new Thickness(2), BorderBrush = new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)) };
        Content = border;
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(handle, GwlExStyle, Native.GetWindowLong(handle, GwlExStyle) | ExTransparent | ExToolWindow | ExNoActivate);
            Native.HideFromCapture(handle);
        };
        ContentRendered += (_, _) => Place();
    }

    public void Move(PixelRect next)
    {
        area = next;
        Place();
    }

    public void SetColor(Color color) => border.BorderBrush = new SolidColorBrush(color);

    public void ShowRecording() => border.BorderBrush = new SolidColorBrush(Color.FromArgb(0xD0, 0xEF, 0x44, 0x44));

    private void Place()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var pad = 3;
        Native.Place(handle, area.X - pad, area.Y - pad, area.Width + (pad * 2), area.Height + (pad * 2));
    }
}

public sealed class RecordBar : Window
{
    private const double Shadow = 14;
    private static readonly Brush Red = Frozen(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)));
    private static readonly Brush BarFill = Frozen(new SolidColorBrush(Color.FromArgb(0xF0, 0x1E, 0x1F, 0x22)));
    private static readonly Brush ItemFill = Frozen(new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)));

    private readonly StackPanel row = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock size = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = NaviTheme.Dim, Margin = new Thickness(10, 0, 10, 0), FontSize = 12 };
    private readonly TextBlock clock = new() { VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.White, FontSize = 13, Margin = new Thickness(8, 0, 12, 0), Text = "0:00" };
    private readonly DispatcherTimer tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private PixelRect display;
    private Func<TimeSpan>? elapsed;

    public RecordBar(PixelRect area, PixelRect display, bool microphone)
    {
        this.display = display;
        Microphone = microphone;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Left = -10000;
        Top = -10000;
        Title = "Navi Record Bar";
        FontFamily = NaviTheme.Font;
        Foreground = NaviTheme.Text;
        Content = new Border
        {
            Margin = new Thickness(Shadow),
            Height = 52,
            Padding = new Thickness(10, 0, 10, 0),
            CornerRadius = new CornerRadius(14),
            Background = BarFill,
            BorderBrush = NaviTheme.SurfaceEdge,
            BorderThickness = new Thickness(1),
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = 0.55, Color = Colors.Black },
            Child = row,
        };
        SetArea(area);
        ShowReady();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && elapsed is null) Cancel?.Invoke(this, EventArgs.Empty);
            if (e.Key == Key.Enter && elapsed is null) Record?.Invoke(this, EventArgs.Empty);
        };
        SourceInitialized += (_, _) => Native.HideFromCapture(new WindowInteropHelper(this).Handle);
        ContentRendered += (_, _) => Place();
        tick.Tick += (_, _) => clock.Text = elapsed?.Invoke() is { } time && time > TimeSpan.Zero ? Duration(time) : "Starting…";
    }

    public event EventHandler? Record;

    public event EventHandler? Cancel;

    public event EventHandler? Stop;

    public event EventHandler? Fullscreen;

    public event EventHandler? MicrophoneToggled;

    public bool Microphone { get; set; }

    public static string Duration(TimeSpan time) => $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    public void SetArea(PixelRect area) => size.Text = $"{Math.Max(2, area.Width & ~1)} × {Math.Max(2, area.Height & ~1)}";

    public void ShowRecording(Func<TimeSpan> time)
    {
        elapsed = time;
        row.Children.Clear();
        row.Children.Add(new System.Windows.Shapes.Ellipse { Width = 10, Height = 10, Fill = Red, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });
        row.Children.Add(clock);
        row.Children.Add(Button("Stop", Red, Brushes.White, () => Stop?.Invoke(this, EventArgs.Empty)));
        tick.Start();
        Dispatcher.BeginInvoke(Place, DispatcherPriority.Loaded);
    }

    protected override void OnClosed(EventArgs e)
    {
        tick.Stop();
        base.OnClosed(e);
    }

    private static SolidColorBrush Frozen(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static Button Button(string text, Brush fill, Brush foreground, Action click)
    {
        var factory = new FrameworkElementFactory(typeof(Border));
        factory.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        factory.SetValue(Border.BackgroundProperty, fill);
        factory.SetValue(Border.PaddingProperty, new Thickness(12, 6, 12, 6));
        factory.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var button = new Button
        {
            Margin = new Thickness(4, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            Template = new ControlTemplate(typeof(Button)) { VisualTree = factory },
            Content = new TextBlock { Text = text, Foreground = foreground, FontSize = 13, FontWeight = FontWeights.SemiBold },
        };
        button.Click += (_, _) => click();
        return button;
    }

    private void ShowReady()
    {
        row.Children.Clear();
        row.Children.Add(Button(Microphone ? "Mic On" : "Mic Off", Microphone ? NaviTheme.Accent : ItemFill, Microphone ? Brushes.White : NaviTheme.Text, () =>
        {
            Microphone = !Microphone;
            ShowReady();
            MicrophoneToggled?.Invoke(this, EventArgs.Empty);
        }));
        row.Children.Add(Button("Fullscreen", ItemFill, NaviTheme.Text, () => Fullscreen?.Invoke(this, EventArgs.Empty)));
        row.Children.Add(size);
        row.Children.Add(Button("● Record", Red, Brushes.White, () => Record?.Invoke(this, EventArgs.Empty)));
        row.Children.Add(Button("✕", ItemFill, NaviTheme.Text, () => Cancel?.Invoke(this, EventArgs.Empty)));
    }

    private void Place()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var dpi = VisualTreeHelper.GetDpi(this);
        var width = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
        var height = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
        var area = Forms.Screen.FromRectangle(new System.Drawing.Rectangle(display.X, display.Y, display.Width, display.Height)).WorkingArea;
        var x = area.Left + ((area.Width - width) / 2);
        var y = area.Bottom - height - (int)((90 - Shadow) * dpi.DpiScaleY);
        Native.MoveWindow(handle, x, y);
        if (elapsed is null)
        {
            Activate();
            Native.BringToFront(handle);
        }
    }
}
