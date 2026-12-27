namespace Bread.Core.Emulation;

/// <summary>
/// Abstraction over the Windows XInput controller slots (four slots in total).
/// Infrastructure implements this to track which physical/virtual controllers are connected.
/// </summary>
public interface IXInputBus
{
    /// <summary>
    /// Gets the total number of XInput controller slots (4).
    /// </summary>
    int MaxControllers { get; }

    /// <summary>
    /// Gets the number of XInput slots that are currently not connected.
    /// </summary>
    int EmptySlotsCount { get; }

    /// <summary>
    /// Clears the virtual-controller tags assigned to all XInput controllers.
    /// </summary>
    void ClearAllTags();

    /// <summary>
    /// Clears the virtual-controller tag assigned to the controller with the given 1-based LED number.
    /// </summary>
    void ClearTagForLed(uint ledNumber);
}
