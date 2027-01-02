namespace Bread.Desktop.Services;

using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

/// <summary>Loads bundled image assets using Avalonia's resource URI scheme.</summary>
public static class UiAssets
{
    public static WindowIcon? LoadWindowIcon(string assetPath)
    {
        try
        {
            var uri = new Uri($"avares://Bread{assetPath}");
            using var stream = AssetLoader.Open(uri);
            return new WindowIcon(stream);
        }
        catch
        {
            return null;
        }
    }
}
