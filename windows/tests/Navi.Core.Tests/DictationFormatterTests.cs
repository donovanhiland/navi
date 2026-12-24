using System.Text.Json;
using Navi.Core;

namespace Navi.Core.Tests;

public sealed class DictationFormatterTests
{
    private static readonly JsonElement Fixture = JsonDocument.Parse(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "shared-fixtures", "dictation", "formatting.json"))).RootElement;

    private static readonly DictationFormatting WordsForNumbers = new() { Numbers = false };

    public static TheoryData<string, string> Cases(string section)
    {
        var data = new TheoryData<string, string>();
        foreach (var item in Fixture.GetProperty(section).EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String) data.Add(item.GetString()!, item.GetString()!);
            else data.Add(item.GetProperty("heard").GetString()!, item.GetProperty("written").GetString()!);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases), "format")]
    [MemberData(nameof(Cases), "keep")]
    public void Formats_the_shared_cases(string heard, string written) =>
        Assert.Equal(written, DictationFormatter.Format(heard, WordsForNumbers));

    [Theory]
    [MemberData(nameof(Cases), "format")]
    [MemberData(nameof(Cases), "keep")]
    public void Formatting_twice_changes_nothing(string heard, string written)
    {
        Assert.NotEmpty(heard);
        Assert.Equal(written, DictationFormatter.Format(written, WordsForNumbers));
    }

    [Theory]
    [MemberData(nameof(Cases), "format")]
    [MemberData(nameof(Cases), "keep")]
    public void Digits_never_change_the_lines(string heard, string written) =>
        Assert.Equal(written.Split('\n').Length, DictationFormatter.Format(heard, DictationFormatting.All).Split('\n').Length);

    [Theory]
    [MemberData(nameof(Cases), "lists")]
    [MemberData(nameof(Cases), "listsKeep")]
    public void Lists_match_the_shared_cases(string heard, string written) => Assert.Equal(written, SpokenLists.Format(heard));

    [Theory]
    [MemberData(nameof(Cases), "punctuation")]
    [MemberData(nameof(Cases), "punctuationKeep")]
    public void Punctuation_matches_the_shared_cases(string heard, string written) => Assert.Equal(written, SpokenPunctuation.Format(heard));

    [Theory]
    [MemberData(nameof(Cases), "oneLine")]
    public void One_line_never_has_a_line_break(string text, string flat) => Assert.Equal(flat, DictationFormatter.OneLine(text));

    [Theory]
    [InlineData("one two three go", "1, 2, 3 go")]
    [InlineData("Testing 123.", "Testing 1, 2, 3.")]
    [InlineData("one or two people", "one or two people")]
    public void Counts_become_digits(string heard, string written) => Assert.Equal(written, SpokenSymbols.Counts(heard));

    [Fact]
    public void Switches_turn_each_part_off()
    {
        const string text = "First, eggs. Second, milk comma please.";
        Assert.Equal(text, DictationFormatter.Format(text, DictationFormatting.Off));
        Assert.Equal("1. Eggs\n2. Milk comma please", DictationFormatter.Format(text, new DictationFormatting { Punctuation = false }));
        Assert.Equal("First, eggs. Second, milk, please.", DictationFormatter.Format(text, new DictationFormatting { Lists = false }));
    }
}
