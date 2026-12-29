namespace Bread.Desktop.ViewModels;

using System.Collections.ObjectModel;
using Bread.Core.Common;
using Bread.Core.Domain;
using Bread.Core.Input;
using Bread.Desktop.Commands;

/// <summary>Selectable activation mode for a mapping context combo box.</summary>
public sealed record ContextActivationOption(string Label, MappingContextActivationKind Kind);

/// <summary>Selectable controller target used when adding a mapping inside a context.</summary>
public sealed record ContextTargetOption(string Label, TargetAction Action);

/// <summary>
/// One context mapping row in the editor: shows source and target, allows toggling the
/// mapping (a disabled mapping blocks the inherited mapping for the same source) and removal.
/// </summary>
public sealed class MappingContextMappingRowViewModel : ObservableObject
{
    private readonly VisualMapperViewModel _owner;
    private readonly MappingContext _context;

    public MappingContextMappingRowViewModel(VisualMapperViewModel owner, MappingContext context, InputMapping mapping)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _context = context ?? throw new ArgumentNullException(nameof(context));
        Mapping = mapping ?? throw new ArgumentNullException(nameof(mapping));
        RemoveCommand = new RelayCommand(() => _owner.RemoveContextMapping(_context, Mapping));
    }

    public InputMapping Mapping { get; }

    public string SourceLabel => _owner.SourceLabelForMapping(Mapping);

    public string TargetLabel => _owner.TargetLabelForMapping(Mapping);

    public string StatusBadge => Mapping.Enabled ? "Override" : "Disabled (blocks inherited)";

    public bool Enabled
    {
        get => Mapping.Enabled;
        set
        {
            if (Mapping.Enabled == value)
            {
                return;
            }

            Mapping.Enabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(StatusBadge));
            _owner.NotifyContextEdited();
        }
    }

    public RelayCommand RemoveCommand { get; }
}

/// <summary>
/// Editable row for one <see cref="MappingContext"/> inside the active mapping profile.
/// Every field writes straight through to the model so the context can be resolved live and
/// persisted by the normal profile save path.
/// </summary>
public sealed class MappingContextRowViewModel : ObservableObject
{
    private readonly VisualMapperViewModel _owner;
    private string _modifiersText;
    private string? _modifiersError;

