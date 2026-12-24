using System.Text;
using System.Text.RegularExpressions;

namespace Navi.Core;

public static partial class DictationText
{
    public static string Clean(string raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        var text = Fillers().Replace(raw, " ");
        text = Spaces().Replace(text, " ").Trim();
        text = SpaceBeforePunctuation().Replace(text, "$1");
        text = text.Trim(' ', ',');
        if (text.Length == 0) return "";
        var builder = new StringBuilder(text);
        if (!text.TakeWhile(char.IsLetter).Any(char.IsUpper)) builder[0] = char.ToUpperInvariant(builder[0]);
        return builder.ToString();
    }

    public static float[] ToMono16k(ReadOnlySpan<float> stereo48k)
    {
        var frames = stereo48k.Length / 2;
        var output = new float[frames / 3];
        for (var i = 0; i < output.Length; i++)
        {
            float sum = 0;
            for (var j = 0; j < 3; j++)
            {
                var f = (i * 3) + j;
                sum += stereo48k[f * 2] + stereo48k[(f * 2) + 1];
            }
            output[i] = sum / 6f;
        }
        return output;
    }

    public static float Loudest(ReadOnlySpan<float> samples, int window = 1600)
    {
        float best = 0;
        for (var start = 0; start + window <= samples.Length; start += window / 2) best = Math.Max(best, Level(samples.Slice(start, window)));
        return best;
    }

    public static float Level(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty) return 0;
        double sum = 0;
        foreach (var s in samples) sum += s * s;
        var rms = Math.Sqrt(sum / samples.Length);
        var db = 20 * Math.Log10(Math.Max(rms, 1e-6));
        return (float)Math.Clamp((db + 60) / 50, 0, 1);
    }

    [GeneratedRegex(@"(?i)(?<![\w'])(?:um+|uh+|erm+|er|ah+|hmm+)(?![\w'])[,.]?")]
    private static partial Regex Fillers();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"\s+([,.!?;:])")]
    private static partial Regex SpaceBeforePunctuation();
}
