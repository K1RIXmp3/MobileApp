using System.Text.Json;
using System.Text.Json.Serialization;

namespace EffectsEditor.Core;

public sealed class EditorState
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public int Version { get; init; } = 1;
    public List<EffectSettings> Effects { get; init; } = [];
    public double Zoom { get; init; } = 1;
    public double OffsetX { get; init; }
    public double OffsetY { get; init; }

    // Добавляем расширение JSON к имени файла фото
    public static string PathForImage(string imagePath) => imagePath + ".json";

    // Читаем JSON и проверяем, можно ли применить настройки
    public static EditorState Load(string path)
    {
        using FileStream stream = File.OpenRead(path);
        EditorState? state = JsonSerializer.Deserialize<EditorState>(stream, JsonOptions);
        if (state is null || state.Version != 1 || state.Effects is null ||
            state.Effects.Any(effect => effect is null || !Enum.IsDefined(effect.Kind)) ||
            !double.IsFinite(state.Zoom) || !double.IsFinite(state.OffsetX) || !double.IsFinite(state.OffsetY))
        {
            throw new InvalidDataException("Неподдерживаемый или повреждённый файл настроек.");
        }

        return state;
    }

    // Сначала пишем JSON во временный файл, затем заменяем готовый
    public void Save(string path)
    {
        string destination = Path.GetFullPath(path);
        string temporary = Path.Combine(Path.GetDirectoryName(destination)!, Path.GetRandomFileName());
        try
        {
            using (FileStream stream = new(temporary, FileMode.CreateNew))
                JsonSerializer.Serialize(stream, this, JsonOptions);

            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
