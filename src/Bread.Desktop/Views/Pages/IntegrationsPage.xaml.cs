using System.Windows.Controls;

namespace Bread.Desktop.Views.Pages;

/// <summary>
/// Integrations page: local named-pipe bridge status, client approvals, persisted grants and
/// diagnostics. All state and commands live in <see cref="ViewModels.IntegrationsViewModel"/>.
/// </summary>
public partial class IntegrationsPage : UserControl
{
    public IntegrationsPage()
    {
        InitializeComponent();
    }
}
