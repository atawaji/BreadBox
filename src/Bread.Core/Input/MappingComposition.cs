namespace Bread.Core.Input;

using System.Text.Json;
using Bread.Core.Analog;
using Bread.Core.Domain;

/// <summary>
/// A reusable named collection of mappings that profiles can include by id. Groups are
/// resolved before a profile's own mappings, so a profile can override or disable a group
/// mapping for the same source.
/// </summary>
public sealed class MappingGroup
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public List<InputMapping> Mappings { get; set; } = new();
}

/// <summary>
/// A reusable named software analogue calibration configuration. Profiles reference it by
/// <see cref="MappingProfile.AnalogConfigId"/>; no physical hardware calibration is implied.
/// </summary>
public sealed class AnalogConfigDefinition
{
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public AnalogCalibrationProfile Calibration { get; set; } = new();
}

/// <summary>Deterministic outcome of resolving a profile's parent, groups and analogue config.</summary>
public sealed class MappingCompositionResolution
{
    public MappingCompositionResolution(
        MappingProfile resolvedProfile,
        IReadOnlyList<string> inheritanceChain,
        IReadOnlyList<string> appliedGroupIds,
        string? appliedAnalogConfigId,
        IReadOnlyList<string> overriddenMappingIds,
        IReadOnlyList<string> disabledMappingIds,
        IReadOnlyList<string> errors,
        IReadOnlyList<string> warnings)
    {
        ResolvedProfile = resolvedProfile;
        InheritanceChain = inheritanceChain;
        AppliedGroupIds = appliedGroupIds;
        AppliedAnalogConfigId = appliedAnalogConfigId;
        OverriddenMappingIds = overriddenMappingIds;
        DisabledMappingIds = disabledMappingIds;
        Errors = errors;
        Warnings = warnings;
    }

    /// <summary>The concrete profile with inherited, group and own mappings already merged.</summary>
    public MappingProfile ResolvedProfile { get; }

    /// <summary>Root ancestor first, requested profile last.</summary>
    public IReadOnlyList<string> InheritanceChain { get; }

    public IReadOnlyList<string> AppliedGroupIds { get; }

    public string? AppliedAnalogConfigId { get; }

    /// <summary>Mapping ids replaced by a higher-precedence layer (including disabled blockers).</summary>
    public IReadOnlyList<string> OverriddenMappingIds { get; }

    /// <summary>Child mapping ids that blocked an inherited mapping for the same source.</summary>
    public IReadOnlyList<string> DisabledMappingIds { get; }

    public IReadOnlyList<string> Errors { get; }

    public IReadOnlyList<string> Warnings { get; }

    public bool HasErrors => Errors.Count > 0;

    public bool HasWarnings => Warnings.Count > 0;

    public IReadOnlyList<string> Diagnostics => Errors.Concat(Warnings).ToList();
}

/// <summary>
/// Pure composition resolver. Precedence is unambiguous: the profile chain is applied root
/// ancestor first; within each profile its listed groups apply in list order and its own
/// mappings apply last. A later mapping with the same normalized source overrides the earlier
/// one, and a disabled mapping blocks the inherited mapping for that source. A profile that
/// references no <see cref="MappingProfile.AnalogConfigId"/> inherits the nearest ancestor's
/// reusable analogue configuration, otherwise its own inline calibration applies.
/// </summary>
public static class MappingCompositionResolver
{
    public static MappingCompositionResolution Resolve(
        MappingProfile profile,
        IEnumerable<MappingProfile>? allProfiles = null,
        IEnumerable<MappingGroup>? mappingGroups = null,
        IEnumerable<AnalogConfigDefinition>? analogConfigs = null)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var errors = new List<string>();
        var warnings = new List<string>();
        var overridden = new List<string>();
        var disabled = new List<string>();
        var validatedMappings = new HashSet<string>(StringComparer.Ordinal);

        var profilesById = new Dictionary<string, MappingProfile>(StringComparer.OrdinalIgnoreCase);
        if (allProfiles is not null)
        {
            foreach (var candidate in allProfiles)
            {
                if (candidate is null || string.IsNullOrWhiteSpace(candidate.ProfileId))
                {
                    continue;
                }

                profilesById.TryAdd(candidate.ProfileId.Trim(), candidate);
            }
        }

