using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Navi.App;

public static class Toast
{
    private static Window? current;

    public static void Show(string message, System.Drawing.Point near, Color? swatch = null)
    {
        current?.Close();
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 16, 0) };
        if (swatch is { } color)
        {
            row.Children.Add(new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(color), BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0) });
        }
        row.Children.Add(new TextBlock { Text = message, FontSize = 13, FontWeight = FontWeights.Medium, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 470, VerticalAlignment = VerticalAlignment.Center });
        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ShowActivated = false,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight,
            Left = -10000,
            Top = -10000,
            Title = "Navi Toast",
            FontFamily = NaviTheme.Font,
            Content = new Border { Height = 34, CornerRadius = new CornerRadius(17), Background = new SolidColorBrush(Color.FromArgb(0xEB, 0x1E, 0x1F, 0x22)), BorderBrush = NaviTheme.SurfaceEdge, BorderThickness = new Thickness(1), Child = row },
        };
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            Native.SetWindowLong(handle, -20, Native.GetWindowLong(handle, -20) | 0x20 | 0x80 | 0x08000000);
            Native.HideFromCapture(handle);
        };
        window.ContentRendered += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            var dpi = VisualTreeHelper.GetDpi(window);
            var width = (int)(window.ActualWidth * dpi.DpiScaleX);
            var height = (int)(window.ActualHeight * dpi.DpiScaleY);
            var area = Forms.Screen.FromPoint(near).WorkingArea;
            Native.MoveWindow(handle, area.Left + ((area.Width - width) / 2), area.Bottom - height - (int)(60 * dpi.DpiScaleY));
        };
        current = window;
        window.Show();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (current != window) return;
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250));
            fade.Completed += (_, _) =>
            {
                window.Close();
                if (current == window) current = null;
            };
            window.BeginAnimation(UIElement.OpacityProperty, fade);
        };
        timer.Start();
    }
}
