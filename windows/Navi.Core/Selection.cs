namespace Navi.Core;

public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;

    public int Bottom => Y + Height;

    public bool IsEmpty => Width <= 0 || Height <= 0;
}

public static class Selection
{
    public const int MinimumDrag = 5;

    public static PixelRect FromDrag(int startX, int startY, int endX, int endY)
    {
        var left = Math.Min(startX, endX);
        var top = Math.Min(startY, endY);
        return new PixelRect(left, top, Math.Abs(endX - startX) + 1, Math.Abs(endY - startY) + 1);
    }

    public static bool IsDrag(int startX, int startY, int endX, int endY) =>
        Math.Abs(endX - startX) >= MinimumDrag || Math.Abs(endY - startY) >= MinimumDrag;

    public static PixelRect Clamp(PixelRect rect, PixelRect bounds)
    {
        var left = Math.Max(rect.X, bounds.X);
        var top = Math.Max(rect.Y, bounds.Y);
        var right = Math.Min(rect.Right, bounds.Right);
        var bottom = Math.Min(rect.Bottom, bounds.Bottom);
        return right <= left || bottom <= top ? default : new PixelRect(left, top, right - left, bottom - top);
    }

    public static string SizeLabel(PixelRect rect) => $"{rect.Width} × {rect.Height}";
}
