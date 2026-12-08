using System.Runtime.InteropServices;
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

public sealed partial class ScrollCapture
{
    private const int TickMs = 40;

    private readonly PixelRect area;
    private readonly Action<byte[], int, int>? finished;
    private readonly ScrollStitcher stitcher;
    private readonly RecordFrame outline;
    private readonly ScrollControls controls;
    private readonly Thread loop;
    private volatile bool stopping;
    private volatile bool keep;
    private volatile bool autoScroll;

    public ScrollCapture(PixelRect area, Action<byte[], int, int> finished)
    {
        this.area = area;
        this.finished = finished ?? throw new ArgumentNullException(nameof(finished));
        stitcher = new ScrollStitcher(area.Width, area.Height);
        outline = new RecordFrame(area);
        outline.SetColor(Color.FromRgb(0x3B, 0x82, 0xF6));
        controls = new ScrollControls(ScreenCapture.DisplayOf(area));
        controls.Done += (_, _) => Stop(keep: true);
        controls.Cancel += (_, _) => Stop(keep: false);
        controls.AutoScrollChanged += (_, on) => autoScroll = on;
        loop = new Thread(Run) { IsBackground = true, Name = "Navi scrolling capture" };
    }

    public event EventHandler? Ended;

    public void Start()
    {
        outline.Show();
        controls.Show();
        loop.Start();
    }

    public void Stop(bool keep)
    {
        if (stopping) return;
        this.keep = keep;
        stopping = true;
    }

    private void Run()
    {
        try
        {
            using var frame = Frame.Blank(area.Width, area.Height);
            var bytes = new byte[area.Width * area.Height * 4];
            while (!stopping && !stitcher.Full)
            {
                var started = Environment.TickCount64;
                frame.Fill(area);
                Marshal.Copy(frame.Bits, bytes, 0, bytes.Length);
                if (stitcher.Add(bytes, area.Width * 4))
                {
                    var status = $"{stitcher.Accepted} {(stitcher.Accepted == 1 ? "frame" : "frames")} · {stitcher.Width} × {stitcher.Height}";
                    controls.Dispatcher.BeginInvoke(() => controls.SetStatus(status));
                }
                if (autoScroll) Wheel();
                var wait = TickMs - (int)(Environment.TickCount64 - started);
                if (wait > 0) Thread.Sleep(wait);
            }
            if (stitcher.Full) keep = true;
        }
#pragma warning disable CA1031
        catch (Exception error)
#pragma warning restore CA1031
        {
            ErrorLog.Write(error);
            keep = false;
        }
        var result = keep ? stitcher.Result() : null;
        controls.Dispatcher.BeginInvoke(() =>
        {
            controls.Close();
            outline.Close();
            if (result is not null) finished?.Invoke(result, stitcher.Width, stitcher.Height);
            Ended?.Invoke(this, EventArgs.Empty);
        });
    }

    private void Wheel()
    {
        Native.SetCursor(area.X + (area.Width / 2), area.Y + (area.Height / 2));
        mouse_event(0x0800, 0, 0, -240, UIntPtr.Zero);
    }

    [LibraryImport("user32.dll")]
    private static partial void mouse_event(uint flags, int dx, int dy, int data, UIntPtr extra);
}

public sealed class ScrollControls : Window
{
    private const double Shadow = 14;
    private static readonly Brush BarFill = Frozen(new SolidColorBrush(Color.FromArgb(0xF0, 0x1E, 0x1F, 0x22)));
    private static readonly Brush ItemFill = Frozen(new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)));

    private readonly StackPanel row = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock status = new() { Text = "Scroll the page", Foreground = NaviTheme.Dim, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 0), MinWidth = 150 };
    private readonly PixelRect display;
    private bool auto;

    public ScrollControls(PixelRect display)
    {
        this.display = display;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Left = -10000;
        Top = -10000;
        Title = "Navi Scrolling Capture";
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
        Build();
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(handle, -20, Native.GetWindowLong(handle, -20) | 0x80 | 0x08000000);
            Native.HideFromCapture(handle);
        };
        ContentRendered += (_, _) => Place();
    }

    public event EventHandler? Done;

    public event EventHandler? Cancel;

    public event EventHandler<bool>? AutoScrollChanged;

    public void SetStatus(string text) => status.Text = text;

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
            Focusable = false,
            Template = new ControlTemplate(typeof(Button)) { VisualTree = factory },
            Content = new TextBlock { Text = text, Foreground = foreground, FontSize = 13, FontWeight = FontWeights.SemiBold },
        };
        button.Click += (_, _) => click();
        return button;
    }

    private void Build()
    {
        row.Children.Clear();
        row.Children.Add(Button("Auto-scroll", auto ? NaviTheme.Accent : ItemFill, auto ? Brushes.White : NaviTheme.Text, () =>
        {
            auto = !auto;
            Build();
            AutoScrollChanged?.Invoke(this, auto);
        }));
        row.Children.Add(status);
        row.Children.Add(Button("Done", NaviTheme.Accent, Brushes.White, () => Done?.Invoke(this, EventArgs.Empty)));
        row.Children.Add(Button("Cancel", ItemFill, NaviTheme.Text, () => Cancel?.Invoke(this, EventArgs.Empty)));
    }

    private void Place()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var dpi = VisualTreeHelper.GetDpi(this);
        var width = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
        var height = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
        var area = Forms.Screen.FromRectangle(new System.Drawing.Rectangle(display.X, display.Y, display.Width, display.Height)).WorkingArea;
        Native.MoveWindow(handle, area.Left + ((area.Width - width) / 2), area.Bottom - height - (int)((90 - Shadow) * dpi.DpiScaleY));
    }
}
