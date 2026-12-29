namespace EffectsEditor.Core;

public static class EffectPipeline
{
    // Применяем эффекты по порядку и сохраняем прозрачность пикселей
    public static byte[] Apply(ReadOnlySpan<byte> source, int width, int height,
        IEnumerable<EffectSettings> effects)
    {
        if (width <= 0 || height <= 0 || source.Length % 4 != 0 || (long)width * height != source.Length / 4)
            throw new ArgumentException("Размер буфера BGRA не соответствует размерам изображения.", nameof(source));

        byte[] result = source.ToArray();
        foreach (EffectSettings effect in effects)
        {
            double amount = effect.Strength / 100.0;
            if (amount == 0)
                continue;

            switch (effect.Kind)
            {
                case EffectKind.Brightness:
                    ApplyLookup(result, value => value + 120 * amount);
                    break;
                case EffectKind.Contrast:
                    ApplyLookup(result, value => (value - 128) * (1 + 1.5 * amount) + 128);
                    break;
                case EffectKind.Saturation:
                    AdjustSaturation(result, 1 + 2 * amount);
                    break;
                case EffectKind.Grayscale:
                    AdjustSaturation(result, 1 - amount);
                    break;
                case EffectKind.Invert:
                    ApplyLookup(result, value => value + (255 - 2 * value) * amount);
                    break;
                case EffectKind.Sepia:
                    ApplySepia(result, amount);
                    break;
                case EffectKind.Blur:
                    BlendWithNeighbors(result, width, height, amount);
                    break;
                case EffectKind.Sharpen:
                    BlendWithNeighbors(result, width, height, -amount);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(effects), effect.Kind, "Unknown effect.");
            }
        }

        return result;
    }

    // Готовим таблицу из 256 значений и по ней меняем цветовые каналы
    private static void ApplyLookup(Span<byte> pixels, Func<int, double> transform)
    {
        Span<byte> levels = stackalloc byte[256];
        for (int level = 0; level < levels.Length; level++)
            levels[level] = ToByte(transform(level));

        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = levels[pixels[i]];
            pixels[i + 1] = levels[pixels[i + 1]];
            pixels[i + 2] = levels[pixels[i + 2]];
        }
    }

    // Приближаем цвет к серому или отдаляем от него
    private static void AdjustSaturation(Span<byte> pixels, double factor)
    {
        for (int i = 0; i < pixels.Length; i += 4)
        {
            double gray = 0.0722 * pixels[i] + 0.7152 * pixels[i + 1] + 0.2126 * pixels[i + 2];
            pixels[i] = ToByte(gray + (pixels[i] - gray) * factor);
            pixels[i + 1] = ToByte(gray + (pixels[i + 1] - gray) * factor);
            pixels[i + 2] = ToByte(gray + (pixels[i + 2] - gray) * factor);
        }
    }

    // Смешиваем исходные цвета с тёплым оттенком сепии
    private static void ApplySepia(Span<byte> pixels, double amount)
    {
        for (int i = 0; i < pixels.Length; i += 4)
        {
            byte blue = pixels[i];
            byte green = pixels[i + 1];
            byte red = pixels[i + 2];
            double sepiaBlue = Math.Min(255, 0.272 * red + 0.534 * green + 0.131 * blue);
            double sepiaGreen = Math.Min(255, 0.349 * red + 0.686 * green + 0.168 * blue);
            double sepiaRed = Math.Min(255, 0.393 * red + 0.769 * green + 0.189 * blue);

            pixels[i] = Mix(blue, sepiaBlue, amount);
            pixels[i + 1] = Mix(green, sepiaGreen, amount);
            pixels[i + 2] = Mix(red, sepiaRed, amount);
        }
    }

    // Считаем средний цвет в области 3 × 3 для размытия и резкости
    private static void BlendWithNeighbors(Span<byte> pixels, int width, int height, double amount)
    {
        // Берём соседей из копии, чтобы читать их до обработки
        byte[] input = pixels.ToArray();
        for (int y = 0; y < height; y++)
        {
            int top = Math.Max(0, y - 1);
            int bottom = Math.Min(height - 1, y + 1);
            for (int x = 0; x < width; x++)
            {
                int left = Math.Max(0, x - 1);
                int right = Math.Min(width - 1, x + 1);
                int blue = 0;
                int green = 0;
                int red = 0;
                int weight = 0;
                for (int row = top; row <= bottom; row++)
                {
                    for (int column = left; column <= right; column++)
                    {
                        int neighbor = (row * width + column) * 4;
                        int alpha = input[neighbor + 3];
                        blue += input[neighbor] * alpha;
                        green += input[neighbor + 1] * alpha;
                        red += input[neighbor + 2] * alpha;
                        weight += alpha;
                    }
                }

                if (weight == 0)
                    continue;

                int i = (y * width + x) * 4;
                // Плюс сближает цвет со средним, минус усиливает разницу
                pixels[i] = Mix(input[i], (double)blue / weight, amount);
                pixels[i + 1] = Mix(input[i + 1], (double)green / weight, amount);
                pixels[i + 2] = Mix(input[i + 2], (double)red / weight, amount);
            }
        }
    }

    // Сдвигаем исходный цвет к нужному на заданную долю
    private static byte Mix(byte original, double target, double amount) =>
        ToByte(original + (target - original) * amount);

    // Округляем значение и укладываем его в диапазон 0–255
    private static byte ToByte(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);
}
