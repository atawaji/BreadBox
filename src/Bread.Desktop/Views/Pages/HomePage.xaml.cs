namespace Bread.Desktop.Views.Pages;

using System.Windows.Controls;

/// <summary>
/// Simple-mode landing page. Binds directly to the shell <see cref="ViewModels.MainViewModel"/>
/// so start/stop emulation, capture, driver installation and navigation all act on the live host.
/// </summary>
public partial class HomePage : UserControl
{
    public HomePage()
    {
        InitializeComponent();
    }
}
