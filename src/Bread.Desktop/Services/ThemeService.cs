namespace Bread.Desktop.Services;

using Avalonia;
using Avalonia.Styling;

/// <summary>Applies the persisted <c>System</c>, <c>Light</c> or <c>Dark</c> theme variant.</summary>
public static class ThemeService
{
    public static readonly IReadOnlyList<string> Options = new[] { "System", "Light", "Dark" };

    public static void Apply(string? theme)
    {
        var resolved = (theme ?? "System").Trim().ToUpperInvariant();
        var variant = resolved switch
        {
            "DARK" => ThemeVariant.Dark,
            "LIGHT" => ThemeVariant.Light,
            _ => ThemeVariant.Default,
        };

        if (Application.Current is not null)
        {
            Application.Current.RequestedThemeVariant = variant;
        }
    }
}
