using Navi.Core;

namespace Navi.Core.Tests;

public class DictationTextTests
{
    [Theory]
    [InlineData("um so the build uh works", "So the build works")]
    [InlineData("  Hello world.  ", "Hello world.")]
    [InlineData("Um, ship it on Friday.", "Ship it on Friday.")]
    [InlineData("the umbrella and the hummus", "The umbrella and the hummus")]
    [InlineData("uh", "")]
    [InlineData("iPhone sales are up.", "iPhone sales are up.")]
    public void Removes_fillers_and_tidies(string raw, string clean) =>
        Assert.Equal(clean, DictationText.Clean(raw));

    [Fact]
    public void Downmixes_and_resamples()
    {
        var stereo = new float[48000 * 2];
        for (var i = 0; i < stereo.Length; i++) stereo[i] = 0.5f;
        var mono = DictationText.ToMono16k(stereo);
        Assert.Equal(16000, mono.Length);
        Assert.All(mono, s => Assert.Equal(0.5f, s, 4));
    }

    [Fact]
    public void Level_goes_from_quiet_to_loud()
    {
        Assert.Equal(0, DictationText.Level(new float[100]));
        Assert.True(DictationText.Level(Enumerable.Repeat(0.5f, 100).ToArray()) > 0.8f);
    }
}

public class SoundGateTests
{
    [Fact]
    public void Silence_with_one_word_counts_as_sound()
    {
        var samples = new float[16000];
        for (var i = 8000; i < 9600; i++) samples[i] = (float)Math.Sin(i * 0.3) * 0.2f;
        Assert.True(DictationText.Loudest(samples) > 0.25f);
        Assert.True(DictationText.Loudest(new float[16000]) < 0.25f);
    }
}
