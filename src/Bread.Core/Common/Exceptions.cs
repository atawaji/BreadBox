namespace Bread.Core.Common;

/// <summary>
/// Base class for all domain exceptions thrown by Keyboard Splitter.
/// </summary>
public class BreadException : Exception
{
    public BreadException()
    {
    }

    public BreadException(string message)
        : base(message)
    {
    }

    public BreadException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
