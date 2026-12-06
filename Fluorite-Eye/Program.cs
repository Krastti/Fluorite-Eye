using Avalonia;
using System;

namespace Fluorite_Eye;

sealed class Program
{
    // Код, которому нужен готовый интерфейс Avalonia или SynchronizationContext, запускается после инициализации приложения.
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

    // Эту конфигурацию Avalonia использует и визуальный редактор.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}