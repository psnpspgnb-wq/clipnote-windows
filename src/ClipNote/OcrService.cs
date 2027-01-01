using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace ClipNote.App;

/// <summary>On-device OCR via Windows.Media.Ocr. No external communication.</summary>
internal sealed class OcrService
{
    private readonly OcrEngine? _engine;

    public bool IsAvailable => _engine is not null;
    public bool JapaneseAvailable { get; }
    public string StatusText { get; }

    public OcrService()
    {
        try
        {
            JapaneseAvailable = OcrEngine.AvailableRecognizerLanguages
                .Any(l => l.LanguageTag.StartsWith("ja", StringComparison.OrdinalIgnoreCase));
            _engine = (JapaneseAvailable
                          ? OcrEngine.TryCreateFromLanguage(new Language("ja"))
                          : null)
                      ?? OcrEngine.TryCreateFromUserProfileLanguages();
        }
        catch
        {
            _engine = null;
            JapaneseAvailable = false;
        }
        StatusText = _engine is null
            ? "OCRを利用できません。Windowsの設定で日本語のOCR言語機能（言語パック）を追加してください。"
            : JapaneseAvailable
                ? "日本語OCRを利用できます。"
                : "日本語OCR言語機能がないため、現在の表示言語でOCRします。" +
                  "日本語を認識するには言語パックの追加が必要です。";
    }

    /// <summary>Recognizes text in PNG bytes. Returns null when OCR is unavailable
    /// or fails; empty string when no text was found.</summary>
    public async Task<string?> RecognizePngAsync(byte[] pngBytes)
    {
        if (_engine is null || pngBytes.Length == 0) return null;
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = stream.AsStreamForWrite())
            {
                await writer.WriteAsync(pngBytes, 0, pngBytes.Length);
                await writer.FlushAsync();
            }
            stream.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(stream);
            var transform = new BitmapTransform();
            var max = OcrEngine.MaxImageDimension;
            if (decoder.PixelWidth > max || decoder.PixelHeight > max)
            {
                var scale = Math.Min(
                    (double)max / decoder.PixelWidth, (double)max / decoder.PixelHeight);
                transform.ScaledWidth = Math.Max(1, (uint)(decoder.PixelWidth * scale));
                transform.ScaledHeight = Math.Max(1, (uint)(decoder.PixelHeight * scale));
            }
            using var bitmap = await decoder.GetSoftwareBitmapAsync(
                BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
            var result = await _engine.RecognizeAsync(bitmap);
            return result?.Text ?? "";
        }
        catch
        {
            return null;
        }
    }
}
