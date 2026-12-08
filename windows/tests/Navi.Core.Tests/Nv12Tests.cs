using Navi.Core;

namespace Navi.Core.Tests;

public class Nv12Tests
{
    private static byte[] Convert(byte r, byte g, byte b)
    {
        const int width = 4, height = 2;
        var bgra = new byte[width * height * 4];
        for (var i = 0; i < bgra.Length; i += 4)
        {
            bgra[i] = b;
            bgra[i + 1] = g;
            bgra[i + 2] = r;
            bgra[i + 3] = 255;
        }
        var nv12 = new byte[Nv12.Size(width, height)];
        Nv12.FromBgra(bgra, width * 4, width, height, nv12);
        return nv12;
    }

    [Theory]
    [InlineData(255, 255, 255, 235, 128, 128)]
    [InlineData(0, 0, 0, 16, 128, 128)]
    [InlineData(255, 0, 0, 62, 102, 240)]
    [InlineData(0, 0, 255, 31, 240, 118)]
    public void Matches_bt709_limited_range(byte r, byte g, byte b, int y, int u, int v)
    {
        var nv12 = Convert(r, g, b);
        Assert.InRange(nv12[0], y - 2, y + 2);
        Assert.InRange(nv12[8], u - 2, u + 2);
        Assert.InRange(nv12[9], v - 2, v + 2);
        Assert.Equal(12, nv12.Length);
    }
}
