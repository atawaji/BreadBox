namespace Bread.Core.Input;

using Bread.Core.Domain;

/// <summary>
/// How a <see cref="MappingContext"/> becomes active. Contexts layer additional mappings on
/// top of the profile's base mappings; the highest-priority active context wins per source.
/// </summary>
public enum MappingContextActivationKind
{
    /// <summary>Active while every listed modifier key is held.</summary>
    ModifiersHeld,

    /// <summary>Active after the modifier chord is pressed once, until cancelled.</summary>
    Toggle,

    /// <summary>Active while the documented host application states are all present.</summary>
    ApplicationState,
}

/// <summary>Documented host states a context may depend on. No game state is inspected.</summary>
[Flags]
public enum MappingApplicationStates
{
    None = 0,
    EmulationRunning = 1 << 0,
    CaptureRunning = 1 << 1,
    GameProfileActive = 1 << 2,
}

/// <summary>
/// A named layer inside a <see cref="MappingProfile"/>. Its mappings override base mappings
/// with the same source while active; a disabled mapping in a context disables the inherited
/// mapping for that source.
/// </summary>
public sealed class MappingContext
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>Higher priority wins when more than one context defines the same source (0..100).</summary>
    public int Priority { get; set; }

    public bool Enabled { get; set; } = true;

    public MappingContextActivationKind Activation { get; set; } = MappingContextActivationKind.ModifiersHeld;

    /// <summary>Modifier keys that form the activation chord. For Toggle this is the tap chord.</summary>
    public List<InputKey> Modifiers { get; set; } = new();

    /// <summary>Required host states when <see cref="Activation"/> is <see cref="MappingContextActivationKind.ApplicationState"/>.</summary>
    public MappingApplicationStates RequiredStates { get; set; } = MappingApplicationStates.EmulationRunning;

    public List<InputMapping> Mappings { get; set; } = new();
}

/// <summary>Pure input to <see cref="MappingContextResolver"/>.</summary>
public sealed record MappingContextInput(
    IReadOnlySet<InputKey>? HeldKeys = null,
    IReadOnlySet<string>? ToggledContexts = null,
    MappingApplicationStates ApplicationStates = MappingApplicationStates.None,
    bool IsFocused = true);

/// <summary>The deterministic outcome of resolving a profile's contexts for one input state.</summary>
public sealed class MappingContextResolution
{
    public const string BaseContextId = "base";

    public MappingContextResolution(
        string activeContextId,
        string activeContextName,
        IReadOnlyList<string> activeContextIds,
        IReadOnlyList<InputMapping> effectiveMappings,
        IReadOnlyList<string> overriddenMappingIds,
        IReadOnlyList<string> diagnostics)
    {
        ActiveContextId = activeContextId;
        ActiveContextName = activeContextName;
        ActiveContextIds = activeContextIds;
        EffectiveMappings = effectiveMappings;
        OverriddenMappingIds = overriddenMappingIds;
        Diagnostics = diagnostics;
    }

    public static MappingContextResolution CreateBase(IReadOnlyList<InputMapping> baseMappings) =>
        new(BaseContextId, "Base", Array.Empty<string>(), baseMappings, Array.Empty<string>(), Array.Empty<string>());

    public string ActiveContextId { get; }

    public string ActiveContextName { get; }

    public bool IsBaseContext => ActiveContextIds.Count == 0;

    /// <summary>Active contexts ordered by priority descending, then declaration order.</summary>
    public IReadOnlyList<string> ActiveContextIds { get; }

    public IReadOnlyList<InputMapping> EffectiveMappings { get; }

    /// <summary>Base or lower-priority mapping ids replaced by an active context.</summary>
    public IReadOnlyList<string> OverriddenMappingIds { get; }

    public IReadOnlyList<string> Diagnostics { get; }
}

/// <summary>
/// Pure, deterministic context resolver. A context is active when enabled, the application is
/// focused, and its activation rule holds. Multiple active contexts stack: per physical source
/// the highest priority context wins (ties keep declaration order). The effective mapping set
/// contains at most one mapping per source, so contradictory states cannot be produced.
/// </summary>
public static class MappingContextResolver
{
    public static MappingContextResolution Resolve(MappingProfile profile, MappingContextInput input)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(input);

