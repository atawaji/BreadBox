using System.Windows.Controls;

namespace Bread.Desktop.Views.Pages;

/// <summary>
/// Dedicated persisted settings page: General, Performance, Input, Game profiles,
/// Diagnostics and Global hotkeys. All state and commands live on the shell view model.
/// </summary>
public partial class SettingsPage : UserControl
{
    public SettingsPage()
    {
        InitializeComponent();
    }
}
