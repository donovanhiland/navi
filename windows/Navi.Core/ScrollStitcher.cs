namespace Navi.Core;

public sealed class ScrollStitcher
{
    public const int MaxPixels = 40000;
    private const int Samples = 48;
    private const double MatchLimit = 6.0;

    private readonly List<byte[]> rows = [];
    private float[][]? lastSignatures;

    public ScrollStitcher(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        Width = width;
        FrameHeight = height;
    }

    public int Width { get; }

    public int FrameHeight { get; }

    public int Height => rows.Count;

    public int Accepted { get; private set; }

    public bool Full => Height >= MaxPixels;

    public static int? Offset(float[][] previous, float[][] next)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);
        var height = Math.Min(previous.Length, next.Length);
        if (height < 8) return null;
        var top = height * 15 / 100;
        var bottom = height * 85 / 100;
        var best = double.MaxValue;
        var bestOffset = -1;
        for (var dy = 0; dy < bottom - top - 4; dy++)
        {
            double total = 0;
            var count = 0;
            for (var row = top; row + dy < bottom; row += 2)
            {
                total += Distance(next[row], previous[row + dy]);
                count++;
                if (total / count > best && count > 16) break;
            }
            if (count < 4) continue;
            var score = total / count;
            if (score < best)
            {
                best = score;
                bestOffset = dy;
            }
        }
        return best <= MatchLimit ? bestOffset : null;
    }

    public static float[][] Signatures(ReadOnlySpan<byte> bgra, int width, int height, int stride)
    {
        var signatures = new float[height][];
        for (var y = 0; y < height; y++)
        {
            var signature = new float[Samples];
            var row = bgra.Slice(y * stride, width * 4);
            for (var i = 0; i < Samples; i++)
            {
                var x = (int)((i + 0.5) * width / Samples);
                var p = x * 4;
                signature[i] = (row[p] * 0.114f) + (row[p + 1] * 0.587f) + (row[p + 2] * 0.299f);
            }
            signatures[y] = signature;
        }
        return signatures;
    }

    public bool Add(ReadOnlySpan<byte> bgra, int stride)
    {
        var signatures = Signatures(bgra, Width, FrameHeight, stride);
        if (lastSignatures is null)
        {
            for (var y = 0; y < FrameHeight; y++) rows.Add(bgra.Slice(y * stride, Width * 4).ToArray());
            lastSignatures = signatures;
            Accepted = 1;
            return true;
        }
        var offset = Offset(lastSignatures, signatures);
        if (offset is not { } dy || dy < FrameHeight / 4) return false;
        var keep = FrameHeight - (FrameHeight * 15 / 100);
        var firstNew = keep - dy;
        if (firstNew < 0) return false;
        var lastOld = rows.Count - (FrameHeight - keep);
        rows.RemoveRange(lastOld, rows.Count - lastOld);
        for (var y = firstNew; y < FrameHeight && rows.Count < MaxPixels; y++) rows.Add(bgra.Slice(y * stride, Width * 4).ToArray());
        lastSignatures = signatures;
        Accepted++;
        return true;
    }

    public byte[] Result()
    {
        var output = new byte[Width * 4 * rows.Count];
        for (var y = 0; y < rows.Count; y++) rows[y].CopyTo(output, y * Width * 4);
        return output;
    }

    private static double Distance(float[] a, float[] b)
    {
        double sum = 0;
        for (var i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return sum / a.Length;
    }
}
