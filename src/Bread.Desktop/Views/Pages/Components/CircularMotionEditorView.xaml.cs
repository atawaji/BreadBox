using System.Windows.Controls;

namespace Bread.Desktop.Views.Pages.Components;

/// <summary>
/// Shared editor for one preset's per-stick circular motion and full-rotation bindings.
/// Used by both the Presets tab and the Visual Mapper tab so both edit the same saved preset.
/// </summary>
public partial class CircularMotionEditorView : UserControl
{
    public CircularMotionEditorView()
    {
        InitializeComponent();
    }
}
