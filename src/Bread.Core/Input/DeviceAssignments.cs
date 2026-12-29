namespace Bread.Core.Input;

using Bread.Core.Domain;

/// <summary>The physical device family a multi-device assignment binding refers to.</summary>
public enum InputDeviceKind
{
    Keyboard,
    Mouse,
}

/// <summary>
/// Stable identity helpers shared by Raw Input state routing, assignment bindings and the
/// controllers UI. Keys are derived from HardwareID (falling back to StrongName) so a device
/// keeps its binding across a replug, when Windows hands it a new DeviceID.
/// </summary>
public static class DeviceAssignmentIdentity
{
    public const string LegacyKeyboardStateId = "keyboard";

    public static string GetDeviceKey(Keyboard keyboard)
    {
        ArgumentNullException.ThrowIfNull(keyboard);
        return "kbd:" + KeyboardPart(keyboard);
    }

    public static string GetDeviceKey(Mouse mouse)
    {
        ArgumentNullException.ThrowIfNull(mouse);
        return MouseControls.GetStateDeviceId(mouse);
    }

    public static string GetDeviceKey(InputDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return device is Keyboard keyboard
            ? GetDeviceKey(keyboard)
            : "mouse:" + MouseControls.GetDeviceKey(device);
    }

    public static string GetStateDeviceId(InputDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return GetDeviceKey(device);
    }

    public static InputDeviceKind GetKind(InputDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        return device.IsKeyboard ? InputDeviceKind.Keyboard : InputDeviceKind.Mouse;
    }

    /// <summary>
    /// Returns whether a state dictionary entry belongs to the physical device identified by
    /// <paramref name="deviceKey"/>. Legacy <c>keyboard</c> entries (direct store writes in
    /// tests and older snapshots) match every keyboard binding so existing mapping profiles
    /// keep working.
    /// </summary>
    public static bool MatchesStateDeviceId(InputDeviceKind kind, string deviceKey, string stateDeviceId)
    {
        if (string.Equals(deviceKey, stateDeviceId, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return kind == InputDeviceKind.Keyboard
            && string.Equals(stateDeviceId, LegacyKeyboardStateId, StringComparison.OrdinalIgnoreCase);
    }

    private static string KeyboardPart(InputDevice keyboard)
    {
        if (!string.IsNullOrWhiteSpace(keyboard.HardwareID))
        {
            return keyboard.HardwareID;
        }

        if (!string.IsNullOrWhiteSpace(keyboard.StrongName))
        {
            return keyboard.StrongName;
        }

        return "unidentified";
    }
}

/// <summary>
/// One physical keyboard or mouse bound to one virtual controller slot. <see cref="Shared"/>
/// marks the binding as shareable with other slots; <see cref="Enabled"/> gates routing
/// independently of any preset; <see cref="MappingProfileId"/> optionally selects a
/// device-specific mapping layer for this binding.
/// </summary>
public sealed class DeviceAssignment
{
    public string DeviceKey { get; set; } = string.Empty;

    public string DeviceName { get; set; } = string.Empty;

    public InputDeviceKind Kind { get; set; }

    public bool Enabled { get; set; } = true;

    public bool Shared { get; set; }

    /// <summary>Optional <see cref="MappingProfile.ProfileId"/> layered over the slot profile.</summary>
    public string? MappingProfileId { get; set; }

    public DeviceAssignment Clone() => new()
    {
        DeviceKey = DeviceKey,
        DeviceName = DeviceName,
        Kind = Kind,
        Enabled = Enabled,
        Shared = Shared,
        MappingProfileId = MappingProfileId,
    };
}

/// <summary>The ordered device bindings assigned to one virtual controller slot.</summary>
public sealed class SlotDeviceAssignment
{
    public uint SlotNumber { get; set; }

    public List<DeviceAssignment> Devices { get; set; } = new();

    public SlotDeviceAssignment Clone() => new()
    {
        SlotNumber = SlotNumber,
        Devices = Devices.Where(device => device is not null).Select(device => device.Clone()).ToList(),
    };
}

/// <summary>A reusable named set of physical device bindings that can be assigned to a slot.</summary>
public sealed class DeviceGroup
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public List<DeviceAssignment> Devices { get; set; } = new();

    public DeviceGroup Clone() => new()
    {
        Id = Id,
        Name = Name,
        Devices = Devices.Where(device => device is not null).Select(device => device.Clone()).ToList(),
    };
}

/// <summary>A reusable named snapshot of one or more slot device assignments.</summary>
public sealed class DeviceAssignmentConfiguration
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public List<SlotDeviceAssignment> Slots { get; set; } = new();

