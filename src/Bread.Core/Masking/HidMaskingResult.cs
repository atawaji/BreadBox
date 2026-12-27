namespace Bread.Core.Masking;

/// <summary>
/// Outcome of applying HID masking rules through a proxy such as hidshim.
/// </summary>
/// <param name="Applied">Whether the proxy accepted the rules.</param>
/// <param name="ConfigPath">Path of the generated proxy configuration, when one was written.</param>
/// <param name="TargetProcessIds">Processes matched by the rules at apply time.</param>
/// <param name="Message">Human readable detail from the proxy or service.</param>
public sealed record HidMaskingResult(
    bool Applied,
    string? ConfigPath,
    IReadOnlyList<int> TargetProcessIds,
    string? Message);
