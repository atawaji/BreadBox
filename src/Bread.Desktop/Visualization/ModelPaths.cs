namespace Bread.Desktop.Visualization;

using System.IO;

/// <summary>
/// Locates the bundled 3D model folders (OBJ meshes plus <c>info.json</c>).
/// </summary>
public static class ModelPaths
{
    public const string Keyboard = "Keyboard";
    public const string Mouse = "Mouse";
    public const string XboxOne = "XboxOne";
    public const string DualSense = "DualSense";

    private const string ModelsFolderName = "Assets";

    public static string GetModelDirectory(string modelName)
    {
        var candidates = new List<string>();

        // Standard location next to the executable (copied as content on build/publish).
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "Assets", "Models", modelName));

        // When tests or tooling run from a nested bin folder, walk up towards the repository
        // and look for the project's Assets/Models folder.
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        for (var depth = 0; depth < 8 && current is not null; depth++, current = current.Parent)
        {
            candidates.Add(Path.Combine(current.FullName, "Assets", "Models", modelName));
            candidates.Add(Path.Combine(current.FullName, "src", "Bread.Desktop", "Assets", "Models", modelName));
        }

        foreach (var candidate in candidates)
        {
            if (File.Exists(Path.Combine(candidate, "info.json")))
            {
                return candidate;
            }
        }

        return Path.Combine(AppContext.BaseDirectory, ModelsFolderName, "Models", modelName);
    }
}