    public DeviceAssignmentConfiguration Clone() => new()
    {
        Id = Id,
        Name = Name,
        Slots = Slots.Where(slot => slot is not null).Select(slot => slot.Clone()).ToList(),
    };
}

/// <summary>Outcome of one assignment mutation; errors are user-facing and specific.</summary>
public sealed record DeviceAssignmentResult(bool Success, string? Error)
{
    public static DeviceAssignmentResult Ok { get; } = new(true, null);

    public static DeviceAssignmentResult Fail(string error) => new(false, error);
}

/// <summary>
/// Pure, UI-agnostic rules for multi-device slot assignment. Enforces explicit sharing:
/// a device already bound to another slot can only be bound again while the existing
/// binding is marked <see cref="DeviceAssignment.Shared"/>. All mutations validate before
/// changing state and return a user-facing error when refused.
/// </summary>
public sealed class DeviceAssignmentSet
{
    public const int MinSlot = 1;
    public const int MaxSlot = 4;

    private readonly List<SlotDeviceAssignment> _slots;
    private readonly List<DeviceGroup> _groups;
    private readonly List<DeviceAssignmentConfiguration> _configurations;

    public DeviceAssignmentSet(
        IEnumerable<SlotDeviceAssignment>? slots = null,
        IEnumerable<DeviceGroup>? groups = null,
        IEnumerable<DeviceAssignmentConfiguration>? configurations = null)
    {
        _slots = slots?.Where(slot => slot is not null).Select(slot => slot.Clone()).ToList() ?? new();
        _groups = groups?.Where(group => group is not null).Select(group => group.Clone()).ToList() ?? new();
        _configurations = configurations?.Where(config => config is not null).Select(config => config.Clone()).ToList() ?? new();
        Normalize();
    }

    public IReadOnlyList<SlotDeviceAssignment> Slots => _slots;

    public IReadOnlyList<DeviceGroup> Groups => _groups;

    public IReadOnlyList<DeviceAssignmentConfiguration> Configurations => _configurations;

    public IReadOnlyList<DeviceAssignment> GetSlotDevices(uint slotNumber)
    {
        var slot = FindSlot(slotNumber);
        return slot is null ? Array.Empty<DeviceAssignment>() : slot.Devices;
    }

    public DeviceAssignment? Find(uint slotNumber, string deviceKey)
    {
        if (string.IsNullOrWhiteSpace(deviceKey))
        {
            return null;
        }

        return FindSlot(slotNumber)?.Devices.FirstOrDefault(device =>
            string.Equals(device.DeviceKey, deviceKey, StringComparison.OrdinalIgnoreCase));
    }

