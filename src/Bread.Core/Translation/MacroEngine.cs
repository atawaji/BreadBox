namespace Bread.Core.Translation;

using System.Collections.Generic;
using Bread.Core.Common;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Preset;
using Microsoft.Extensions.Logging;

/// <summary>
/// Executes and cancels macros for a single emulation slot.
/// </summary>
/// <remarks>
/// Independently testable: macro execution is driven by <see cref="TimeProvider"/>
/// delays and <see cref="CancellationTokenSource"/> cancellation, with no UI or
/// dispatcher coupling.
/// </remarks>
public sealed class MacroEngine : IDisposable
{
    private readonly IEmulationSlot _slot;
    private readonly ILogger? _logger;
    private readonly TimeProvider _timeProvider;
    private readonly CancellationTokenSource _lifetimeCts = new();

    private readonly Dictionary<PresetMacro, CancellationTokenSource> _activeMacros = new();
    private int _activeMacrosCount;
    private long _macroStepsExecuted;
    private bool _disposed;

    public MacroEngine(IEmulationSlot slot, ILogger? logger = null, TimeProvider? timeProvider = null)
    {
        _slot = slot ?? throw new ArgumentNullException(nameof(slot));
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Gets the number of currently executing macros.</summary>
    public int ActiveMacrosCount => Volatile.Read(ref _activeMacrosCount);

    /// <summary>Gets the total macro steps executed.</summary>
    public long MacroStepsExecuted => Interlocked.Read(ref _macroStepsExecuted);

    /// <summary>
    /// Checks whether <paramref name="e"/> triggers a macro on the slot. If so, starts
    /// macro execution and returns <see langword="true"/>. Returns <see langword="false"/>
    /// when the key is not a macro trigger or the macro could not be started.
    /// </summary>
    public bool TryTrigger(InputEventArgs e)
    {
        if (_disposed || _lifetimeCts.IsCancellationRequested)
        {
            return false;
        }

        var triggered = false;
        foreach (var macro in _slot.Preset.Macros.ToArray())
        {
            if (macro.Key != e.Key)
            {
                continue;
            }

            triggered = true;
            if (!e.IsDown)
            {
                continue;
            }

            var key = macro;
            if (_activeMacros.ContainsKey(key))
            {
                if (!macro.IsToggle)
                {
                    continue;
                }

                if (_activeMacros.Remove(key, out var running))
                {
                    running.Cancel();
                }

                _logger?.LogDebug("Macro {Key} on slot #{Slot} cancelled by toggle", macro.Key, _slot.SlotNumber);
                continue;
            }

            if (macro.Steps.Count == 0)
            {
                continue;
            }

            StartMacroLocked(key);
        }

        return triggered;
    }

    /// <summary>Cancels all running macros.</summary>
    /// <remarks>
    /// Cancels the linked cancellation sources so each running macro observes
    /// cancellation and releases its held state in its <see cref="RunMacroAsync"/>
    /// finally block. The <see cref="ActiveMacrosCount"/> is decremented naturally
    /// as each macro task completes — not reset eagerly — so callers that wait on
    /// the count see an accurate value only after all controls are released.
    /// </remarks>
    public void CancelAll()
    {
        lock (_activeMacros)
        {
            foreach (var cts in _activeMacros.Values.ToArray())
            {
                try
                {
                    cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
            }

            _activeMacros.Clear();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelAll();
        _lifetimeCts.Cancel();
    }

    private void StartMacroLocked(PresetMacro macro)
    {
        if (_disposed || _lifetimeCts.IsCancellationRequested)
        {
            return;
        }

        CancellationTokenSource cts;
        try
        {
            cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        lock (_activeMacros)
        {
            if (_disposed)
            {
                return;
            }

            _activeMacros[macro] = cts;
        }

        Interlocked.Increment(ref _activeMacrosCount);
        _ = RunMacroAsync(macro, cts);
    }

    private async Task RunMacroAsync(PresetMacro macro, CancellationTokenSource cts)
    {
        var cancellationToken = cts.Token;
        PresetMacroStep? pressedStep = null;

        try
        {
            foreach (var step in macro.Steps.ToArray())
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!Enum.IsDefined(typeof(XboxCustomFunction), step.Function))
                {
                    continue;
                }

                var hold = Math.Max(0, step.HoldMilliseconds);
                var delay = Math.Max(0, step.DelayMilliseconds);

                pressedStep = step;
                _slot.Output.SetCustomFunction(ControllerOutputService.PresetMacroContributor, (uint)step.Function, true);
                Interlocked.Increment(ref _macroStepsExecuted);
                _logger?.LogDebug(
                    "Macro {Key} on slot #{Slot}: {Function} down for {Hold}ms",
                    macro.Key,
                    _slot.SlotNumber,
                    step.Function,
                    hold);

                if (hold > 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(hold), _timeProvider, cancellationToken).ConfigureAwait(false);
                }

                _slot.Output.SetCustomFunction(ControllerOutputService.PresetMacroContributor, (uint)step.Function, false);
                pressedStep = null;

                if (delay > 0)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(delay), _timeProvider, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled by toggle, emulation stop or disposal.
        }
        catch (Exception exception)
        {
            _logger?.LogError(exception, "Macro {Key} on slot #{Slot} failed", macro.Key, _slot.SlotNumber);
        }
        finally
        {
            if (pressedStep is not null)
            {
                try
                {
                    _slot.Output.SetCustomFunction(ControllerOutputService.PresetMacroContributor, (uint)pressedStep.Function, false);
                }
                catch (Exception exception)
                {
                    _logger?.LogWarning(exception, "Releasing the interrupted macro step failed");
                }
            }

            try
            {
                cts.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }

            lock (_activeMacros)
            {
                if (_activeMacros.TryGetValue(macro, out var current) && ReferenceEquals(current, cts))
                {
                    _activeMacros.Remove(macro);
                }
            }

            Interlocked.Decrement(ref _activeMacrosCount);
        }
    }
}
