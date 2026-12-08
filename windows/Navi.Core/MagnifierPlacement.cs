namespace Navi.Core;

public readonly record struct Side(int X, int Y)
{
    public static Side Standard => new(1, 1);
}

public static class MagnifierPlacement
{
    public const double Gap = 20;
    public const double Margin = 4;
    public const double SwitchBack = 40;
    public const double Size = 76;
    public const double FooterHeight = 22;
    public const int PixelCount = 9;

    public static Side Fit(double x, double y, double width, double height, PixelRect bounds, double scale, Side? current, Side preferred)
    {
        var gap = Gap * scale;
        var margin = Margin * scale;
        var back = SwitchBack * scale;
        var dx = preferred.X < 0 ? -1 : 1;
        var dy = preferred.Y < 0 ? -1 : 1;
        var xSlack = (current?.X ?? dx) * dx < 0 ? back : 0;
        var ySlack = (current?.Y ?? dy) * dy < 0 ? back : 0;
        var xFits = dx > 0
            ? x + gap + width + xSlack <= bounds.Right - margin
            : x - gap - width - xSlack >= bounds.X + margin;
        var yFits = dy > 0
            ? y + gap + height + ySlack <= bounds.Bottom - margin
            : y - gap - height - ySlack >= bounds.Y + margin;
        return new Side(xFits ? dx : -dx, yFits ? dy : -dy);
    }

    public static Side Away(double x, double y, PixelRect area, Side last)
    {
        var midX = area.X + (area.Width / 2.0);
        var midY = area.Y + (area.Height / 2.0);
        return new Side(x > midX ? 1 : x < midX ? -1 : last.X, y > midY ? 1 : y < midY ? -1 : last.Y);
    }

    public static (double X, double Y) TopLeft(double x, double y, double width, double height, double scale, double sideX, double sideY)
    {
        var gap = Gap * scale;
        var centerX = x + (sideX * (gap + (width / 2)));
        var centerY = y + (sideY * (gap + (height / 2)));
        return (centerX - (width / 2), centerY - (height / 2));
    }
}

public sealed record OnScreenWindow(IntPtr Handle, PixelRect Bounds, int ProcessId, string Title);

public static class WindowPick
{
    public static OnScreenWindow? At(IReadOnlyList<OnScreenWindow> topToBottom, int x, int y)
    {
        ArgumentNullException.ThrowIfNull(topToBottom);
        foreach (var window in topToBottom)
        {
            var b = window.Bounds;
            if (x >= b.X && x < b.Right && y >= b.Y && y < b.Bottom) return window;
        }
        return null;
    }
}