    public int CountSlotsUsing(string deviceKey)
    {
        if (string.IsNullOrWhiteSpace(deviceKey))
        {
            return 0;
        }

        return _slots.Count(slot => slot.Devices.Any(device =>
            string.Equals(device.DeviceKey, deviceKey, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Gets whether the binding is used by more than one slot (actually shared right now).</summary>
    public bool IsSharedAcrossSlots(string deviceKey) => CountSlotsUsing(deviceKey) > 1;

    public DeviceAssignmentResult Assign(
        uint slotNumber,
        InputDeviceKind kind,
        string deviceKey,
        string deviceName,
        bool shared = false,
        string? mappingProfileId = null)
    {
        if (slotNumber is < MinSlot or > MaxSlot)
        {
            return DeviceAssignmentResult.Fail($"Slot {slotNumber} is outside the valid range {MinSlot}-{MaxSlot}.");
        }

        if (string.IsNullOrWhiteSpace(deviceKey))
        {
            return DeviceAssignmentResult.Fail("A device key is required.");
        }

        var key = deviceKey.Trim();
        var slot = GetOrCreateSlot(slotNumber);
        if (slot.Devices.Any(device => string.Equals(device.DeviceKey, key, StringComparison.OrdinalIgnoreCase)))
        {
            return DeviceAssignmentResult.Fail($"Device '{deviceName}' is already assigned to slot {slotNumber}.");
        }

        foreach (var other in _slots)
        {
            if (other.SlotNumber == slotNumber)
            {
                continue;
            }

            var existing = other.Devices.FirstOrDefault(device =>
                string.Equals(device.DeviceKey, key, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                continue;
            }

            if (!existing.Shared)
            {
                return DeviceAssignmentResult.Fail(
                    $"Device '{existing.DeviceName}' is exclusive to slot {other.SlotNumber}. Mark it shared there before assigning it to slot {slotNumber}.");
            }

            shared = true;
        }

        var binding = new DeviceAssignment
        {
            DeviceKey = key,
            DeviceName = string.IsNullOrWhiteSpace(deviceName) ? key : deviceName.Trim(),
            Kind = kind,
            Enabled = true,
            Shared = shared,
            MappingProfileId = NormalizeProfileId(mappingProfileId),
        };
        slot.Devices.Add(binding);

        if (shared)
        {
            // A shared binding must be marked shareable on every slot that holds it, so
            // disabling sharing later is rejected while the device is still in use elsewhere.
            foreach (var other in _slots)
            {
                var sibling = other.Devices.FirstOrDefault(device =>
                    string.Equals(device.DeviceKey, key, StringComparison.OrdinalIgnoreCase));
                if (sibling is not null)
                {
                    sibling.Shared = true;
                }
            }
        }

        return DeviceAssignmentResult.Ok;
    }

    public DeviceAssignmentResult Assign(uint slotNumber, InputDevice device, bool shared = false, string? mappingProfileId = null)
    {
        ArgumentNullException.ThrowIfNull(device);
        var name = string.IsNullOrWhiteSpace(device.FriendlyName) ? device.StrongName : device.FriendlyName;
        return Assign(
            slotNumber,
            DeviceAssignmentIdentity.GetKind(device),
            DeviceAssignmentIdentity.GetDeviceKey(device),
            name,
            shared,
            mappingProfileId);
    }

    public DeviceAssignmentResult Remove(uint slotNumber, string deviceKey)
    {
        var slot = FindSlot(slotNumber);
        var binding = Find(slotNumber, deviceKey);
        if (slot is null || binding is null)
        {
            return DeviceAssignmentResult.Fail($"Device is not assigned to slot {slotNumber}.");
        }

        slot.Devices.Remove(binding);
        if (slot.Devices.Count == 0)
        {
            _slots.Remove(slot);
        }

        return DeviceAssignmentResult.Ok;
    }

    public DeviceAssignmentResult SetEnabled(uint slotNumber, string deviceKey, bool enabled)
    {
        var binding = Find(slotNumber, deviceKey);
        if (binding is null)
        {
            return DeviceAssignmentResult.Fail($"Device is not assigned to slot {slotNumber}.");
        }

        binding.Enabled = enabled;
        return DeviceAssignmentResult.Ok;
    }

    public DeviceAssignmentResult SetShared(uint slotNumber, string deviceKey, bool shared)
    {
        var binding = Find(slotNumber, deviceKey);
        if (binding is null)
        {
            return DeviceAssignmentResult.Fail($"Device is not assigned to slot {slotNumber}.");
        }

        if (!shared)
        {
            var otherSlot = _slots.FirstOrDefault(slot =>
                slot.SlotNumber != slotNumber
                && slot.Devices.Any(device => string.Equals(device.DeviceKey, binding.DeviceKey, StringComparison.OrdinalIgnoreCase)));
            if (otherSlot is not null)
            {
                return DeviceAssignmentResult.Fail(
                    $"Device '{binding.DeviceName}' is still assigned to slot {otherSlot.SlotNumber}. Remove it there before making this binding exclusive.");
            }
        }

        binding.Shared = shared;
        return DeviceAssignmentResult.Ok;
    }

    public DeviceAssignmentResult SetLayer(uint slotNumber, string deviceKey, string? mappingProfileId)
    {
        var binding = Find(slotNumber, deviceKey);
        if (binding is null)
        {
            return DeviceAssignmentResult.Fail($"Device is not assigned to slot {slotNumber}.");
        }

        binding.MappingProfileId = NormalizeProfileId(mappingProfileId);
        return DeviceAssignmentResult.Ok;
    }

    public DeviceAssignmentResult AddOrUpdateGroup(string id, string name, IEnumerable<DeviceAssignment> devices)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return DeviceAssignmentResult.Fail("A device group id is required.");
        }

        var groupId = id.Trim();
        var cloned = devices?.Where(device => device is not null)
            .Select(device => device.Clone())
            .Where(device => !string.IsNullOrWhiteSpace(device.DeviceKey))
            .GroupBy(device => device.DeviceKey, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList() ?? new List<DeviceAssignment>();
        if (cloned.Count == 0)
        {
            return DeviceAssignmentResult.Fail("A device group needs at least one device.");
        }

        var existing = _groups.FindIndex(group => string.Equals(group.Id, groupId, StringComparison.OrdinalIgnoreCase));
        var replacement = new DeviceGroup
        {
            Id = groupId,
            Name = string.IsNullOrWhiteSpace(name) ? groupId : name.Trim(),
            Devices = cloned,
        };
        if (existing >= 0)
        {
            _groups[existing] = replacement;
        }
        else
        {
            _groups.Add(replacement);
        }

        return DeviceAssignmentResult.Ok;
    }

    public DeviceAssignmentResult RemoveGroup(string groupId)
    {
        var removed = _groups.RemoveAll(group => string.Equals(group.Id, groupId, StringComparison.OrdinalIgnoreCase));
        return removed > 0
            ? DeviceAssignmentResult.Ok
            : DeviceAssignmentResult.Fail($"Device group '{groupId}' was not found.");
    }

    public DeviceAssignmentResult AssignGroup(string groupId, uint slotNumber)
    {
        var group = _groups.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, groupId, StringComparison.OrdinalIgnoreCase));
        if (group is null)
        {
            return DeviceAssignmentResult.Fail($"Device group '{groupId}' was not found.");
        }

        var candidate = Clone();
        foreach (var device in group.Devices)
        {
            var result = candidate.Assign(
                slotNumber,
                device.Kind,
                device.DeviceKey,
                device.DeviceName,
                device.Shared,
                device.MappingProfileId);
            if (!result.Success)
            {
                return result;
            }
        }

        Replace(candidate);
        return DeviceAssignmentResult.Ok;
    }

    /// <summary>Captures the current bindings of the given slots as a reusable configuration.</summary>
    public DeviceAssignmentResult SaveConfiguration(string id, string name, IEnumerable<uint> slots)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return DeviceAssignmentResult.Fail("An assignment configuration id is required.");
        }

        var slotNumbers = slots?.Distinct().Where(IsValidSlot).ToList() ?? new List<uint>();
        if (slotNumbers.Count == 0)
        {
            return DeviceAssignmentResult.Fail("Select at least one slot with assigned devices to save.");
        }

        var captured = new List<SlotDeviceAssignment>();
        foreach (var slotNumber in slotNumbers)
        {
            var slot = FindSlot(slotNumber);
            if (slot is null || slot.Devices.Count == 0)
            {
                return DeviceAssignmentResult.Fail($"Slot {slotNumber} has no device assignments to save.");
            }

            captured.Add(slot.Clone());
        }

        var configurationId = id.Trim();
        var replacement = new DeviceAssignmentConfiguration
        {
            Id = configurationId,
            Name = string.IsNullOrWhiteSpace(name) ? configurationId : name.Trim(),
            Slots = captured,
        };
        var existing = _configurations.FindIndex(configuration =>
            string.Equals(configuration.Id, configurationId, StringComparison.OrdinalIgnoreCase));
        if (existing >= 0)
        {
            _configurations[existing] = replacement;
        }
        else
        {
            _configurations.Add(replacement);
        }

        return DeviceAssignmentResult.Ok;
    }

