using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using EffectsEditor.Core;
using Microsoft.Win32;

namespace EffectsEditor.Desktop;

public partial class MainWindow : Window
{
    private sealed record EffectOption(EffectKind Kind, string Label);

    private sealed record EffectRow(EffectSettings Settings, string Label);

    private static readonly string[] ImageExtensions =
    [
        ".png", ".jpg", ".jpeg", ".tif", ".tiff", ".heif", ".heic", ".bmp", ".gif",
        ".webp", ".avif", ".ico", ".wdp", ".jxr"
    ];

    private static readonly EffectOption[] Options =
    [
        new(EffectKind.Brightness, "Яркость"),
        new(EffectKind.Contrast, "Контраст"),
        new(EffectKind.Saturation, "Насыщенность"),
        new(EffectKind.Grayscale, "Чёрно-белый"),
        new(EffectKind.Invert, "Инверсия"),
        new(EffectKind.Sepia, "Сепия"),
        new(EffectKind.Blur, "Размытие"),
        new(EffectKind.Sharpen, "Резкость")
    ];

    private readonly ObservableCollection<EffectRow> _effects = [];
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(45) };
    private ImageDocument? _document;
    private double _zoom = 1;
    private Point? _panStart;
    private Vector _offset;
    private Vector _initialOffset;
    private bool _exporting;

    // Настраиваем список эффектов и таймер предпросмотра
    public MainWindow()
    {
        InitializeComponent();
        EffectPicker.ItemsSource = Options;
        EffectPicker.SelectedIndex = 0;
        EffectsList.ItemsSource = _effects;
        _previewTimer.Tick += (_, _) =>
        {
            _previewTimer.Stop();
            RefreshPreview();
        };
        UpdateControls();
    }

    // При запуске открываем фото по переданному пути или показываем справку
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        string[] args = App.LaunchArguments;
        if (args.Length == 1 && args[0] is "--help" or "-h" or "/?")
        {
            ShowHelp(sender, e);
            return;
        }

        if (args.Length == 1)
            OpenPath(args[0]);
        else if (args.Length > 1)
            ShowError("Укажите путь к одному изображению. Путь с пробелами заключите в кавычки.");
    }

    // Кнопка Открыть фото показывает окно выбора файла
    private void OpenImage(object sender, RoutedEventArgs e)
    {
        OpenFileDialog dialog = new()
        {
            Title = "Открыть изображение",
            Filter = $"Изображения|*{string.Join(";*", ImageExtensions)}|Все файлы|*.*"
        };
        if (dialog.ShowDialog(this) == true)
            OpenPath(dialog.FileName);
    }

    // Показываем, можно ли бросить перетаскиваемый файл в окно
    private void ImageDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
            return;

        e.Effects = FindDroppedImage(files) is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    // Открываем фото, которое перетащили из Проводника
    private void ImageDropped(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
            return;

        e.Handled = true;
        if (FindDroppedImage(files) is string path)
            OpenPath(path);
    }

    // Берём первое фото с подходящим расширением
    private static string? FindDroppedImage(string[] files) =>
        files.FirstOrDefault(path => ImageExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase));

    // Открываем фото и подхватываем настройки из JSON рядом с ним
    private void OpenPath(string path)
    {
        try
        {
            _document = ImageDocument.Open(path);
        }
        catch (Exception error) when (IsFileError(error))
        {
            ShowError($"Не удалось открыть изображение.\n{error.Message}");
            return;
        }

        ApplyState(new EditorState());
        UpdateControls();
        Status.Text = $"{Path.GetFileName(_document.Path)}  ·  {_document.Width} × {_document.Height} пикс.";
        Title = $"Редактор эффектов — {Path.GetFileName(_document.Path)}";

        string sidecar = EditorState.PathForImage(_document.Path);
        if (File.Exists(sidecar))
            LoadState(sidecar);
    }

    // Кнопка Загрузить настройки даёт выбрать файл JSON
    private void LoadSettings(object sender, RoutedEventArgs e)
    {
        if (_document is null)
            return;

        OpenFileDialog dialog = new()
        {
            Title = "Загрузить настройки эффектов",
            InitialDirectory = Path.GetDirectoryName(_document.Path),
            FileName = Path.GetFileName(EditorState.PathForImage(_document.Path)),
            Filter = "Настройки JSON|*.json"
        };
        if (dialog.ShowDialog(this) == true)
            LoadState(dialog.FileName);
    }

    // Читаем настройки из файла и применяем их к фото
    private void LoadState(string path)
    {
        try
        {
            ApplyState(EditorState.Load(path));
            Status.Text = $"Загружены настройки: {Path.GetFileName(path)}";
        }
        catch (Exception error) when (IsFileError(error))
        {
            ShowError($"Не удалось загрузить настройки.\n{error.Message}");
        }
    }

    // Восстанавливаем эффекты, масштаб и положение картинки
    private void ApplyState(EditorState state)
    {
        foreach (EffectRow row in _effects)
            row.Settings.PropertyChanged -= EffectChanged;
        _effects.Clear();

        foreach (EffectSettings settings in state.Effects)
            AddRow(settings);

        EffectsList.SelectedIndex = _effects.Count == 0 ? -1 : 0;
        _zoom = Math.Clamp(state.Zoom, 0.25, 8);
        _offset = new Vector(state.OffsetX, state.OffsetY);
        _previewTimer.Stop();
        RefreshPreview();
        UpdatePreviewLayout();
    }

    // Кнопка Сохранить настройки записывает JSON рядом с фото
    private void SaveSettings(object sender, RoutedEventArgs e)
    {
        if (_document is null)
            return;

        string path = EditorState.PathForImage(_document.Path);
        try
        {
            new EditorState
            {
                Effects = SnapshotEffects(),
                Zoom = _zoom,
                OffsetX = _offset.X,
                OffsetY = _offset.Y
            }.Save(path);
            Status.Text = $"Настройки сохранены: {Path.GetFileName(path)}";
        }
        catch (Exception error) when (IsFileError(error))
        {
            ShowError($"Не удалось сохранить настройки.\n{error.Message}");
        }
    }

    // Берём копию настроек эффектов на момент обработки или сохранения
    private List<EffectSettings> SnapshotEffects() =>
        _effects.Select(row => new EffectSettings
        {
            Kind = row.Settings.Kind,
            Strength = row.Settings.Strength
        }).ToList();

    // Кнопка Добавить ставит выбранный эффект в конец списка
    private void AddEffect(object sender, RoutedEventArgs e)
    {
        if (EffectPicker.SelectedItem is not EffectOption option)
            return;

        AddRow(new EffectSettings { Kind = option.Kind, Strength = 35 });
        EffectsList.SelectedIndex = _effects.Count - 1;
        QueuePreview();
    }

    // Добавляем строку и следим за изменением её интенсивности
    private void AddRow(EffectSettings settings)
    {
        string label = Options.First(option => option.Kind == settings.Kind).Label;
        settings.PropertyChanged += EffectChanged;
        _effects.Add(new EffectRow(settings, label));
    }

    // После движения ползунка просим обновить картинку
    private void EffectChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) =>
        QueuePreview();

    // Переключаем ползунок на настройки выбранного эффекта
    private void SelectedEffectChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        StrengthControls.DataContext = (EffectsList.SelectedItem as EffectRow)?.Settings;
        UpdateControls();
    }

    // Кнопка Удалить убирает выбранный эффект
    private void RemoveEffect(object sender, RoutedEventArgs e)
    {
        int index = EffectsList.SelectedIndex;
        if (index < 0)
            return;

        _effects[index].Settings.PropertyChanged -= EffectChanged;
        _effects.RemoveAt(index);
        EffectsList.SelectedIndex = Math.Min(index, _effects.Count - 1);
        QueuePreview();
    }

    // Кнопка Выше сдвигает эффект на одну позицию вверх
    private void MoveEffectUp(object sender, RoutedEventArgs e) => MoveEffect(-1);

    // Кнопка Ниже сдвигает эффект на одну позицию вниз
    private void MoveEffectDown(object sender, RoutedEventArgs e) => MoveEffect(1);

    // Меняем порядок эффектов и обновляем предпросмотр
    private void MoveEffect(int step)
    {
        int current = EffectsList.SelectedIndex;
        int target = current + step;
        if (current < 0 || target < 0 || target >= _effects.Count)
            return;

        _effects.Move(current, target);
        EffectsList.SelectedIndex = target;
        QueuePreview();
    }

    // Ждём немного, чтобы обработать несколько движений ползунка за раз
    private void QueuePreview()
    {
        if (!_previewTimer.IsEnabled)
            _previewTimer.Start();
    }

    // Применяем эффекты к уменьшенной копии и показываем результат
    private void RefreshPreview()
    {
        if (_document is not null)
            PreviewImage.Source = _document.RenderPreview(SnapshotEffects());
    }

    // Включаем кнопки, когда для них есть фото или выбран эффект
    private void UpdateControls()
    {
        bool hasImage = _document is not null;
        SaveSettingsButton.IsEnabled = hasImage;
        LoadSettingsButton.IsEnabled = hasImage;
        ExportButton.IsEnabled = hasImage && !_exporting;
        CopyButton.IsEnabled = hasImage && !_exporting;
        ZoomControls.IsEnabled = hasImage;
        EffectsControls.IsEnabled = hasImage;
        OrderControls.IsEnabled = EffectsList.SelectedIndex >= 0;
        StrengthControls.IsEnabled = EffectsList.SelectedIndex >= 0;
        EmptyPreview.Visibility = hasImage ? Visibility.Collapsed : Visibility.Visible;
    }

    // Кнопка Экспорт в файл спрашивает, куда сохранить результат
    private async void ExportImage(object sender, RoutedEventArgs e)
    {
        if (_document is null || _exporting)
            return;

        SaveFileDialog dialog = new()
        {
            Title = "Экспорт изображения",
            AddExtension = true,
            FileName = Path.GetFileNameWithoutExtension(_document.Path) + "-effects",
            Filter = "PNG|*.png|JPEG|*.jpg|TIFF|*.tif"
        };
        if (dialog.ShowDialog(this) != true)
            return;

        string destination = Path.GetFullPath(dialog.FileName);
        if (string.Equals(destination, _document.Path, StringComparison.OrdinalIgnoreCase))
        {
            ShowError("Для экспорта выберите другое имя файла.");
            return;
        }

        await ExportAsync(destination);
    }

    // Кнопка Копировать изображение отправляет результат в буфер обмена
    private async void CopyImage(object sender, RoutedEventArgs e) => await ExportAsync(null);

    // Обрабатываем фото в полном размере и отдаём результат в файл или буфер
    private async Task ExportAsync(string? destination)
    {
        if (_document is not ImageDocument document || _exporting)
            return;

        _exporting = true;
        UpdateControls();
        List<EffectSettings> effects = SnapshotEffects();
        try
        {
            Status.Text = "Обработка изображения в полном разрешении…";
            BitmapSource image = await Task.Run(() =>
            {
                BitmapSource rendered = document.RenderFullSize(effects);
                if (destination is not null)
                    ImageDocument.Export(rendered, destination);

                return rendered;
            });

            if (destination is null)
                Clipboard.SetImage(image);

            if (ReferenceEquals(document, _document))
                Status.Text = destination is null ? "Изображение скопировано." : $"Экспорт завершён: {Path.GetFileName(destination)}";
        }
        catch (Exception error) when (IsFileError(error) || error is System.Runtime.InteropServices.ExternalException)
        {
            Status.Text = "Экспорт не выполнен.";
            ShowError($"Не удалось экспортировать изображение.\n{error.Message}");
        }
        finally
        {
            _exporting = false;
            UpdateControls();
        }
    }

    // Пересчитываем размеры картинки, когда меняется область просмотра
    private void ViewportSizeChanged(object sender, SizeChangedEventArgs e) => UpdatePreviewLayout();

    // Вписываем картинку и учитываем зум и смещение
    private void UpdatePreviewLayout()
    {
        if (_document is null || Viewport.ActualWidth <= 0 || Viewport.ActualHeight <= 0)
            return;

        double fit = Math.Min(Viewport.ActualWidth / _document.Width, Viewport.ActualHeight / _document.Height);
        PreviewImage.Width = _document.Width * fit * _zoom;
        PreviewImage.Height = _document.Height * fit * _zoom;
        double maxX = Math.Max(0, (PreviewImage.Width - Viewport.ActualWidth) / 2);
        double maxY = Math.Max(0, (PreviewImage.Height - Viewport.ActualHeight) / 2);
        _offset = new Vector(Math.Clamp(_offset.X, -maxX, maxX), Math.Clamp(_offset.Y, -maxY, maxY));
        System.Windows.Controls.Canvas.SetLeft(PreviewImage, (Viewport.ActualWidth - PreviewImage.Width) / 2 + _offset.X);
        System.Windows.Controls.Canvas.SetTop(PreviewImage, (Viewport.ActualHeight - PreviewImage.Height) / 2 + _offset.Y);
        ZoomLabel.Text = $"{_zoom:P0} от вписанного";
    }

    // Меняем зум вокруг выбранной точки
    private void SetZoom(double zoom, Vector anchor)
    {
        if (_document is null)
            return;

        double next = Math.Clamp(zoom, 0.25, 8);
        _offset = anchor + (_offset - anchor) * (next / _zoom);
        _zoom = next;
        UpdatePreviewLayout();
    }

    // Кнопка + приближает картинку
    private void ZoomIn(object sender, RoutedEventArgs e) => SetZoom(_zoom * 1.25, default);

    // Кнопка − отдаляет картинку
    private void ZoomOut(object sender, RoutedEventArgs e) => SetZoom(_zoom / 1.25, default);

    // Кнопка Вписать показывает фото целиком по центру
    private void FitImage(object sender, RoutedEventArgs e)
    {
        _zoom = 1;
        _offset = default;
        UpdatePreviewLayout();
    }

    // Колесо мыши меняет зум возле курсора
    private void ViewportMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_document is null)
            return;

        Point center = new(Viewport.ActualWidth / 2, Viewport.ActualHeight / 2);
        SetZoom(_zoom * Math.Pow(1.25, e.Delta / 120.0), e.GetPosition(Viewport) - center);
        e.Handled = true;
    }

    // Запоминаем стартовую точку перетаскивания увеличенного фото
    private void StartPan(object sender, MouseButtonEventArgs e)
    {
        if (_document is null || _zoom <= 1 || !Viewport.CaptureMouse())
            return;

        _panStart = e.GetPosition(Viewport);
        _initialOffset = _offset;
        Viewport.Cursor = Cursors.SizeAll;
        e.Handled = true;
    }

    // Двигаем фото вслед за мышью
    private void ContinuePan(object sender, MouseEventArgs e)
    {
        if (_panStart is not Point start)
            return;

        _offset = _initialOffset + (e.GetPosition(Viewport) - start);
        UpdatePreviewLayout();
    }

    // Отпустили кнопку мыши, значит перетаскивание закончено
    private void StopPan(object sender, MouseButtonEventArgs e) => Viewport.ReleaseMouseCapture();

    // Сбрасываем точку перетаскивания и возвращаем обычный курсор
    private void LostPanCapture(object sender, MouseEventArgs e)
    {
        _panStart = null;
        Viewport.Cursor = null;
    }

    // Горячие клавиши для открытия, сохранения и справки
    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F1)
            ShowHelp(sender, e);
        else if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control)
            OpenImage(sender, e);
        else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
            SaveSettings(sender, e);
        else
            return;

        e.Handled = true;
    }

    // Кнопка Справка (F1) показывает клавиши и пример запуска
    private void ShowHelp(object sender, RoutedEventArgs e) =>
        MessageBox.Show(this,
            "Ctrl+O - открыть фото\n" +
            "Ctrl+S - сохранить настройки рядом с фото\n" +
            "F1 - открыть справку\n\n" +
            "Фото можно перетащить из Проводника в окно.\n" +
            "Колесо мыши меняет масштаб.\n" +
            "Чтобы сдвинуть увеличенное фото, зажмите левую кнопку мыши и потяните.\n\n" +
            "Открыть фото при запуске\n" +
            "EffectsEditor.exe \"C:\\Фото\\image.jpg\"\n\n" +
            "Открыть справку при запуске\n" +
            "EffectsEditor.exe --help",
            "Справка", MessageBoxButton.OK, MessageBoxImage.Information);

    // Показываем предупреждение в отдельном окне
    private void ShowError(string message) =>
        MessageBox.Show(this, message, "Редактор эффектов", MessageBoxButton.OK, MessageBoxImage.Warning);

    // Отбираем ошибки файлов и форматов, которые покажем пользователю
    private static bool IsFileError(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
            or FormatException or InvalidOperationException or NotSupportedException or JsonException
            or System.Runtime.InteropServices.COMException;
}
