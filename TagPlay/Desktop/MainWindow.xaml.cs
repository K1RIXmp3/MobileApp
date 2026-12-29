using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using TagPlay.Core;

namespace TagPlay.Desktop;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<Track> _tracks = [];
    private readonly MediaPlayer _player = new() { ScrubbingEnabled = true };
    private readonly DispatcherTimer _playerTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private bool _updatingPosition;
    private bool _copying;

    private Track? SelectedTrack => TrackList.SelectedItem as Track;

    // Подключаем плейлист, события плеера и таймер
    public MainWindow()
    {
        InitializeComponent();
        TrackList.ItemsSource = _tracks;
        _player.MediaOpened += PlayerOpened;
        _player.MediaEnded += PlayerEnded;
        _player.MediaFailed += PlayerFailed;
        _playerTimer.Tick += (_, _) => UpdatePosition();
        _playerTimer.Start();
        ResetPlayer();
        UpdateControls();
    }

    // Кнопка Открыть MP3 даёт выбрать один или несколько треков
    private void OpenTracks_Click(object sender, RoutedEventArgs e)
    {
        OpenFileDialog dialog = new()
        {
            Title = "Открыть MP3",
            Filter = "Аудио MP3|*.mp3",
            Multiselect = true
        };
        if (dialog.ShowDialog(this) == true)
            AddTracks(dialog.FileNames);
    }

    // Показываем, можно ли бросить эти файлы в окно
    private void TracksDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
            return;

        e.Effects = files.Any(IsMp3) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    // Добавляем MP3, которые перетащили из Проводника
    private void TracksDropped(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
            return;

        e.Handled = true;
        string[] tracks = files.Where(IsMp3).ToArray();
        if (tracks.Length > 0)
            AddTracks(tracks);
    }

    // Проверяем расширение файла без учёта регистра
    private static bool IsMp3(string path) =>
        string.Equals(Path.GetExtension(path), ".mp3", StringComparison.OrdinalIgnoreCase);

    // Читаем теги и добавляем новые треки в плейлист
    private void AddTracks(IEnumerable<string> paths)
    {
        Track? firstAdded = null;
        int added = 0;
        string? firstError = null;
        foreach (string path in paths)
        {
            if (_tracks.Any(track => string.Equals(track.FilePath, path, StringComparison.OrdinalIgnoreCase)))
                continue;

            try
            {
                Track track = Mp3Tags.Read(path);
                _tracks.Add(track);
                firstAdded ??= track;
                added++;
            }
            catch (Exception error) when (Mp3Tags.IsFileError(error))
            {
                firstError ??= $"{Path.GetFileName(path)}: {error.Message}";
            }
        }

        if (firstAdded is not null)
            TrackList.SelectedItem = firstAdded;
        UpdateControls();
        Status.Text = firstError is not null ? $"Добавлено: {added}. Не удалось открыть {firstError}"
            : added == 0 ? "Выбранные файлы уже в плейлисте." : $"Добавлено треков: {added}.";
    }

    // Показываем теги и обложку выбранного трека
    private void TrackSelected(object sender, SelectionChangedEventArgs e)
    {
        TagEditor.DataContext = SelectedTrack;
        ResetPlayer();
        UpdateControls();
        Status.Text = SelectedTrack?.FileName ?? "Выберите трек в плейлисте.";
        RefreshCover();
    }

    // Включаем нужные кнопки с учётом выбора и состояния плеера
    private void UpdateControls()
    {
        TagEditor.IsEnabled = SelectedTrack is not null;
        PlaylistOrder.IsEnabled = SelectedTrack is not null;
        CopyPlaylistButton.IsEnabled = _tracks.Count > 0 && !_copying;
        PlayButton.IsEnabled = SelectedTrack is not null && !PauseButton.IsEnabled;
    }

    // Кнопка Выше поднимает трек на одну позицию
    private void MoveUp_Click(object sender, RoutedEventArgs e) => MoveTrack(-1);

    // Кнопка Ниже опускает трек на одну позицию
    private void MoveDown_Click(object sender, RoutedEventArgs e) => MoveTrack(1);

    // Меняем место трека в плейлисте и сохраняем его выделение
    private void MoveTrack(int offset)
    {
        int current = TrackList.SelectedIndex;
        int target = current + offset;
        if (current >= 0 && target >= 0 && target < _tracks.Count)
        {
            _tracks.Move(current, target);
            TrackList.SelectedIndex = target;
        }
    }

    // Кнопка Убрать удаляет трек только из списка
    private void RemoveTrack_Click(object sender, RoutedEventArgs e)
    {
        int index = TrackList.SelectedIndex;
        if (index < 0)
            return;

        _tracks.RemoveAt(index);
        TrackList.SelectedIndex = Math.Min(index, _tracks.Count - 1);
        UpdateControls();
    }

    // Кнопка Сохранить теги освобождает файл из плеера и записывает правки
    private void SaveTags_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTrack is not Track track)
            return;

        ResetPlayer();
        try
        {
            Mp3Tags.Save(track);
            Status.Text = $"Теги записаны в {track.FileName}.";
        }
        catch (Exception error) when (Mp3Tags.IsFileError(error))
        {
            Status.Text = $"Не удалось записать теги. {error.Message}";
        }
    }

    // Кнопка Выбрать обложку загружает PNG или JPEG для трека
    private void ChooseCover_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTrack is not Track track)
            return;

        OpenFileDialog dialog = new() { Title = "Выбрать обложку", Filter = "PNG и JPEG|*.png;*.jpg;*.jpeg" };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            byte[] bytes = File.ReadAllBytes(dialog.FileName);
            BitmapDecoder decoder = DecodeCover(bytes);
            string mime = decoder switch
            {
                PngBitmapDecoder => "image/png",
                JpegBitmapDecoder => "image/jpeg",
                _ => throw new FormatException("Для обложки выберите PNG или JPEG.")
            };
            track.PendingCover = new CoverEdit(bytes, mime);
            ShowCover(decoder.Frames[0]);
            Status.Text = "Обложка изменена. Нажмите «Сохранить теги», чтобы записать её в MP3.";
        }
        catch (Exception error) when (Mp3Tags.IsFileError(error))
        {
            Status.Text = $"Не удалось открыть обложку. {error.Message}";
        }
    }

    // Кнопка Убрать обложку помечает её на удаление при сохранении тегов
    private void RemoveCover_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTrack is not Track track)
            return;

        track.PendingCover = new CoverEdit(null, null);
        ShowCover(null);
        Status.Text = "Нажмите «Сохранить теги», чтобы убрать обложку из MP3.";
    }

    // Берём обложку из черновика или из самого MP3
    private void RefreshCover()
    {
        ShowCover(null);
        if (SelectedTrack is not Track track)
            return;

        try
        {
            byte[]? bytes = Mp3Tags.ReadCover(track);
            if (bytes is not null)
                ShowCover(DecodeCover(bytes).Frames[0]);
        }
        catch (Exception error) when (Mp3Tags.IsFileError(error))
        {
            Status.Text = $"Не удалось прочитать обложку {track.FileName}. {error.Message}";
        }
    }

    // Превращаем байты обложки в картинку для окна
    private static BitmapDecoder DecodeCover(byte[] bytes)
    {
        using MemoryStream stream = new(bytes);
        return BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
    }

    // Показываем обложку или надпись Нет обложки
    private void ShowCover(ImageSource? image)
    {
        CoverPreview.Source = image;
        NoCover.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;
        RemoveCoverButton.IsEnabled = image is not null;
    }

    // Кнопка Играть запускает трек или продолжает после паузы
    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTrack is not Track track)
            return;

        if (!File.Exists(track.FilePath))
        {
            Status.Text = $"Файл не найден: {track.FileName}.";
            return;
        }

        if (_player.Source is null)
            _player.Open(new Uri(track.FilePath));
        _player.Play();
        PlayButton.IsEnabled = false;
        PauseButton.IsEnabled = true;
        Status.Text = $"Воспроизведение: {track.FileName}";
    }

    // Кнопка Пауза приостанавливает трек на текущем месте
    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        _player.Pause();
        PlayButton.IsEnabled = SelectedTrack is not null;
        PauseButton.IsEnabled = false;
        Status.Text = "Пауза.";
    }

    // Пробел управляет плеером, а в поле тега вводит пробел
    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || Keyboard.Modifiers != ModifierKeys.None || SelectedTrack is null ||
            e.OriginalSource is TextBox)
            return;

        e.Handled = true;
        if (e.IsRepeat)
            return;

        if (PauseButton.IsEnabled)
            Pause_Click(sender, e);
        else
            Play_Click(sender, e);
    }

    // Когда трек открыт, настраиваем ползунок по его длительности
    private void PlayerOpened(object? sender, EventArgs e)
    {
        if (_player.NaturalDuration.HasTimeSpan)
        {
            SeekSlider.Maximum = _player.NaturalDuration.TimeSpan.TotalSeconds;
            SeekSlider.IsEnabled = SeekSlider.Maximum > 0;
        }
        UpdatePosition();
    }

    // В конце трека останавливаем плеер и снова включаем кнопку Играть
    private void PlayerEnded(object? sender, EventArgs e)
    {
        _player.Stop();
        PlayButton.IsEnabled = SelectedTrack is not null;
        PauseButton.IsEnabled = false;
        UpdatePosition();
        Status.Text = "Воспроизведение завершено.";
    }

    // Сбрасываем плеер и показываем ошибку воспроизведения
    private void PlayerFailed(object? sender, ExceptionEventArgs e)
    {
        ResetPlayer();
        Status.Text = $"Не удалось воспроизвести MP3. {e.ErrorException.Message}";
    }

    // Движение ползунка перематывает трек на выбранную секунду
    private void SeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_updatingPosition && SeekSlider.IsEnabled)
            _player.Position = TimeSpan.FromSeconds(e.NewValue);
    }

    // По таймеру показываем текущую позицию на ползунке и рядом с ним
    private void UpdatePosition()
    {
        if (!SeekSlider.IsEnabled || SeekSlider.IsMouseCaptureWithin)
            return;

        // Обновление от таймера не должно перематывать трек
        _updatingPosition = true;
        SeekSlider.Value = _player.Position.TotalSeconds;
        _updatingPosition = false;
        PlaybackTime.Text = $"{FormatTime(_player.Position)} / {FormatTime(_player.NaturalDuration.TimeSpan)}";
    }

    // Показываем время в формате минут и секунд
    private static string FormatTime(TimeSpan time) => $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    // Закрываем трек и сбрасываем время и ползунок
    private void ResetPlayer()
    {
        _player.Close();
        SeekSlider.IsEnabled = false;
        SeekSlider.Value = 0;
        PlaybackTime.Text = "0:00 / 0:00";
        PlayButton.IsEnabled = SelectedTrack is not null;
        PauseButton.IsEnabled = false;
    }

    // Кнопка Сохранить сессию записывает плейлист и черновики в JSON
    private void SaveSession_Click(object sender, RoutedEventArgs e)
    {
        SaveFileDialog dialog = new() { FileName = "tagplay-session.json", Filter = "Сессия JSON|*.json" };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            new EditorSession { Tracks = _tracks.ToList(), SelectedPath = SelectedTrack?.FilePath }.Save(dialog.FileName);
            Status.Text = $"Сессия сохранена: {Path.GetFileName(dialog.FileName)}.";
        }
        catch (Exception error) when (Mp3Tags.IsFileError(error))
        {
            Status.Text = $"Не удалось сохранить сессию. {error.Message}";
        }
    }

    // Кнопка Загрузить сессию читает выбранный JSON
    private void LoadSession_Click(object sender, RoutedEventArgs e)
    {
        OpenFileDialog dialog = new() { Title = "Загрузить сессию", Filter = "Сессия JSON|*.json" };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            RestoreSession(EditorSession.Load(dialog.FileName));
            int missing = _tracks.Count(track => !File.Exists(track.FilePath));
            Status.Text = missing == 0 ? $"Сессия загружена. Треков: {_tracks.Count}."
                : $"Сессия загружена. Перемещённых или недоступных файлов: {missing}.";
        }
        catch (Exception error) when (error is JsonException || Mp3Tags.IsFileError(error))
        {
            Status.Text = $"Не удалось загрузить сессию. {error.Message}";
        }
    }

    // Восстанавливаем порядок треков и выбранный трек
    private void RestoreSession(EditorSession session)
    {
        _tracks.Clear();
        foreach (Track track in session.Tracks)
            _tracks.Add(track);

        TrackList.SelectedItem = _tracks.FirstOrDefault(track =>
            string.Equals(track.FilePath, session.SelectedPath, StringComparison.OrdinalIgnoreCase));
        UpdateControls();
    }

    // Кнопка Копировать с нумерацией копирует треки в порядке плейлиста
    private async void CopyPlaylist_Click(object sender, RoutedEventArgs e)
    {
        if (_copying || _tracks.Count == 0)
            return;

        OpenFolderDialog dialog = new() { Title = "Выбрать папку для копии плейлиста" };
        if (dialog.ShowDialog(this) != true)
            return;

        string[] files = _tracks.Select(track => track.FilePath).ToArray();
        _copying = true;
        UpdateControls();
        try
        {
            Status.Text = "Копирование треков…";
            string destination = await Task.Run(() => PlaylistExport.Copy(files, dialog.FolderName));
            Status.Text = $"Скопировано треков: {files.Length}. Папка: {destination}";
        }
        catch (Exception error) when (Mp3Tags.IsFileError(error))
        {
            Status.Text = $"Не удалось скопировать плейлист. {error.Message}";
        }
        finally
        {
            _copying = false;
            UpdateControls();
        }
    }

    // При закрытии окна останавливаем таймер и освобождаем плеер
    protected override void OnClosed(EventArgs e)
    {
        _playerTimer.Stop();
        _player.Close();
        base.OnClosed(e);
    }
}