        if (!string.IsNullOrWhiteSpace(profile.ProfileId))
        {
            profilesById[profile.ProfileId.Trim()] = profile;
        }

        var groupsById = new Dictionary<string, MappingGroup>(StringComparer.OrdinalIgnoreCase);
        if (mappingGroups is not null)
        {
            foreach (var group in mappingGroups)
            {
                if (group is null || string.IsNullOrWhiteSpace(group.Id))
                {
                    continue;
                }

                if (!groupsById.TryAdd(group.Id.Trim(), group))
                {
                    warnings.Add($"Duplicate mapping group id '{group.Id.Trim()}'; the first definition is used.");
                }
            }
        }

        var configsById = new Dictionary<string, AnalogConfigDefinition>(StringComparer.OrdinalIgnoreCase);
        if (analogConfigs is not null)
        {
            foreach (var config in analogConfigs)
            {
                if (config is null || string.IsNullOrWhiteSpace(config.Id))
                {
                    continue;
                }

                if (!configsById.TryAdd(config.Id.Trim(), config))
                {
                    warnings.Add($"Duplicate analogue configuration id '{config.Id.Trim()}'; the first definition is used.");
                }
            }
        }

        // 1. Walk the single-parent chain, stopping safely on missing or circular references.
        var chain = new List<MappingProfile>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        MappingProfile? current = profile;
        while (current is not null)
        {
            var key = current.ProfileId?.Trim() ?? string.Empty;
            if (key.Length > 0 && !visited.Add(key))
            {
                var cycle = string.Join(" -> ", chain.Select(item => item.ProfileId).Append(key));
                errors.Add($"Circular profile inheritance detected: {cycle}.");
                break;
            }

            chain.Add(current);
            var parentId = current.ParentProfileId?.Trim();
            if (string.IsNullOrEmpty(parentId))
            {
                break;
            }

            if (string.Equals(parentId, key, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add($"Profile '{current.ProfileId}' cannot inherit from itself.");
                break;
            }

            if (!profilesById.TryGetValue(parentId, out var parent))
            {
                errors.Add($"Profile '{current.ProfileId}' references missing parent profile '{parentId}'.");
                break;
            }

            current = parent;
        }

        chain.Reverse();
        var chainIds = chain.Select(item => item.ProfileId).ToList();

        // 2. Compose mappings root-first. Groups of one profile are applied in list order,
        //    then the profile's own mappings; cross-profile overrides are intentional.
        var effective = new Dictionary<SourceKey, InputMapping>();
        var order = new List<SourceKey>();
        var appliedGroups = new List<string>();
        var validatedGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void ApplyMapping(InputMapping mapping)
        {
            if (validatedMappings.Add(mapping.MappingId))
            {
                MappingProfile.ValidateMapping(mapping, errors);
            }

            var key = SourceKey.From(mapping.SourceInputId);
            if (!mapping.Enabled)
            {
                if (effective.Remove(key, out var blocked))
                {
                    order.Remove(key);
                    overridden.Add(blocked.MappingId);
                    disabled.Add(mapping.MappingId);
                }

                return;
            }

            if (effective.TryGetValue(key, out var existing))
            {
                overridden.Add(existing.MappingId);
                effective[key] = CloneMapping(mapping);
            }
            else
            {
                effective[key] = CloneMapping(mapping);
                order.Add(key);
            }
        }

        foreach (var layerProfile in chain)
        {
            var groupSourceOwner = new Dictionary<SourceKey, string>();
            var listedGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var rawGroupId in layerProfile.MappingGroupIds ?? new List<string>())
            {
                var groupId = rawGroupId?.Trim();
                if (string.IsNullOrEmpty(groupId))
                {
                    errors.Add($"Profile '{layerProfile.ProfileId}' lists an empty mapping group id.");
                    continue;
                }

                if (!listedGroups.Add(groupId))
                {
                    errors.Add($"Profile '{layerProfile.ProfileId}' lists mapping group '{groupId}' more than once.");
                    continue;
                }

                if (!groupsById.TryGetValue(groupId, out var group))
                {
                    errors.Add($"Profile '{layerProfile.ProfileId}' references missing mapping group '{groupId}'.");
                    continue;
                }

                if (validatedGroups.Add(groupId))
                {
                    foreach (var error in ValidateGroupStructure(group))
                    {
                        errors.Add(error);
                    }
                }

                appliedGroups.Add(group.Id);

                foreach (var mapping in group.Mappings ?? new List<InputMapping>())
                {
                    if (mapping is null)
                    {
                        errors.Add($"Mapping group '{group.Id}' contains an empty mapping entry.");
                        continue;
                    }

                    var key = SourceKey.From(mapping.SourceInputId);
                    if (groupSourceOwner.TryGetValue(key, out var previousGroup)
                        && !string.Equals(previousGroup, group.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        warnings.Add(
                            $"Conflicting overrides: mapping groups '{previousGroup}' and '{group.Id}' both map " +
                            $"{mapping.SourceInputId}; '{group.Id}' wins by list order.");
                    }

                    groupSourceOwner[key] = group.Id;
                    ApplyMapping(mapping);
                }
            }

            foreach (var mapping in layerProfile.Mappings)
            {
                if (mapping is null)
                {
                    errors.Add($"Profile '{layerProfile.ProfileId}' contains an empty mapping entry.");
                    continue;
                }

                ApplyMapping(mapping);
            }
        }

        // 3. Resolve the reusable analogue configuration (nearest ancestor reference, child wins).
        var resolvedConfigId = (string?)null;
        var resolvedConfigOwner = (string?)null;
        var resolvedConfig = (AnalogConfigDefinition?)null;
        foreach (var layerProfile in chain)
        {
            var configId = layerProfile.AnalogConfigId?.Trim();
            if (string.IsNullOrEmpty(configId))
            {
                continue;
            }

            if (!configsById.TryGetValue(configId, out var config))
            {
                errors.Add($"Profile '{layerProfile.ProfileId}' references missing analogue configuration '{configId}'.");
                continue;
            }

            resolvedConfig = config;
            resolvedConfigId = config.Id;
            resolvedConfigOwner = layerProfile.ProfileId;
        }

        var calibration = resolvedConfig is not null
            ? AnalogCalibrationCloning.Clone(resolvedConfig.Calibration)
            : AnalogCalibrationCloning.Clone(profile.AnalogCalibration);
        if (resolvedConfig is not null && resolvedConfigOwner is not null
            && !string.Equals(resolvedConfigOwner, profile.ProfileId, StringComparison.OrdinalIgnoreCase))
        {
            // Inherited configs are valid; keep no warning, just provenance.
        }

        foreach (var error in calibration.Validate())
        {
            var label = resolvedConfig is not null
                ? $"Analogue configuration '{resolvedConfig.Name}' ({resolvedConfig.Id})"
                : $"Profile '{profile.Name}' analogue calibration";
            errors.Add($"{label}: {error}");
        }

        // 4. Build the concrete resolved profile.
        var resolved = new MappingProfile(
            profile.ProfileId,
            profile.Name,
            profile.KeyboardLayoutId,
            profile.ControllerVisualLayoutId,
            profile.SchemaVersion,
            profile.SelectedPhysicalDeviceId)
        {
            ParentProfileId = null,
            MappingGroupIds = new List<string>(),
            AnalogConfigId = resolvedConfigId,
            AnalogCalibration = calibration,
            AnalogArbitration = profile.AnalogArbitration,
            MouseStick = profile.MouseStick,
            MouseLayout = CloneMouseLayout(profile.MouseLayout),
            Contexts = CloneContexts(profile.Contexts),
        };

        foreach (var key in order)
        {
            resolved.AddOrUpdate(CloneMapping(effective[key]));
        }

        foreach (var pair in profile.GameMouseStickProfiles)
        {
            if (pair.Value is not null)
            {
                resolved.SetGameMouseStick(pair.Key, pair.Value);
            }
        }

        foreach (var pair in profile.BackendAnalogCalibrations)
        {
            if (pair.Value is not null)
            {
                resolved.SetBackendCalibration(pair.Key, AnalogCalibrationCloning.Clone(pair.Value));
            }
        }

        return new MappingCompositionResolution(
            resolved,
            chainIds,
            appliedGroups,
            resolvedConfigId,
            overridden.Distinct(StringComparer.Ordinal).ToList(),
            disabled.Distinct(StringComparer.Ordinal).ToList(),
            errors,
            warnings);
    }

