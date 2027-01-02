namespace Bread.Desktop;

using Avalonia;

/// <summary>
/// Avalonia process entry point. Keeps the explicit startup so the app can be launched
/// through the normal Windows executable without generated WPF plumbing.
/// </summary>
public static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
