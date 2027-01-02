using Bread.Aim.Input.Contracts;
using Bread.Aim.Input.Gamepad.Interaction;
using Nextended.UI.Input.Gamepad;
using SharpDX.XInput;

namespace Bread.Aim.Input;

/// <summary>
///     Reads the physical XInput pad: it feeds key-bind detection (<see cref="ButtonEvent"/> →
///     <see cref="GamepadManagerReader"/>) and the optional manual-override / anti-strafe sampling in the
///     aim stick mixer. Output never goes through here — every output leaves through
///     <see cref="BreadBridgeService"/> onto Bread's virtual controller.
/// </summary>
public static class GamepadManager
{
    public static bool CanRead { get; private set; }
    public static IGamepadReader? GamepadReader { get; private set; }

    public static event EventHandler<GamepadEventArgs>? ButtonEvent;

    /// <summary>True while the Bread output pipeline is accepting frames.</summary>
    public static bool CanSend => BreadBridgeService.IsRunning;

    public static void Init()
    {
        if (GamepadReader != null) return;
        try
        {
            var reader = new GamepadReader();
            reader.ButtonEvent += OnReaderButtonEvent;
            GamepadReader = reader;
            CanRead = true;
        }
        catch (Exception e)
        {
            Console.WriteLine($"[GamepadManager] Reader init failed: {e.Message}");
            GamepadReader = null;
            CanRead = false;
        }
    }

    private static void OnReaderButtonEvent(object? sender, GamepadEventArgs e) => ButtonEvent?.Invoke(sender, e);

    /// <summary>Fresh physical XInput snapshot, or null when no physical pad is connected.</summary>
    public static SharpDX.XInput.Gamepad? PhysicalGamepad
    {
        get
        {
            if (GamepadReader is IGamepadStateSource { IsConnected: true } source)
            {
                try { return source.GetState().Gamepad; }
                catch { /* transient read failure */ }
            }
            return null;
        }
    }

    public static void Dispose()
    {
        if (GamepadReader != null)
        {
            GamepadReader.ButtonEvent -= OnReaderButtonEvent;
            try { GamepadReader.Dispose(); } catch { /* ignore */ }
            GamepadReader = null;
        }
        CanRead = false;
    }
}