    /// <summary>Validates reusable mapping group and analogue configuration libraries.</summary>
    public static IReadOnlyList<string> ValidateLibraries(
        IEnumerable<MappingGroup>? mappingGroups,
        IEnumerable<AnalogConfigDefinition>? analogConfigs)
    {
        var errors = new List<string>();
        var groupIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (mappingGroups is not null)
        {
            foreach (var group in mappingGroups)
            {
                if (group is null)
                {
                    errors.Add("A mapping group entry is missing.");
                    continue;
                }

                var label = string.IsNullOrWhiteSpace(group.Name) ? group.Id : group.Name;
                if (string.IsNullOrWhiteSpace(group.Id))
                {
                    errors.Add($"Mapping group '{label}' must have an id.");
                }
                else if (!groupIds.Add(group.Id.Trim()))
                {
                    errors.Add($"Duplicate mapping group id '{group.Id}'.");
                }

                if (string.IsNullOrWhiteSpace(group.Name))
                {
                    errors.Add($"Mapping group '{group.Id}' must have a name.");
                }

                errors.AddRange(ValidateGroup(group));
            }
        }

        var configIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (analogConfigs is not null)
        {
            foreach (var config in analogConfigs)
            {
                if (config is null)
                {
                    errors.Add("An analogue configuration entry is missing.");
                    continue;
                }

                var label = string.IsNullOrWhiteSpace(config.Name) ? config.Id : config.Name;
                if (string.IsNullOrWhiteSpace(config.Id))
                {
                    errors.Add($"Analogue configuration '{label}' must have an id.");
                }
                else if (!configIds.Add(config.Id.Trim()))
                {
                    errors.Add($"Duplicate analogue configuration id '{config.Id}'.");
                }

                if (string.IsNullOrWhiteSpace(config.Name))
                {
                    errors.Add($"Analogue configuration '{config.Id}' must have a name.");
                }

                if (config.Calibration is null)
                {
                    errors.Add($"Analogue configuration '{label}' is missing its calibration.");
                }
                else
                {
                    errors.AddRange(config.Calibration.Validate().Select(error => $"Analogue configuration '{label}': {error}"));
                }
            }
        }

        return errors;
    }

