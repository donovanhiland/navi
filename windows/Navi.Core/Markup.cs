namespace Navi.Core;

public enum MarkupTool
{
    Select,
    Arrow,
    Rectangle,
    FilledRectangle,
    Ellipse,
    Line,
    Pencil,
    Highlighter,
    Text,
    Counter,
    Blur,
    Pixelate,
    Spotlight,
    Crop,
}

public readonly record struct MarkPoint(double X, double Y);

public static class Markup
{
    public static IReadOnlyList<MarkupTool> Tools { get; } = Enum.GetValues<MarkupTool>();

    public static IReadOnlyList<double> StrokeSizes { get; } = [2, 4, 8];

    public static string Title(MarkupTool tool) => tool switch
    {
        MarkupTool.FilledRectangle => "Filled rectangle",
        _ => tool.ToString(),
    };

    public static char Shortcut(MarkupTool tool) => tool switch
    {
        MarkupTool.Select => 'V',
        MarkupTool.Arrow => 'A',
        MarkupTool.Rectangle => 'R',
        MarkupTool.FilledRectangle => 'F',
        MarkupTool.Ellipse => 'O',
        MarkupTool.Line => 'L',
        MarkupTool.Pencil => 'P',
        MarkupTool.Highlighter => 'H',
        MarkupTool.Text => 'T',
        MarkupTool.Counter => 'N',
        MarkupTool.Blur => 'B',
        MarkupTool.Pixelate => 'X',
        MarkupTool.Spotlight => 'S',
        MarkupTool.Crop => 'C',
        _ => ' ',
    };

    public static (double X, double Y, double Width, double Height) Bounds(MarkupTool kind, MarkPoint start, MarkPoint end, IReadOnlyList<MarkPoint> points, double width, double fontSize)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (kind is MarkupTool.Pencil or MarkupTool.Highlighter && points.Count > 0)
        {
            var minX = points.Min(p => p.X);
            var minY = points.Min(p => p.Y);
            var pad = kind == MarkupTool.Highlighter ? width * 2 : width / 2;
            return (minX - pad, minY - pad, points.Max(p => p.X) - minX + (pad * 2), points.Max(p => p.Y) - minY + (pad * 2));
        }
        if (kind == MarkupTool.Counter)
        {
            var r = CounterRadius(fontSize);
            return (start.X - r, start.Y - r, r * 2, r * 2);
        }
        var (x, y, w, h) = Box(start, end);
        var grow = Math.Max(width, 4);
        return (x - grow, y - grow, w + (grow * 2), h + (grow * 2));
    }

    public static MarkupTool? ForShortcut(char key) =>
        Tools.Cast<MarkupTool?>().FirstOrDefault(tool => Shortcut(tool!.Value) == char.ToUpperInvariant(key));

    public static (MarkPoint ShaftEnd, MarkPoint Tip, MarkPoint Left, MarkPoint Right)? Arrow(MarkPoint start, MarkPoint end, double width)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        if (length <= 1) return null;
        var angle = Math.Atan2(dy, dx);
        var head = Math.Min(length * 0.6, Math.Max(width * 4.5, 18));
        var half = head * 0.9 / 2;
        var shaftEnd = new MarkPoint(end.X - (Math.Cos(angle) * head * 0.8), end.Y - (Math.Sin(angle) * head * 0.8));
        var back = new MarkPoint(end.X - (Math.Cos(angle) * head), end.Y - (Math.Sin(angle) * head));
        var nx = -Math.Sin(angle) * half;
        var ny = Math.Cos(angle) * half;
        return (shaftEnd, end, new MarkPoint(back.X + nx, back.Y + ny), new MarkPoint(back.X - nx, back.Y - ny));
    }

    public static (double X, double Y, double Width, double Height) Box(MarkPoint a, MarkPoint b) =>
        (Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));

    public static double CounterRadius(double fontSize) => fontSize * 0.8;

    public static double FontSize(double strokeSize, double scale) => ((strokeSize * 3) + 8) * scale * 1.6;
}
