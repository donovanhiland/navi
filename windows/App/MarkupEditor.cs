using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Navi.Core;
using Forms = System.Windows.Forms;

namespace Navi.App;

public sealed class Mark
{
    public required MarkupTool Kind { get; init; }

    public MarkPoint Start { get; set; }

    public MarkPoint End { get; set; }

    public List<MarkPoint> Points { get; init; } = [];

    public Color Color { get; set; }

    public double Width { get; set; }

    public string? Text { get; set; }

    public int Number { get; init; }

    public double FontSize { get; set; }

    public Mark Copy() => new()
    {
        Kind = Kind,
        Start = Start,
        End = End,
        Points = [.. Points],
        Color = Color,
        Width = Width,
        Text = Text,
        Number = Number,
        FontSize = FontSize,
    };
}

public sealed class MarkupCanvas : FrameworkElement
{
    private static readonly Typeface TextFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface CounterFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Black, FontStretches.Normal);
    private static readonly Brush Shade = Frozen(new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)));
    private static readonly Brush CropShade = Frozen(new SolidColorBrush(Color.FromArgb(0xA0, 0, 0, 0)));

    private readonly DrawingGroup pixelated;
    private readonly ImageSource blurred;

    public MarkupCanvas(BitmapSource image)
    {
        Image = image ?? throw new ArgumentNullException(nameof(image));
        var size = Math.Max(image.PixelWidth, image.PixelHeight);
        var blurFactor = Math.Max(4, size / 160.0);
        var blurSmall = new TransformedBitmap(image, new ScaleTransform(1 / blurFactor, 1 / blurFactor));
        blurSmall.Freeze();
        blurred = blurSmall;
        var pixelFactor = Math.Max(10, size / 90.0);
        var pixelSmall = new TransformedBitmap(image, new ScaleTransform(1 / pixelFactor, 1 / pixelFactor));
        pixelSmall.Freeze();
        pixelated = new DrawingGroup();
        RenderOptions.SetBitmapScalingMode(pixelated, BitmapScalingMode.NearestNeighbor);
        using (var dc = pixelated.Open()) dc.DrawImage(pixelSmall, new Rect(0, 0, image.PixelWidth, image.PixelHeight));
        pixelated.Freeze();
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    public BitmapSource Image { get; }

    public List<Mark> Marks { get; set; } = [];

    public Mark? Live { get; set; }

    public Rect? CropBox { get; set; }

    public Mark? Selected { get; set; }

    public static Rect Bounds(Mark mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        if (mark.Kind == MarkupTool.Text)
        {
            var text = new FormattedText(mark.Text ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, TextFace, mark.FontSize, Brushes.Black, 1.0);
            return new Rect(mark.Start.X - 4, mark.Start.Y - 4, text.Width + 8, text.Height + 8);
        }
        var (x, y, w, h) = Markup.Bounds(mark.Kind, mark.Start, mark.End, mark.Points, mark.Width, mark.FontSize);
        return new Rect(x, y, w, h);
    }

    public static bool IsBox(MarkupTool kind) => kind is MarkupTool.Rectangle or MarkupTool.FilledRectangle or MarkupTool.Ellipse or MarkupTool.Blur or MarkupTool.Pixelate or MarkupTool.Spotlight;

    public static IReadOnlyList<MarkPoint> Handles(Mark mark)
    {
        ArgumentNullException.ThrowIfNull(mark);
        if (mark.Kind is MarkupTool.Arrow or MarkupTool.Line) return [mark.Start, mark.End];
        if (!IsBox(mark.Kind)) return [];
        var (x, y, w, h) = Markup.Box(mark.Start, mark.End);
        return [new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h)];
    }

    public int HandleAt(Mark mark, MarkPoint at)
    {
        var handles = Handles(mark);
        var reach = 10 * PixelsPerUnit;
        for (var i = 0; i < handles.Count; i++)
        {
            if (Math.Abs(handles[i].X - at.X) <= reach && Math.Abs(handles[i].Y - at.Y) <= reach) return i;
        }
        return -1;
    }

    public Mark? HitTest(MarkPoint at)
    {
        for (var i = Marks.Count - 1; i >= 0; i--)
        {
            var bounds = Bounds(Marks[i]);
            bounds.Inflate(6 * PixelsPerUnit, 6 * PixelsPerUnit);
            if (bounds.Contains(at.X, at.Y)) return Marks[i];
        }
        return null;
    }

    public double PixelsPerUnit => ActualWidth <= 0 ? 1 : Image.PixelWidth / ActualWidth;

    public MarkPoint ToImage(Point at) => new(at.X * PixelsPerUnit, at.Y * PixelsPerUnit);

    public void Paint(DrawingContext dc, bool editing)
    {
        ArgumentNullException.ThrowIfNull(dc);
        var full = new Rect(0, 0, Image.PixelWidth, Image.PixelHeight);
        dc.DrawImage(Image, full);
        foreach (var mark in Marks) Draw(dc, mark, full);
        if (Live is not null) Draw(dc, Live, full);
        if (editing && Selected is not null && Marks.Contains(Selected))
        {
            var outline = Bounds(Selected);
            var dash = new Pen(Brushes.White, 1.5 * PixelsPerUnit) { DashStyle = new DashStyle([4, 3], 0) };
            dc.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)), 3 * PixelsPerUnit), outline);
            dc.DrawRectangle(null, dash, outline);
            var size = 9 * PixelsPerUnit;
            foreach (var handle in Handles(Selected))
            {
                dc.DrawRectangle(Brushes.White, new Pen(new SolidColorBrush(Color.FromArgb(0xB0, 0, 0, 0)), PixelsPerUnit), new Rect(handle.X - (size / 2), handle.Y - (size / 2), size, size));
            }
        }
        if (editing && CropBox is { } crop)
        {
            dc.DrawGeometry(CropShade, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(full), new RectangleGeometry(crop)));
            dc.DrawRectangle(null, new Pen(Brushes.White, 2 * PixelsPerUnit), crop);
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        if (ActualWidth <= 0) return;
        drawingContext.PushTransform(new ScaleTransform(1 / PixelsPerUnit, 1 / PixelsPerUnit));
        Paint(drawingContext, editing: true);
        drawingContext.Pop();
    }

    private static SolidColorBrush Frozen(SolidColorBrush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static Point P(MarkPoint p) => new(p.X, p.Y);

    private static Rect Box(Mark mark)
    {
        var (x, y, w, h) = Markup.Box(mark.Start, mark.End);
        return new Rect(x, y, w, h);
    }

    private void Draw(DrawingContext dc, Mark mark, Rect full)
    {
        var brush = new SolidColorBrush(mark.Color);
        var pen = new Pen(brush, mark.Width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var box = Box(mark);
        switch (mark.Kind)
        {
            case MarkupTool.Arrow:
                if (Markup.Arrow(mark.Start, mark.End, mark.Width) is { } arrow)
                {
                    dc.DrawLine(pen, P(mark.Start), P(arrow.ShaftEnd));
                    var head = new StreamGeometry();
                    using (var g = head.Open())
                    {
                        g.BeginFigure(P(arrow.Tip), true, true);
                        g.LineTo(P(arrow.Left), true, false);
                        g.LineTo(P(arrow.Right), true, false);
                    }
                    dc.DrawGeometry(brush, null, head);
                }
                break;
            case MarkupTool.Line:
                dc.DrawLine(pen, P(mark.Start), P(mark.End));
                break;
            case MarkupTool.Rectangle:
                dc.DrawRoundedRectangle(null, pen, box, mark.Width, mark.Width);
                break;
            case MarkupTool.FilledRectangle:
                dc.DrawRoundedRectangle(brush, null, box, mark.Width, mark.Width);
                break;
            case MarkupTool.Ellipse:
                dc.DrawEllipse(null, pen, new Point(box.X + (box.Width / 2), box.Y + (box.Height / 2)), box.Width / 2, box.Height / 2);
                break;
            case MarkupTool.Pencil:
                DrawPath(dc, pen, mark.Points);
                break;
            case MarkupTool.Highlighter:
                var marker = new Pen(new SolidColorBrush(Color.FromArgb(115, mark.Color.R, mark.Color.G, mark.Color.B)), mark.Width * 4) { StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square, LineJoin = PenLineJoin.Round };
                DrawPath(dc, marker, mark.Points);
                break;
            case MarkupTool.Text:
                var text = new FormattedText(mark.Text ?? "", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, TextFace, mark.FontSize, brush, 1.0);
                var halo = text.BuildGeometry(P(mark.Start));
                var contrast = mark.Color.R + mark.Color.G + mark.Color.B > 384 ? Colors.Black : Colors.White;
                dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(160, contrast.R, contrast.G, contrast.B)), mark.FontSize / 8) { LineJoin = PenLineJoin.Round }, halo);
                dc.DrawText(text, P(mark.Start));
                break;
            case MarkupTool.Counter:
                var radius = Markup.CounterRadius(mark.FontSize);
                dc.DrawEllipse(brush, null, P(mark.Start), radius, radius);
                var label = new FormattedText(mark.Number.ToString(CultureInfo.InvariantCulture), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, CounterFace, mark.FontSize, Brushes.White, 1.0);
                dc.DrawText(label, new Point(mark.Start.X - (label.Width / 2), mark.Start.Y - (label.Height / 2)));
                break;
            case MarkupTool.Blur:
                dc.PushClip(new RectangleGeometry(box));
                dc.DrawImage(blurred, full);
                dc.Pop();
                break;
            case MarkupTool.Pixelate:
                dc.PushClip(new RectangleGeometry(box));
                dc.DrawDrawing(pixelated);
                dc.Pop();
                break;
            case MarkupTool.Spotlight:
                var radiusBox = Math.Min(16 * PixelsPerUnit, Math.Min(box.Width, box.Height) / 2);
                dc.DrawGeometry(Shade, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(full), new RectangleGeometry(box, radiusBox, radiusBox)));
                break;
            default:
                break;
        }
    }

    private static void DrawPath(DrawingContext dc, Pen pen, List<MarkPoint> points)
    {
        if (points.Count == 0) return;
        var path = new StreamGeometry();
        using (var g = path.Open())
        {
            g.BeginFigure(P(points[0]), false, false);
            if (points.Count == 1) g.LineTo(P(points[0]), true, true);
            g.PolyLineTo(points.Skip(1).Select(P).ToList(), true, true);
        }
        dc.DrawGeometry(null, pen, path);
    }
}

