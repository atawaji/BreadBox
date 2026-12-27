namespace Bread.Infrastructure.HidMaestro;

using HIDMaestro;
using Bread.Core.Emulation;
using Microsoft.Extensions.Logging;

/// <summary>
/// Owns the shared HIDMaestro <see cref="HMContext"/> and profile catalog and exposes
/// virtual Xbox 360 controllers through the <see cref="IVirtualGamepad"/> /
/// <see cref="IXInputBus"/> abstractions.
/// </summary>
public sealed class HidMaestroBus : IXInputBus, IVirtualControllerDriver, IDisposable
{
    public const string DefaultProfileId = "xbox-360-wired";
    public const int MaxControllersCount = 4;
    public const string DefaultIdentityPrefix = "bread";

    private readonly object _sync = new();
    private readonly ILogger? _logger;
    private readonly string _profileId;
    private readonly string _identityPrefix;
    private HMContext? _context;
    private HMProfile? _profile;
    private bool _disposed;

    public HidMaestroBus(
        ILogger? logger = null,
        string profileId = DefaultProfileId,
        string identityPrefix = DefaultIdentityPrefix)
    {
        ArgumentNullException.ThrowIfNull(profileId);
        _logger = logger;
        _profileId = string.IsNullOrWhiteSpace(profileId)
            ? throw new ArgumentException("Profile id is required.", nameof(profileId))
            : profileId;
        _identityPrefix = string.IsNullOrWhiteSpace(identityPrefix)
            ? DefaultIdentityPrefix
            : identityPrefix;
    }

    /// <summary>Gets the controller profile id presented by this bus.</summary>
    public string ProfileId => _profileId;

    /// <summary>Gets whether the HIDMaestro driver is currently installed.</summary>
    public bool IsDriverInstalled
    {
        get
        {
            lock (_sync)
            {
                try
                {
                    return GetOrCreateContextLocked().IsDriverInstalled;
                }
                catch (Exception exception)
                {
                    _logger?.LogError(exception, "Unable to query the HIDMaestro driver state");
                    return false;
                }
            }
        }
    }

    public int MaxControllers => MaxControllersCount;

    public int EmptySlotsCount
    {
        get
        {
            lock (_sync)
            {
                try
                {
                    var active = _context?.ActiveControllers.Count ?? 0;
                    return Math.Max(0, MaxControllersCount - active);
                }
                catch (ObjectDisposedException)
                {
                    return MaxControllersCount;
                }
            }
        }
    }

    /// <summary>
    /// Ensures the driver is installed. Requires an elevated process on first use.
    /// </summary>
    public void InstallDriver()
    {
        lock (_sync)
        {
            ThrowIfDisposed();
            var context = GetOrCreateContextLocked();
            if (!context.IsDriverInstalled)
            {
                context.InstallDriver();
            }
        }
    }

    /// <summary>
    /// Removes virtual controllers left behind by exited programs and uninstalls the driver
    /// packages. Requires administrator rights.
    /// </summary>
    public void UninstallDriver()
    {
        HMContext.RemoveAllVirtualControllers();
    }

    /// <inheritdoc />
    public void RefreshDriverState()
    {
        HMContext? context;
        lock (_sync)
        {
            ThrowIfDisposed();
            context = _context;
            _context = null;
            _profile = null;
        }

        if (context is null)
        {
            return;
        }

        try
        {
            context.Dispose();
        }
        catch (Exception exception)
        {
            _logger?.LogDebug(exception, "Disposing the HIDMaestro context failed");
        }
    }

    /// <summary>
    /// Creates a new virtual Xbox 360 controller using the bus' default profile.
    /// </summary>
    public IVirtualGamepad CreateGamepad(uint userIndex)
    {
        ValidateUserIndex(userIndex);
        lock (_sync)
        {
            ThrowIfDisposed();
        }

        return new HidMaestroGamepad(userIndex, this, _logger);
    }

    /// <summary>
    /// Creates a new virtual Xbox 360 controller factory bound to this bus.
    /// </summary>
    public Func<uint, IVirtualGamepad> CreateGamepadFactory() => CreateGamepad;

    public void ClearAllTags()
    {
        // HIDMaestro tracks controller ownership itself; no XInput slot tagging is needed.
    }

    public void ClearTagForLed(uint ledNumber)
    {
    }

    public void Dispose()
    {
        HMContext? context;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            context = _context;
            _context = null;
            _profile = null;
        }

        context?.Dispose();
    }

    internal HMController CreateController(uint userIndex, out HMProfile profile)
    {
        ValidateUserIndex(userIndex);

        lock (_sync)
        {
            ThrowIfDisposed();
            var context = GetOrCreateContextLocked();
            profile = _profile ?? throw new InvalidOperationException("HIDMaestro profile is not loaded.");
            var identityKey = $"{_identityPrefix}-slot-{userIndex}";
            var controller = context.CreateController(profile, identityKey);
            try
            {
                // HIDMaestro recommends re-applying device names after controllers are
                // created so the friendly name survives later PnP driver-bind activity.
                context.FinalizeNames();
            }
            catch (Exception exception)
            {
                _logger?.LogWarning(exception, "Finalizing HIDMaestro controller names failed");
            }

            return controller;
        }
    }

    private HMContext GetOrCreateContextLocked()
    {
        if (_context is not null)
        {
            return _context;
        }

        var context = new HMContext();
        context.LoadDefaultProfiles();
        var profile = context.GetProfile(_profileId)
            ?? throw new InvalidOperationException(
                $"HIDMaestro could not find the embedded controller profile '{_profileId}'.");

        _context = context;
        _profile = profile;
        return context;
    }

    private static void ValidateUserIndex(uint userIndex)
    {
        if (userIndex is < 1 or > MaxControllersCount)
        {
            throw new ArgumentException("userIndex must be in range 1 - 4", nameof(userIndex));
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}
