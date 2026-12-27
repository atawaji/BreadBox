namespace Bread.Desktop.ViewModels;

/// <summary>
/// Reports a status-bar message with an optional error flag. The default lets callers
/// report informational messages with a single argument.
/// </summary>
/// <param name="message">Text shown in the status strip.</param>
/// <param name="isError">Whether the message should be presented as an error.</param>
public delegate void StatusReporter(string message, bool isError = false);
