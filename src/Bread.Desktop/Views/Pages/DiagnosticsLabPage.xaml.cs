using System.Windows.Controls;

namespace Bread.Desktop.Views.Pages;

/// <summary>
/// Diagnostics Laboratory page: renders the bounded, redacted snapshot produced by
/// <c>DiagnosticsLabService</c> and drives live monitoring, recording, graphs, history
/// and redacted bundle export.
/// </summary>
public partial class DiagnosticsLabPage : UserControl
{
    public DiagnosticsLabPage()
    {
        InitializeComponent();
    }
}
