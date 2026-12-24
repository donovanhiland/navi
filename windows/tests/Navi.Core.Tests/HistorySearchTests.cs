using System.Globalization;
using System.Text;
using Navi.Core;

namespace Navi.Core.Tests;

public class HistorySearchTests
{
    private const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    private static CaptureItem Item(string? text, string? app = null, CaptureKind kind = CaptureKind.Text) =>
        new(Guid.NewGuid(), kind, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, 1, false, text, text is null ? "a.png" : null, app, null, "h");

    private static bool Matches(string text, string query) => HistorySearch.Find([Item(text)], query).Count == 1;

    private static List<string> KnownCharacters()
    {
        var known = new List<string>();
        for (var i = 1; i < 0x10000; i++)
        {
            if (char.IsSurrogate((char)i)) continue;
            if (i < 0x80 || SearchFold.IsIdeographOrHangul((char)i) || SearchFold.FoldChar((char)i) is not null) known.Add(((char)i).ToString());
        }
        for (var i = 0x1F000; i < 0x1FB00; i++)
        {
            if (SearchFold.IsEmoji(i) && CharUnicodeInfo.GetUnicodeCategory(i) != UnicodeCategory.OtherNotAssigned) known.Add(char.ConvertFromUtf32(i));
        }
        return known;
    }

    public static TheoryData<string> Cultures => ["", "cs-CZ", "de-DE", "el-GR", "en-US", "es-ES", "fr-FR", "he-IL", "hi-IN", "hr-HR", "hu-HU", "id-ID", "it-IT", "nl-NL", "pl-PL", "pt-BR", "ro-RO", "ru-RU", "sk-SK", "uk-UA", "vi-VN", "zh-CN"];

    [Theory]
    [MemberData(nameof(Cultures))]
    public void Characters_the_culture_calls_equal_fold_to_the_same_text(string name)
    {
        var culture = CultureInfo.GetCultureInfo(name);
        Assert.True(SearchFold.Covers(culture));
        var groups = new Dictionary<string, string>(StringComparer.Ordinal);
        var wrong = new List<string>();
        void Check(string text)
        {
            var folded = SearchFold.Fold(text, out var exact);
            if (!exact) return;
            var key = Convert.ToHexString(culture.CompareInfo.GetSortKey(text, Loose).KeyData);
            if (!groups.TryAdd(key, folded) && groups[key] != folded) wrong.Add($"{text} U+{(int)text[0]:X4}");
            if (text.Length == 1 && folded.Length != 1 && key != Convert.ToHexString(culture.CompareInfo.GetSortKey(folded, Loose).KeyData)) wrong.Add($"{text} is not {folded}");
        }
        foreach (var each in KnownCharacters()) Check(each);
        for (var a = ' '; a < '\u007F'; a++)
        {
            for (var b = ' '; b < '\u007F'; b++) Check($"{a}{b}");
            for (var b = '\u00A0'; b < '\u0180'; b++) Check($"{a}{b}");
        }
        for (var a = 'ぁ'; a <= 'ヺ'; a++)
        {
            foreach (var b in "ーあいうえおアイウエオ") Check($"{a}{b}");
        }
        for (var a = '\u0621'; a <= '\u064A'; a++)
        {
            for (var b = '\u0621'; b <= '\u0652'; b++) Check($"{a}{b}");
        }
        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("pt-BR")]
    [InlineData("ja-JP")]
    [InlineData("ar-SA")]
    [InlineData("tr-TR")]
    [InlineData("da-DK")]
    [InlineData("ko-KR")]
    [InlineData("lt-LT")]
    public void Everything_the_culture_comparison_finds_is_still_found(string name)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
        try
        {
            var random = new Random(42);
            string[] alphabets =
            [
                "abcABC iIyvVwW'\"-.,1 \t\r\n",
                "aàáâãäåæAÅÆ oòöøœOeéèE\u0301\u0308sSßtTłlL·ıİiI d đð",
                "I'm I’m “q” \"q\" – - … . \u00A0\u200B\u200D\u00AD\u0001\uFEFF²2½1/4①٣३",
                "かがカガｶﾞーｰアァぁあっつ゛ヽ々漢字AＡａ１1각가ᄀ",
                "йиІіїґгеёЕЁσςΣάα שׁשלםמ العربيةأآؤئىٱ\u0654\u0651ـ لا हिन्दी\u093C ﬁfi",
                "👍🏽👍❤\uFE0F🇧🇷🇺🇸👩\u200D💻𝐀Aａ🄰",
            ];
            var missed = new List<string>();
            foreach (var alphabet in alphabets)
            {
                var runes = alphabet.EnumerateRunes().ToArray();
                string Text(int length) => string.Concat(Enumerable.Range(0, length).Select(_ => runes[random.Next(runes.Length)].ToString()));
                for (var i = 0; i < 6000; i++)
                {
                    var text = Text(random.Next(1, 14));
                    var query = Text(random.Next(1, 4)).Trim();
                    if (query.Length == 0) continue;
                    if (CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, query, Loose) >= 0 && !Matches(text, query)) missed.Add($"{text} ~ {query}");
                }
            }
            Assert.Empty(missed);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData("Ação rápida", "acao")]
    [InlineData("acao", "AÇÃO")]
    [InlineData("I’m here", "i'm")]
    [InlineData("I'm here", "I’m")]
    [InlineData("Straße", "STRASSE")]
    [InlineData("ＡＢＣ１２３", "abc123")]
    [InlineData("soft\u00ADhyphen", "softhyphen")]
    [InlineData("cafe\u0301", "café")]
    [InlineData("Привет", "привет")]
    [InlineData("コピー", "コピー")]
    [InlineData("nice 👍🏽", "👍")]
    public void Case_accents_and_width_do_not_matter(string text, string query) => Assert.True(Matches(text, query));

    [Theory]
    [InlineData("hello", "world")]
    [InlineData("a-b", "a_b")]
    [InlineData("한국어", "중국")]
    public void Other_text_is_not_found(string text, string query) => Assert.False(Matches(text, query));

    [Fact]
    public void Text_too_long_for_a_key_is_still_searched()
    {
        var text = new StringBuilder("ação ").Append('x', HistorySearch.KeyLimit).Append(" fim").ToString();
        Assert.True(Matches(text, "ACAO"));
        Assert.True(Matches(text, "fim"));
        Assert.False(Matches(text, "zzq"));
    }

    [Fact]
    public void Broken_text_is_still_searched()
    {
        Assert.True(Matches("a\uD83D b ação\uFFFF", "ACAO"));
        Assert.True(Matches("\uDC4D end", "end"));
        Assert.False(Matches("a\uD83D", "zz"));
        Assert.False(Matches("text", "q\uD83D"));
    }

    [Fact]
    public void A_limit_keeps_the_first_matches_in_order()
    {
        var items = Enumerable.Range(0, 20).Select(i => Item(i % 2 == 0 ? $"even {i}" : $"odd {i}")).ToList();
        Assert.Equal(["odd 1", "odd 3", "odd 5"], HistorySearch.Find(items, "odd", limit: 3).Select(x => x.Text));
        Assert.Empty(HistorySearch.Find(items, "odd", limit: 0));
        Assert.Equal(10, HistorySearch.Find(items, "odd").Count);
    }

    [Fact]
    public void The_app_name_and_the_scope_count()
    {
        var items = new[] { Item("note", "Notepad"), Item(null, "Notepad", CaptureKind.Screenshot) };
        Assert.Equal(2, HistorySearch.Find(items, "NOTEPAD").Count);
        Assert.Single(HistorySearch.Find(items, "notepad", HistoryScope.Images));
    }
}
