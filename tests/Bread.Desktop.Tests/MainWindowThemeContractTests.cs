namespace Bread.Desktop.Tests;

using System.Xml.Linq;

/// <summary>
/// Locks the shell-level theme contract: the Avalonia window and its root grid paint the
/// app background themselves so the chosen theme is not overridden by a platform surface.
/// </summary>
public sealed class MainWindowThemeContractTests
{
    private static readonly XNamespace Avalonia = "https://github.com/avaloniaui";
    private static readonly XNamespace ShadUi = "clr-namespace:ShadUI;assembly=ShadUI";

    [Fact]
    public void ShellWindow_AndRootGrid_PaintApplicationBackground()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "UiSnapshot", "MainWindow.axaml");
        Assert.True(File.Exists(path), $"MainWindow snapshot not found at '{path}'.");

        var document = XDocument.Load(path);
        var window = document.Root!;
        Assert.Equal(ShadUi + "Window", window.Name);
        Assert.Equal("{DynamicResource ApplicationBackgroundBrush}", (string?)window.Attribute("Background"));

        var grid = window.Elements(Avalonia + "Grid").Single();
        Assert.Equal("{DynamicResource ApplicationBackgroundBrush}", (string?)grid.Attribute("Background"));
    }
}
