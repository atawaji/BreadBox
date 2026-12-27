namespace Bread.Core.Domain;

/// <summary>
/// Raised when a keyboard or mouse is attached to or removed from the system.
/// </summary>
public class InputDeviceChangedEventArgs : EventArgs
{
    public InputDeviceChangedEventArgs(InputDevice changedDevice, bool isRemoved)
    {
        ChangedDevice = changedDevice ?? throw new ArgumentNullException(nameof(changedDevice));
        IsRemoved = isRemoved;
    }

    public InputDevice ChangedDevice { get; }

    public bool IsRemoved { get; }

    public override string ToString() =>
        $"{ChangedDevice.StrongName} [{ChangedDevice.FriendlyName}] was {(IsRemoved ? "removed" : "attached")}";
}
