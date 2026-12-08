using Navi.Core;

namespace Navi.Core.Tests;

public class ScrollStitcherTests
{
    private const int Width = 120;
    private const int Height = 600;
    private const int Header = 40;
    private const int Footer = 30;

    private static byte[] Page(int rows)
    {
        var random = new Random(11);
        var page = new byte[Width * 4 * rows];
        for (var y = 0; y < rows; y++)
        {
            var shade = random.Next(256);
            for (var x = 0; x < Width; x++)
            {
                var i = ((y * Width) + x) * 4;
                page[i] = (byte)(shade + (x * 3));
                page[i + 1] = (byte)((y * 7) + (x % 13));
                page[i + 2] = (byte)(shade ^ (x * 5));
                page[i + 3] = 255;
            }
        }
        return page;
    }

    private static byte[] Frame(byte[] page, int top)
    {
        var frame = new byte[Width * 4 * Height];
        Array.Copy(page, top * Width * 4, frame, 0, frame.Length);
        for (var y = 0; y < Header; y++) Array.Fill(frame, (byte)200, y * Width * 4, Width * 4);
        for (var y = Height - Footer; y < Height; y++) Array.Fill(frame, (byte)90, y * Width * 4, Width * 4);
        return frame;
    }

    [Fact]
    public void Finds_how_far_the_page_moved()
    {
        var page = Page(3000);
        var a = ScrollStitcher.Signatures(Frame(page, 0), Width, Height, Width * 4);
        var b = ScrollStitcher.Signatures(Frame(page, 230), Width, Height, Width * 4);
        Assert.Equal(230, ScrollStitcher.Offset(a, b));
    }

    [Fact]
    public void Unrelated_frames_do_not_match()
    {
        var a = ScrollStitcher.Signatures(Frame(Page(3000), 0), Width, Height, Width * 4);
        var other = new Random(99);
        var noise = new byte[Width * 4 * Height];
        other.NextBytes(noise);
        Assert.Null(ScrollStitcher.Offset(a, ScrollStitcher.Signatures(noise, Width, Height, Width * 4)));
    }

    [Fact]
    public void Stitches_a_long_page_once_with_header_and_footer_kept_out_of_the_middle()
    {
        var page = Page(3000);
        var stitcher = new ScrollStitcher(Width, Height);
        for (var k = 0; k <= 10; k++) Assert.True(stitcher.Add(Frame(page, k * 200), Width * 4));
        Assert.Equal(600 + (10 * 200), stitcher.Height);
        var result = stitcher.Result();
        for (var y = Header; y < stitcher.Height - Footer; y += 37)
        {
            Assert.Equal(page.AsSpan(y * Width * 4, Width * 4).ToArray(), result.AsSpan(y * Width * 4, Width * 4).ToArray());
        }
    }

    [Fact]
    public void Small_moves_are_skipped()
    {
        var page = Page(3000);
        var stitcher = new ScrollStitcher(Width, Height);
        stitcher.Add(Frame(page, 0), Width * 4);
        Assert.False(stitcher.Add(Frame(page, 60), Width * 4));
        Assert.Equal(Height, stitcher.Height);
    }
}
