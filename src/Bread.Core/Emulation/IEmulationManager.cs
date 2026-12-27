namespace Bread.Core.Emulation;

using System.Collections.ObjectModel;

/// <summary>
/// Manages the virtual controller slots and their lifecycle.
/// </summary>
public interface IEmulationManager : IDisposable
{
    event EventHandler? EmulationStarted;

    event EventHandler? EmulationStopped;

    bool IsEmulationStarted { get; }

    ObservableCollection<IEmulationSlot> Slots { get; }

    void Start(bool forced = false);

    void Stop();

    void ChangeSlotsCountBy(int amount);

    void Destroy();
}
