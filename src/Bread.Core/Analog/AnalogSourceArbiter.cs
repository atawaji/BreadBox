namespace Bread.Core.Analog;

/// <summary>Logical producers of analogue stick motion.</summary>
public enum AnalogSourceKind
{
    /// <summary>Scripted motion: target positions, angular transitions and trajectories.</summary>
    Trajectory = 0,

    /// <summary>Directional keyboard/mapped digital inputs.</summary>
    Keyboard = 1,

    /// <summary>Direct mouse-to-stick processing.</summary>
    Mouse = 2,

    /// <summary>Other external analogue input such as a physical stick passthrough.</summary>
    External = 3,
}

/// <summary>How multiple active analogue sources are combined for a stick.</summary>
public enum AnalogArbitrationMode
{
    /// <summary>The highest-priority active source owns the stick; a higher source preempts immediately.</summary>
    Priority,

    /// <summary>All active sources are blended by weight.</summary>
    Blend,

    /// <summary>
    /// One source owns the stick exclusively. A higher-priority source does not preempt the
    /// current owner until the owner ends; the next active source then takes over.
    /// </summary>
    Exclusive,
}

/// <summary>Per-stick source arbitration configuration.</summary>
public sealed class StickArbitrationSettings
{
    public static readonly IReadOnlyDictionary<AnalogSourceKind, int> DefaultPriorities =
        new Dictionary<AnalogSourceKind, int>
        {
            [AnalogSourceKind.Trajectory] = 300,
            [AnalogSourceKind.Keyboard] = 200,
            [AnalogSourceKind.Mouse] = 100,
            [AnalogSourceKind.External] = 150,
        };

    public static readonly IReadOnlyDictionary<AnalogSourceKind, double> DefaultWeights =
        new Dictionary<AnalogSourceKind, double>
        {
            [AnalogSourceKind.Trajectory] = 1.0,
            [AnalogSourceKind.Keyboard] = 1.0,
            [AnalogSourceKind.Mouse] = 1.0,
            [AnalogSourceKind.External] = 1.0,
        };

    public AnalogArbitrationMode Mode { get; init; } = AnalogArbitrationMode.Priority;

    /// <summary>Source priorities; missing entries fall back to the default priority table.</summary>
    public IReadOnlyDictionary<AnalogSourceKind, int> Priorities { get; init; } = DefaultPriorities;

    /// <summary>Blend weights used in <see cref="AnalogArbitrationMode.Blend"/>.</summary>
    public IReadOnlyDictionary<AnalogSourceKind, double> BlendWeights { get; init; } = DefaultWeights;

    public int GetPriority(AnalogSourceKind source) =>
        Priorities is not null && Priorities.TryGetValue(source, out var priority)
            ? priority
            : DefaultPriorities[source];

    public double GetWeight(AnalogSourceKind source) =>
        BlendWeights is not null && BlendWeights.TryGetValue(source, out var weight) && double.IsFinite(weight)
            ? weight
            : 1.0;

    public IReadOnlyList<string> Validate(string label)
    {
        var errors = new List<string>();
        if (!Enum.IsDefined(Mode))
        {
            errors.Add($"{label}: unknown arbitration mode '{Mode}'.");
        }

        if (Priorities is not null)
        {
            foreach (var pair in Priorities)
            {
                if (!Enum.IsDefined(pair.Key))
                {
                    errors.Add($"{label}: unknown arbitration source '{pair.Key}'.");
                }
            }
        }

        if (BlendWeights is not null)
        {
            foreach (var pair in BlendWeights)
            {
                if (!Enum.IsDefined(pair.Key))
                {
                    errors.Add($"{label}: unknown blend source '{pair.Key}'.");
                }

                if (!double.IsFinite(pair.Value) || pair.Value is < 0 or > 100)
                {
                    errors.Add($"{label}: blend weight for {pair.Key} must be between 0 and 100.");
                }
            }
        }

        return errors;
    }
}

/// <summary>Per-stick arbitration settings for left and right sticks.</summary>
public sealed class AnalogArbitrationProfile
{
    public StickArbitrationSettings LeftStick { get; init; } = new();
    public StickArbitrationSettings RightStick { get; init; } = new();

    public StickArbitrationSettings GetStick(AnalogStickId stick) =>
        stick == AnalogStickId.Left ? LeftStick : RightStick;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (LeftStick is null)
        {
            errors.Add("Left stick arbitration settings are missing.");
        }
        else
        {
            errors.AddRange(LeftStick.Validate("Left stick"));
        }

        if (RightStick is null)
        {
            errors.Add("Right stick arbitration settings are missing.");
        }
        else
        {
            errors.AddRange(RightStick.Validate("Right stick"));
        }

        return errors;
    }

    public static AnalogArbitrationProfile Default => new();
}

/// <summary>One source's latest submitted analogue value.</summary>
public readonly record struct AnalogSourceValue(
    AnalogSourceKind Source,
    double X,
    double Y,
    bool Active,
    long TimestampTicks);

/// <summary>Authoritative resolved output for one stick.</summary>
public readonly record struct AnalogArbitrationResult(
    bool Active,
    double X,
    double Y,
    AnalogSourceKind? Owner,
    AnalogArbitrationMode Mode,
    IReadOnlyList<AnalogSourceKind> ActiveSources);

/// <summary>
/// Resolves direct mouse, keyboard direction, trajectory and other analogue sources into one
/// authoritative stick value using configurable priority, blending or exclusive policies.
/// All values are clamped to [-1, 1] before publication; non-finite inputs are treated as zero.
/// </summary>
public sealed class AnalogSourceArbiter
{
    private readonly object _sync = new();
    private readonly Dictionary<AnalogStickId, Dictionary<AnalogSourceKind, AnalogSourceValue>> _states = new()
    {
        [AnalogStickId.Left] = new(),
        [AnalogStickId.Right] = new(),
    };

