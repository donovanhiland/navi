using System.Globalization;
using System.Text;

namespace Navi.Core;

public static class SoundKey
{
    private const char SilentE = 'E';
    private const string Vowels = "aeiou";
    private const int OneSlipLength = 7;
    private const int TwoSlipLength = 9;

    private static readonly (string Written, string Sound)[] Starts = [("kn", "n"), ("gn", "n"), ("wr", "r"), ("ps", "s")];

    private static readonly (string Written, string Sound)[] Groups =
    [
        ("sch", "sk"), ("tch", "C"), ("ph", "f"), ("ck", "k"), ("ch", "C"), ("sh", "S"), ("th", "T"), ("wh", "w"), ("qu", "kw"),
        ("ee", "i"), ("ea", "i"), ("ie", "i"), ("ei", "i"), ("ey", "i"), ("ai", "e"), ("ay", "e"),
        ("oo", "u"), ("ou", "u"), ("ue", "u"), ("ew", "u"), ("au", "o"), ("aw", "o"), ("oa", "o"), ("ow", "o"),
    ];

    public static string Of(string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        var letters = Plain(word);
        var key = new StringBuilder();
        var at = 0;
        foreach (var (written, sound) in Starts)
        {
            if (!letters.StartsWith(written, StringComparison.Ordinal)) continue;
            key.Append(sound);
            at = written.Length;
            break;
        }
        while (at < letters.Length)
        {
            var rest = letters.AsSpan(at);
            if (at > 1 && rest.Length > 2 && rest.StartsWith("er") && !IsVowelLetter(rest[2]) && key.ToString().AsSpan().IndexOfAny(Vowels) >= 0)
            {
                Append(key, "a");
                at += 2;
                continue;
            }
            var group = Array.Find(Groups, g => letters.AsSpan(at).StartsWith(g.Written));
            if (group.Written is not null)
            {
                Append(key, group.Sound);
                at += group.Written.Length;
                continue;
            }
            Append(key, Single(letters, at));
            at++;
        }
        return key.ToString();
    }

    public static bool IsClose(string heardKey, string termKey, int termLength)
    {
        ArgumentNullException.ThrowIfNull(heardKey);
        ArgumentNullException.ThrowIfNull(termKey);
        var a = heardKey;
        var b = termKey;
        if (a == b) return a.Length > 0;
        var budget = termLength >= TwoSlipLength ? 2 : termLength >= OneSlipLength ? 1 : 0;
        if (budget == 0) return false;
        if (a.EndsWith(SilentE) != b.EndsWith(SilentE))
        {
            budget--;
            a = a.TrimEnd(SilentE);
            b = b.TrimEnd(SilentE);
        }
        if (a.Length != b.Length) return false;
        var firstVowel = b.AsSpan().IndexOfAny(Vowels);
        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] == b[i]) continue;
            if (i <= firstVowel || i == a.Length - 1 || !Vowels.Contains(a[i], StringComparison.Ordinal) || !Vowels.Contains(b[i], StringComparison.Ordinal)) return false;
            budget--;
        }
        return budget >= 0;
    }

    private static string Single(string letters, int at)
    {
        var letter = letters[at];
        var next = at + 1 < letters.Length ? letters[at + 1] : '\0';
        switch (letter)
        {
            case 'c': return next is 'e' or 'i' or 'y' ? "s" : "k";
            case 'q': return "k";
            case 'x': return at == 0 ? "s" : "ks";
            case 'z': return "s";
            case 'h': return at == 0 ? "h" : "";
            case 'y': return at == 0 && IsVowelLetter(next) ? "y" : "i";
            case 'm' when next is 'd' or 't' or 'k' or 'g' or 's' or 'f': return "n";
            case 'e' when next == '\0' && at > 2 && !IsVowelLetter(letters[at - 1]): return "E";
            default: return letter.ToString();
        }
    }

    private static void Append(StringBuilder key, string sound)
    {
        foreach (var c in sound)
        {
            if (key.Length > 0 && key[^1] == c && !Vowels.Contains(c, StringComparison.Ordinal)) continue;
            key.Append(c);
        }
    }

    private static bool IsVowelLetter(char c) => c is 'a' or 'e' or 'i' or 'o' or 'u' or 'y';

    private static string Plain(string word)
    {
        var plain = new StringBuilder(word.Length);
        foreach (var c in word.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && char.IsLetter(c)) plain.Append(char.ToLowerInvariant(c));
        }
        return plain.ToString();
    }
}
