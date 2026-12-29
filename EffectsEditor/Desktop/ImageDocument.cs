using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using EffectsEditor.Core;

namespace EffectsEditor.Desktop;

internal sealed class ImageDocument
{
    private const int PreviewEdge = 1000;
    private const long MaxPixels = 32_000_000;
    private readonly BitmapSource _original;
    private readonly BitmapSource _preview;
    private readonly byte[] _previewPixels;

    // Храним оригинал, уменьшенную копию и её пиксели
    private ImageDocument(string path, BitmapSource original, BitmapSource preview)
    {
        Path = path;
        _original = original;
        _preview = preview;
        _previewPixels = ReadPixels(preview);
    }

    public string Path { get; }
    public int Width => _original.PixelWidth;
    public int Height => _original.PixelHeight;

    // Читаем фото и готовим картинку для предпросмотра
    public static ImageDocument Open(string path)
    {
        string fullPath = System.IO.Path.GetFullPath(path);
        using FileStream stream = File.OpenRead(fullPath);
        BitmapDecoder decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat,
            BitmapCacheOption.OnDemand);
        BitmapFrame frame = decoder.Frames[0];

        if ((long)frame.PixelWidth * frame.PixelHeight > MaxPixels)
            throw new InvalidDataException("Размер изображения превышает 32 мегапикселя.");

        // Копируем пиксели в память, пока файл открыт
        BitmapSource format = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        BitmapSource original = CreateBitmap(format, ReadPixels(format));

        double scale = Math.Min(1.0, (double)PreviewEdge / Math.Max(original.PixelWidth, original.PixelHeight));
        BitmapSource preview = scale == 1 ? original : new TransformedBitmap(original, new ScaleTransform(scale, scale));
        preview.Freeze();
        return new ImageDocument(fullPath, original, preview);
    }

    // Применяем эффекты к уменьшенной копии для окна
    public BitmapSource RenderPreview(IReadOnlyList<EffectSettings> effects) =>
        effects.Count == 0 ? _preview : Render(_preview, _previewPixels, effects);

    // Применяем эффекты к оригиналу в полном разрешении
    public BitmapSource RenderFullSize(IReadOnlyList<EffectSettings> effects) =>
        effects.Count == 0 ? _original : Render(_original, ReadPixels(_original), effects);

    // Прогоняем пиксели через эффекты и собираем из них картинку
    private static BitmapSource Render(BitmapSource bitmap, byte[] pixels, IReadOnlyList<EffectSettings> effects)
    {
        byte[] filtered = EffectPipeline.Apply(pixels, bitmap.PixelWidth, bitmap.PixelHeight, effects);
        return CreateBitmap(bitmap, filtered);
    }

    // Выбираем формат по расширению и сохраняем готовое фото
    public static void Export(BitmapSource image, string path)
    {
        BitmapEncoder encoder = System.IO.Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => new PngBitmapEncoder(),
            ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = 95 },
            ".tif" or ".tiff" => new TiffBitmapEncoder { Compression = TiffCompressOption.Zip },
            _ => throw new NotSupportedException("Для экспорта выберите PNG, JPEG или TIFF.")
        };

        encoder.Frames.Add(BitmapFrame.Create(image));
        string temporary = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!,
            System.IO.Path.GetRandomFileName());
        try
        {
            using (FileStream stream = new(temporary, FileMode.CreateNew))
                encoder.Save(stream);

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }

    // Копируем пиксели картинки в массив байтов
    private static byte[] ReadPixels(BitmapSource bitmap)
    {
        int stride = checked(bitmap.PixelWidth * 4);
        byte[] pixels = new byte[checked(stride * bitmap.PixelHeight)];
        bitmap.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    // Собираем картинку WPF из пикселей и замораживаем для передачи между потоками
    private static BitmapSource CreateBitmap(BitmapSource source, byte[] pixels)
    {
        double dpiX = source.DpiX > 0 ? source.DpiX : 96;
        double dpiY = source.DpiY > 0 ? source.DpiY : 96;
        BitmapSource bitmap = BitmapSource.Create(source.PixelWidth, source.PixelHeight, dpiX, dpiY,
            PixelFormats.Bgra32, null, pixels, source.PixelWidth * 4);
        bitmap.Freeze();
        return bitmap;
    }
}