        var baseMappings = profile.Mappings;
        var diagnostics = new List<string>();
        if (!input.IsFocused)
        {
            return new MappingContextResolution(
                MappingContextResolution.BaseContextId,
                "Base",
                Array.Empty<string>(),
                baseMappings,
                Array.Empty<string>(),
                diagnostics);
        }

        var held = input.HeldKeys;
        var toggled = input.ToggledContexts;
        var active = new List<(MappingContext Context, int Index)>();
        for (var index = 0; index < profile.Contexts.Count; index++)
        {
            var context = profile.Contexts[index];
            if (!context.Enabled || string.IsNullOrWhiteSpace(context.Id))
            {
                continue;
            }

            var isActive = context.Activation switch
            {
                MappingContextActivationKind.ModifiersHeld => IsChordHeld(context, held),
                MappingContextActivationKind.Toggle => toggled is not null && toggled.Contains(context.Id),
                MappingContextActivationKind.ApplicationState => context.RequiredStates != MappingApplicationStates.None
                    && (input.ApplicationStates & context.RequiredStates) == context.RequiredStates,
                _ => false,
            };
            if (isActive)
            {
                active.Add((context, index));
            }
        }

        active.Sort((left, right) =>
        {
            var priority = right.Context.Priority.CompareTo(left.Context.Priority);
            return priority != 0 ? priority : left.Index.CompareTo(right.Index);
        });

        // Apply lowest priority first so higher priority layers overwrite earlier entries.
        var effective = new Dictionary<SourceKey, InputMapping>();
        var order = new List<SourceKey>();
        void Put(InputMapping mapping)
        {
            var key = SourceKey.From(mapping.SourceInputId);
            if (!effective.ContainsKey(key))
            {
                order.Add(key);
            }

            effective[key] = mapping;
        }

        var overridden = new List<string>();
        foreach (var mapping in baseMappings)
        {
            var key = SourceKey.From(mapping.SourceInputId);
            if (effective.TryGetValue(key, out var existing))
            {
                overridden.Add(existing.MappingId);
            }

            Put(mapping);
        }

        var layerStates = new Dictionary<SourceKey, (int Priority, int Index, string MappingId, string ContextId)>();
        for (var layer = active.Count - 1; layer >= 0; layer--)
        {
            var (context, index) = active[layer];
            foreach (var mapping in context.Mappings)
            {
                var key = SourceKey.From(mapping.SourceInputId);
                if (layerStates.TryGetValue(key, out var prior))
                {
                    if (prior.Priority == context.Priority)
                    {
                        diagnostics.Add(
                            $"Contexts '{prior.ContextId}' and '{context.Id}' both map {mapping.SourceInputId} at priority {context.Priority}; " +
                            $"'{prior.ContextId}' wins by declaration order.");
                    }

                    overridden.Add(prior.MappingId);
                }
                else if (effective.TryGetValue(key, out var baseMapping))
                {
                    overridden.Add(baseMapping.MappingId);
                }

                Put(mapping);
                layerStates[key] = (context.Priority, index, mapping.MappingId, context.Id);
            }
        }

        var effectiveMappings = order.Select(key => effective[key]).ToList();
        if (active.Count == 0)
        {
            return new MappingContextResolution(
                MappingContextResolution.BaseContextId,
                "Base",
                Array.Empty<string>(),
                effectiveMappings,
                overridden.Distinct(StringComparer.Ordinal).ToList(),
                diagnostics);
        }

