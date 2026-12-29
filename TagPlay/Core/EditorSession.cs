using System.Text.Json;

namespace TagPlay.Core;

public sealed class EditorSession
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public int Version { get; init; } = 1;
    public List<Track> Tracks { get; init; } = [];
    public string? SelectedPath { get; init; }

    // Сохраняем сессию через временный файл
    public void Save(string path)
    {
        string temporary = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
        try
        {
            using (FileStream stream = File.Create(temporary))
                JsonSerializer.Serialize(stream, this, JsonOptions);

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    // Читаем сессию и проверяем версию, пути и черновики
    public static EditorSession Load(string path)
    {
        using FileStream stream = File.OpenRead(path);
        EditorSession? session = JsonSerializer.Deserialize<EditorSession>(stream, JsonOptions);
        if (session is null || session.Version != 1 || session.Tracks is null)
            throw new InvalidDataException("Файл сессии повреждён или имеет неподдерживаемую версию.");

        HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
        foreach (Track track in session.Tracks)
        {
            if (track is null || track.FilePath is null || track.Title is null || track.Artist is null ||
                track.Album is null || track.Year is null || track.Genre is null || track.Number is null ||
                track.Comment is null || !paths.Add(track.FilePath))
                throw new InvalidDataException("В файле сессии есть неполные или повторяющиеся записи.");

            Mp3Tags.ValidatePath(track.FilePath);
            if (track.PendingCover is { Data: not null, MimeType: not ("image/png" or "image/jpeg") })
                throw new InvalidDataException("В файле сессии указан неизвестный формат обложки.");
        }

        return session;
    }
}
