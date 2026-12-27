namespace Bread.Core.Emulation;

/// <summary>
/// Optional capability implemented by <see cref="IXInputBus"/> adapters that rely on a
/// separately installed virtual-controller driver (for example HIDMaestro).
/// </summary>
public interface IVirtualControllerDriver
{
    /// <summary>Gets whether the virtual-controller driver is installed.</summary>
    bool IsDriverInstalled { get; }

    /// <summary>Installs the virtual-controller driver. Requires an elevated process.</summary>
    void InstallDriver();

    /// <summary>
    /// Drops cached driver state so the next query observes changes made by another process
    /// (for example an elevated installer). Must only be called while emulation is stopped.
    /// </summary>
    void RefreshDriverState();
}