        var primary = active[0].Context;
        return new MappingContextResolution(
            primary.Id,
            string.IsNullOrWhiteSpace(primary.Name) ? primary.Id : primary.Name,
            active.Select(item => item.Context.Id).ToList(),
            effectiveMappings,
            overridden.Distinct(StringComparer.Ordinal).ToList(),
            diagnostics);
    }

    public static bool IsChordHeld(MappingContext context, IReadOnlySet<InputKey>? heldKeys)
    {
        if (heldKeys is null || context.Modifiers.Count == 0)
        {
            return false;
        }

        foreach (var modifier in context.Modifiers)
        {
            if (!heldKeys.Contains(modifier))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Returns the effective mappings for a context, used for previews and tests.</summary>
    public static IReadOnlyList<InputMapping> ResolveEffectiveMappings(MappingProfile profile, MappingContextInput input) =>
        Resolve(profile, input).EffectiveMappings;

    private readonly record struct SourceKey(string DeviceId, InputKind Kind, int NativeCode, string SemanticId, int SubIndex)
    {
        public static SourceKey From(PhysicalInputId source) => new(
            (source.DeviceId ?? string.Empty).Trim().ToLowerInvariant(),
            source.InputKind,
            source.NativeCode,
            (source.SemanticId ?? string.Empty).Trim().ToLowerInvariant(),
            source.SubIndex);
    }
}

/// <summary>
/// Stateful, deterministic helper around <see cref="MappingContextResolver"/> that tracks
/// held modifier chords for toggle activation and clears toggles on cancellation, focus loss
/// or deactivation. Pure with respect to the outside world.
/// </summary>
public sealed class MappingContextController
{
    private readonly object _sync = new();
    private MappingProfile _profile;
    private readonly HashSet<InputKey> _previousHeld = new();
    private readonly HashSet<string> _previousCompleteChords = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _toggled = new(StringComparer.OrdinalIgnoreCase);

    public MappingContextController(MappingProfile profile)
    {
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
    }

    public MappingProfile Profile
    {
        get
        {
            lock (_sync)
            {
                return _profile;
            }
        }
    }

    public void SetProfile(MappingProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        lock (_sync)
        {
            _profile = profile;
            ResetStateLocked();
        }
    }

    /// <summary>
    /// Resolves the active context for the supplied held keys and application states. When
    /// focus is lost every toggle is cleared and the base context is returned.
    /// </summary>
    public MappingContextResolution Update(
        IReadOnlySet<InputKey>? heldKeys,
        MappingApplicationStates applicationStates,
        bool isFocused = true)
    {
        lock (_sync)
        {
            if (!isFocused)
            {
                ResetStateLocked();
                return ResolveBaseLocked();
            }

            var held = heldKeys ?? EmptyKeys;
            var complete = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var context in _profile.Contexts)
            {
                if (!context.Enabled
                    || context.Activation != MappingContextActivationKind.Toggle
                    || string.IsNullOrWhiteSpace(context.Id))
                {
                    continue;
                }

                if (!MappingContextResolver.IsChordHeld(context, held))
                {
                    continue;
                }

                complete.Add(context.Id);
                if (!_previousCompleteChords.Contains(context.Id))
                {
                    if (!_toggled.Add(context.Id))
                    {
                        _toggled.Remove(context.Id);
                    }
                }
            }

            _previousCompleteChords.Clear();
            _previousCompleteChords.UnionWith(complete);
            _previousHeld.Clear();
            _previousHeld.UnionWith(held);

            var input = new MappingContextInput(held, _toggled, applicationStates, IsFocused: true);
            return MappingContextResolver.Resolve(_profile, input);
        }
    }

    /// <summary>Explicit cancellation: clears toggles and returns the base context.</summary>
    public MappingContextResolution Cancel()
    {
        lock (_sync)
        {
            ResetStateLocked();
            return ResolveBaseLocked();
        }
    }

    /// <summary>Deactivation is equivalent to cancellation: the base context is restored.</summary>
    public MappingContextResolution Deactivate() => Cancel();

    public IReadOnlyCollection<string> ToggledContextIds
    {
        get
        {
            lock (_sync)
            {
                return _toggled.ToList();
            }
        }
    }

    private MappingContextResolution ResolveBaseLocked() =>
        MappingContextResolver.Resolve(_profile, new MappingContextInput(IsFocused: false));

    private void ResetStateLocked()
    {
        _previousHeld.Clear();
        _previousCompleteChords.Clear();
        _toggled.Clear();
    }

    private static readonly IReadOnlySet<InputKey> EmptyKeys = new HashSet<InputKey>();
}
