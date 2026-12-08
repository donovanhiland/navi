using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Navi.Core;

namespace Navi.App;

public sealed class BackdropEditor : Window
{
    private const int PreviewLimit = 1100;

    private readonly BitmapSource image;
    private readonly double scale;
    private readonly Action<byte[]> apply;
    private readonly Image preview = new() { Stretch = Stretch.Uniform };
    private readonly StackPanel side = new() { Width = 250, Margin = new Thickness(14, 12, 14, 12) };
    private int gradient;
    private double padding = Backdrop.Padding;
    private double corners = Backdrop.CornerRadius;
    private bool shadow = true;
    private bool balance;
    private BackdropAspect aspect = BackdropAspect.Auto;

    public BackdropEditor(BitmapSource image, double scale, Action<byte[]> apply)
    {
        this.image = image ?? throw new ArgumentNullException(nameof(image));
        this.scale = scale;
        this.apply = apply ?? throw new ArgumentNullException(nameof(apply));
        Title = "Navi Background";
        Background = NaviTheme.WindowBackground;
        Foreground = NaviTheme.Text;
        FontFamily = NaviTheme.Font;
        FontSize = NaviTheme.FontSize;
        Width = 980;
        Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new Border { Margin = new Thickness(20), Child = preview });
        var panel = new Border { Background = NaviTheme.Sidebar, Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = side } };
        Grid.SetColumn(panel, 1);
        grid.Children.Add(panel);
        Content = grid;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            if (e.Key == Key.Enter) Apply();
        };
        SourceInitialized += (_, _) => Native.UseDarkTitleBar(new System.Windows.Interop.WindowInteropHelper(this).Handle);
        Build();
        Render();
    }

    private static Color ToColor(Rgb c) => Color.FromRgb(c.R, c.G, c.B);

    private static TextBlock Header(string text) => new() { Text = text, Foreground = NaviTheme.SectionTitle, FontWeight = FontWeights.Medium, Margin = new Thickness(0, 12, 0, 6) };

    private void Build()
    {
        side.Children.Clear();
        side.Children.Add(Header("Background"));
        var swatches = new UniformGrid { Columns = 5 };
        var none = Swatch(Brushes.Transparent, gradient < 0, () => gradient = -1);
        ((Border)none).BorderBrush = gradient < 0 ? NaviTheme.Accent : NaviTheme.Dim;
        swatches.Children.Add(none);
        for (var i = 0; i < Backdrop.Gradients.Count; i++)
        {
            var (from, to) = Backdrop.Gradients[i];
            var index = i;
            swatches.Children.Add(Swatch(new LinearGradientBrush(ToColor(from), ToColor(to), 45), gradient == i, () => gradient = index));
        }
        side.Children.Add(swatches);
        side.Children.Add(Header($"Padding  {padding:0}"));
        side.Children.Add(Slider(0, 200, padding, v => padding = v));
        side.Children.Add(Header($"Corners  {corners:0}"));
        side.Children.Add(Slider(0, 40, corners, v => corners = v));
        side.Children.Add(Check("Shadow", shadow, v => shadow = v));
        side.Children.Add(Check("Auto-balance", balance, v => balance = v));
        side.Children.Add(Header("Aspect ratio"));
        var aspects = new WrapPanel();
        foreach (var each in Backdrop.Aspects)
        {
            var target = each;
            var chip = new Border { Margin = new Thickness(0, 0, 6, 6), Padding = new Thickness(10, 3, 10, 4), CornerRadius = new CornerRadius(9), Background = each == aspect ? NaviTheme.Accent : NaviTheme.ButtonFill, Cursor = Cursors.Hand, Child = new TextBlock { Text = Backdrop.Title(each), Foreground = each == aspect ? Brushes.White : NaviTheme.Text, FontSize = NaviTheme.SmallFontSize } };
            chip.MouseLeftButtonUp += (_, _) =>
            {
                aspect = target;
                Build();
                Render();
            };
            aspects.Children.Add(chip);
        }
        side.Children.Add(aspects);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(TextButton("Cancel", NaviTheme.ButtonFill, Close));
        buttons.Children.Add(TextButton("Apply", NaviTheme.Accent, Apply));
        side.Children.Add(buttons);
    }

    private Border Swatch(Brush fill, bool on, Action pick)
    {
        var swatch = new Border { Width = 34, Height = 34, Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(8), Background = fill, BorderBrush = on ? NaviTheme.Accent : new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(on ? 3 : 1), Cursor = Cursors.Hand };
        swatch.MouseLeftButtonUp += (_, _) =>
        {
            pick();
            Build();
            Render();
        };
        return swatch;
    }

    private Slider Slider(double min, double max, double value, Action<double> set)
    {
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, Margin = new Thickness(0, 0, 0, 4) };
        slider.ValueChanged += (_, e) =>
        {
            set(Math.Round(e.NewValue));
            Render();
        };
        slider.PreviewMouseLeftButtonUp += (_, _) => Build();
        return slider;
    }

    private CheckBox Check(string text, bool value, Action<bool> set)
    {
        var box = new CheckBox { Content = text, IsChecked = value, Foreground = NaviTheme.Text, Margin = new Thickness(0, 12, 0, 0) };
        box.Click += (_, _) =>
        {
            set(box.IsChecked == true);
            Render();
        };
        return box;
    }

    private static Button TextButton(string text, Brush fill, Action click)
    {
        var factory = new FrameworkElementFactory(typeof(Border));
        factory.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        factory.SetValue(Border.BackgroundProperty, fill);
        factory.SetValue(Border.PaddingProperty, new Thickness(14, 5, 14, 6));
        factory.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        var button = new Button { Margin = new Thickness(8, 0, 0, 0), Cursor = Cursors.Hand, Template = new ControlTemplate(typeof(Button)) { VisualTree = factory }, Content = new TextBlock { Text = text, Foreground = Brushes.White } };
        button.Click += (_, _) => click();
        return button;
    }

    private void Render()
    {
        var factor = Math.Min(1.0, PreviewLimit / (double)Math.Max(image.PixelWidth, image.PixelHeight));
        preview.Source = Draw(factor);
    }

    private RenderTargetBitmap Draw(double factor)
    {
        var content = new Int32Rect(0, 0, image.PixelWidth, image.PixelHeight);
        if (balance)
        {
            var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
            var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            converted.CopyPixels(pixels, image.PixelWidth * 4, 0);
            var width = image.PixelWidth;
            var (x, y, w, h) = Backdrop.BalancedRect(image.PixelWidth, image.PixelHeight, (px, py) => BitConverter.ToUInt32(pixels, ((py * width) + px) * 4));
            content = new Int32Rect(x, y, w, h);
        }
        var source = content.Width == image.PixelWidth && content.Height == image.PixelHeight ? image : new CroppedBitmap(image, content);
        var pad = padding * scale * factor;
        var contentWidth = source.PixelWidth * factor;
        var contentHeight = source.PixelHeight * factor;
        var (canvasWidth, canvasHeight) = Backdrop.CanvasSize((int)Math.Round(contentWidth), (int)Math.Round(contentHeight), pad, Backdrop.Ratio(aspect));
        var rect = new Rect((canvasWidth - contentWidth) / 2, (canvasHeight - contentHeight) / 2, contentWidth, contentHeight);
        var radius = corners * scale * factor;
        var root = new ContainerVisual();
        var fill = new DrawingVisual();
        using (var dc = fill.RenderOpen())
        {
            if (gradient >= 0)
            {
                var (from, to) = Backdrop.Gradients[gradient];
                dc.DrawRectangle(new LinearGradientBrush(ToColor(from), ToColor(to), new Point(0, 0), new Point(1, 1)), null, new Rect(0, 0, canvasWidth, canvasHeight));
            }
        }
        root.Children.Add(fill);
        if (shadow && pad > 0)
        {
            var shade = new DrawingVisual { Effect = new BlurEffect { Radius = 40 * scale * factor, RenderingBias = RenderingBias.Performance } };
            using (var dc = shade.RenderOpen())
            {
                var offset = rect;
                offset.Offset(0, 10 * scale * factor);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(115, 0, 0, 0)), null, offset, radius, radius);
            }
            root.Children.Add(shade);
        }
        var body = new DrawingVisual();
        using (var dc = body.RenderOpen())
        {
            dc.PushClip(new RectangleGeometry(rect, radius, radius));
            dc.DrawImage(source, rect);
            dc.Pop();
        }
        root.Children.Add(body);
        var target = new RenderTargetBitmap(canvasWidth, canvasHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(root);
        target.Freeze();
        return target;
    }

    private void Apply()
    {
        var result = Draw(1.0);
        var pixels = new byte[result.PixelWidth * result.PixelHeight * 4];
        result.CopyPixels(pixels, result.PixelWidth * 4, 0);
        var png = gradient < 0 ? EncodeWithAlpha(result) : PngEncoder.EncodeBgra(pixels, result.PixelWidth, result.PixelHeight, result.PixelWidth * 4);
        Close();
        apply(png);
    }

    private static byte[] EncodeWithAlpha(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = new System.IO.MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
}
