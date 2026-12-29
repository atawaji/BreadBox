namespace Bread.Desktop.Views.Pages.Components;

using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using Bread.Core.Input;
using Bread.Desktop.ViewModels;
using Bread.Desktop.Visualization;

/// <summary>
/// Visual mouse view: renders the bundled 3D mouse model with orbit/zoom/pan, tags each mesh
/// with the mouse controls it represents (honouring per-profile part overrides and hidden
/// controls), and forwards hover/click to the visual mapper view model.
/// </summary>
public partial class MouseVisualView : UserControl
{
    private const double DefaultYaw = 0.0;
    private const double DefaultPitch = 58.0;

    private readonly Dictionary<VisualModelPart, List<string>> _partControls = new();
    private readonly Dictionary<string, List<VisualModelPart>> _partsByControlId = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<VisualMouseState> _subscribedStates = new();

    private VisualMapperViewModel? _vm;
    private VisualModel? _model;
    private bool _modelLoadFailed;
    private VisualMouseState? _hoveredState;

    public MouseVisualView()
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
                RebuildPartMappings();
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
        _vm.MouseStates.CollectionChanged += OnMouseStatesChanged;
        LoadModelIfNeeded();
        RebuildPartMappings();
        SyncAllStates();
    }

    private void DetachViewModel()
    {
        if (_vm is null)
        {
            return;
        }

        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.MouseStates.CollectionChanged -= OnMouseStatesChanged;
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
                var directory = ModelPaths.GetModelDirectory(ModelPaths.Mouse);
                _model = VisualModel.Load(directory);
                ModelView.SetModel(_model, DefaultYaw, DefaultPitch);
                ModelView.SetMessage(null);
            }
            catch (Exception exception)
            {
                _modelLoadFailed = true;
                _model = null;
                ModelView.SetModel(null, DefaultYaw, DefaultPitch);
                ModelView.SetMessage("3D mouse model could not be loaded. " + exception.Message);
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
        if (e.PropertyName is nameof(VisualMapperViewModel.MouseLayoutRevision)
            or nameof(VisualMapperViewModel.MouseLayout))
        {
            ClearHover();
            RebuildPartMappings();
            SyncAllStates();
        }
        else if (e.PropertyName is nameof(VisualMapperViewModel.SelectedMouseControl)
            or nameof(VisualMapperViewModel.SelectedKey)
            or nameof(VisualMapperViewModel.SelectedControl))
        {
            SyncAllStates();
        }
    }

    private void OnMouseStatesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        EnsureHoverIsCurrent();
        SyncAllStates();
    }

    private void EnsureHoverIsCurrent()
    {
        if (_hoveredState is not null && (_vm is null || !_vm.MouseStates.Contains(_hoveredState)))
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
            state.PropertyChanged -= OnMouseStatePropertyChanged;
        }

        _subscribedStates.Clear();
    }

    /// <summary>
    /// Recomputes which mouse controls each mesh part represents. Default bindings come from
    /// <c>info.json</c>; per-profile part overrides can move a control onto another mesh, and
    /// hidden controls are stripped from every part. A bound part whose controls are all
    /// hidden is hidden as well; unbound shell parts stay visible.
    /// </summary>
    private void RebuildPartMappings()
    {
        _partControls.Clear();
        _partsByControlId.Clear();
        if (_model is null || _vm is null)
        {
            if (_model is not null)
            {
                foreach (var part in _model.Parts)
                {
                    part.Tag = null;
                    part.SetVisible(true);
                }
            }

            return;
        }

        var hidden = _vm.MouseLayout.HiddenControls;
        var effectiveParts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var definition in MouseControls.All)
        {
            effectiveParts[definition.Id] = _vm.GetEffectivePartFileName(definition);
        }

        var movementPart = effectiveParts.TryGetValue(MouseControls.MoveX, out var movePart) ? movePart : string.Empty;

        foreach (var part in _model.Parts)
        {
            var defaultIds = ModelBindingMapper.GetMouseControlIds(part.Info.InputBinding);
            var isBoundPart = defaultIds.Count > 0;
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in defaultIds)
            {
                ids.Add(id);
            }

            foreach (var definition in MouseControls.All)
            {
                if (!effectiveParts.TryGetValue(definition.Id, out var fileName)
                    || string.IsNullOrEmpty(fileName)
                    || !string.Equals(fileName, part.Info.FileName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                ids.Add(definition.Id);
                isBoundPart = true;
            }

            if (!string.IsNullOrEmpty(movementPart)
                && string.Equals(movementPart, part.Info.FileName, StringComparison.OrdinalIgnoreCase))
            {
                ids.Add(MouseControls.Movement);
                isBoundPart = true;
            }

            ids.RemoveWhere(hidden.Contains);

            var visible = !isBoundPart || ids.Count > 0;
            part.SetVisible(visible);
            if (ids.Count == 0)
            {
                part.Tag = null;
                continue;
            }

            var list = ids.ToList();
            part.Tag = list;
            _partControls[part] = list;
            foreach (var id in list)
            {
                if (!_partsByControlId.TryGetValue(id, out var parts))
                {
                    parts = new List<VisualModelPart>();
                    _partsByControlId[id] = parts;
                }

                parts.Add(part);
            }
        }
    }

    private void SyncAllStates()
    {
        if (_vm is null)
        {
            return;
        }

        foreach (var oldState in _subscribedStates.Where(state => !_vm.MouseStates.Contains(state)).ToList())
        {
            oldState.PropertyChanged -= OnMouseStatePropertyChanged;
            _subscribedStates.Remove(oldState);
        }

        foreach (var state in _vm.MouseStates)
        {
            if (_subscribedStates.Add(state))
            {
                state.PropertyChanged += OnMouseStatePropertyChanged;
            }
        }

        ApplyAllParts();
    }

    private void OnMouseStatePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is VisualMouseState state
            && _vm is not null
            && _partsByControlId.TryGetValue(state.ControlId, out var parts))
        {
            foreach (var part in parts)
            {
                if (_partControls.TryGetValue(part, out var ids))
                {
                    ApplyPartState(part, ids);
                }
            }
        }
    }

    private void ApplyAllParts()
    {
        foreach (var (part, ids) in _partControls)
        {
            ApplyPartState(part, ids);
        }
    }

    private void ApplyPartState(VisualModelPart part, IReadOnlyList<string> controlIds)
    {
        if (_vm is null)
        {
            return;
        }

        var bestRank = -1;
        var bestState = PartVisualState.Normal;
        var press = 0.0;
        foreach (var controlId in controlIds)
        {
            VisualMouseState? state = null;
            foreach (var candidate in _vm.MouseStates)
            {
                if (string.Equals(candidate.ControlId, controlId, StringComparison.OrdinalIgnoreCase))
                {
                    state = candidate;
                    break;
                }
            }

            if (state is null)
            {
                continue;
            }

            var rank = state.IsPressed ? 4 : state.IsSelected ? 3 : state.IsHovered ? 2 : state.IsMapped ? 1 : 0;
            var visual = rank switch
            {
                4 => PartVisualState.Pressed,
                3 => PartVisualState.Selected,
                2 => PartVisualState.Hover,
                1 => PartVisualState.Mapped,
                _ => PartVisualState.Normal,
            };

            if (rank > bestRank)
            {
                bestRank = rank;
                bestState = visual;
            }

            if (state.IsPressed)
            {
                press = Math.Max(press, state.IsPseudoMovement
                    ? Math.Clamp(state.AnalogValue, 0.0, 1.0)
                    : 1.0);
            }
        }

        part.SetState(bestState);
        part.SetPress(press);
    }

    private void OnHoverChanged(VisualModelPart? part)
    {
        VisualMouseState? newState = null;
        string? hoverText = null;
        var target = part?.ResolveTarget();
        if (target?.Tag is List<string> controlIds && _vm is not null)
        {
            foreach (var id in controlIds)
            {
                foreach (var candidate in _vm.MouseStates)
                {
                    if (string.Equals(candidate.ControlId, id, StringComparison.OrdinalIgnoreCase))
                    {
                        newState = candidate;
                        break;
                    }
                }

                if (newState is not null)
                {
                    break;
                }
            }

            hoverText = newState?.Label ?? controlIds.FirstOrDefault();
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

        var target = part?.ResolveTarget();
        if (target?.Tag is List<string> controlIds && controlIds.Count > 0)
        {
            _vm.SelectMouseControl(controlIds[0]);
        }
        else
        {
            _vm.ClearSelection();
        }
    }
}
