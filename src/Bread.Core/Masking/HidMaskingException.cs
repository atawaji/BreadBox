namespace Bread.Core.Masking;

/// <summary>
/// Thrown when per-process HID masking cannot be applied because the hidshim-style
/// proxy is missing or failed.
/// </summary>
public class HidMaskingException : Exception
{
    public HidMaskingException(string message)
        : base(message)
    {
    }

    public HidMaskingException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Thrown when no hidshim-style proxy executable could be located.
/// </summary>
public sealed class HidMaskingUnavailableException : HidMaskingException
{
    public HidMaskingUnavailableException(string message)
        : base(message)
    {
    }

    public HidMaskingUnavailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
