namespace Bread.Desktop.Controls;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

public enum InfoBarSeverity
{
    Informational,
    Success,
    Warning,
    Error,
}

/// <summary>
/// Small Avalonia equivalent of WPF-UI's InfoBar: an inline severity-styled notice with a
/// title and message. Severity colours are supplied by the app theme via classes.
/// </summary>
public sealed class InfoBar : Border
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<InfoBar, string?>(nameof(Title));

    public static readonly StyledProperty<string?> MessageProperty =
        AvaloniaProperty.Register<InfoBar, string?>(nameof(Message));

    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<InfoBar, bool>(nameof(IsOpen), true);

    public static readonly StyledProperty<bool> IsClosableProperty =
        AvaloniaProperty.Register<InfoBar, bool>(nameof(IsClosable), true);

    public static readonly StyledProperty<InfoBarSeverity> SeverityProperty =
        AvaloniaProperty.Register<InfoBar, InfoBarSeverity>(nameof(Severity));

    private readonly SymbolIcon _icon;
    private readonly TextBlock _title;
    private readonly TextBlock _message;

    static InfoBar()
    {
        TitleProperty.Changed.AddClassHandler<InfoBar>((bar, _) => bar.UpdateText());
        MessageProperty.Changed.AddClassHandler<InfoBar>((bar, _) => bar.UpdateText());
        IsOpenProperty.Changed.AddClassHandler<InfoBar>((bar, _) => bar.UpdateVisibility());
        SeverityProperty.Changed.AddClassHandler<InfoBar>((bar, _) => bar.UpdateSeverity());
    }

    public InfoBar()
    {
        Classes.Add("InfoBar");
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(8);
        Padding = new Thickness(12, 10);

        _icon = new SymbolIcon
        {
            Symbol = "Info24",
            FontSize = 16,
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        _title = new TextBlock
        {
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
        };
        _message = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.82,
            Margin = new Thickness(0, 2, 0, 0),
        };

        var text = new StackPanel();
        text.Children.Add(_title);
        text.Children.Add(_message);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
        };
        Grid.SetColumn(_icon, 0);
        Grid.SetColumn(text, 1);
        grid.Children.Add(_icon);
        grid.Children.Add(text);
        Child = grid;

        UpdateText();
        UpdateSeverity();
        UpdateVisibility();
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string? Message
    {
        get => GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }

    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public bool IsClosable
    {
        get => GetValue(IsClosableProperty);
        set => SetValue(IsClosableProperty, value);
    }

    public InfoBarSeverity Severity
    {
        get => GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    private void UpdateText()
    {
        _title.Text = Title ?? string.Empty;
        _title.IsVisible = !string.IsNullOrEmpty(Title);
        _message.Text = Message ?? string.Empty;
        _message.IsVisible = !string.IsNullOrEmpty(Message);
    }

    private void UpdateVisibility() => IsVisible = IsOpen;

    private void UpdateSeverity()
    {
        Classes.Remove("severity-informational");
        Classes.Remove("severity-success");
        Classes.Remove("severity-warning");
        Classes.Remove("severity-error");
        Classes.Add(Severity switch
        {
            InfoBarSeverity.Success => "severity-success",
            InfoBarSeverity.Warning => "severity-warning",
            InfoBarSeverity.Error => "severity-error",
            _ => "severity-informational",
        });
    }
}