    public MappingContextRowViewModel(VisualMapperViewModel owner, MappingContext context)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        Context = context ?? throw new ArgumentNullException(nameof(context));
        _modifiersText = string.Join(", ", context.Modifiers);
        RefreshMappings();
    }

    public MappingContext Context { get; }

    public ObservableCollection<MappingContextMappingRowViewModel> Mappings { get; } = new();

    public string Id => Context.Id;

    public string DisplayName => string.IsNullOrWhiteSpace(Context.Name) ? Context.Id : Context.Name;

    public string Name
    {
        get => Context.Name;
        set
        {
            var text = value ?? string.Empty;
            if (string.Equals(Context.Name, text, StringComparison.Ordinal))
            {
                return;
            }

            Context.Name = text;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DisplayName));
            OnPropertyChanged(nameof(Summary));
            _owner.NotifyContextEdited();
        }
    }

    public int Priority
    {
        get => Context.Priority;
        set
        {
            var clamped = Math.Clamp(value, 0, 100);
            if (Context.Priority == clamped)
            {
                return;
            }

            Context.Priority = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Summary));
            _owner.NotifyContextEdited();
        }
    }

    public bool Enabled
    {
        get => Context.Enabled;
        set
        {
            if (Context.Enabled == value)
            {
                return;
            }

            Context.Enabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Summary));
            _owner.NotifyContextEdited();
        }
    }

    public int ActivationIndex
    {
        get => (int)Context.Activation;
        set
        {
            var kind = (MappingContextActivationKind)Math.Clamp(value, 0, 2);
            if (Context.Activation == kind)
            {
                return;
            }

            Context.Activation = kind;
            OnPropertyChanged();
            OnPropertyChanged(nameof(UsesModifiers));
            OnPropertyChanged(nameof(UsesApplicationStates));
            OnPropertyChanged(nameof(Summary));
            _owner.NotifyContextEdited();
        }
    }

    public bool UsesModifiers => Context.Activation != MappingContextActivationKind.ApplicationState;

    public bool UsesApplicationStates => Context.Activation == MappingContextActivationKind.ApplicationState;

    public string ModifiersText
    {
        get => _modifiersText;
        set
        {
            var text = value ?? string.Empty;
            if (!SetProperty(ref _modifiersText, text))
            {
                return;
            }

            if (TryParseModifiers(text, out var parsed, out var error))
            {
                _modifiersError = null;
                var changed = !parsed.SequenceEqual(Context.Modifiers);
                Context.Modifiers = parsed;
                if (changed)
                {
                    _owner.NotifyContextEdited();
                }
            }
            else
            {
                _modifiersError = error;
            }

            OnPropertyChanged(nameof(ModifiersError));
            OnPropertyChanged(nameof(HasModifiersError));
            OnPropertyChanged(nameof(Summary));
        }
    }

    public string? ModifiersError => _modifiersError;

    public bool HasModifiersError => !string.IsNullOrEmpty(_modifiersError);

    public bool RequireEmulationRunning
    {
        get => Context.RequiredStates.HasFlag(MappingApplicationStates.EmulationRunning);
        set => SetStateFlag(MappingApplicationStates.EmulationRunning, value);
    }

    public bool RequireCaptureRunning
    {
        get => Context.RequiredStates.HasFlag(MappingApplicationStates.CaptureRunning);
        set => SetStateFlag(MappingApplicationStates.CaptureRunning, value);
    }

    public bool RequireGameProfileActive
    {
        get => Context.RequiredStates.HasFlag(MappingApplicationStates.GameProfileActive);
        set => SetStateFlag(MappingApplicationStates.GameProfileActive, value);
    }

    public string RequiredStatesLabel => Context.RequiredStates switch
    {
        MappingApplicationStates.None => "No states required",
        _ => string.Join(" + ", new[]
        {
            Context.RequiredStates.HasFlag(MappingApplicationStates.EmulationRunning) ? "Emulation running" : null,
            Context.RequiredStates.HasFlag(MappingApplicationStates.CaptureRunning) ? "Capture running" : null,
            Context.RequiredStates.HasFlag(MappingApplicationStates.GameProfileActive) ? "Game profile active" : null,
        }.Where(part => part is not null)),
    };

    public string ActivationLabel => Context.Activation switch
    {
        MappingContextActivationKind.ModifiersHeld => "Hold modifiers",
        MappingContextActivationKind.Toggle => "Toggle on chord",
        _ => "Application state",
    };

    public string Summary
    {
        get
        {
            var activation = Context.Activation == MappingContextActivationKind.ApplicationState
                ? $"when {RequiredStatesLabel.ToLowerInvariant()}"
                : $"on {(_modifiersText.Length == 0 ? "(no keys)" : _modifiersText)}";
            var state = Context.Enabled ? string.Empty : " · disabled";
            return $"{ActivationLabel} {activation} · priority {Context.Priority}{state}";
        }
    }

    public void RefreshMappings()
    {
        Mappings.Clear();
        foreach (var mapping in Context.Mappings)
        {
            Mappings.Add(new MappingContextMappingRowViewModel(_owner, Context, mapping));
        }
    }

    /// <summary>
    /// Parses comma/semicolon/plus/space separated key names (<c>LeftShift, LeftControl</c>).
    /// Unknown names fail the whole parse so the context keeps its previous valid modifiers
    /// and the row reports the offending token.
    /// </summary>
    public static bool TryParseModifiers(string text, out List<InputKey> keys, out string? error)
    {
        keys = new List<InputKey>();
        error = null;
        var tokens = (text ?? string.Empty).Split(
            new[] { ',', ';', '+', ' ' },
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var token in tokens)
        {
            if (!Enum.TryParse<InputKey>(token, ignoreCase: true, out var key)
                || key == InputKey.None
                || !Enum.IsDefined(key))
            {
                error = $"Unknown key '{token}'.";
                keys.Clear();
                return false;
            }

            if (!keys.Contains(key))
            {
                keys.Add(key);
            }
        }

        return true;
    }

    private void SetStateFlag(MappingApplicationStates flag, bool value)
    {
        var current = Context.RequiredStates;
        var updated = value ? current | flag : current & ~flag;
        if (updated == current)
        {
            return;
        }

        Context.RequiredStates = updated;
        OnPropertyChanged(nameof(RequireEmulationRunning));
        OnPropertyChanged(nameof(RequireCaptureRunning));
        OnPropertyChanged(nameof(RequireGameProfileActive));
        OnPropertyChanged(nameof(RequiredStatesLabel));
        OnPropertyChanged(nameof(Summary));
        _owner.NotifyContextEdited();
    }
}
