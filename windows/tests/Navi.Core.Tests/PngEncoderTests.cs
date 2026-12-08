using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Navi.Core;

namespace Navi.Core.Tests;

public class PngEncoderTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 2)]
    [InlineData(17, 95)]
    [InlineData(64, 96)]
    [InlineData(250, 97)]
    [InlineData(301, 400)]
    public void Round_trips_the_exact_pixels(int width, int height)
    {
        var stride = (width * 4) + 8;
        var pixels = Pixels(width, height, stride, seed: width * height);
        var png = PngEncoder.EncodeBgra(pixels, width, height, stride);
        var (w, h, rgb) = Decode(png);
        Assert.Equal(width, w);
        Assert.Equal(height, h);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var p = (y * stride) + (x * 4);
                var o = ((y * width) + x) * 3;
                Assert.Equal(pixels[p + 2], rgb[o]);
                Assert.Equal(pixels[p + 1], rgb[o + 1]);
                Assert.Equal(pixels[p], rgb[o + 2]);
            }
        }
    }

    [Fact]
    public void Adler_combine_matches_one_pass()
    {
        var data = Pixels(123, 45, 123 * 4, seed: 7);
        var split = 4001;
        var combined = PngEncoder.AdlerCombine(PngEncoder.Adler32(data.AsSpan(0, split)), PngEncoder.Adler32(data.AsSpan(split)), data.Length - split);
        Assert.Equal(PngEncoder.Adler32(data), combined);
    }

    [Fact]
    public void Crc_matches_the_png_check_value() =>
        Assert.Equal(0xCBF43926u, PngEncoder.Crc32(0, "123456789"u8));

    [Fact]
    public void Bench_4k()
    {
        if (Environment.GetEnvironmentVariable("NAVI_BENCH") != "1") return;
        const int width = 3840, height = 2160;
        var pixels = ScreenLike(width, height);
        PngEncoder.EncodeBgra(pixels, width, height, width * 4);
        var times = new List<double>();
        byte[] png = [];
        for (var i = 0; i < 10; i++)
        {
            var start = Stopwatch.GetTimestamp();
            png = PngEncoder.EncodeBgra(pixels, width, height, width * 4);
            times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
        times.Sort();
        TestContext.Current.SendDiagnosticMessage($"png-encode-4k median {times[5]:F1} ms, {png.Length / 1024} KB");
        Console.WriteLine($"png-encode-4k median {times[5]:F1} ms, {png.Length / 1024} KB");
    }

    private static byte[] ScreenLike(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        var random = new Random(3);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = ((y * width) + x) * 4;
                var panel = ((x / 400) + (y / 300)) % 3;
                var text = (x % 9 < 2 && y % 17 < 11 && (x / 60 + y / 40) % 2 == 0) ? 120 : 0;
                pixels[i] = (byte)(30 + (panel * 40) + text);
                pixels[i + 1] = (byte)(32 + (panel * 35) + text);
                pixels[i + 2] = (byte)(36 + (panel * 30) + text + (y * 40 / height));
                pixels[i + 3] = 0;
            }
        }
        for (var n = 0; n < 200_000; n++) pixels[random.Next(pixels.Length)] = (byte)random.Next(256);
        return pixels;
    }

    private static byte[] Pixels(int width, int height, int stride, int seed)
    {
        var random = new Random(seed);
        var pixels = new byte[stride * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width * 4; x++)
            {
                pixels[(y * stride) + x] = (x / 4 + y) % 5 == 0 ? (byte)random.Next(256) : (byte)((x * 3) + y);
            }
        }
        return pixels;
    }

    private static (int Width, int Height, byte[] Rgb) Decode(byte[] png)
    {
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        var at = 8;
        int width = 0, height = 0;
        using var idat = new MemoryStream();
        var sawEnd = false;
        while (at < png.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            var type = Encoding.ASCII.GetString(png, at + 4, 4);
            var data = png.AsSpan(at + 8, length);
            var crc = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at + 8 + length));
            Assert.Equal(PngEncoder.Crc32(0, png.AsSpan(at + 4, 4 + length)), crc);
            if (type == "IHDR")
            {
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data[4..]);
                Assert.Equal(8, data[8]);
                Assert.Equal(2, data[9]);
            }
            if (type == "IDAT") idat.Write(data);
            if (type == "IEND") sawEnd = true;
            at += 12 + length;
        }
        Assert.True(sawEnd);
        idat.Position = 0;
        using var inflate = new ZLibStream(idat, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        inflate.CopyTo(raw);
        var filtered = raw.ToArray();
        var rowBytes = width * 3;
        Assert.Equal((rowBytes + 1) * height, filtered.Length);
        var rgb = new byte[rowBytes * height];
        for (var y = 0; y < height; y++)
        {
            var filter = filtered[y * (rowBytes + 1)];
            for (var i = 0; i < rowBytes; i++)
            {
                var value = filtered[(y * (rowBytes + 1)) + 1 + i];
                var left = i >= 3 ? rgb[(y * rowBytes) + i - 3] : 0;
                var up = y > 0 ? rgb[((y - 1) * rowBytes) + i] : 0;
                rgb[(y * rowBytes) + i] = filter switch
                {
                    0 => value,
                    1 => (byte)(value + left),
                    2 => (byte)(value + up),
                    _ => throw new InvalidDataException($"filter {filter}"),
                };
            }
        }
        return (width, height, rgb);
    }
}
