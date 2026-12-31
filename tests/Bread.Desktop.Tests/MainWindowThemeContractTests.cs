namespace Bread.Desktop.Tests;

using System.Xml.Linq;

/// <summary>
/// Locks the shell-level theme fix: FluentWindow's Mica surface follows the Windows system theme,
/// not the app theme, so the root grid must paint the app background itself.
/// </summary>
public sealed class MainWindowThemeContractTests
{
    private static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    [Fact]
    public void RootGrid_PaintsApplicationBackground_SoMicaDoesNotOverrideTheChosenTheme()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "UiSnapshot", "MainWindow.xaml");
        Assert.True(File.Exists(path), $"MainWindow snapshot not found at '{path}'.");

        var document = XDocument.Load(path);
        var grid = document.Root!.Elements(Wpf + "Grid").Single();

        Assert.Equal("{DynamicResource ApplicationBackgroundBrush}", (string?)grid.Attribute("Background"));
    }
}
