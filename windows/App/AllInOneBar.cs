using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Navi.Core;
using Forms = System.Windows.Forms;

namespace Navi.App;

public enum AllInOneMode
{
    Area,
    Window,
    Text,
    Scroll,
    Record,
}

public sealed class AllInOneBar : Window
{
    private const double Shadow = 14;
    private static readonly int[] Timers = [0, 3, 5, 10];
    private static readonly Brush BarFill = Frozen(new SolidColorBrush(Color.FromArgb(0xF0, 0x1E, 0x1F, 0x22)));
    private static readonly Brush ItemFill = Frozen(new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush Red = Frozen(new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)));
    private static readonly Brush Line = Frozen(new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)));

    private readonly StackPanel row = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly PixelRect display;

    public AllInOneBar(PixelRect display)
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
        Title = "Navi All-in-One";
        FontFamily = NaviTheme.Font;
        Foreground = NaviTheme.Text;
        Content = new Border
        {
            Margin = new Thickness(Shadow),
            Height = 52,
            Padding = new Thickness(8, 0, 8, 0),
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
            HwndSource.FromHwnd(handle)?.AddHook(NoActivate);
        };
        ContentRendered += (_, _) => Place();
    }

    public event EventHandler<AllInOneMode>? ModeChanged;

    public event EventHandler? Fullscreen;

    public event EventHandler? PickColor;

    public event EventHandler? Cancel;

    public AllInOneMode Mode { get; private set; } = AllInOneMode.Area;

    public int Timer { get; private set; }

    private static IntPtr NoActivate(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != 0x0021) return IntPtr.Zero;
        handled = true;
        return 3;
    }

    private static SolidColorBrush Frozen(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static Button Item(string glyph, string title, string tip, bool on, Brush? onFill, Action click)
    {
        var factory = new FrameworkElementFactory(typeof(Border));
        factory.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        factory.SetValue(Border.BackgroundProperty, on ? onFill ?? NaviTheme.Accent : Brushes.Transparent);
        factory.SetValue(Border.PaddingProperty, new Thickness(10, 4, 10, 4));
        factory.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var content = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        content.Children.Add(new TextBlock { Text = glyph, FontFamily = NaviTheme.Icons, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, Foreground = on ? Brushes.White : NaviTheme.Text });
        content.Children.Add(new TextBlock { Text = title, FontSize = 10.5, Margin = new Thickness(0, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Center, Foreground = on ? Brushes.White : NaviTheme.Text });
        var button = new Button
        {
            Margin = new Thickness(2, 0, 2, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            ToolTip = tip,
            Focusable = false,
            Template = new ControlTemplate(typeof(Button)) { VisualTree = factory },
            Content = content,
        };
        button.Click += (_, _) => click();
        return button;
    }

    private static Border Divider() => new() { Width = 1, Height = 28, Background = Line, Margin = new Thickness(6, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };

    private void Build()
    {
        row.Children.Clear();
        row.Children.Add(Item("", "Area", "Capture an area", Mode == AllInOneMode.Area, null, () => SetMode(AllInOneMode.Area)));
        row.Children.Add(Item("", "Window", "Capture a window (Space)", Mode == AllInOneMode.Window, null, () => SetMode(AllInOneMode.Window)));
        row.Children.Add(Item("", "Fullscreen", "Capture the whole display", false, null, () => Fullscreen?.Invoke(this, EventArgs.Empty)));
        row.Children.Add(Divider());
        row.Children.Add(Item("\uE8CB", "Scrolling", "Capture a long page as it scrolls", Mode == AllInOneMode.Scroll, null, () => SetMode(AllInOneMode.Scroll)));
        row.Children.Add(Item("", "Text", "Copy the text in an area", Mode == AllInOneMode.Text, null, () => SetMode(AllInOneMode.Text)));
        row.Children.Add(Item("\uEF3C", "Color", "Copy the color under the pointer", false, null, () => PickColor?.Invoke(this, EventArgs.Empty)));
        row.Children.Add(Item("", "Record", "Record the screen", Mode == AllInOneMode.Record, Red, () => SetMode(AllInOneMode.Record)));
        row.Children.Add(Divider());
        row.Children.Add(Item("", Timer == 0 ? "Timer" : $"{Timer}s", "Self-timer: click to change", Timer > 0, null, () =>
        {
            Timer = Timers[(Array.IndexOf(Timers, Timer) + 1) % Timers.Length];
            Build();
        }));
        row.Children.Add(Item("", "Cancel", "Cancel (Esc)", false, null, () => Cancel?.Invoke(this, EventArgs.Empty)));
    }

    private void SetMode(AllInOneMode mode)
    {
        Mode = mode;
        Build();
        ModeChanged?.Invoke(this, mode);
    }

    private void Place()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var dpi = VisualTreeHelper.GetDpi(this);
        var width = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
        var height = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
        var area = Forms.Screen.FromRectangle(new System.Drawing.Rectangle(display.X, display.Y, display.Width, display.Height)).Bounds;
        Native.MoveWindow(handle, area.Left + ((area.Width - width) / 2), area.Bottom - height - (int)((90 - Shadow) * dpi.DpiScaleY));
    }
}
