using Avalonia.Controls;
using Avalonia.Interactivity;
using Bread.Desktop.ViewModels;

namespace Bread.Desktop.Views.Pages;

/// <summary>
/// Preset library and editor page, including single-key button bindings and read-only mappings.
/// </summary>
public partial class PresetsPage : UserControl
{
    public PresetsPage()
    {
        InitializeComponent();
        Unloaded += OnUnloaded;
    }

    /// <summary>
    /// Leaving the page disarms a pending key capture so the next physical key press elsewhere in
    /// Windows does not silently change the binding editor's key.
    /// </summary>
    private void OnUnloaded(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel)
        {
            viewModel.Presets.CancelKeyCapture();
        }
    }
}
