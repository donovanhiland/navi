using Navi.Core;

namespace Navi.Core.Tests;

public class MarkupTests
{
    [Fact]
    public void Every_tool_has_its_own_letter()
    {
        var letters = Markup.Tools.Select(Markup.Shortcut).ToList();
        Assert.Equal(letters.Count, letters.Distinct().Count());
        Assert.Equal(MarkupTool.Counter, Markup.ForShortcut('n'));
        Assert.Null(Markup.ForShortcut('q'));
    }

    [Fact]
    public void Arrow_head_matches_the_mac_shape()
    {
        var arrow = Markup.Arrow(new MarkPoint(0, 0), new MarkPoint(100, 0), 4);
        Assert.NotNull(arrow);
        var (shaftEnd, tip, left, right) = arrow.Value;
        Assert.Equal(100, tip.X);
        Assert.Equal(100 - (18 * 0.8), shaftEnd.X, 6);
        Assert.Equal(82, left.X, 6);
        Assert.Equal(8.1, left.Y, 6);
        Assert.Equal(-8.1, right.Y, 6);
    }

    [Fact]
    public void A_tiny_arrow_draws_nothing() =>
        Assert.Null(Markup.Arrow(new MarkPoint(5, 5), new MarkPoint(5.5, 5), 4));

    [Fact]
    public void Box_works_in_any_drag_direction() =>
        Assert.Equal((10.0, 20.0, 30.0, 40.0), Markup.Box(new MarkPoint(40, 60), new MarkPoint(10, 20)));
}

public class MarkupBoundsTests
{
    [Fact]
    public void Pencil_bounds_cover_the_stroke()
    {
        var (x, y, w, h) = Markup.Bounds(MarkupTool.Pencil, default, default, [new MarkPoint(10, 10), new MarkPoint(30, 50)], 4, 0);
        Assert.Equal((8.0, 8.0, 24.0, 44.0), (x, y, w, h));
    }

    [Fact]
    public void Counter_bounds_are_its_circle() =>
        Assert.Equal((92.0, 92.0, 16.0, 16.0), Markup.Bounds(MarkupTool.Counter, new MarkPoint(100, 100), new MarkPoint(100, 100), [], 0, 10));
}
