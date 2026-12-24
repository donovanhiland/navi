using System.Globalization;
using System.Runtime.CompilerServices;

namespace Navi.Core;

public static class HistorySearch
{
    public const int KeyLimit = 1 << 18;

    private static readonly ConditionalWeakTable<string, Key> Keys = new();

    public static IReadOnlyList<CaptureItem> Find(IEnumerable<CaptureItem> items, string query, HistoryScope scope = HistoryScope.All, int limit = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(items);
        var found = new List<CaptureItem>();
        if (limit <= 0) return found;
        var trimmed = (query ?? "").Trim();
        if (trimmed.Length == 0)
        {
            foreach (var item in items)
            {
                if (!HistoryView.InScope(item, scope)) continue;
                found.Add(item);
                if (found.Count >= limit) break;
            }
            return found;
        }
        var needle = new Needle(trimmed);
        foreach (var item in items)
        {
            if (!HistoryView.InScope(item, scope) || !needle.Matches(item)) continue;
            found.Add(item);
            if (found.Count >= limit) break;
        }
        return found;
    }

    public static void Warm(IEnumerable<CaptureItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        foreach (var item in items)
        {
            if (item.Text is not null) KeyFor(item.Text);
            if (item.SourceApp is not null) KeyFor(item.SourceApp);
        }
    }

    private static Key KeyFor(string text) => Keys.GetValue(text, static value =>
    {
        if (SearchFold.IsPlain(value)) return Key.Plain;
        if (value.Length > KeyLimit) return Key.Unfolded;
        var folded = SearchFold.Fold(value, out var exact);
        return new Key(folded, exact);
    });

    private sealed class Key(string? folded, bool exact)
    {
        public static readonly Key Plain = new(null, true);
        public static readonly Key Unfolded = new(null, false);

        public string? Folded { get; } = folded;

        public bool Exact { get; } = exact;
    }

    private readonly struct Needle
    {
        private readonly string query;
        private readonly string folded;
        private readonly bool exact;
        private readonly bool ascii;
        private readonly CompareInfo compare;

        public Needle(string query)
        {
            this.query = query;
            var culture = CultureInfo.CurrentCulture;
            compare = culture.CompareInfo;
            folded = SearchFold.Fold(query, out exact);
            exact = exact && folded.Length > 0 && SearchFold.Covers(culture);
            ascii = System.Text.Ascii.IsValid(folded);
        }

        public bool Matches(CaptureItem item) => Contains(item.Text) || Contains(item.SourceApp);

        private bool Contains(string? text)
        {
            if (text is null) return false;
            var key = KeyFor(text);
            if (folded.Length > 0)
            {
                if (key.Folded is { } value)
                {
                    if (value.Contains(folded, StringComparison.Ordinal)) return true;
                }
                else if (key.Exact && ascii && text.Contains(folded, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return !(exact && key.Exact) && compare.IndexOf(text, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
        }
    }
}
