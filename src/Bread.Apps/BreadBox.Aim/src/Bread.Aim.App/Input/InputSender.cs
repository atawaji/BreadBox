using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;
using Bread.Aim.Config;
using Bread.Aim.Input.Gamepad;
using Bread.Integrations.Protocol;
using Nextended.UI.Input;
using Nextended.UI.Input.Gamepad;

namespace Bread.Aim.Input;

public enum KeyPressState
{
    DownAndUp,
    Down,
    Up,
}

/// <summary>
///     The single "send input" entry point. Every output leaves through the Bread integration bridge
///     (<see cref="BreadBridgeService"/>): the aim/recoil pipeline writes the virtual pad's sticks into the
///     stick mixer and triggers press buttons/triggers on <see cref="BreadBridgeService.Pad"/>.
///     The output pump calls <see cref="ComposeFrame"/> each tick to build the complete pad frame.
/// </summary>
public static class InputSender
{
    // Latest aim vector for the aim stick; the mixer keeps it for 80 ms after the last aim frame and
    // fades it to neutral afterwards so the view doesn't keep panning once the target is lost.
    private static readonly StickMixer _stickMixer = new();
    private static readonly Stopwatch _stickClock = Stopwatch.StartNew();
    private static readonly Random _random = new();

    private static double _lastRecoilMs = double.NegativeInfinity;

    // Calibration pattern override (right stick + right bumper), active while the stopwatch is before _patternUntilMs.
    private static volatile Func<double, (double X, double Y, bool Bumper)>? _pattern;
    private static double _patternStartMs;
    private static double _patternUntilMs = double.NegativeInfinity;

    /// <summary>The Bread bridge is the only output, so gamepad aim is always available while the app runs.</summary>
    public static bool GamepadAimAvailable => BreadBridgeService.IsRunning;

    /// <summary>Aim always drives the virtual pad now that mouse output no longer exists.</summary>
    public static bool GamepadAimActive => BreadBridgeService.IsRunning;

    // ===========================================================================
    //  Aim / recoil — writes the virtual pad's aim stick
    // ===========================================================================

    /// <summary>Apply an incremental aim delta (mouse-count units, ±150 px ≈ full deflection).</summary>
    public static void Move(int dx, int dy)
    {
        const double scale = 200.0;
        double ax = Math.Clamp(dx * scale, -short.MaxValue, short.MaxValue) / short.MaxValue;
        double ay = Math.Clamp(-dy * scale, -short.MaxValue, short.MaxValue) / short.MaxValue;
        var (sx, sy) = StickOutputShaper.ShapeAi(ax, ay, StickOptions());
        _stickMixer.SetAi(sx, sy, _stickClock.Elapsed.TotalMilliseconds);
    }

    /// <summary>
    ///     A recoil-compensation step. A stick sets a speed, so the steps become a share of the game's turn
    ///     speed that rides on top of the aim vector (or the user's stick) instead of replacing it.
    /// </summary>
    public static void MoveRecoil(int dx, int dy)
    {
        double now = _stickClock.Elapsed.TotalMilliseconds;
        double stepMs = Math.Clamp(now - _lastRecoilMs, 4, 250); // the first step of a burst counts as a slow one
        _lastRecoilMs = now;
        double turnSpeed = Math.Max(100, AppConfig.Current?.ControllerSettings?.StickTurnSpeedPxPerSec ?? 3000);
        var options = StickOptions();
        double x = dx * 1000.0 / stepMs / turnSpeed;
        double y = -dy * 1000.0 / stepMs / turnSpeed; // stick Y is up
        if (options.InvertAiY) y = -y;
        _stickMixer.SetRecoil(Math.Clamp(x, -1, 1), Math.Clamp(y, -1, 1), now + stepMs * 1.5 + 20);
    }

    /// <summary>Compute the delta from the detected point to the crosshair centre and drive the aim stick.</summary>
    public static void MoveCrosshair(int detectedX, int detectedY, Rectangle area)
    {
        // Coarse aim direction for the debug visualizer.
        InputEventBus.MouseMove(detectedX - area.Width / 2.0, detectedY - area.Height / 2.0);

        int halfW = area.Width / 2;
        int halfH = area.Height / 2;
        int targetX = detectedX - halfW;
        int targetY = detectedY - halfH;
        double aspect = area.Height > 0 ? (double)area.Width / area.Height : 1.0;
        targetY = (int)(targetY * aspect);
        targetX = Math.Clamp(targetX, -150, 150);
        targetY = Math.Clamp(targetY, -150, 150);
        double t = 1 - AppConfig.Current.SliderSettings.MouseSensitivity;
        Move((int)(targetX * t), (int)(targetY * t));
    }