    private static IReadOnlyList<string> ValidateGroup(MappingGroup group)
    {
        var errors = ValidateGroupStructure(group).ToList();
        foreach (var mapping in group.Mappings ?? new List<InputMapping>())
        {
            if (mapping is not null)
            {
                MappingProfile.ValidateMapping(mapping, errors);
            }
        }

        return errors;
    }

    private static IReadOnlyList<string> ValidateGroupStructure(MappingGroup group)
    {
        var errors = new List<string>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mapping in group.Mappings ?? new List<InputMapping>())
        {
            if (mapping is null)
            {
                errors.Add($"Mapping group '{group.Id}' contains an empty mapping entry.");
                continue;
            }

            if (!ids.Add(mapping.MappingId))
            {
                errors.Add($"Mapping group '{group.Id}' has duplicate mapping id '{mapping.MappingId}'.");
            }
        }

        return errors;
    }

    public static InputMapping CloneMapping(InputMapping mapping) => new(
        mapping.MappingId,
        mapping.SourceInputId,
        mapping.TargetAction,
        mapping.Direction,
        mapping.Enabled,
        mapping.Priority);

    /// <summary>Deep clones a reusable mapping group so callers cannot mutate stored libraries.</summary>
    public static MappingGroup CloneGroup(MappingGroup source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new MappingGroup
        {
            Id = source.Id,
            Name = source.Name,
            Mappings = source.Mappings?.Where(mapping => mapping is not null).Select(CloneMapping).ToList()
                ?? new List<InputMapping>(),
        };
    }

    /// <summary>Deep clones a reusable analogue configuration, including its calibration.</summary>
    public static AnalogConfigDefinition CloneAnalogConfig(AnalogConfigDefinition source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new AnalogConfigDefinition
        {
            Id = source.Id,
            Name = source.Name,
            Calibration = AnalogCalibrationCloning.Clone(source.Calibration),
        };
    }

    private static MouseLayoutProfile CloneMouseLayout(MouseLayoutProfile? source)
    {
        var clone = new MouseLayoutProfile();
        if (source is null)
        {
            return clone;
        }

        foreach (var pair in source.PartOverrides)
        {
            clone.PartOverrides[pair.Key] = pair.Value;
        }

        foreach (var hidden in source.HiddenControls)
        {
            clone.HiddenControls.Add(hidden);
        }

        return clone;
    }

    private static List<MappingContext> CloneContexts(IEnumerable<MappingContext>? contexts)
    {
        var clone = new List<MappingContext>();
        if (contexts is null)
        {
            return clone;
        }

        foreach (var context in contexts)
        {
            if (context is null)
            {
                continue;
            }

            clone.Add(new MappingContext
            {
                Id = context.Id,
                Name = context.Name,
                Priority = context.Priority,
                Enabled = context.Enabled,
                Activation = context.Activation,
                Modifiers = context.Modifiers.ToList(),
                RequiredStates = context.RequiredStates,
                Mappings = context.Mappings.Select(CloneMapping).ToList(),
            });
        }

        return clone;
    }

    private readonly record struct SourceKey(string DeviceId, InputKind Kind, int NativeCode, string SemanticId, int SubIndex)
    {
        public static SourceKey From(PhysicalInputId source) => new(
            (source.DeviceId ?? string.Empty).Trim().ToLowerInvariant(),
            source.InputKind,
            source.NativeCode,
            (source.SemanticId ?? string.Empty).Trim().ToLowerInvariant(),
            source.SubIndex);
    }
}

