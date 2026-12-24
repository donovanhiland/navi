using System.Globalization;
using System.Text;

namespace Navi.Core;

internal static class SearchFold
{
    private const int TableSize = 0x3100;

    private static readonly string?[] Table = new string?[TableSize];
    private static readonly string Unknown = new('?', 1);

    private static readonly HashSet<string> Languages = new(StringComparer.Ordinal)
    {
        "", "cs", "de", "el", "en", "es", "fr", "he", "hi", "hr", "hu", "id", "it", "nl", "pl", "pt", "ro", "ru", "sk", "uk", "vi", "zh",
    };

    public static bool Covers(CultureInfo culture) =>
        Languages.Contains(culture.TwoLetterISOLanguageName is "iv" ? "" : culture.TwoLetterISOLanguageName) && !culture.Name.Contains('_', StringComparison.Ordinal);

    public static bool IsPlain(ReadOnlySpan<char> text) =>
        Ascii.IsValid(text) && !text.ContainsAnyInRange('\0', '\u0008') && !text.ContainsAnyInRange('\u000E', '\u001F') && !text.Contains('\u007F');

    public static string Fold(string text, out bool exact)
    {
        exact = true;
        if (Ascii.IsValid(text) && IsPlain(text)) return text.ToLowerInvariant();
        var builder = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c < 0x80)
            {
                if (c is < '\u0009' or (> '\u000D' and < ' ') or '\u007F') continue;
                builder.Append(char.ToLowerInvariant(c));
            }
            else if (IsIdeographOrHangul(c))
            {
                builder.Append(c);
            }
            else if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                if (!IsEmoji(char.ConvertToUtf32(c, text[i + 1]))) exact = false;
                builder.Append(c).Append(text[++i]);
            }
            else
            {
                var folded = FoldChar(c);
                if (c == '\u00B7' && builder.Length > 0 && builder[^1] == 'l') exact = false;
                if (folded is null)
                {
                    exact = false;
                    builder.Append(char.ToLowerInvariant(c));
                }
                else
                {
                    builder.Append(folded);
                }
            }
        }
        return builder.ToString();
    }

    internal static string? FoldChar(char c)
    {
        if (c >= TableSize) return Compute(c);
        var known = Table[c];
        if (known is null)
        {
            known = Compute(c) ?? Unknown;
            Table[c] = known;
        }
        return ReferenceEquals(known, Unknown) ? null : known;
    }

    internal static bool IsIdeographOrHangul(char c) => c is (>= '\u4E00' and <= '\u9FFF') or (>= '\uAC00' and <= '\uD7A3');

    internal static bool IsEmoji(int point) => point is (>= 0x1F1E6 and <= 0x1F1FF) or (>= 0x1F300 and <= 0x1F6FF) or (>= 0x1F900 and <= 0x1F9FF);

    private static string? Compute(char c)
    {
        if (IsIgnored(c)) return "";
        if (Special(c) is { } special) return special;
        if (!IsKnown(c)) return null;
        var digit = CharUnicodeInfo.GetDecimalDigitValue(c);
        if (digit >= 0) return digit.ToString(CultureInfo.InvariantCulture);
        var builder = new StringBuilder();
        foreach (var part in c.ToString().Normalize(NormalizationForm.FormKD))
        {
            if (IsIgnored(part)) continue;
            var lower = char.ToLowerInvariant(part);
            builder.Append(Special(lower) ?? lower.ToString());
        }
        return builder.ToString();
    }

    private static string? Special(char c) => c switch
    {
        'ß' or 'ẞ' => "ss",
        'æ' or 'Æ' => "ae",
        'œ' or 'Œ' => "oe",
        'ø' or 'Ø' => "o",
        'đ' or 'Đ' or 'ð' or 'Ð' => "d",
        'ł' or 'Ł' or 'ŀ' or 'Ŀ' => "l",
        'ħ' or 'Ħ' => "h",
        'ς' => "σ",
        'ґ' or 'Ґ' => "г",
        '\u2044' => "/",
        >= '\u2018' and <= '\u201B' => "'",
        >= '\u201C' and <= '\u201F' => "\"",
        >= '\u301D' and <= '\u301F' => "\"",
        'ぁ' => "あ",
        'ぃ' => "い",
        'ぅ' => "う",
        'ぇ' => "え",
        'ぉ' => "お",
        'っ' => "つ",
        'ゃ' => "や",
        'ゅ' => "ゆ",
        'ょ' => "よ",
        'ゎ' => "わ",
        'ゕ' => "か",
        'ゖ' => "け",
        'ך' => "כ",
        'ם' => "מ",
        'ן' => "נ",
        'ף' => "פ",
        'ץ' => "צ",
        _ => null,
    };

    private static bool IsIgnored(char c) => c is
        (>= '\u0300' and <= '\u0362') or
        (>= '\u0080' and <= '\u0084') or (>= '\u0086' and <= '\u009F') or
        '\u00AD' or (>= '\u200B' and <= '\u200F') or (>= '\u202A' and <= '\u202E') or (>= '\u2060' and <= '\u2064') or
        (>= '\u0591' and <= '\u05BD') or '\u05BF' or '\u05C1' or '\u05C2' or (>= '\u064B' and <= '\u0652') or '\u093C' or
        '\u3099' or '\u309A' or (>= '\uFE00' and <= '\uFE0F') or '\uFEFF';

    private static bool IsKnown(char c) => c is
        '\u0085' or
        (>= '\u00A0' and <= '\u00A7') or (>= '\u00A9' and <= '\u00AC') or '\u00AE' or (>= '\u00B0' and <= '\u00B3') or
        (>= '\u00B5' and <= '\u00B7') or (>= '\u00B9' and <= '\u00BB') or (>= '\u00BF' and <= '\u017F') or
        (>= '\u0386' and <= '\u03CE') or
        (>= '\u0400' and <= '\u045F') or (>= '\u0490' and <= '\u04FF') or
        (>= '\u05D0' and <= '\u05EA') or
        (>= '\u0621' and <= '\u063A') or (>= '\u0641' and <= '\u064A') or (>= '\u0660' and <= '\u0669') or '\u060C' or '\u061B' or '\u061F' or
        (>= '\u0904' and <= '\u0939') or (>= '\u093D' and <= '\u094D') or (>= '\u0958' and <= '\u096F') or
        (>= '\u1E00' and <= '\u1E99') or (>= '\u1EA0' and <= '\u1EF9') or
        (>= '\u2000' and <= '\u200A') or (>= '\u2010' and <= '\u2016') or (>= '\u2020' and <= '\u2027') or (>= '\u202F' and <= '\u203A') or
        (>= '\u20A0' and <= '\u20A7') or (>= '\u20A9' and <= '\u20BF') or
        '\u2122' or (>= '\u2190' and <= '\u21FF') or (>= '\u2200' and <= '\u22FF') or
        (>= '\u2300' and <= '\u23FF') or (>= '\u2460' and <= '\u2473') or (>= '\u2500' and <= '\u2775') or (>= '\u2794' and <= '\u27BF') or
        (>= '\u3000' and <= '\u3003') or (>= '\u3008' and <= '\u3020') or
        (>= '\u3041' and <= '\u3096') or (>= '\u30A1' and <= '\u30FA') or '\u30FB' or '\u30FC' or
        (>= '\uFF01' and <= '\uFF6F') or (>= '\uFF71' and <= '\uFF9D');
}
