using System.Windows;

namespace EffectsEditor.Desktop;

public partial class App : Application
{
    internal static string[] LaunchArguments { get; private set; } = [];

    // Запоминаем аргументы командной строки для окна редактора
    protected override void OnStartup(StartupEventArgs e)
    {
        LaunchArguments = e.Args;
        base.OnStartup(e);
    }
}