public sealed class MarkupEditor : Window
{
    private static readonly Color[] Presets =
    [
        Color.FromRgb(245, 59, 59), Color.FromRgb(255, 148, 0), Color.FromRgb(255, 204, 0), Color.FromRgb(51, 199, 89),
        Color.FromRgb(0, 122, 255), Color.FromRgb(176, 82, 222), Colors.White, Colors.Black,
    ];

    private static readonly string[] SizeNames = ["Thin", "Medium", "Thick"];

    private static readonly Dictionary<MarkupTool, string> Glyphs = new()
    {
        [MarkupTool.Select] = "⬉",
        [MarkupTool.Arrow] = "↗",
        [MarkupTool.Rectangle] = "▭",
        [MarkupTool.FilledRectangle] = "■",
        [MarkupTool.Ellipse] = "◯",
        [MarkupTool.Line] = "╱",
        [MarkupTool.Pencil] = "✎",
        [MarkupTool.Highlighter] = "▬",
        [MarkupTool.Text] = "T",
        [MarkupTool.Counter] = "①",
        [MarkupTool.Blur] = "◌",
        [MarkupTool.Pixelate] = "▦",
        [MarkupTool.Spotlight] = "◉",
        [MarkupTool.Crop] = "⌗",
    };

    private readonly MarkupCanvas canvas;
    private readonly Canvas textLayer = new();
    private readonly StackPanel tools = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Action<byte[]> done;
    private readonly double scale;
    private readonly Stack<(List<Mark> Marks, Rect? Crop)> undo = new();
    private readonly Stack<(List<Mark> Marks, Rect? Crop)> redo = new();
    private MarkupTool tool = MarkupTool.Arrow;
    private Color color = Presets[0];
    private double size = Markup.StrokeSizes[1];
    private MarkPoint? pressed;
    private Rect? cropAtPress;
    private (Mark Mark, MarkPoint From, Mark Original, bool Moved, int Handle)? moving;
    private TextBox? editing;
    private MarkPoint editingAt;

