namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using System.ComponentModel;
using Bread.Core.Input;

/// <summary>
/// Contract between the shared 3D controller renderer and any view model that supplies a
/// controller layout, live highlight states and click-to-select behavior. Implemented by the
/// visual mapper and the controller testing studio.
/// </summary>
public interface IControllerVisualSource : INotifyPropertyChanged
{
    ControllerLayoutDefinition? SelectedControllerLayout { get; }

    ObservableCollection<VisualControlState> ControlStates { get; }

    void SelectControl(string controlId);

    void ClearSelection();
}
