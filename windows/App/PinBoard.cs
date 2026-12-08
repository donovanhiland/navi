using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace Navi.App;

public sealed class PinBoard
{
    private readonly List<PinWindow> pins = [];
    private readonly Action<byte[]> copy;

    public PinBoard(Action<byte[]> copy)
    {
        this.copy = copy ?? throw new ArgumentNullException(nameof(copy));
    }

    public bool HasPins => pins.Count > 0;

    public void Pin(byte[] png, System.Drawing.Point near)
    {
        ArgumentNullException.ThrowIfNull(png);
        BitmapSource image;
        using (var stream = new MemoryStream(png))
        {
            image = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        }
        image.Freeze();
        var pin = new PinWindow(image, png, pins.Count, near, copy);
        pin.Closed += (_, _) => pins.Remove(pin);
        pins.Add(pin);
        pin.Show();
    }

    public void UnlockAll()
    {
        foreach (var pin in pins) pin.SetLocked(false);
    }

    public void CloseAll()
    {
        foreach (var pin in pins.ToList()) pin.Close();
    }
}

public sealed class PinWindow : Window
{
    private const int GwlExStyle = -20;
    private const int ExTransparent = 0x20;
    private const int ExToolWindow = 0x80;
    private const double Shadow = 12;
    private const double SmallestWidth = 60;
    private const double MaxWidthDip = 4000;

    private readonly BitmapSource image;
    private readonly byte[] png;
    private readonly int index;
    private readonly System.Drawing.Point near;
    private readonly Border closeButton;
    private readonly Image picture;
    private bool placed;

    public PinWindow(BitmapSource image, byte[] png, int index, System.Drawing.Point near, Action<byte[]> copy)
    {
        this.image = image ?? throw new ArgumentNullException(nameof(image));
        this.png = png;
        this.index = index;
        this.near = near;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -10000;
        Top = -10000;
        Title = "Navi Pin";
        picture = new Image { Source = image, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        closeButton = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Background = new SolidColorBrush(Color.FromArgb(0xD9, 0xFF, 0xFF, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(6),
            Cursor = Cursors.Hand,
            Visibility = Visibility.Collapsed,
            ToolTip = "Close. Right-click for opacity and lock.",
            Child = new TextBlock { Text = "", FontFamily = NaviTheme.Icons, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        closeButton.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Close();
        };
        var body = new Grid { Children = { picture, new Border { BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) }, closeButton } };
        Content = new Border
        {
            Margin = new Thickness(Shadow),
            CornerRadius = new CornerRadius(6),
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 4, Direction = 270, Opacity = 0.5, Color = Colors.Black },
            Background = Brushes.Black,
            Child = new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = body },
        };
        SizeChanged += (_, _) => ((Border)((Border)Content).Child).Clip = new RectangleGeometry(new Rect(0, 0, Math.Max(0, ActualWidth - (Shadow * 2)), Math.Max(0, ActualHeight - (Shadow * 2))), 6, 6);
        MouseEnter += (_, _) => closeButton.Visibility = Visibility.Visible;
        MouseLeave += (_, _) => closeButton.Visibility = Visibility.Collapsed;
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        };
        MouseWheel += (_, e) => Zoom(e.Delta);
        ContextMenu = Menu(copy);
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            Native.SetWindowLong(handle, GwlExStyle, Native.GetWindowLong(handle, GwlExStyle) | ExToolWindow);
            Native.HideFromCapture(handle);
        };
        var startScale = Native.DpiAt(near.X, near.Y) / 96.0;
        var area = Forms.Screen.FromPoint(near).WorkingArea;
        var widthDip = image.PixelWidth / startScale;
        var heightDip = image.PixelHeight / startScale;
        SetSize(widthDip * Math.Min(1, Math.Min(area.Width / startScale * 0.5 / widthDip, area.Height / startScale * 0.5 / heightDip)));
        ContentRendered += (_, _) => PlaceOnce();
    }

    public bool Locked { get; private set; }

    public void SetLocked(bool locked)
    {
        Locked = locked;
        var handle = new WindowInteropHelper(this).Handle;
        var style = Native.GetWindowLong(handle, GwlExStyle);
        Native.SetWindowLong(handle, GwlExStyle, locked ? style | ExTransparent : style & ~(nint)ExTransparent);
        if (locked) closeButton.Visibility = Visibility.Collapsed;
    }

    private double Scale() => VisualTreeHelper.GetDpi(this).DpiScaleX;

    private void PlaceOnce()
    {
        if (placed) return;
        placed = true;
        var scale = Scale();
        var area = Forms.Screen.FromPoint(near).WorkingArea;
        var offset = index % 8 * 24 * scale;
        var x = area.Left + ((area.Width - (ActualWidthPixels())) / 2) + offset;
        var y = area.Top + ((area.Height - (ActualHeightPixels())) / 2) + offset;
        Native.MoveWindow(new WindowInteropHelper(this).Handle, (int)x, (int)y);
    }

    private double ActualWidthPixels() => Width * Scale();

    private double ActualHeightPixels() => Height * Scale();

    private void SetSize(double bodyWidth)
    {
        var width = Math.Clamp(bodyWidth, SmallestWidth, MaxWidthDip);
        var height = width * image.PixelHeight / Math.Max(1, image.PixelWidth);
        Width = width + (Shadow * 2);
        Height = height + (Shadow * 2);
    }

    private void Zoom(int delta)
    {
        var handle = new WindowInteropHelper(this).Handle;
        Native.GetWindowRect(handle, out var before);
        var factor = 1 + (delta / 120.0 * 0.08);
        SetSize((Width - (Shadow * 2)) * factor);
        UpdateLayout();
        var scale = Scale();
        var newWidth = Width * scale;
        var newHeight = Height * scale;
        var centerX = (before.Left + before.Right) / 2.0;
        var centerY = (before.Top + before.Bottom) / 2.0;
        Native.MoveWindow(handle, (int)(centerX - (newWidth / 2)), (int)(centerY - (newHeight / 2)));
    }

    private ContextMenu Menu(Action<byte[]> copy)
    {
        var menu = new ContextMenu();
        var opacity = new MenuItem { Header = "Opacity" };
        foreach (var value in new[] { 1.0, 0.75, 0.5, 0.25 })
        {
            var item = new MenuItem { Header = $"{(int)(value * 100)}%" };
            item.Click += (_, _) => Opacity = value;
            opacity.Items.Add(item);
        }
        menu.Items.Add(opacity);
        menu.Items.Add(Item("Lock (Clicks Go Through)", () => SetLocked(true)));
        menu.Items.Add(Item("Copy", () => copy(png)));
        menu.Items.Add(Item("Actual Size", () =>
        {
            SetSize(image.PixelWidth / Scale());
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Close", Close));
        return menu;
    }

    private static MenuItem Item(string header, Action click)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => click();
        return item;
    }
}
