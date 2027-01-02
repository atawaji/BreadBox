using Avalonia;
using Avalonia.Headless;
using Avalonia.Themes.Simple;

[assembly: AvaloniaTestApplication(typeof(Bread.Desktop.Tests.TestAppBuilder))]

namespace Bread.Desktop.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<TestApp>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions());
}

/// <summary>
/// Minimal Avalonia application for layout/input tests: enough theme for stock controls
/// (ScrollViewer, ComboBox) to apply their templates without starting the real app host.
/// </summary>
public sealed class TestApp : Avalonia.Application
{
    public override void Initialize()
    {
        Styles.Add(new SimpleTheme());
    }
}
