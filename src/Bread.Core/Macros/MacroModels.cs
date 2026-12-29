namespace Bread.Core.Macros;

using Bread.Core.Domain;

/// <summary>How a physical activation key starts and stops a macro.</summary>
public enum MacroTriggerMode
{
    /// <summary>A key-down starts one complete run; the key may be released immediately.</summary>
    Press,

    /// <summary>Each key-down toggles the macro between running and stopped.</summary>
    Toggle,

    /// <summary>The macro runs while the activation key is held; release stops it.</summary>
    Hold,
}

/// <summary>The action performed by one macro timeline step.</summary>
public enum MacroStepKind
{
    /// <summary>Press a keyboard key for <see cref="MacroStep.DurationMs"/>, then release.</summary>
    KeyPress,

    /// <summary>Press a mouse control for <see cref="MacroStep.DurationMs"/>, then release.</summary>
    MouseButtonClick,

    /// <summary>Emit relative mouse movement spread evenly across <see cref="MacroStep.DurationMs"/>.</summary>
    MouseMove,

    /// <summary>Wait for <see cref="MacroStep.DurationMs"/> without producing input.</summary>
    Delay,
}

/// <summary>Why a running macro stopped.</summary>
public enum MacroStopReason
{
    Completed,
    Cancelled,
    TriggerReleased,
    ToggledOff,
    EmulationStopped,
    DeviceRemoved,
    ScopeChanged,
    InvalidTrigger,
    Replaced,
    Reset,
}

/// <summary>Key classification helpers shared by the macro model, recorder and scheduler.</summary>
public static class MacroInputKeys
{
    /// <summary>Returns whether the key is a discrete mouse control usable in a click step.</summary>
    public static bool IsMouseControl(InputKey key) => key is
        InputKey.MouseLeftButton
        or InputKey.MouseRightButton
        or InputKey.MouseMiddleButton
        or InputKey.MouseExtraLeft
        or InputKey.MouseExtraRight
        or InputKey.MouseWheelUp
        or InputKey.MouseWheelDown
        or InputKey.MouseWheelLeft
        or InputKey.MouseWheelRight;

    /// <summary>Returns whether the key is a keyboard key that can be pressed or used as a trigger.</summary>
    public static bool IsKeyboardKey(InputKey key) =>
        key != InputKey.None && Enum.IsDefined(key) && !IsMouseControl(key)
        && ((int)key < (int)InputKey.MouseLeftButton || (int)key > (int)InputKey.MouseMoveDown);
}

/// <summary>
/// One editable step of a macro timeline. <see cref="DurationMs"/> is the hold, movement or
/// wait time of the step itself; <see cref="DelayMs"/> is the pause after the step completes.
/// </summary>
public sealed class MacroStep
{
    public const double MaxDurationMs = 60_000;
    public const double MaxDelayMs = 60_000;
    public const double MaxMoveDelta = 10_000;

    public string Id { get; set; } = NewId();

    public MacroStepKind Kind { get; set; } = MacroStepKind.KeyPress;

    /// <summary>Keyboard key or mouse control pressed by this step.</summary>
    public InputKey Key { get; set; } = InputKey.A;

    public double DurationMs { get; set; } = 50;

    public double DelayMs { get; set; }

    public double DeltaX { get; set; }

    public double DeltaY { get; set; }

    public static string NewId() => $"step-{Guid.NewGuid():N}";

    /// <summary>Gets the total wall-clock time this step occupies including its trailing delay.</summary>
    public double TotalDurationMs => DurationMs + DelayMs;

    public MacroStep Clone() => new()
    {
        Id = Id,
        Kind = Kind,
        Key = Key,
        DurationMs = DurationMs,
        DelayMs = DelayMs,
        DeltaX = DeltaX,
        DeltaY = DeltaY,
    };

    /// <summary>Returns every validation error for this step; an empty list means valid.</summary>
    public IReadOnlyList<string> Validate(int index)
    {
        var errors = new List<string>();
        var label = $"Step {index + 1}";
        if (string.IsNullOrWhiteSpace(Id))
        {
            errors.Add($"{label} id must not be empty.");
        }

        if (!Enum.IsDefined(Kind))
        {
            errors.Add($"{label} has unknown kind '{Kind}'.");
        }

        if (!double.IsFinite(DurationMs) || DurationMs < 0 || DurationMs > MaxDurationMs)
        {
            errors.Add($"{label} duration must be between 0 and {MaxDurationMs:0} ms.");
        }

        if (!double.IsFinite(DelayMs) || DelayMs < 0 || DelayMs > MaxDelayMs)
        {
            errors.Add($"{label} delay must be between 0 and {MaxDelayMs:0} ms.");
        }

        switch (Kind)
        {
            case MacroStepKind.KeyPress:
                if (!MacroInputKeys.IsKeyboardKey(Key))
                {
                    errors.Add($"{label} key '{Key}' is not a keyboard key.");
                }

                break;

            case MacroStepKind.MouseButtonClick:
                if (!MacroInputKeys.IsMouseControl(Key))
                {
                    errors.Add($"{label} key '{Key}' is not a mouse button or wheel control.");
                }

                break;

            case MacroStepKind.MouseMove:
                if (!double.IsFinite(DeltaX) || Math.Abs(DeltaX) > MaxMoveDelta)
                {
                    errors.Add($"{label} horizontal movement must be finite and within ±{MaxMoveDelta:0}.");
                }

                if (!double.IsFinite(DeltaY) || Math.Abs(DeltaY) > MaxMoveDelta)
                {
                    errors.Add($"{label} vertical movement must be finite and within ±{MaxMoveDelta:0}.");
                }

                if (DeltaX == 0 && DeltaY == 0)
                {
                    errors.Add($"{label} movement must not be zero on both axes.");
                }

                break;

            case MacroStepKind.Delay:
                break;
        }

        return errors;
    }
}

