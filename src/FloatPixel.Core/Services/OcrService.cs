using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace FloatPixel.Core.Services;

/// <summary>
/// Extracts text from image buffers using the native Windows 10/11 WinRT OCR engine.
/// </summary>
public static class OcrService
{
    public static async Task<string?> RecognizeTextAsync(byte[] imageBytes)
    {
        if (imageBytes.Length == 0) return null;

        try
        {
            var engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine is null) return null;

            using var ms = new MemoryStream(imageBytes);
            using var ras = ms.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(ras);
            using var softwareBitmap = await decoder.GetSoftwareBitmapAsync();
            var result = await engine.RecognizeAsync(softwareBitmap);
            var text = result?.Text?.Trim();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch
        {
            return null;
        }
    }
}
