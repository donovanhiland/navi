using System.Globalization;

namespace Navi.Core;

public static class CaptureFiles
{
    public static string FileName(DateTimeOffset localTime, string fileExtension) =>
        string.Create(CultureInfo.InvariantCulture, $"Navi {localTime:yyyy-MM-dd} at {localTime:HH.mm.ss}.{fileExtension}");

    public static string UniquePath(string folder, string name, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(exists);
        var first = Path.Combine(folder, name);
        if (!exists(first)) return first;
        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        for (var number = 2; ; number++)
        {
            var candidate = Path.Combine(folder, $"{stem} ({number.ToString(CultureInfo.InvariantCulture)}){extension}");
            if (!exists(candidate)) return candidate;
        }
    }

    public static string SaveFolder(string? chosen, string? screenshotsFolder, string pictures)
    {
        if (!string.IsNullOrWhiteSpace(chosen)) return chosen;
        if (!string.IsNullOrWhiteSpace(screenshotsFolder)) return screenshotsFolder;
        return Path.Combine(pictures, "Screenshots");
    }
}