/// <summary>Result of comparing two mapping profiles, including composition metadata.</summary>
public sealed class MappingComparisonResult
{
    public MappingComparisonResult(IReadOnlyList<string> differences)
    {
        Differences = differences;
    }

    public IReadOnlyList<string> Differences { get; }

    public bool HasDifferences => Differences.Count > 0;
}

/// <summary>
/// Compares two authored or resolved mapping profiles by metadata, composition references,
/// contexts, analogue calibration and per-source mapping definitions. Ordering of the
/// mapping dictionary is normalized by source, so import/export round trips do not produce
/// spurious differences.
/// </summary>
public static class MappingCompositionComparer
{
    public static MappingComparisonResult Compare(
        MappingProfile left,
        MappingProfile right,
        string leftLabel = "left",
        string rightLabel = "right")
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        var differences = new List<string>();

        CompareValue(differences, leftLabel, rightLabel, "name", left.Name, right.Name);
        CompareValue(differences, leftLabel, rightLabel, "keyboard layout", left.KeyboardLayoutId, right.KeyboardLayoutId);
        CompareValue(differences, leftLabel, rightLabel, "controller layout", left.ControllerVisualLayoutId, right.ControllerVisualLayoutId);
        CompareValue(differences, leftLabel, rightLabel, "parent profile", left.ParentProfileId ?? string.Empty, right.ParentProfileId ?? string.Empty);
        CompareValue(differences, leftLabel, rightLabel, "analogue config", left.AnalogConfigId ?? string.Empty, right.AnalogConfigId ?? string.Empty);

        var leftGroups = left.MappingGroupIds ?? new List<string>();
        var rightGroups = right.MappingGroupIds ?? new List<string>();
        if (!leftGroups.SequenceEqual(rightGroups, StringComparer.OrdinalIgnoreCase))
        {
            differences.Add(
                $"mapping groups differ: {leftLabel}=[{string.Join(", ", leftGroups)}] {rightLabel}=[{string.Join(", ", rightGroups)}]");
        }

