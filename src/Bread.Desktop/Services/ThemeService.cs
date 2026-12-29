namespace Bread.Desktop.Services;

using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

/// <summary>Applies the persisted <c>System</c>, <c>Light</c> or <c>Dark</c> theme to WPF-UI.</summary>
public static class ThemeService
{
    public static readonly IReadOnlyList<string> Options = new[] { "System", "Light", "Dark" };

    public static void Apply(string? theme)
    {
        var resolved = (theme ?? "System").Trim();
        var applicationTheme = resolved.ToUpperInvariant() switch
        {
            "DARK" => ApplicationTheme.Dark,
            "LIGHT" => ApplicationTheme.Light,
            _ => ResolveSystemTheme(),
        };

        ApplicationThemeManager.Apply(applicationTheme, WindowBackdropType.Mica, true);
    }

    private static ApplicationTheme ResolveSystemTheme()
    {
        var system = ApplicationThemeManager.GetSystemTheme();
        return system switch
        {
            SystemTheme.Light => ApplicationTheme.Light,
            SystemTheme.Dark or SystemTheme.Custom or SystemTheme.Glow
                or SystemTheme.CapturedMotion or SystemTheme.Sunrise or SystemTheme.Flow => ApplicationTheme.Dark,
            SystemTheme.HCWhite or SystemTheme.HCBlack or SystemTheme.HC1 or SystemTheme.HC2 => ApplicationTheme.HighContrast,
            _ => ApplicationTheme.Light,
        };
    }
}
