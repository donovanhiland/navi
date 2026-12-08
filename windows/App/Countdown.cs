using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Navi.Core;

namespace Navi.App;

public static class Countdown
{
    public static async Task Run(int seconds, PixelRect display)
    {
        if (seconds <= 0) return;
        var label = new TextBlock { FontSize = 96, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontFamily = NaviTheme.Font };
        var window = new Window
        {
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Topmost = true,
            ShowInTaskbar = false,
            ShowActivated = false,
            ResizeMode = ResizeMode.NoResize,
            Width = 160,
            Height = 160,
            Left = -10000,
            Top = -10000,
            Title = "Navi Countdown",
            Content = new Border { CornerRadius = new CornerRadius(32), Background = new SolidColorBrush(Color.FromArgb(0xD9, 0x1E, 0x1F, 0x22)), Child = label },
        };
        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            Native.SetWindowLong(handle, -20, Native.GetWindowLong(handle, -20) | 0x20 | 0x80 | 0x08000000);
            Native.HideFromCapture(handle);
            var scale = Native.DpiAt(display.X + (display.Width / 2), display.Y + (display.Height / 2)) / 96.0;
            var size = (int)(160 * scale);
            Native.Place(handle, display.X + ((display.Width - size) / 2), display.Y + ((display.Height - size) / 2), size, size);
        };
        window.Show();
        for (var remaining = seconds; remaining > 0; remaining--)
        {
            label.Text = remaining.ToString(System.Globalization.CultureInfo.InvariantCulture);
            await Task.Delay(1000).ConfigureAwait(true);
        }
        window.Close();
        await Task.Delay(80).ConfigureAwait(true);
    }
}
