namespace Navi.Core;

public enum BackdropAspect
{
    Auto,
    Wide,
    Standard,
    Square,
    Tall,
}

public readonly record struct Rgb(byte R, byte G, byte B);

public static class Backdrop
{
    public const double Padding = 64;
    public const double CornerRadius = 10;

    public static IReadOnlyList<(Rgb From, Rgb To)> Gradients { get; } =
    [
        (Color(0.40, 0.49, 0.98), Color(0.77, 0.38, 0.93)),
        (Color(0.98, 0.55, 0.36), Color(0.96, 0.29, 0.51)),
        (Color(0.20, 0.83, 0.68), Color(0.13, 0.52, 0.86)),
        (Color(0.99, 0.84, 0.40), Color(0.98, 0.51, 0.29)),
        (Color(0.13, 0.14, 0.20), Color(0.29, 0.31, 0.42)),
        (Color(0.92, 0.93, 0.96), Color(0.78, 0.81, 0.88)),
        (Color(0.55, 0.85, 0.98), Color(0.67, 0.55, 0.98)),
        (Color(0.36, 0.80, 0.40), Color(0.11, 0.55, 0.48)),
    ];

    public static IReadOnlyList<BackdropAspect> Aspects { get; } = Enum.GetValues<BackdropAspect>();

    public static string Title(BackdropAspect aspect) => aspect switch
    {
        BackdropAspect.Auto => "Auto",
        BackdropAspect.Wide => "16:9",
        BackdropAspect.Standard => "4:3",
        BackdropAspect.Square => "1:1",
        BackdropAspect.Tall => "9:16",
        _ => "",
    };

    public static double? Ratio(BackdropAspect aspect) => aspect switch
    {
        BackdropAspect.Wide => 16.0 / 9,
        BackdropAspect.Standard => 4.0 / 3,
        BackdropAspect.Square => 1,
        BackdropAspect.Tall => 9.0 / 16,
        _ => null,
    };

    public static (int Width, int Height) CanvasSize(int contentWidth, int contentHeight, double padding, double? ratio)
    {
        var width = contentWidth + (padding * 2);
        var height = contentHeight + (padding * 2);
        if (ratio is { } r && r > 0)
        {
            if (width / height < r) width = Math.Round(height * r);
            else height = Math.Round(width / r);
        }
        return ((int)Math.Round(width), (int)Math.Round(height));
    }

    public static (int X, int Y, int Width, int Height) BalancedRect(int width, int height, Func<int, int, uint> pixel, int tolerance = 8)
    {
        ArgumentNullException.ThrowIfNull(pixel);
        var full = (0, 0, width, height);
        if (width <= 2 || height <= 2) return full;
        var edge = pixel(0, 0);
        bool Plain(int x, int y)
        {
            var p = pixel(x, y);
            for (var shift = 0; shift < 32; shift += 8)
            {
                if (Math.Abs((int)((p >> shift) & 0xFF) - (int)((edge >> shift) & 0xFF)) > tolerance) return false;
            }
            return true;
        }
        bool RowPlain(int y)
        {
            for (var x = 0; x < width; x++) if (!Plain(x, y)) return false;
            return true;
        }
        bool ColumnPlain(int x)
        {
            for (var y = 0; y < height; y++) if (!Plain(x, y)) return false;
            return true;
        }
        var top = 0;
        while (top < height && RowPlain(top)) top++;
        if (top >= height) return full;
        var bottom = 0;
        while (bottom < height - top && RowPlain(height - 1 - bottom)) bottom++;
        var left = 0;
        while (left < width && ColumnPlain(left)) left++;
        var right = 0;
        while (right < width - left && ColumnPlain(width - 1 - right)) right++;
        var margin = Math.Min(Math.Min(top, bottom), Math.Min(left, right));
        return (left - margin, top - margin, width - left - right + (margin * 2), height - top - bottom + (margin * 2));
    }

    private static Rgb Color(double r, double g, double b) => new((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));
}