    private readonly Dictionary<AnalogStickId, AnalogSourceKind?> _owners = new()
    {
        [AnalogStickId.Left] = null,
        [AnalogStickId.Right] = null,
    };

    public AnalogSourceArbiter(AnalogArbitrationProfile? profile = null)
    {
        _profile = profile ?? AnalogArbitrationProfile.Default;
    }

    private AnalogArbitrationProfile _profile;

    public AnalogArbitrationProfile Profile
    {
        get
        {
            lock (_sync)
            {
                return _profile;
            }
        }
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            lock (_sync)
            {
                _profile = value;
                _owners[AnalogStickId.Left] = null;
                _owners[AnalogStickId.Right] = null;
            }
        }
    }

    public void Submit(
        AnalogStickId stick,
        AnalogSourceKind source,
        double x,
        double y,
        bool active,
        long timestampTicks)
    {
        lock (_sync)
        {
            _states[stick][source] = new AnalogSourceValue(
                source,
                ClampInput(x),
                ClampInput(y),
                active,
                timestampTicks);
        }
    }

    public void Release(AnalogStickId stick, AnalogSourceKind source)
    {
        lock (_sync)
        {
            _states[stick].Remove(source);
            if (_owners[stick] == source)
            {
                _owners[stick] = null;
            }
        }
    }

    public void Clear(AnalogStickId? stick = null)
    {
        lock (_sync)
        {
            if (stick is null)
            {
                foreach (var id in new[] { AnalogStickId.Left, AnalogStickId.Right })
                {
                    _states[id].Clear();
                    _owners[id] = null;
                }
            }
            else
            {
                _states[stick.Value].Clear();
                _owners[stick.Value] = null;
            }
        }
    }

    public AnalogSourceValue? GetSourceValue(AnalogStickId stick, AnalogSourceKind source)
    {
        lock (_sync)
        {
            return _states[stick].TryGetValue(source, out var value) ? value : null;
        }
    }

    public AnalogArbitrationResult Resolve(AnalogStickId stick)
    {
        lock (_sync)
        {
            var settings = _profile.GetStick(stick);
            var active = _states[stick].Values
                .Where(value => value.Active)
                .OrderBy(value => value.Source)
                .ToList();
            if (active.Count == 0)
            {
                _owners[stick] = null;
                return new AnalogArbitrationResult(false, 0, 0, null, settings.Mode, Array.Empty<AnalogSourceKind>());
            }

            return settings.Mode switch
            {
                AnalogArbitrationMode.Blend => ResolveBlend(stick, settings, active),
                AnalogArbitrationMode.Exclusive => ResolveExclusive(stick, settings, active),
                _ => ResolvePriority(stick, settings, active),
            };
        }
    }

    private AnalogArbitrationResult ResolveBlend(
        AnalogStickId stick,
        StickArbitrationSettings settings,
        List<AnalogSourceValue> active)
    {
        var totalWeight = 0.0;
        var sumX = 0.0;
        var sumY = 0.0;
        foreach (var value in active)
        {
            var weight = settings.GetWeight(value.Source);
            if (weight <= 0)
            {
                continue;
            }

            totalWeight += weight;
            sumX += value.X * weight;
            sumY += value.Y * weight;
        }

        AnalogSourceKind? owner = ChoosePriority(settings, active)
            .Select(value => (AnalogSourceKind?)value.Source)
            .FirstOrDefault();
        if (totalWeight <= 1e-12)
        {
            return new AnalogArbitrationResult(false, 0, 0, null, settings.Mode, active.Select(v => v.Source).ToList());
        }

        _owners[stick] = owner;
        return new AnalogArbitrationResult(
            true,
            ClampInput(sumX / totalWeight),
            ClampInput(sumY / totalWeight),
            owner,
            settings.Mode,
            active.Select(v => v.Source).ToList());
    }

    private AnalogArbitrationResult ResolveExclusive(
        AnalogStickId stick,
        StickArbitrationSettings settings,
        List<AnalogSourceValue> active)
    {
        var currentOwner = _owners[stick];
        AnalogSourceValue? ownerValue = null;
        if (currentOwner is { } ownerKind)
        {
            foreach (var value in active)
            {
                if (value.Source == ownerKind)
                {
                    ownerValue = value;
                    break;
                }
            }
        }

        if (ownerValue is null)
        {
            ownerValue = ChoosePriority(settings, active)[0];
        }

        var owner = ownerValue.Value;
        _owners[stick] = owner.Source;
        return new AnalogArbitrationResult(
            true,
            ClampInput(owner.X),
            ClampInput(owner.Y),
            owner.Source,
            settings.Mode,
            new[] { owner.Source });
    }

    private AnalogArbitrationResult ResolvePriority(
        AnalogStickId stick,
        StickArbitrationSettings settings,
        List<AnalogSourceValue> active)
    {
        var owner = ChoosePriority(settings, active)[0];
        _owners[stick] = owner.Source;
        return new AnalogArbitrationResult(
            true,
            ClampInput(owner.X),
            ClampInput(owner.Y),
            owner.Source,
            settings.Mode,
            new[] { owner.Source });
    }

    private static List<AnalogSourceValue> ChoosePriority(
        StickArbitrationSettings settings,
        List<AnalogSourceValue> active)
    {
        return active
            .OrderByDescending(value => settings.GetPriority(value.Source))
            // Deterministic tie-break: enum declaration order (trajectory, keyboard, mouse, external).
            .ThenBy(value => (int)value.Source)
            .ToList();
    }

    private static double ClampInput(double value) =>
        double.IsFinite(value) ? Math.Clamp(value, -1.0, 1.0) : 0.0;
}
