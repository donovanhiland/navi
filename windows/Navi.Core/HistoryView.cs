using System.Globalization;
using System.Text;

namespace Navi.Core;

public enum HistoryScope
{
    All,
    Text,
    Images,
    Dictation,
}

public static class HistoryView
{
    public const int RowTextLimit = 200;

    public static IReadOnlyList<HistoryScope> Scopes { get; } = [HistoryScope.All, HistoryScope.Text, HistoryScope.Images, HistoryScope.Dictation];

    public static string ScopeTitle(HistoryScope scope) => scope switch
    {
        HistoryScope.All => "All",
        HistoryScope.Text => "Text",
        HistoryScope.Images => "Images",
        HistoryScope.Dictation => "Dictation",
        _ => throw new ArgumentOutOfRangeException(nameof(scope), scope, null),
    };

    public static bool InScope(CaptureItem item, HistoryScope scope)
    {
        ArgumentNullException.ThrowIfNull(item);
        return scope switch
        {
            HistoryScope.All => true,
            HistoryScope.Text => item.Kind == CaptureKind.Text,
            HistoryScope.Images => item.Kind is CaptureKind.Image or CaptureKind.Screenshot or CaptureKind.Recording,
            HistoryScope.Dictation => item.Kind == CaptureKind.Dictation,
            _ => false,
        };
    }

    public static IReadOnlyList<CaptureItem> Filter(IEnumerable<CaptureItem> items, string query, HistoryScope scope)
    {
        ArgumentNullException.ThrowIfNull(items);
        var trimmed = (query ?? "").Trim();
        return items
            .Where(item => InScope(item, scope))
            .Where(item => trimmed.Length == 0 || Contains(item.Text, trimmed) || Contains(item.SourceApp, trimmed))
            .ToList();
    }

    public static string RowText(CaptureItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Text is null)
        {
            return item.Kind switch
            {
                CaptureKind.Screenshot => "Screenshot",
                CaptureKind.Recording => "Recording",
                CaptureKind.Image => "Image",
                _ => item.FileName ?? "File",
            };
        }
        var text = item.Text.Trim();
        if (text.Length > RowTextLimit) text = text[..RowTextLimit];
        var builder = new StringBuilder(text.Length);
        var lastWasBreak = false;
        foreach (var c in text)
        {
            if (c is '\r' or '\n')
            {
                if (!lastWasBreak) builder.Append(" ⏎ ");
                lastWasBreak = true;
                continue;
            }
            lastWasBreak = false;
            builder.Append(c == '\t' ? ' ' : c);
        }
        return builder.ToString();
    }

    public static string KindTitle(CaptureItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Kind switch
        {
            CaptureKind.Text => "Copied text",
            CaptureKind.Dictation => "Talk to Type",
            CaptureKind.Screenshot => "Screenshot",
            CaptureKind.Recording => "Recording",
            CaptureKind.Image => "Copied image",
            _ => "File",
        };
    }

    private static bool Contains(string? text, string query) =>
        text is not null && CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
}
