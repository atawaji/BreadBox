namespace Bread.Core.Domain;

public class InputEventArgs : EventArgs
{
    public InputEventArgs(InputDevice inputDevice, InputKey key, bool isDown, bool handled)
    {
        InputDevice = inputDevice ?? throw new ArgumentNullException(nameof(inputDevice));
        Key = key;
        IsDown = isDown;
        Handled = handled;
    }

    public InputDevice InputDevice { get; }
    public InputKey Key { get; }
    public bool IsDown { get; }
    public bool Handled { get; set; }

    public override string ToString() =>
        $"{Key} on {InputDevice.StrongName} {(IsDown ? "pressed" : "released")}";
}