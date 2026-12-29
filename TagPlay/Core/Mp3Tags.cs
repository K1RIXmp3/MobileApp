using System.Globalization;
using TagLib;
using Mp3File = TagLib.File;

namespace TagPlay.Core;

public static class Mp3Tags
{
    // Читаем теги MP3 в объект трека для формы
    public static Track Read(string path)
    {
        string fullPath = Path.GetFullPath(path);
        using Mp3File file = Open(fullPath, ReadStyle.Average);
        if (file.Properties.AudioSampleRate == 0)
            throw new InvalidDataException("Не удалось найти звуковую дорожку MP3.");
        Tag tag = file.Tag;
        return new Track
        {
            FilePath = fullPath,
            Title = tag.Title ?? "",
            Artist = string.Join("; ", tag.Performers),
            Album = tag.Album ?? "",
            Year = NumberToText(tag.Year),
            Genre = string.Join("; ", tag.Genres),
            Number = NumberToText(tag.Track),
            Comment = tag.Comment ?? ""
        };
    }

    // Сначала смотрим черновик обложки, потом сам файл
    public static byte[]? ReadCover(Track track)
    {
        if (track.PendingCover is CoverEdit edit)
            return edit.Data;

        using Mp3File file = Open(track.FilePath);
        IPicture[] pictures = file.Tag.Pictures;
        IPicture? cover = pictures.FirstOrDefault(picture => picture.Type == PictureType.FrontCover)
            ?? pictures.FirstOrDefault(picture => picture.Type == PictureType.Other);
        return cover?.Data.Data;
    }

    // Проверяем поля и записываем теги и обложку в MP3
    public static void Save(Track track)
    {
        ValidatePath(track.FilePath);
        if ((System.IO.File.GetAttributes(track.FilePath) & FileAttributes.ReadOnly) != 0)
            throw new IOException("Файл открыт только для чтения.");

        uint year = ParseNumber(track.Year, "Год");
        uint number = ParseNumber(track.Number, "Номер трека");
        if (year > 9999)
            throw new FormatException("Год должен быть числом от 1 до 9999 или пустым полем.");

        // Сначала пишем в копию, чтобы сбой не испортил оригинал
        string folder = Path.GetDirectoryName(track.FilePath)!;
        string temporary = Path.Combine(folder, $".tagplay-{Guid.NewGuid():N}.mp3");
        try
        {
            System.IO.File.Copy(track.FilePath, temporary);
            using (Mp3File file = Open(temporary))
            {
                Tag tag = file.Tag;
                tag.Title = track.Title;
                tag.Performers = SplitValues(track.Artist);
                tag.Album = track.Album;
                tag.Year = year;
                tag.Genres = SplitValues(track.Genre);
                tag.Track = number;
                tag.Comment = track.Comment;

                if (track.PendingCover is CoverEdit edit)
                    ApplyCover(tag, edit);

                file.Save();
            }

            System.IO.File.Move(temporary, track.FilePath, overwrite: true);
            track.PendingCover = null;
        }
        finally
        {
            System.IO.File.Delete(temporary);
        }
    }

    // Отбираем ошибки файлов и тегов, которые покажем пользователю
    public static bool IsFileError(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
            or FormatException or InvalidOperationException or NotSupportedException
            or CorruptFileException or UnsupportedFormatException;

    // Проверяем, что передан полный путь к MP3
    internal static void ValidatePath(string path)
    {
        if (!Path.IsPathFullyQualified(path) || !Path.GetExtension(path).Equals(".mp3", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("Укажите полный путь к файлу MP3.");
    }

    // Открываем MP3 через TagLibSharp
    private static Mp3File Open(string path, ReadStyle style = ReadStyle.None)
    {
        ValidatePath(path);
        return Mp3File.Create(path, style);
    }

    // Определяем, относится ли вложенная картинка к обложке
    private static bool IsCover(IPicture picture) =>
        picture.Type is PictureType.FrontCover or PictureType.Other;

    // Применяем замену или удаление обложки в тегах
    private static void ApplyCover(Tag tag, CoverEdit edit)
    {
        List<IPicture> pictures = tag.Pictures.Where(picture => !IsCover(picture)).ToList();
        if (edit.Data is not null)
        {
            pictures.Insert(0, new Picture(new ByteVector(edit.Data))
            {
                Type = PictureType.FrontCover,
                MimeType = edit.MimeType!,
                Description = ""
            });
        }

        tag.Pictures = pictures.ToArray();
    }

    // Разделяем исполнителей и жанры по точке с запятой
    private static string[] SplitValues(string text) =>
        text.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    // Показываем нулевой год или номер как пустое поле
    private static string NumberToText(uint value) =>
        value == 0 ? "" : value.ToString(CultureInfo.InvariantCulture);

    // Проверяем, что из поля можно получить положительное число или пустой тег
    private static uint ParseNumber(string text, string field)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0;
        if (uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out uint number) && number > 0)
            return number;

        throw new FormatException($"{field}: введите целое положительное число или оставьте поле пустым.");
    }
}
