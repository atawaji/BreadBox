namespace Bread.Desktop.Controls;

using Avalonia.Markup.Xaml;

/// <summary>
/// Creates a <see cref="SymbolIcon"/> for use as an attached property value such as the
/// ShadUI button icon without wrapping every button in a full property element.
/// </summary>
public sealed class SymbolIconExtension : MarkupExtension
{
    public SymbolIconExtension()
    {
    }

    public SymbolIconExtension(string symbol)
    {
        Symbol = symbol;
    }

    public string Symbol { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        return new SymbolIcon
        {
            Symbol = Symbol,
            FontSize = 16,
            Margin = new Avalonia.Thickness(0, 0, 6, 0),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };
    }
}