/// <summary>
/// A named, profile- and slot-bindable macro. The definition is immutable while a scheduler
/// instance is running it: the scheduler clones on start so edits never mutate a live run.
/// </summary>
public sealed class MacroDefinition
{
    public const int MaxSteps = 512;
    public const int MaxNameLength = 80;
    public const int MaxProfileIdLength = 128;
    public const int MaxRepetitionsLimit = 100;
    public const double MaxTotalDurationMs = 600_000;
    public const uint AnySlot = 0;
    public const int MaxSlotNumber = 4;

    public string Id { get; set; } = NewId();

    public string Name { get; set; } = "New macro";

    public List<MacroStep> Steps { get; set; } = new();

    /// <summary>How many times the step sequence runs per activation (1..<see cref="MaxRepetitions"/>).</summary>
    public int RepeatCount { get; set; } = 1;

    /// <summary>Hard upper bound on repetitions accepted for this macro (1..<see cref="MaxRepetitionsLimit"/>).</summary>
    public int MaxRepetitions { get; set; } = 10;

    /// <summary>Optional mapping profile id; null or empty means available to every profile.</summary>
    public string? ProfileId { get; set; }

    /// <summary>Optional slot binding (1-4); <see cref="AnySlot"/> means available to every slot.</summary>
    public uint SlotNumber { get; set; } = AnySlot;

    /// <summary>Physical keyboard key that triggers the macro; <see cref="InputKey.None"/> means manual only.</summary>
    public InputKey TriggerKey { get; set; } = InputKey.None;

    public MacroTriggerMode TriggerMode { get; set; } = MacroTriggerMode.Press;

    public static string NewId() => $"macro-{Guid.NewGuid():N}";

    public double SingleRunDurationMs =>
        Steps is null ? 0 : Steps.Where(step => step is not null).Sum(step => step.TotalDurationMs);

    public double TotalDurationMs => SingleRunDurationMs * Math.Max(0, RepeatCount);

    public MacroDefinition Clone() => new()
    {
        Id = Id,
        Name = Name,
        Steps = Steps?.Where(step => step is not null).Select(step => step.Clone()).ToList() ?? new List<MacroStep>(),
        RepeatCount = RepeatCount,
        MaxRepetitions = MaxRepetitions,
        ProfileId = ProfileId,
        SlotNumber = SlotNumber,
        TriggerKey = TriggerKey,
        TriggerMode = TriggerMode,
    };

    /// <summary>Returns every validation error for this definition; an empty list means valid.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Id))
        {
            errors.Add("Macro id must not be empty.");
        }

        if (string.IsNullOrWhiteSpace(Name))
        {
            errors.Add("Macro name must not be empty.");
        }
        else if (Name.Length > MaxNameLength)
        {
            errors.Add($"Macro name must be at most {MaxNameLength} characters.");
        }

        if (!string.IsNullOrWhiteSpace(ProfileId) && ProfileId.Length > MaxProfileIdLength)
        {
            errors.Add($"Profile binding must be at most {MaxProfileIdLength} characters.");
        }

        if (SlotNumber > MaxSlotNumber)
        {
            errors.Add($"Slot binding must be 0 (any) or 1-{MaxSlotNumber}.");
        }

        if (MaxRepetitions is < 1 or > MaxRepetitionsLimit)
        {
            errors.Add($"Maximum repetitions must be between 1 and {MaxRepetitionsLimit}.");
        }

        if (RepeatCount < 1 || RepeatCount > MaxRepetitionsLimit)
        {
            errors.Add($"Repeat count must be between 1 and {MaxRepetitionsLimit}.");
        }
        else if (RepeatCount > MaxRepetitions)
        {
            errors.Add($"Repeat count {RepeatCount} exceeds the macro's maximum repetitions {MaxRepetitions}.");
        }

        if (!Enum.IsDefined(TriggerMode))
        {
            errors.Add($"Trigger mode '{TriggerMode}' is not supported.");
        }

        if (TriggerKey != InputKey.None && !MacroInputKeys.IsKeyboardKey(TriggerKey))
        {
            errors.Add($"Trigger key '{TriggerKey}' must be a keyboard key or None.");
        }

        var steps = Steps ?? new List<MacroStep>();
        if (steps.Count == 0)
        {
            errors.Add("Macro must contain at least one step.");
        }
        else if (steps.Count > MaxSteps)
        {
            errors.Add($"Macro must contain at most {MaxSteps} steps.");
        }

        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            if (step is null)
            {
                errors.Add($"Step {i + 1} is missing.");
                continue;
            }

            errors.AddRange(step.Validate(i));
        }

        if (errors.Count == 0 && TotalDurationMs > MaxTotalDurationMs)
        {
            errors.Add(
                $"Total macro duration {TotalDurationMs:0} ms exceeds the {MaxTotalDurationMs:0} ms limit.");
        }

        return errors;
    }
}