    public MarkupEditor(BitmapSource image, double scale, Action<byte[]> done)
    {
        ArgumentNullException.ThrowIfNull(image);
        this.done = done ?? throw new ArgumentNullException(nameof(done));
        this.scale = scale;
        canvas = new MarkupCanvas(image) { Cursor = Cursors.Cross };
        Title = "Navi Markup";
        Background = NaviTheme.WindowBackground;
        Foreground = NaviTheme.Text;
        FontFamily = NaviTheme.Font;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var area = Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
        var maxWidth = area.Width / scale * 0.85;
        var maxHeight = (area.Height / scale * 0.85) - 60;
        var fit = Math.Min(1, Math.Min(maxWidth / (image.PixelWidth / scale), maxHeight / (image.PixelHeight / scale)));
        canvas.Width = image.PixelWidth / scale * fit;
        canvas.Height = image.PixelHeight / scale * fit;
        SizeToContent = SizeToContent.WidthAndHeight;
        MinWidth = 760;
        var stage = new Grid { Width = canvas.Width, Height = canvas.Height, Children = { canvas, textLayer } };
        var toolbar = new Border
        {
            Background = NaviTheme.Sidebar,
            BorderBrush = NaviTheme.Divider,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(8, 6, 8, 6),
            Child = tools,
        };
        var root = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(toolbar, Dock.Top);
        root.Children.Add(toolbar);
        root.Children.Add(new Border { Padding = new Thickness(16), Child = stage, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        Content = root;
        BuildToolbar();
        canvas.MouseLeftButtonDown += OnDown;
        canvas.MouseMove += OnMove;
        canvas.MouseLeftButtonUp += OnUp;
        PreviewKeyDown += OnKey;
        SourceInitialized += (_, _) => Native.UseDarkTitleBar(new System.Windows.Interop.WindowInteropHelper(this).Handle);
    }

    private static Button Button(string label, string tip, bool on, Action click, double width = 32, Brush? fill = null)
    {
        var factory = new FrameworkElementFactory(typeof(Border));
        factory.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        factory.SetValue(Border.BackgroundProperty, on ? NaviTheme.Accent : fill ?? Brushes.Transparent);
        factory.SetValue(Border.MinWidthProperty, width);
        factory.SetValue(Border.HeightProperty, 30.0);
        factory.SetValue(Border.PaddingProperty, new Thickness(6, 0, 6, 0));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        factory.AppendChild(presenter);
        var button = new Button
        {
            Margin = new Thickness(1, 0, 1, 0),
            Focusable = false,
            Cursor = Cursors.Hand,
            ToolTip = tip,
            Template = new ControlTemplate(typeof(Button)) { VisualTree = factory },
            Content = new TextBlock { Text = label, FontSize = 15, Foreground = on ? Brushes.White : NaviTheme.Text },
        };
        button.Click += (_, _) => click();
        return button;
    }

    private static Border Gap() => new() { Width = 1, Height = 22, Background = NaviTheme.Divider, Margin = new Thickness(6, 0, 6, 0) };

    private void BuildToolbar()
    {
        tools.Children.Clear();
        foreach (var each in Markup.Tools)
        {
            var target = each;
            tools.Children.Add(Button(Glyphs[each], $"{Markup.Title(each)} ({Markup.Shortcut(each)})", each == tool, () =>
            {
                CommitText();
                tool = target;
                BuildToolbar();
            }));
        }
        tools.Children.Add(Gap());
        var swatch = Button("●", "Color", false, OpenColors);
        ((TextBlock)swatch.Content).Foreground = new SolidColorBrush(color);
        ((TextBlock)swatch.Content).FontSize = 20;
        tools.Children.Add(swatch);
        for (var i = 0; i < Markup.StrokeSizes.Count; i++)
        {
            var value = Markup.StrokeSizes[i];
            var dot = Button("●", SizeNames[i], value == size, () =>
            {
                size = value;
                Restyle();
                BuildToolbar();
            });
            ((TextBlock)dot.Content).FontSize = 7 + (i * 4);
            tools.Children.Add(dot);
        }
        tools.Children.Add(Gap());
        tools.Children.Add(Button("↶", "Undo (Ctrl+Z)", false, Undo));
        tools.Children.Add(Button("↷", "Redo (Ctrl+Shift+Z)", false, Redo));
        tools.Children.Add(Gap());
        tools.Children.Add(Button("Cancel", "Close without saving (Esc)", false, Close, 64, NaviTheme.ButtonFill));
        var finish = Button("Done", "Save the marks (Ctrl+Enter)", true, Finish, 64);
        tools.Children.Add(finish);
    }

    private void OpenColors()
    {
        var grid = new UniformGrid { Columns = 4, Margin = new Thickness(8) };
        var popup = new Popup { Placement = PlacementMode.MousePoint, StaysOpen = false, AllowsTransparency = true };
        foreach (var preset in Presets)
        {
            var chip = new Border { Width = 26, Height = 26, Margin = new Thickness(4), CornerRadius = new CornerRadius(13), Background = new SolidColorBrush(preset), BorderBrush = preset == color ? NaviTheme.Accent : new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(preset == color ? 3 : 1), Cursor = Cursors.Hand };
            chip.MouseLeftButtonUp += (_, _) =>
            {
                color = preset;
                popup.IsOpen = false;
                Restyle();
                BuildToolbar();
            };
            grid.Children.Add(chip);
        }
        popup.Child = new Border { Background = NaviTheme.Surface, CornerRadius = new CornerRadius(10), BorderBrush = NaviTheme.SurfaceEdge, BorderThickness = new Thickness(1), Child = grid };
        popup.IsOpen = true;
    }

    private void Remember()
    {
        undo.Push(([.. canvas.Marks.Select(m => m.Copy())], canvas.CropBox));
        redo.Clear();
    }

    private void Undo()
    {
        CommitText();
        if (undo.Count == 0) return;
        redo.Push(([.. canvas.Marks.Select(m => m.Copy())], canvas.CropBox));
        (canvas.Marks, canvas.CropBox) = undo.Pop();
        canvas.InvalidateVisual();
    }

    private void Redo()
    {
        if (redo.Count == 0) return;
        undo.Push(([.. canvas.Marks.Select(m => m.Copy())], canvas.CropBox));
        (canvas.Marks, canvas.CropBox) = redo.Pop();
        canvas.InvalidateVisual();
    }

    private int NextNumber() => canvas.Marks.Count(m => m.Kind == MarkupTool.Counter) + 1;

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        var at = canvas.ToImage(e.GetPosition(canvas));
        CommitText();
        if (tool == MarkupTool.Select)
        {
            if (canvas.Selected is { } current && canvas.Marks.Contains(current) && canvas.HandleAt(current, at) is var handle && handle >= 0)
            {
                moving = (current, at, current.Copy(), false, handle);
                canvas.CaptureMouse();
                return;
            }
            var hit = canvas.HitTest(at);
            canvas.Selected = hit;
            if (hit is not null)
            {
                moving = (hit, at, hit.Copy(), false, -1);
                canvas.CaptureMouse();
            }
            canvas.InvalidateVisual();
            return;
        }
        if (tool == MarkupTool.Text)
        {
            StartText(at, e.GetPosition(canvas));
            e.Handled = true;
            return;
        }
        if (tool == MarkupTool.Counter)
        {
            Remember();
            canvas.Marks.Add(new Mark { Kind = MarkupTool.Counter, Start = at, End = at, Color = color, Number = NextNumber(), FontSize = Markup.FontSize(size, scale) * 0.8 });
            canvas.InvalidateVisual();
            return;
        }
        pressed = at;
        cropAtPress = canvas.CropBox;
        canvas.CaptureMouse();
        canvas.Live = new Mark { Kind = tool, Start = at, End = at, Color = color, Width = size * scale, Points = [at] };
        canvas.InvalidateVisual();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (moving is null && pressed is null) UpdateCursor(canvas.ToImage(e.GetPosition(canvas)));
        if (moving is { } move)
        {
            var now = canvas.ToImage(e.GetPosition(canvas));
            var dx = now.X - move.From.X;
            var dy = now.Y - move.From.Y;
            if (!move.Moved)
            {
                if (Math.Abs(dx) < 2 && Math.Abs(dy) < 2) return;
                Remember();
                moving = move with { Moved = true };
            }
            if (move.Handle >= 0)
            {
                Resize(move.Mark, move.Original, move.Handle, now);
                canvas.InvalidateVisual();
                return;
            }
            move.Mark.Start = new MarkPoint(move.Original.Start.X + dx, move.Original.Start.Y + dy);
            move.Mark.End = new MarkPoint(move.Original.End.X + dx, move.Original.End.Y + dy);
            move.Mark.Points.Clear();
            move.Mark.Points.AddRange(move.Original.Points.Select(p => new MarkPoint(p.X + dx, p.Y + dy)));
            canvas.InvalidateVisual();
            return;
        }
        if (pressed is null || canvas.Live is not { } live) return;
        var at = canvas.ToImage(e.GetPosition(canvas));
        at = new MarkPoint(Math.Clamp(at.X, 0, canvas.Image.PixelWidth), Math.Clamp(at.Y, 0, canvas.Image.PixelHeight));
        live.End = at;
        if (live.Kind is MarkupTool.Pencil or MarkupTool.Highlighter) live.Points.Add(at);
        if (live.Kind == MarkupTool.Crop)
        {
            var (x, y, w, h) = Markup.Box(live.Start, live.End);
            canvas.CropBox = new Rect(x, y, w, h);
        }
        canvas.InvalidateVisual();
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (moving is not null)
        {
            moving = null;
            canvas.ReleaseMouseCapture();
            return;
        }
        if (pressed is null || canvas.Live is not { } live) return;
        pressed = null;
        canvas.ReleaseMouseCapture();
        canvas.Live = null;
        var (_, _, w, h) = Markup.Box(live.Start, live.End);
        var tiny = w < 3 && h < 3 && live.Kind is not (MarkupTool.Pencil or MarkupTool.Highlighter);
        if (live.Kind == MarkupTool.Crop)
        {
            var crop = canvas.CropBox;
            canvas.CropBox = cropAtPress;
            if (!tiny)
            {
                Remember();
                canvas.CropBox = crop;
            }
        }
        else if (!tiny)
        {
            Remember();
            canvas.Marks.Add(live);
            SelectNew(live);
        }
        canvas.InvalidateVisual();
    }

    private void UpdateCursor(MarkPoint at)
    {
        if (tool != MarkupTool.Select)
        {
            canvas.Cursor = tool == MarkupTool.Text ? Cursors.IBeam : Cursors.Cross;
            return;
        }
        if (canvas.Selected is { } current && canvas.Marks.Contains(current) && canvas.HandleAt(current, at) is var handle && handle >= 0)
        {
            canvas.Cursor = current.Kind is MarkupTool.Arrow or MarkupTool.Line ? Cursors.SizeAll : handle % 2 == 0 ? Cursors.SizeNWSE : Cursors.SizeNESW;
            return;
        }
        canvas.Cursor = canvas.HitTest(at) is null ? Cursors.Arrow : Cursors.SizeAll;
    }

    private static void Resize(Mark mark, Mark original, int handle, MarkPoint now)
    {
        if (mark.Kind is MarkupTool.Arrow or MarkupTool.Line)
        {
            if (handle == 0) mark.Start = now;
            else mark.End = now;
            return;
        }
        var corners = MarkupCanvas.Handles(original);
        mark.Start = corners[(handle + 2) % 4];
        mark.End = now;
    }

    private void SelectNew(Mark mark)
    {
        canvas.Selected = mark;
        tool = MarkupTool.Select;
        BuildToolbar();
    }

    private void DeleteSelected()
    {
        if (canvas.Selected is not { } mark || !canvas.Marks.Contains(mark)) return;
        Remember();
        canvas.Marks.Remove(mark);
        canvas.Selected = null;
        canvas.InvalidateVisual();
    }

    private void Restyle()
    {
        if (canvas.Selected is not { } mark || !canvas.Marks.Contains(mark)) return;
        Remember();
        mark.Color = color;
        if (mark.Kind is MarkupTool.Text) mark.FontSize = Markup.FontSize(size, scale);
        else if (mark.Kind is MarkupTool.Counter) mark.FontSize = Markup.FontSize(size, scale) * 0.8;
        else mark.Width = size * scale;
        canvas.InvalidateVisual();
    }

    private void StartText(MarkPoint at, Point view)
    {
        editingAt = at;
        var fontSize = Markup.FontSize(size, scale);
        editing = new TextBox
        {
            MinWidth = 40,
            FontSize = fontSize / canvas.PixelsPerUnit,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(color),
            Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)),
            BorderThickness = new Thickness(1),
            BorderBrush = NaviTheme.Accent,
            CaretBrush = new SolidColorBrush(color),
            AcceptsReturn = true,
            Padding = new Thickness(0),
        };
        Canvas.SetLeft(editing, view.X);
        Canvas.SetTop(editing, view.Y);
        textLayer.Children.Add(editing);
        editing.Focus();
    }

    private void CommitText()
    {
        if (editing is null) return;
        var text = editing.Text.TrimEnd();
        textLayer.Children.Remove(editing);
        editing = null;
        if (text.Length == 0) return;
        Remember();
        var mark = new Mark { Kind = MarkupTool.Text, Start = editingAt, End = editingAt, Color = color, Text = text, FontSize = Markup.FontSize(size, scale) };
        canvas.Marks.Add(mark);
        SelectNew(mark);
        canvas.InvalidateVisual();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (editing is not null)
        {
            if (e.Key == Key.Escape)
            {
                textLayer.Children.Remove(editing);
                editing = null;
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && !shift)
            {
                CommitText();
                e.Handled = true;
            }
            return;
        }
        if (e.Key == Key.Escape) Close();
        else if (e.Key is Key.Delete or Key.Back) DeleteSelected();
        else if (e.Key == Key.Enter && ctrl) Finish();
        else if (e.Key == Key.Z && ctrl && shift) Redo();
        else if (e.Key == Key.Z && ctrl) Undo();
        else if (e.Key == Key.Y && ctrl) Redo();
        else if (!ctrl && e.Key is >= Key.A and <= Key.Z && Markup.ForShortcut((char)('A' + (e.Key - Key.A))) is { } chosen)
        {
            tool = chosen;
            BuildToolbar();
        }
        else return;
        e.Handled = true;
    }

    private void Finish()
    {
        CommitText();
        var image = canvas.Image;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) canvas.Paint(dc, editing: false);
        var target = new RenderTargetBitmap(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        BitmapSource result = target;
        if (canvas.CropBox is { } crop && crop.Width >= 2 && crop.Height >= 2)
        {
            var box = new Int32Rect((int)crop.X, (int)crop.Y, Math.Max(1, (int)crop.Width), Math.Max(1, (int)crop.Height));
            result = new CroppedBitmap(target, box);
        }
        var width = result.PixelWidth;
        var height = result.PixelHeight;
        var pixels = new byte[width * height * 4];
        result.CopyPixels(pixels, width * 4, 0);
        var png = PngEncoder.EncodeBgra(pixels, width, height, width * 4);
        Close();
        done(png);
    }

    public static BitmapSource Decode(byte[] png)
    {
        using var stream = new MemoryStream(png);
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }
}
