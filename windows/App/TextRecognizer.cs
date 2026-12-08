using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Navi.App;

public static class TextRecognizer
{
    public static uint MaxDimension => OcrEngine.MaxImageDimension;

    public static async Task<string> Recognize(byte[] bgra, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(bgra);
        var engine = OcrEngine.TryCreateFromUserProfileLanguages() ?? OcrEngine.TryCreateFromLanguage(new Windows.Globalization.Language("en-US"));
        if (engine is null)
        {
            ErrorLog.Write("No OCR language is installed");
            return "";
        }
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(bgra.AsBuffer(), BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Ignore);
        var result = await engine.RecognizeAsync(bitmap);
        var seen = new HashSet<string>();
        return string.Join("\n", result.Lines.Select(line => line.Text).Where(seen.Add));
    }
}
