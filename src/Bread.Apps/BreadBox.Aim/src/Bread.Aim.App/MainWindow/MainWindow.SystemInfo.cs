using Bread.Aim.Class;

namespace Bread.Aim;

public partial class MainWindow
{
    internal static string? GetProcessorName()
    {
        return GetSpecs.GetSpecification("Win32_Processor", "Name");
    }

    internal static string? GetVideoControllerName()
    {
        return GetSpecs.GetSpecification("Win32_VideoController", "Name");
    }

    internal static string? GetFormattedMemorySize()
    {
        var raw = GetSpecs.GetSpecification("CIM_OperatingSystem", "TotalVisibleMemorySize");
        if (!long.TryParse(raw, out var totalMemorySize)) return "?";
        return Math.Round(totalMemorySize / (1024.0 * 1024.0), 0).ToString();
    }
}
