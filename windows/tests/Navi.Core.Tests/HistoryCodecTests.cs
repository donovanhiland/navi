using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Navi.Core;

namespace Navi.Core.Tests;

public sealed class HistoryCodecTests
{
    private const string Good = """{"id":"6BA7B810-9DAD-11D1-80B4-00C04FD430C8","kind":"text","createdAt":1.5,"pinned":false,"contentHash":"x"}""";

    private static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    [Fact]
    public void WritesTheSameBytesAsTheSerializer()
    {
        string?[] texts = [null, "", "plain", "quote \" slash \\ / <a href='x'>&+`", "\0\u0001\b\t\n\f\r\u007F\u2028", "ação привет 会議 😀 e\u0301", "lone \uD800 half", new string('é', 5000)];
        DateTimeOffset[] dates = [HistoryJson.AppleReferenceDate, new(2026, 12, 23, 1, 2, 3, 456, TimeSpan.FromHours(-7)), new(1999, 1, 1, 0, 0, 0, TimeSpan.Zero), DateTimeOffset.UtcNow];
        var items = new List<CaptureItem>();
        foreach (var text in texts)
        {
            foreach (var date in dates)
            {
                items.Add(new CaptureItem(Guid.NewGuid(), (CaptureKind)(items.Count % 6), date, date.AddTicks(1), items.Count, items.Count % 2 == 0, text, text, text, text, text ?? "h"));
            }
        }
        var records = items.Select(x => new
        {
            Id = HistoryJson.IdString(x.Id),
            Kind = HistoryJson.KindName(x.Kind),
            CreatedAt = HistoryJson.ToAppleSeconds(x.CreatedAt),
            LastUsedAt = HistoryJson.ToAppleSeconds(x.LastUsedAt),
            x.CopyCount,
            x.Pinned,
            x.Text,
            x.FileName,
            x.SourceApp,
            sourceBundleID = x.SourceBundleId,
            x.ContentHash,
        });
        var expected = JsonSerializer.Serialize(records, Options);
        Assert.Equal(expected, HistoryJson.Encode(items));

        var encoder = new HistoryEncoder();
        for (var round = 0; round < 2; round++)
        {
            Assert.Equal(expected, "[" + string.Join(',', encoder.Encode(items).Select(Encoding.UTF8.GetString)) + "]");
        }
        items[3] = items[3] with { CopyCount = 99 };
        Assert.Equal(HistoryJson.Encode(items), "[" + string.Join(',', encoder.Encode(items).Select(Encoding.UTF8.GetString)) + "]");
    }

    [Theory]
    [InlineData("[]")]
    [InlineData(" \r\n[ ] \n")]
    [InlineData("[" + Good + "]")]
    [InlineData("\uFEFF[" + Good + " , " + Good + "]\n")]
    [InlineData("""[{"extra":{"a":[1,{"b":null}]},"id":"6BA7B810-9DAD-11D1-80B4-00C04FD430C8","kind":"file","createdAt":1e3,"lastUsedAt":null,"copyCount":null,"pinned":true,"text":null,"te\u0078t2":1,"sourceApp":"\ud83d\ude00\/\u00e9","contentHash":""}]""")]
    public void FastReaderAgreesWithTheSerializer(string json)
    {
        var fast = HistoryReader.TryRead(Encoding.UTF8.GetBytes(json));
        Assert.NotNull(fast);
        Assert.Equal(HistoryJson.Decode(json.TrimStart('\uFEFF')), fast);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ not json")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("[1]")]
    [InlineData("[,]")]
    [InlineData("[" + Good + ",]")]
    [InlineData("[," + Good + "]")]
    [InlineData("[" + Good + " " + Good + "]")]
    [InlineData("[" + Good + "]]")]
    [InlineData("[" + Good)]
    [InlineData("""[{"id":"nope","kind":"text","createdAt":0,"pinned":false,"contentHash":"x"}]""")]
    [InlineData("""[{"kind":"text","createdAt":0,"pinned":false,"contentHash":"x"}]""")]
    [InlineData("""[{"id":"6BA7B810-9DAD-11D1-80B4-00C04FD430C8","kind":"text","createdAt":"0","pinned":false,"contentHash":"x"}]""")]
    [InlineData("""[{"id":"6BA7B810-9DAD-11D1-80B4-00C04FD430C8","kind":"text","createdAt":0,"copyCount":1.5,"pinned":false,"contentHash":"x"}]""")]
    public void BothReadersRejectTheSameFiles(string json)
    {
        Assert.Null(HistoryReader.TryRead(Encoding.UTF8.GetBytes(json)));
        Assert.Throws<JsonException>(() => HistoryJson.Decode(json));
        Assert.Throws<JsonException>(() => HistoryJson.Decode(Encoding.UTF8.GetBytes(json)));
    }

    [Fact]
    public void FilesOnlyTheSerializerReadsStillLoad()
    {
        var utf16 = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("[" + Good + "]")).ToArray();
        Assert.Null(HistoryReader.TryRead(utf16));
        Assert.Single(HistoryJson.Decode(utf16));

        var broken = Encoding.UTF8.GetBytes("[" + Good.Replace("\"x\"", "\"?\"", StringComparison.Ordinal) + "]");
        broken[Array.LastIndexOf(broken, (byte)'?')] = 0xFF;
        Assert.Equal("\uFFFD", HistoryJson.Decode(broken).Single().ContentHash);
    }
}