    /// <summary>
    ///     Drive the aim stick with a share of the game's full turn speed per axis (screen coordinates,
    ///     −1..1). Deadzone remap, response curve and ceiling are applied here.
    /// </summary>
    public static bool SetAimStick(double speedX, double speedY)
    {
        if (!BreadBridgeService.IsRunning) return false;
        var options = StickOptions();
        var (sx, sy) = StickOutputShaper.ShapeAi(speedX, -speedY, options); // stick Y is up
        _stickMixer.SetAi(sx, sy, _stickClock.Elapsed.TotalMilliseconds);
        return true;
    }

    public static StickShapeOptions CurrentStickOptions => StickOptions();

    private static StickShapeOptions StickOptions()
    {
        var c = AppConfig.Current?.ControllerSettings;
        return c == null
            ? StickShapeOptions.Default
            : new(c.GameDeadzonePct, c.MaxOutputPct, c.ResponseCurve, c.ManualOverridePct, c.AntiStrafePct, c.InvertAiY);
    }

    /// <summary>
    ///     Play a calibration pattern on the aim stick (and right bumper) for <paramref name="seconds"/>,
    ///     then return the stick to neutral and release the bumper. The values go unshaped, so the deadzone
    ///     check sends exactly the configured deadzone.
    /// </summary>
    public static async Task<bool> PlayStickPatternAsync(Func<double, (double X, double Y, bool Bumper)> pattern,
        double seconds, CancellationToken cancellationToken = default)
    {
        if (!BreadBridgeService.IsRunning) return false;
        double now = _stickClock.Elapsed.TotalMilliseconds;
        _patternStartMs = now;
        _patternUntilMs = now + seconds * 1000.0;
        _pattern = pattern;
        try
        {
            var started = Stopwatch.StartNew();
            while (started.Elapsed.TotalSeconds < seconds && !cancellationToken.IsCancellationRequested)
            {
                try { await Task.Delay(10, cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
        finally
        {
            _pattern = null;
            _patternUntilMs = double.NegativeInfinity;
            BreadBridgeService.Pad.SetButton(Pad.RightShoulder, false);
            _stickMixer.SetAi(0, 0, _stickClock.Elapsed.TotalMilliseconds);
        }
        return true;
    }

    /// <summary>
    ///     Builds one complete pad frame: every <c>Pad.*</c> control with its current value. The pump sends
    ///     this whole frame (the host applies frames whole and as the lowest-priority contributor, so
    ///     neutral controls leave the physical controller in charge).
    /// </summary>
    public static IReadOnlyDictionary<string, double> ComposeFrame()
    {
        var frame = BreadBridgeService.Pad.Snapshot();
        foreach (var control in BreadPadMap.AllControls)
            if (!frame.ContainsKey(control)) frame[control] = 0;

        double now = _stickClock.Elapsed.TotalMilliseconds;

        // Calibration pattern overrides the aim stick and the right bumper directly.
        var pattern = _pattern;
        if (pattern != null && now < _patternUntilMs)
        {
            var (px, py, bumper) = pattern((now - _patternStartMs) / 1000.0);
            _stickMixer.SetAi(px, py, now);
            frame[Pad.RightStickX] = Math.Clamp(px, -1, 1);
            frame[Pad.RightStickY] = Math.Clamp(py, -1, 1);
            frame[Pad.RightShoulder] = bumper ? 1 : 0;
            return frame;
        }

        var options = StickOptions();
        bool southpaw = AppConfig.Current?.ControllerSettings?.AimStickLeft == true;
        double userX = 0, userY = 0, leftX = 0;
        if (options.ManualOverridePct > 0 || options.AntiStrafePct > 0)
        {
            var pad = GamepadManager.PhysicalGamepad;
            if (pad is { } state)
            {
                userX = (southpaw ? state.LeftThumbX : state.RightThumbX) / (double)short.MaxValue;
                userY = (southpaw ? state.LeftThumbY : state.RightThumbY) / (double)short.MaxValue;
                leftX = (southpaw ? state.RightThumbX : state.LeftThumbX) / (double)short.MaxValue;
            }
        }

        var (x, y) = _stickMixer.Next(now, userX, userY, leftX, options);
        x = Math.Clamp(x, -1, 1);
        y = Math.Clamp(y, -1, 1);
        if (southpaw)
        {
            frame[Pad.LeftStickX] = x;
            frame[Pad.LeftStickY] = y;
        }
        else
        {
            frame[Pad.RightStickX] = x;
            frame[Pad.RightStickY] = y;
        }
        return frame;
    }

    // ===========================================================================
    //  Keypress / button dispatch (triggers, rapid fire) — maps onto Pad.* controls
    // ===========================================================================

    private static TimeSpan PressDelay()
    {
        double seconds = AppConfig.Current?.SliderSettings?.FirePressDelay ?? 0.1;
        int ms = Math.Max(0, (int)TimeSpan.FromSeconds(seconds).TotalMilliseconds);
        return TimeSpan.FromMilliseconds(ms <= 0 ? 0 : _random.Next(0, ms));
    }

    public static Task SendKeyAsync(StoredInputBinding evt, CancellationTokenSource? token = null) =>
        SendKeyAsync(evt, KeyPressState.DownAndUp, token);

    public static async Task SendKeyAsync(StoredInputBinding evt, KeyPressState pressState, CancellationTokenSource? token = null)
    {
        if (!evt.IsCombo)
        {
            await SendSingleAsync(evt, pressState).ConfigureAwait(false);
            return;
        }

        // Chord: press components in order, release in reverse.
        switch (pressState)
        {
            case KeyPressState.Down:
                foreach (var c in evt.Components!)
                    await SendSingleAsync(c, KeyPressState.Down).ConfigureAwait(false);
                break;
            case KeyPressState.Up:
                foreach (var c in Enumerable.Reverse(evt.Components!))
                    await SendSingleAsync(c, KeyPressState.Up).ConfigureAwait(false);
                break;
            default: // DownAndUp
                foreach (var c in evt.Components!)
                    await SendSingleAsync(c, KeyPressState.Down).ConfigureAwait(false);
                foreach (var c in Enumerable.Reverse(evt.Components!))
                    await SendSingleAsync(c, KeyPressState.Up).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>Sends ONE input as a Pad.* control. Keyboard bindings have no pad equivalent and are dropped.</summary>
    private static async Task SendSingleAsync(StoredInputBinding evt, KeyPressState pressState)
    {
        var pad = BreadBridgeService.Pad;
        string? control = null;
        bool isTrigger = false;
        double downValue = 1.0;

        if (evt.MouseButton is { } button)
        {
            control = BreadPadMap.FromMouseButton(button);
            isTrigger = control is Pad.LeftTrigger or Pad.RightTrigger;
        }
        else if (evt.ToGamepadEventArgs() is { } args)
        {
            control = BreadPadMap.FromGamepadEventArgs(args);
            if (control != null)
            {
                isTrigger = control is Pad.LeftTrigger or Pad.RightTrigger
                            || (control.EndsWith("StickX", StringComparison.Ordinal) || control.EndsWith("StickY", StringComparison.Ordinal));
                if (args.GamepadAxis != null && args.Value is { } axisValue)
                    downValue = Math.Clamp(axisValue, -1, 1);
                else if (args.GamepadSlider != null && args.Value is { } sliderValue)
                    downValue = Math.Clamp(sliderValue, 0, 1);
                if (downValue <= 0) downValue = 1.0;
            }
        }

        if (control == null) return; // keyboard / unmapped input: nothing to send through Bread

        void Apply(bool down)
        {
            if (isTrigger) pad.SetControl(control, down ? downValue : 0);
            else pad.SetControl(control, down ? 1 : 0);
        }

        switch (pressState)
        {
            case KeyPressState.Down:
                Apply(true);
                break;
            case KeyPressState.Up:
                Apply(false);
                break;
            default:
                Apply(true);
                await Task.Delay(PressDelay()).ConfigureAwait(false);
                Apply(false);
                break;
        }
    }

    public static void Shutdown()
    {
        _stickMixer.SetAi(0, 0, _stickClock.Elapsed.TotalMilliseconds);
        BreadBridgeService.Pad.ReleaseAll();
    }
}
