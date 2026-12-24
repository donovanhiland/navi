using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using Navi.Core;

namespace Navi.App;

public sealed class WindowsWordList : IWordList
{
    private const int CacheLimit = 10_000;
    private const int LanguageLimit = 4;
    private static readonly Guid Factory = new("7AB36653-1796-484B-BDFA-E74F1DB7C1DC");
    private static readonly HashSet<string> ListedButNeverSaid = ["superbase", "superbases"];
    private static readonly string[] English = ["en-US", "en-GB", "en-CA", "en-AU"];

    private readonly Lock gate = new();
    private readonly ConcurrentDictionary<string, WordKind> kinds = new();
    private readonly ConcurrentDictionary<string, bool> typos = new();
    private IReadOnlyList<ISpellChecker>? checkers;

    public void Warm() => Look("hello");

    public WordKind Look(string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        if (word.Length == 0) return WordKind.Word;
        var lowered = word.ToLowerInvariant();
        if (ListedButNeverSaid.Contains(lowered)) return WordKind.Unknown;
        return Remember(kinds, lowered, WordKind.Word, all =>
        {
            if (all.Count == 0 || all.Any(c => Knows(c, lowered))) return WordKind.Word;
            var capitalized = char.ToUpperInvariant(lowered[0]) + lowered[1..];
            return all.Any(c => Knows(c, capitalized)) ? WordKind.Name : WordKind.Unknown;
        });
    }

    public bool LooksLikeTypo(string word)
    {
        ArgumentNullException.ThrowIfNull(word);
        return Remember(typos, word, true, all => all.Count == 0 || Read(all[0].Suggest(word)).Any(guess => WordLearner.IsOneEditAway(word, guess)));
    }

    private T Remember<T>(ConcurrentDictionary<string, T> cache, string word, T whenBroken, Func<IReadOnlyList<ISpellChecker>, T> ask)
    {
        if (cache.TryGetValue(word, out var known)) return known;
        lock (gate)
        {
            try
            {
                var answer = ask(checkers ??= Open());
                if (cache.Count >= CacheLimit) cache.Clear();
                cache[word] = answer;
                return answer;
            }
            catch (Exception error) when (error is COMException or InvalidCastException or ArgumentException)
            {
                ErrorLog.Write($"The Windows spell checker failed: {error.Message}");
                checkers = [];
                return whenBroken;
            }
        }
    }

    private static IReadOnlyList<ISpellChecker> Open()
    {
        if (Type.GetTypeFromCLSID(Factory) is not { } type || Activator.CreateInstance(type) is not ISpellCheckerFactory factory) return [];
        var supported = Read(factory.SupportedLanguages()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var spoken = Windows.System.UserProfile.GlobalizationPreferences.Languages;
        var languages = English.Concat(spoken).Where(supported.Contains).Distinct(StringComparer.OrdinalIgnoreCase).Take(LanguageLimit).ToList();
        if (languages.Count == 0) ErrorLog.Write("Windows has no dictionary for these languages, so only exact vocabulary spellings are fixed");
        return [.. languages.Select(factory.CreateSpellChecker)];
    }

    private static bool Knows(ISpellChecker checker, string word) => checker.Check(word).Next(out _) != 0;

    private static List<string> Read(IEnumString list)
    {
        var found = new List<string>();
        var one = new string[1];
        while (list.Next(1, one, IntPtr.Zero) == 0) found.Add(one[0]);
        return found;
    }

    [ComImport]
    [Guid("8E018A9D-2415-4677-BF08-794EA61F94BB")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellCheckerFactory
    {
        IEnumString SupportedLanguages();

        [return: MarshalAs(UnmanagedType.Bool)]
        bool IsSupported([MarshalAs(UnmanagedType.LPWStr)] string language);

        ISpellChecker CreateSpellChecker([MarshalAs(UnmanagedType.LPWStr)] string language);
    }

    [ComImport]
    [Guid("B6FD0B71-E2BC-4653-8D05-F197E412770B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISpellChecker
    {
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string LanguageTag();

        IEnumSpellingError Check([MarshalAs(UnmanagedType.LPWStr)] string text);

        IEnumString Suggest([MarshalAs(UnmanagedType.LPWStr)] string word);
    }

    [ComImport]
    [Guid("803E3BD4-2828-4410-8290-418D1D73C762")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumSpellingError
    {
        [PreserveSig]
        int Next([MarshalAs(UnmanagedType.IUnknown)] out object? error);
    }
}
