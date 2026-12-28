namespace Bread.Desktop.Views.Pages.Components;

using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Bread.Core.Domain;
using Bread.Core.Input;
using Bread.Desktop.ViewModels;
using Bread.Desktop.Visualization;

/// <summary>
/// Visual keyboard view: renders the real 3D keyboard model with orbit/zoom/pan and maps
/// part highlights and clicks onto the visual mapper view model.
/// </summary>
public partial class KeyboardVisualView : UserControl
{
    private const double DefaultYaw = 0.0;
    private const double DefaultPitch = 64.0;

    private readonly Dictionary<InputKey, VisualModelPart> _partsByKey = new();
    private readonly HashSet<VisualKeyState> _subscribedStates = new();

    private VisualMapperViewModel? _vm;
    private VisualModel? _model;
    private bool _modelLoadFailed;
    private VisualKeyState? _hoveredState;

    public KeyboardVisualView()
    {
        InitializeComponent();
        ModelView.PartClicked += OnPartClicked;
        ModelView.HoverChanged += OnHoverChanged;
        DataContextChanged += OnDataContextChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AttachViewModel(DataContext as VisualMapperViewModel);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        DetachViewModel();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsLoaded)
        {
            AttachViewModel(e.NewValue as VisualMapperViewModel);
        }
    }

    private void AttachViewModel(VisualMapperViewModel? vm)
    {
        if (ReferenceEquals(_vm, vm))
        {
            if (vm is not null)
            {
                SyncAllStates();
            }

            return;
        }

        DetachViewModel();
        _vm = vm;
        if (_vm is null)
        {
            return;
        }

        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.KeyStates.CollectionChanged += OnKeyStatesChanged;
        LoadModelIfNeeded();
        SyncAllStates();
    }

    private void DetachViewModel()
    {
        if (_vm is null)
        {
            return;
        }

        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.KeyStates.CollectionChanged -= OnKeyStatesChanged;
        ClearHover();
        UnsubscribeAllStates();
        _vm = null;
    }

    private void LoadModelIfNeeded()
    {
        if (_model is null && !_modelLoadFailed)
        {
            try
            {
                var directory = ModelPaths.GetModelDirectory(ModelPaths.Keyboard);
                _model = VisualModel.Load(directory);

                _partsByKey.Clear();
                foreach (var part in _model.Parts)
                {
                    if (ModelBindingMapper.TryParseKeyboardKey(part.Info.InputBinding, out var key))
                    {
                        part.Tag = key;
                        _partsByKey[key] = part;
                    }
                }

                ModelView.SetModel(_model, DefaultYaw, DefaultPitch);
                ModelView.SetMessage(null);
            }
            catch (Exception exception)
            {
                _modelLoadFailed = true;
                ModelView.SetModel(null, DefaultYaw, DefaultPitch);
                ModelView.SetMessage("3D keyboard model could not be loaded. " + exception.Message);
            }

            return;
        }

        if (_model is not null && !ReferenceEquals(ModelView.Model, _model))
        {
            ModelView.SetModel(_model, DefaultYaw, DefaultPitch);
            ModelView.SetMessage(null);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(VisualMapperViewModel.SelectedKey)
            or nameof(VisualMapperViewModel.SelectedControl)
            or nameof(VisualMapperViewModel.SelectedKeyboardLayout))
        {
            SyncAllStates();
        }
    }

    private void OnKeyStatesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        EnsureHoverIsCurrent();
        SyncAllStates();
    }

    private void EnsureHoverIsCurrent()
    {
        if (_hoveredState is not null && (_vm is null || !_vm.KeyStates.Contains(_hoveredState)))
        {
            ClearHover();
        }
    }

    private void ClearHover()
    {
        if (_hoveredState is not null)
        {
            _hoveredState.IsHovered = false;
            _hoveredState = null;
        }

        ModelView.SetHoverText(null);
    }

    private void UnsubscribeAllStates()
    {
        foreach (var state in _subscribedStates)
        {
            state.PropertyChanged -= OnKeyStatePropertyChanged;
        }

        _subscribedStates.Clear();
    }

    private void SyncAllStates()
    {
        if (_vm is null)
        {
            return;
        }

        foreach (var oldState in _subscribedStates.Where(state => !_vm.KeyStates.Contains(state)).ToList())
        {
            oldState.PropertyChanged -= OnKeyStatePropertyChanged;
            _subscribedStates.Remove(oldState);
        }

        foreach (var state in _vm.KeyStates)
        {
            if (_subscribedStates.Add(state))
            {
                state.PropertyChanged += OnKeyStatePropertyChanged;
            }

            ApplyKeyState(state);
        }
    }

    private void OnKeyStatePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is VisualKeyState state)
        {
            ApplyKeyState(state);
        }
    }

    private void ApplyKeyState(VisualKeyState state)
    {
        if (!_partsByKey.TryGetValue(state.InputKey, out var part))
        {
            return;
        }

        var visualState = state.IsPressed ? PartVisualState.Pressed
            : state.IsSelected ? PartVisualState.Selected
            : state.IsHovered ? PartVisualState.Hover
            : state.IsMapped ? PartVisualState.Mapped
            : PartVisualState.Normal;

        part.SetState(visualState);
        part.SetPress(state.IsPressed ? 1.0 : 0.0);
    }

    private void OnHoverChanged(VisualModelPart? part)
    {
        VisualKeyState? newState = null;
        string? hoverText = null;

        if (part?.Tag is InputKey key && _vm is not null)
        {
            newState = _vm.KeyStates.FirstOrDefault(state => state.InputKey == key);
            hoverText = newState?.Label ?? key.ToString();
        }

        if (ReferenceEquals(newState, _hoveredState))
        {
            ModelView.SetHoverText(hoverText);
            return;
        }

        if (_hoveredState is not null)
        {
            _hoveredState.IsHovered = false;
        }

        _hoveredState = newState;
        if (_hoveredState is not null)
        {
            _hoveredState.IsHovered = true;
        }

        ModelView.SetHoverText(hoverText);
    }

    private void OnPartClicked(VisualModelPart? part)
    {
        if (_vm is null)
        {
            return;
        }

        if (part?.Tag is InputKey key)
        {
            _vm.SelectKey(key);
        }
        else
        {
            _vm.ClearSelection();
        }
    }
}
