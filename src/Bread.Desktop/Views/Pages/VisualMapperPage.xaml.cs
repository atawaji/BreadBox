namespace Bread.Desktop.Views.Pages;

using System.Windows;
using System.Windows.Controls;
using Bread.Desktop.ViewModels;

/// <summary>
/// Visual keyboard/mouse mapper page. Displays a graphical keyboard with live
/// pressed-key highlighting and click-to-assign configuration.
/// </summary>
/// <remarks>
/// Parameterless constructor so the NavigationView can auto-create it. The DataContext
/// is set to <see cref="MainViewModel.VisualMapper"/> from the window's data context.
/// </remarks>
public partial class VisualMapperPage : UserControl
{
    public VisualMapperPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            DataContext = vm.VisualMapper;
        }
    }
}
