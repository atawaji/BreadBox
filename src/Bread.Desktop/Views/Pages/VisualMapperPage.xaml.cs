namespace Bread.Desktop.Views.Pages;

using System;
using System.Windows;
using System.Windows.Controls;

/// <summary>
/// Visual keyboard/mouse mapper page. Displays a keyboard and controller side by side,
/// connects live physical input to visual highlighting, and implements the click-to-map
/// workflow in both directions.
/// </summary>
public partial class VisualMapperPage : UserControl
{
    public VisualMapperPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is ViewModels.MainViewModel vm)
        {
            DataContext = vm.VisualMapper;
        }
    }
}