        var leftCalibration = JsonSerializer.Serialize(left.AnalogCalibration ?? new AnalogCalibrationProfile());
        var rightCalibration = JsonSerializer.Serialize(right.AnalogCalibration ?? new AnalogCalibrationProfile());
        if (!string.Equals(leftCalibration, rightCalibration, StringComparison.Ordinal))
        {
            differences.Add("analogue calibration differs");
        }

        var leftContexts = ContextSignature(left);
        var rightContexts = ContextSignature(right);
        if (!string.Equals(leftContexts, rightContexts, StringComparison.Ordinal))
        {
            differences.Add($"mapping contexts differ ({leftLabel}: {left.Contexts.Count}, {rightLabel}: {right.Contexts.Count})");
        }

        var leftBySource = left.Mappings
            .GroupBy(mapping => SourceLabel(mapping.SourceInputId))
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);
        var rightBySource = right.Mappings
            .GroupBy(mapping => SourceLabel(mapping.SourceInputId))
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        foreach (var pair in leftBySource.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!rightBySource.TryGetValue(pair.Key, out var other))
            {
                differences.Add($"only in {leftLabel}: {pair.Key} -> {TargetLabel(pair.Value)}");
                continue;
            }

            CompareMapping(differences, leftLabel, rightLabel, pair.Key, pair.Value, other);
        }

        foreach (var pair in rightBySource.OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase))
        {
            if (!leftBySource.ContainsKey(pair.Key))
            {
                differences.Add($"only in {rightLabel}: {pair.Key} -> {TargetLabel(pair.Value)}");
            }
        }

        return new MappingComparisonResult(differences);
    }

    private static void CompareMapping(
        List<string> differences,
        string leftLabel,
        string rightLabel,
        string source,
        InputMapping left,
        InputMapping right)
    {
        if (left.TargetAction != right.TargetAction)
        {
            differences.Add($"mapping target differs for {source}: {leftLabel}={TargetLabel(left)} {rightLabel}={TargetLabel(right)}");
        }

        if (left.Direction != right.Direction)
        {
            differences.Add($"mapping direction differs for {source}: {leftLabel}={left.Direction} {rightLabel}={right.Direction}");
        }

        if (left.Enabled != right.Enabled)
        {
            differences.Add($"mapping enabled differs for {source}: {leftLabel}={left.Enabled} {rightLabel}={right.Enabled}");
        }

        if (left.Priority != right.Priority)
        {
            differences.Add($"mapping priority differs for {source}: {leftLabel}={left.Priority} {rightLabel}={right.Priority}");
        }
    }

    private static void CompareValue(
        List<string> differences,
        string leftLabel,
        string rightLabel,
        string field,
        string left,
        string right)
    {
        if (!string.Equals(left, right, StringComparison.Ordinal))
        {
            differences.Add($"{field} differs: {leftLabel}='{left}' {rightLabel}='{right}'");
        }
    }

    private static string ContextSignature(MappingProfile profile)
    {
        return string.Join("|", profile.Contexts.Select(context => string.Join(
            ";",
            context.Id,
            context.Name,
            context.Priority,
            context.Enabled,
            context.Activation,
            context.RequiredStates,
            string.Join(",", context.Modifiers),
            string.Join(",", context.Mappings
                .OrderBy(mapping => SourceLabel(mapping.SourceInputId), StringComparer.OrdinalIgnoreCase)
                .Select(mapping => $"{SourceLabel(mapping.SourceInputId)}={TargetLabel(mapping)}:{mapping.Enabled}:{mapping.Direction}:{mapping.Priority}")))));
    }

    private static string SourceLabel(PhysicalInputId source) =>
        $"{source.DeviceId}:{source.SemanticId ?? $"{source.InputKind}:{source.NativeCode}:{source.SubIndex}"}";

    private static string TargetLabel(InputMapping mapping) =>
        $"{mapping.TargetAction.Type}:{mapping.TargetAction.SemanticId ?? mapping.TargetAction.Label ?? mapping.TargetAction.ControlId.ToString()}"
        + (mapping.TargetAction.AxisInversion ? " [inverted]" : string.Empty);
}