    public DeviceAssignmentResult RemoveConfiguration(string id)
    {
        var removed = _configurations.RemoveAll(configuration =>
            string.Equals(configuration.Id, id, StringComparison.OrdinalIgnoreCase));
        return removed > 0
            ? DeviceAssignmentResult.Ok
            : DeviceAssignmentResult.Fail($"Assignment configuration '{id}' was not found.");
    }

    /// <summary>
    /// Replaces every slot binding with the saved configuration after validating explicit
    /// sharing. Validation happens on a candidate copy so a failed apply leaves state untouched.
    /// </summary>
    public DeviceAssignmentResult ApplyConfiguration(string id)
    {
        var configuration = _configurations.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, id, StringComparison.OrdinalIgnoreCase));
        if (configuration is null)
        {
            return DeviceAssignmentResult.Fail($"Assignment configuration '{id}' was not found.");
        }

        var candidate = new DeviceAssignmentSet(configuration.Slots, _groups, _configurations);
        var invalid = candidate.ValidateSharing();
        if (invalid is not null)
        {
            return DeviceAssignmentResult.Fail(invalid);
        }

        Replace(candidate);
        return DeviceAssignmentResult.Ok;
    }

    /// <summary>Returns null when sharing is consistent, otherwise the first conflicting key.</summary>
    public string? ValidateSharing()
    {
        foreach (var group in _slots.SelectMany(slot => slot.Devices)
                     .GroupBy(device => device.DeviceKey, StringComparer.OrdinalIgnoreCase))
        {
            if (group.Select(device => device.DeviceKey).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
            {
                return $"Device key '{group.Key}' is ambiguous across slots.";
            }

            if (group.Count() > 1 && group.Any(device => !device.Shared))
            {
                return $"Device '{group.First().DeviceName}' is assigned to multiple slots but is not marked shared.";
            }
        }

        return null;
    }

    /// <summary>Drops every device binding for one slot (used when a slot is reset).</summary>
    public void ClearSlot(uint slotNumber) => _slots.RemoveAll(slot => slot.SlotNumber == slotNumber);

    /// <summary>Drops bindings for slots that no longer exist (slot removed from the host).</summary>
    public void PruneSlots(IEnumerable<uint> existingSlotNumbers)
    {
        var existing = existingSlotNumbers.ToHashSet();
        _slots.RemoveAll(slot => !existing.Contains(slot.SlotNumber));
    }

    public void ClearBindings() => _slots.Clear();

    public DeviceAssignmentSet Clone() => new(_slots, _groups, _configurations);

    public void Replace(DeviceAssignmentSet source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _slots.Clear();
        _slots.AddRange(source._slots.Select(slot => slot.Clone()));
        _groups.Clear();
        _groups.AddRange(source._groups.Select(group => group.Clone()));
        _configurations.Clear();
        _configurations.AddRange(source._configurations.Select(configuration => configuration.Clone()));
    }

    private string? ValidateSharingBeforeCommit() => ValidateSharing();


    private void Normalize()
    {
        _slots.RemoveAll(slot => !IsValidSlot(slot.SlotNumber));
        foreach (var slot in _slots)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            slot.Devices = slot.Devices
                .Where(device => device is not null && !string.IsNullOrWhiteSpace(device.DeviceKey))
                .Where(device => seen.Add(device.DeviceKey.Trim()))
                .ToList();
            foreach (var device in slot.Devices)
            {
                device.DeviceKey = device.DeviceKey.Trim();
                device.DeviceName = string.IsNullOrWhiteSpace(device.DeviceName) ? device.DeviceKey : device.DeviceName.Trim();
                device.MappingProfileId = NormalizeProfileId(device.MappingProfileId);
            }
        }

        _slots.RemoveAll(slot => slot.Devices.Count == 0);
    }

    private SlotDeviceAssignment GetOrCreateSlot(uint slotNumber)
    {
        var slot = FindSlot(slotNumber);
        if (slot is null)
        {
            slot = new SlotDeviceAssignment { SlotNumber = slotNumber };
            _slots.Add(slot);
            _slots.Sort((left, right) => left.SlotNumber.CompareTo(right.SlotNumber));
        }

        return slot;
    }

    private SlotDeviceAssignment? FindSlot(uint slotNumber) =>
        _slots.FirstOrDefault(slot => slot.SlotNumber == slotNumber);

    private static bool IsValidSlot(uint slotNumber) => slotNumber is >= MinSlot and <= MaxSlot;

    private static string? NormalizeProfileId(string? mappingProfileId) =>
        string.IsNullOrWhiteSpace(mappingProfileId) ? null : mappingProfileId.Trim();
}
