using Navi.Core;

namespace Navi.Core.Tests;

public class BackdropTests
{
    [Fact]
    public void Canvas_adds_padding_on_every_side() =>
        Assert.Equal((228, 128), Backdrop.CanvasSize(100, 0, 64, null));

    [Fact]
    public void Canvas_grows_to_the_aspect_ratio()
    {
        Assert.Equal((1778, 1000), Backdrop.CanvasSize(872, 872, 64, 16.0 / 9));
        Assert.Equal((1000, 1000), Backdrop.CanvasSize(872, 500, 64, 1));
    }

    [Fact]
    public void Auto_balance_evens_out_the_plain_margins()
    {
        uint Pixel(int x, int y) => x >= 10 && x < 80 && y >= 20 && y < 50 ? 0xFF000000u : 0xFFFFFFFFu;
        Assert.Equal((0, 10, 90, 50), Backdrop.BalancedRect(100, 60, Pixel));
    }

    [Fact]
    public void A_plain_image_stays_whole() =>
        Assert.Equal((0, 0, 50, 50), Backdrop.BalancedRect(50, 50, (_, _) => 0xFFFFFFFFu));
}
