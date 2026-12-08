using Navi.Core;

namespace Navi.Core.Tests;

public class MagnifierPlacementTests
{
    private static readonly PixelRect Screen = new(0, 0, 1000, 800);

    [Fact]
    public void Sits_right_and_below_when_it_fits() =>
        Assert.Equal(new Side(1, 1), MagnifierPlacement.Fit(100, 100, 76, 98, Screen, 1, null, Side.Standard));

    [Fact]
    public void Flips_at_the_right_and_bottom_edges() =>
        Assert.Equal(new Side(-1, -1), MagnifierPlacement.Fit(950, 750, 76, 98, Screen, 1, null, Side.Standard));

    [Fact]
    public void Goes_back_only_with_room_to_spare()
    {
        var x = 1000 - 4 - 76 - 20 - 10;
        Assert.Equal(1, MagnifierPlacement.Fit(x, 100, 76, 98, Screen, 1, null, Side.Standard).X);
        Assert.Equal(-1, MagnifierPlacement.Fit(x, 100, 76, 98, Screen, 1, new Side(-1, 1), Side.Standard).X);
        Assert.Equal(1, MagnifierPlacement.Fit(x - 40, 100, 76, 98, Screen, 1, new Side(-1, 1), Side.Standard).X);
    }

    [Fact]
    public void Stays_away_from_the_middle_of_the_area()
    {
        var area = new PixelRect(100, 100, 200, 200);
        Assert.Equal(new Side(1, 1), MagnifierPlacement.Away(300, 300, area, Side.Standard));
        Assert.Equal(new Side(-1, -1), MagnifierPlacement.Away(100, 100, area, Side.Standard));
        Assert.Equal(new Side(-1, 1), MagnifierPlacement.Away(200, 200, area, new Side(-1, 1)));
    }

    [Fact]
    public void Picks_the_top_window_under_the_point()
    {
        var top = new OnScreenWindow(1, new PixelRect(0, 0, 100, 100), 1, "top");
        var under = new OnScreenWindow(2, new PixelRect(0, 0, 500, 500), 2, "under");
        Assert.Equal(top, WindowPick.At([top, under], 50, 50));
        Assert.Equal(under, WindowPick.At([top, under], 200, 200));
        Assert.Null(WindowPick.At([top, under], 600, 600));
    }
}
