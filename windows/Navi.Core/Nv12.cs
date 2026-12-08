namespace Navi.Core;

public static unsafe class Nv12
{
    public static int Size(int width, int height) => width * height * 3 / 2;

    public static void FromBgra(byte[] bgra, int stride, int width, int height, byte[] nv12)
    {
        ArgumentNullException.ThrowIfNull(bgra);
        ArgumentNullException.ThrowIfNull(nv12);
        if (nv12.Length < Size(width, height) || bgra.Length < stride * height) throw new ArgumentException("A buffer is too small.");
        fixed (byte* source = bgra)
        fixed (byte* target = nv12) FromBgra(source, stride, width, height, target);
    }

    public static void FromBgra(byte* bgra, int stride, int width, int height, byte* nv12)
    {
        var uv = nv12 + ((long)width * height);
        Parallel.For(0, height / 2, pair =>
        {
            var y0 = pair * 2;
            var top = bgra + ((long)y0 * stride);
            var bottom = top + stride;
            var lumaTop = nv12 + ((long)y0 * width);
            var lumaBottom = lumaTop + width;
            var chroma = uv + ((long)pair * width);
            for (var x = 0; x < width; x += 2)
            {
                int r = 0, g = 0, b = 0;
                Pixel(top + (x * 4), lumaTop + x, ref r, ref g, ref b);
                Pixel(top + ((x + 1) * 4), lumaTop + x + 1, ref r, ref g, ref b);
                Pixel(bottom + (x * 4), lumaBottom + x, ref r, ref g, ref b);
                Pixel(bottom + ((x + 1) * 4), lumaBottom + x + 1, ref r, ref g, ref b);
                chroma[x] = (byte)((((-26 * r) - (87 * g) + (112 * b)) >> 10) + 128);
                chroma[x + 1] = (byte)((((112 * r) - (102 * g) - (10 * b)) >> 10) + 128);
            }
        });
    }

    private static void Pixel(byte* p, byte* luma, ref int r, ref int g, ref int b)
    {
        int pb = p[0], pg = p[1], pr = p[2];
        *luma = (byte)((((47 * pr) + (157 * pg) + (16 * pb)) >> 8) + 16);
        r += pr;
        g += pg;
        b += pb;
    }
}
