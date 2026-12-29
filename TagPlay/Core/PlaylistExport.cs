using System.Globalization;

namespace TagPlay.Core;

public static class PlaylistExport
{
    // Копируем треки в отдельную папку и ставим номер перед каждым именем
    public static string Copy(IReadOnlyList<string> tracks, string folder)
    {
        if (tracks.Count == 0)
            throw new InvalidOperationException("Добавьте треки в плейлист.");

        string staging = Path.Combine(folder, $".tagplay-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            int digits = Math.Max(3, tracks.Count.ToString(CultureInfo.InvariantCulture).Length);
            for (int i = 0; i < tracks.Count; i++)
            {
                string source = tracks[i];
                Mp3Tags.ValidatePath(source);
                string number = (i + 1).ToString($"D{digits}", CultureInfo.InvariantCulture);
                string name = $"{number} - {Path.GetFileName(source)}";
                File.Copy(source, Path.Combine(staging, name));
            }

            string destination = Path.Combine(folder, "TagPlay - плейлист");
            for (int i = 2; Directory.Exists(destination) || File.Exists(destination); i++)
                destination = Path.Combine(folder, $"TagPlay - плейлист ({i})");

            Directory.Move(staging, destination);
            return destination;
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                foreach (string file in Directory.EnumerateFiles(staging))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                    File.Delete(file);
                }
                Directory.Delete(staging);
            }
        }
    }
}
