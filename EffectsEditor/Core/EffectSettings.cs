using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace EffectsEditor.Core;

public enum EffectKind
{
    Brightness,
    Contrast,
    Saturation,
    Grayscale,
    Invert,
    Sepia,
    Blur,
    Sharpen
}

public sealed class EffectSettings : INotifyPropertyChanged
{
    private int _strength;

    public EffectKind Kind { get; init; }

    public int Strength
    {
        get => _strength;
        set
        {
            int strength = Math.Clamp(value, 0, 100);
            if (_strength == strength)
                return;

            _strength = strength;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    // Сообщаем окну, что настройка эффекта поменялась
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
