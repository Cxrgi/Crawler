using System.Runtime.InteropServices.WindowsRuntime;
using Crawler.Core;
using SkiaSharp;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Crawler.Windows;

/// <summary>
/// Texterkennung mit der in Windows 10/11 eingebauten OCR (offline). Liest echte Wörter samt
/// Position aus einem Ausschnitt des Bildschirmfotos.
/// </summary>
internal sealed class Ocr
{
    readonly OcrEngine engine;

    public Ocr()
    {
        try
        {
            engine = OcrEngine.TryCreateFromUserProfileLanguages()
                     ?? OcrEngine.TryCreateFromLanguage(new global::Windows.Globalization.Language("en-US"));
        }
        catch (Exception e)
        {
            Log.Write("ocr-init", e);
        }
    }

    public bool Available => engine != null;
    public string Language => engine?.RecognizerLanguage?.DisplayName ?? "–";

    /// <summary>Liest den Ausschnitt (x,y,w,h) aus dem Bild; Ergebnis in Bildschirmkoordinaten.</summary>
    public List<SeenWord> Read(byte[] buf, int stride, int x, int y, int w, int h, float originX, float originY)
    {
        var words = new List<SeenWord>();
        if (engine == null || w < 16 || h < 16) return words;
        int max = (int)OcrEngine.MaxImageDimension;
        w = Math.Min(w, max);
        h = Math.Min(h, max);
        var crop = new byte[w * h * 4];
        for (int row = 0; row < h; row++)
            Array.Copy(buf, (y + row) * stride + x * 4, crop, row * w * 4, w * 4);
        using var bmp = SoftwareBitmap.CreateCopyFromBuffer(crop.AsBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Ignore);
        var result = WindowsRuntimeSystemExtensions.AsTask(engine.RecognizeAsync(bmp)).GetAwaiter().GetResult();
        foreach (var line in result.Lines)
            foreach (var word in line.Words)
            {
                var r = word.BoundingRect;
                if (r.Width < 3 || r.Height < 4) continue;
                float sx = originX + x + (float)r.X, sy = originY + y + (float)r.Y;
                words.Add(new SeenWord(new SKRect(sx, sy, sx + (float)r.Width, sy + (float)r.Height), word.Text));
            }
        return words;
    }
}
