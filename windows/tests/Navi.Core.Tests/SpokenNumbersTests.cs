using System.Text.Json;
using Navi.Core;

namespace Navi.Core.Tests;

public class SpokenNumbersTests
{
    private static readonly string Fixture = Path.Combine(AppContext.BaseDirectory, "shared-fixtures", "dictation", "numbers.json");

    [Fact]
    public void SharedCasesMatchTheMac()
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Fixture));
        var cases = file.RootElement.GetProperty("numbers").EnumerateArray().ToList();
        var wrong = new List<string>();
        foreach (var item in cases)
        {
            var said = item.GetProperty("said").GetString()!;
            var written = item.GetProperty("written").GetString()!;
            string[] terms = item.TryGetProperty("terms", out var list) ? [.. list.EnumerateArray().Select(x => x.GetString()!)] : [];
            var actual = SpokenNumbers.Digits(said, terms);
            if (actual != written) wrong.Add($"{said}\n  wanted {written}\n  got    {actual}");
            var again = SpokenNumbers.Digits(actual, terms);
            if (again != actual) wrong.Add($"{said}\n  changes twice: {actual}\n  then {again}");
        }
        Assert.True(cases.Count > 200);
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public void DigitsAndListsWorkTogether()
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Fixture));
        foreach (var item in file.RootElement.GetProperty("withLists").EnumerateArray())
        {
            Assert.Equal(item.GetProperty("written").GetString(), DictationFormatter.Format(item.GetProperty("said").GetString()!, DictationFormatting.All));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("one")]
    [InlineData("- ( )")]
    [InlineData("point")]
    [InlineData("oh oh oh")]
    [InlineData("two hundred and")]
    [InlineData("one two one two hundred point point five and")]
    public void OddTextNeverCrashes(string text) => Assert.NotNull(SpokenNumbers.Digits(text));

    [Fact]
    public void EveryShortRunOfNumberWordsIsSafe()
    {
        string[] words = ["one", "two", "ten", "twenty", "hundred", "million", "and", "point", "oh", "to", "percent", "dogs", "5", "at"];
        foreach (var a in words)
        {
            foreach (var b in words)
            {
                foreach (var c in words)
                {
                    foreach (var d in words) Assert.NotEmpty(SpokenNumbers.Digits($"{a} {b} {c} {d}"));
                }
            }
        }
    }
}
