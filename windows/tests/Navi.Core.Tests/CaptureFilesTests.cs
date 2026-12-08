using Navi.Core;

namespace Navi.Core.Tests;

public class CaptureFilesTests
{
    [Fact]
    public void Names_match_the_mac_build() =>
        Assert.Equal("Navi 2026-12-08 at 07.05.09.png", CaptureFiles.FileName(new DateTimeOffset(2026, 12, 8, 7, 5, 9, TimeSpan.FromHours(-7)), "png"));

    [Fact]
    public void Taken_names_get_a_number()
    {
        var taken = new HashSet<string> { Path.Combine("f", "a.png"), Path.Combine("f", "a (2).png") };
        Assert.Equal(Path.Combine("f", "a (3).png"), CaptureFiles.UniquePath("f", "a.png", taken.Contains));
        Assert.Equal(Path.Combine("f", "b.png"), CaptureFiles.UniquePath("f", "b.png", taken.Contains));
    }

    [Fact]
    public void Save_folder_prefers_the_chosen_one_then_screenshots()
    {
        Assert.Equal("C", CaptureFiles.SaveFolder("C", "S", "P"));
        Assert.Equal("S", CaptureFiles.SaveFolder(null, "S", "P"));
        Assert.Equal(Path.Combine("P", "Screenshots"), CaptureFiles.SaveFolder(null, null, "P"));
    }
}
