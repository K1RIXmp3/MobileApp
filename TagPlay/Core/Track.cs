using System.Text.Json.Serialization;

namespace TagPlay.Core;

public sealed class Track
{
    public string FilePath { get; init; } = "";
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Album { get; set; } = "";
    public string Year { get; set; } = "";
    public string Genre { get; set; } = "";
    public string Number { get; set; } = "";
    public string Comment { get; set; } = "";
    public CoverEdit? PendingCover { get; set; }

    [JsonIgnore]
    public string FileName => Path.GetFileName(FilePath);
}

// Без правки обложку оставляем как есть
// Правка с пустыми данными убирает обложку
public sealed record CoverEdit(byte[]? Data, string? MimeType);
