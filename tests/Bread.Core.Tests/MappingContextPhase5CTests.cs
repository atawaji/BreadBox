namespace Bread.Core.Tests;

using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Core.Input;

public class MappingContextPhase5CTests
{
    private static PhysicalInputId KeyId(InputKey key) =>
        new("keyboard", InputKind.Key, (int)key, $"Key.{key}");

    private static TargetAction Button(string semantic, string label, uint id) =>
        new(TargetActionType.VirtualGamepadButton, id, label) { SemanticId = semantic };

    private static InputMapping KeyMapping(string id, InputKey key, string semantic, string label, uint controlId, bool enabled = true, int priority = 0) =>
        new(id, KeyId(key), Button(semantic, label, controlId), MappingDirection.KeyboardToGamepad, enabled, priority);

    private static MappingProfile ProfileWithContexts()
    {
        var profile = new MappingProfile("ctx", "Contexts", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.AddOrUpdate(KeyMapping("base-k", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A));
        profile.Contexts.Add(new MappingContext
        {
            Id = "sprint",
            Name = "Sprint layer",
            Priority = 10,
            Activation = MappingContextActivationKind.ModifiersHeld,
            Modifiers = { InputKey.LeftShift },
            Mappings =
            {
                KeyMapping("sprint-k", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A, priority: 20),
                KeyMapping("sprint-l", InputKey.L, "Pad.FaceEast", "B", (uint)XboxButton.B),
            },
        });
        return profile;
    }

    [Fact]
    public void Resolver_ModifierHeldOverridesBaseSourceAndRestoresBaseWhenReleased()
    {
        var profile = ProfileWithContexts();
        var baseResolution = MappingContextResolver.Resolve(profile, new MappingContextInput());
        Assert.True(baseResolution.IsBaseContext);
        var baseMapping = Assert.Single(baseResolution.EffectiveMappings);
        Assert.Equal("base-k", baseMapping.MappingId);

        var held = MapContextResolverHeld(InputKey.LeftShift);
        var active = MappingContextResolver.Resolve(profile, new MappingContextInput(held));
        Assert.Equal("sprint", active.ActiveContextId);
        Assert.Equal("Sprint layer", active.ActiveContextName);
        Assert.Equal(2, active.EffectiveMappings.Count);
        Assert.DoesNotContain(active.EffectiveMappings, m => m.MappingId == "base-k");
        Assert.Contains(active.EffectiveMappings, m => m.MappingId == "sprint-k" && m.Priority == 20);
        Assert.Contains(active.EffectiveMappings, m => m.MappingId == "sprint-l");
        Assert.Single(active.OverriddenMappingIds, "base-k");
    }

    [Fact]
    public void Resolver_PriorityWinsAndTieIsDocumentedDeterministic()
    {
        var profile = new MappingProfile("p", "P", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.Contexts.Add(new MappingContext
        {
            Id = "low",
            Name = "Low",
            Priority = 1,
            Activation = MappingContextActivationKind.ModifiersHeld,
            Modifiers = { InputKey.LeftShift },
            Mappings = { KeyMapping("low-a", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A) },
        });
        var high = new MappingContext
        {
            Id = "high",
            Name = "High",
            Priority = 20,
            Activation = MappingContextActivationKind.ModifiersHeld,
            Modifiers = { InputKey.LeftControl },
            Mappings = { KeyMapping("high-x", InputKey.K, "Pad.FaceWest", "X", (uint)XboxButton.X) },
        };
        var tie = new MappingContext
        {
            Id = "tie",
            Name = "Tie",
            Priority = 20,
            Activation = MappingContextActivationKind.ModifiersHeld,
            Modifiers = { InputKey.LeftAlt },
            Mappings = { KeyMapping("tie-y", InputKey.K, "Pad.FaceNorth", "Y", (uint)XboxButton.Y) },
        };
        profile.Contexts.Add(high);
        profile.Contexts.Add(tie);

        var held = MapContextResolverHeld(InputKey.LeftShift, InputKey.LeftControl, InputKey.LeftAlt);
        var all = MappingContextResolver.Resolve(profile, new MappingContextInput(held));
        Assert.Equal(new[] { "high", "tie", "low" }, all.ActiveContextIds);
        Assert.Equal("high-x", Assert.Single(all.EffectiveMappings).MappingId);
        Assert.Contains(all.Diagnostics, d => d.Contains("high", StringComparison.Ordinal) && d.Contains("tie", StringComparison.Ordinal));

        high.Enabled = false;
        var withoutHigh = MappingContextResolver.Resolve(profile, new MappingContextInput(held));
        Assert.Equal("tie-y", Assert.Single(withoutHigh.EffectiveMappings).MappingId);
    }

    [Fact]
    public void Resolver_DisabledContextMappingDisablesInheritedSource()
    {
        var profile = ProfileWithContexts();
        profile.Contexts[0].Mappings[0] = KeyMapping("sprint-off", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A, enabled: false);
        var held = MapContextResolverHeld(InputKey.LeftShift);

        var resolution = MappingContextResolver.Resolve(profile, new MappingContextInput(held));

        var mapping = Assert.Single(resolution.EffectiveMappings, m => m.MappingId == "sprint-off");
        Assert.False(mapping.Enabled);
        Assert.DoesNotContain(resolution.EffectiveMappings, m => m.MappingId == "base-k");
    }

    [Fact]
    public void Resolver_ApplicationStateContextActivatesOnlyWhenAllRequiredStatesPresent()
    {
        var profile = new MappingProfile("p", "P", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.Contexts.Add(new MappingContext
        {
            Id = "game",
            Name = "In game",
            Activation = MappingContextActivationKind.ApplicationState,
            RequiredStates = MappingApplicationStates.EmulationRunning | MappingApplicationStates.GameProfileActive,
            Mappings = { KeyMapping("game-k", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A) },
        });

        Assert.True(MappingContextResolver.Resolve(profile, new MappingContextInput(ApplicationStates: MappingApplicationStates.EmulationRunning)).IsBaseContext);
        var active = MappingContextResolver.Resolve(
            profile,
            new MappingContextInput(ApplicationStates: MappingApplicationStates.EmulationRunning | MappingApplicationStates.GameProfileActive | MappingApplicationStates.CaptureRunning));
        Assert.Equal("game", active.ActiveContextId);
    }

    [Fact]
    public void Controller_ToggleActivatesOnChordPressAndClearsOnCancelFocusLossAndDeactivate()
    {
        var profile = new MappingProfile("p", "P", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.Contexts.Add(new MappingContext
        {
            Id = "toggle",
            Name = "Toggle",
            Activation = MappingContextActivationKind.Toggle,
            Modifiers = { InputKey.CapsLock },
            Mappings = { KeyMapping("toggle-k", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A) },
        });
        var controller = new MappingContextController(profile);

        var first = controller.Update(MapContextResolverHeld(InputKey.CapsLock), MappingApplicationStates.EmulationRunning);
        Assert.Equal("toggle", first.ActiveContextId);
        var stillHeld = controller.Update(MapContextResolverHeld(InputKey.CapsLock), MappingApplicationStates.EmulationRunning);
        Assert.Equal("toggle", stillHeld.ActiveContextId);
        var released = controller.Update(MapContextResolverHeld(), MappingApplicationStates.EmulationRunning);
        Assert.Equal("toggle", released.ActiveContextId);
        var secondPress = controller.Update(MapContextResolverHeld(InputKey.CapsLock), MappingApplicationStates.EmulationRunning);
        Assert.True(secondPress.IsBaseContext); // toggled off

        controller.Update(MapContextResolverHeld(), MappingApplicationStates.EmulationRunning);
        Assert.Equal("toggle", controller.Update(MapContextResolverHeld(InputKey.CapsLock), MappingApplicationStates.EmulationRunning).ActiveContextId);
        Assert.Equal("toggle", controller.Update(MapContextResolverHeld(), MappingApplicationStates.EmulationRunning).ActiveContextId);
        Assert.True(controller.Cancel().IsBaseContext);
        Assert.Empty(controller.ToggledContextIds);

        controller.Update(MapContextResolverHeld(InputKey.CapsLock), MappingApplicationStates.EmulationRunning);
        var lostFocus = controller.Update(MapContextResolverHeld(InputKey.CapsLock), MappingApplicationStates.EmulationRunning, isFocused: false);
        Assert.True(lostFocus.IsBaseContext);
        Assert.True(controller.Deactivate().IsBaseContext);
    }

    [Fact]
    public void Validation_ReportsContextErrors()
    {
        var profile = new MappingProfile("p", "P", AnsiKeyboardLayout.LayoutId, XboxControllerLayout.LayoutId);
        profile.Contexts.Add(new MappingContext
        {
            Id = "dup",
            Name = "One",
            Priority = 150,
            Activation = MappingContextActivationKind.ModifiersHeld,
            Modifiers = { },
            Mappings = { KeyMapping("a", InputKey.K, "Pad.FaceSouth", "A", (uint)XboxButton.A), KeyMapping("b", InputKey.K, "Pad.FaceEast", "B", (uint)XboxButton.B) },
        });
        profile.Contexts.Add(new MappingContext
        {
            Id = "DUP",
            Name = "",
            Activation = MappingContextActivationKind.ApplicationState,
            RequiredStates = MappingApplicationStates.None,
        });

        var errors = profile.Validate();

        Assert.Contains(errors, e => e.Contains("Duplicate mapping context id", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("must list at least one modifier", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("more than once", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("priority 150", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("must have a name", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("at least one application state", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Store_RoundTripsContextsAtSchemaFiveAndLegacyHasNone()
    {
        using var temp = new TempDirectory();
        var store = new MappingProfileStore(temp.File("mapping_profiles.json"));
        var profile = ProfileWithContexts();
        store.Save(new[] { profile });

        var json = File.ReadAllText(store.FilePath);
        Assert.Contains($"\"schemaVersion\": {MappingProfileStore.CurrentSchemaVersion}", json);
        Assert.Contains("\"contexts\"", json);
        var loaded = Assert.Single(store.Load());
        var context = Assert.Single(loaded.Contexts);
        Assert.Equal("sprint", context.Id);
        Assert.Equal(MappingContextActivationKind.ModifiersHeld, context.Activation);
        Assert.Equal(new[] { InputKey.LeftShift }, context.Modifiers);
        Assert.Equal(2, context.Mappings.Count);
        Assert.Equal("Pad.FaceEast", context.Mappings[1].TargetAction.SemanticId);

        var legacy = MappingProfileStore.FromJson("""
            { "schemaVersion": 4, "profiles": [ { "profileId": "old", "name": "Old", "keyboardLayoutId": "ansi-104", "controllerVisualLayoutId": "xbox-360" } ] }
            """);
        Assert.Empty(Assert.Single(legacy).Contexts);
    }

    [Fact]
    public void Executor_ApplyContextReleasesStaleOutputsAndDrivesNewMapping()
    {
        var profile = ProfileWithContexts();
        var executor = new MappingExecutor(profile);
        var gamepad = new FakeVirtualGamepad(0);
        var snapshot = new InputSnapshot(
            new Dictionary<PhysicalInputId, InputValue> { [KeyId(InputKey.K)] = KeyValue(InputKey.K) },
            new Dictionary<PhysicalInputId, InputValue>(),
            1);

        executor.Apply(snapshot, gamepad);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));

        var held = MapContextResolverHeld(InputKey.LeftShift);
        var resolution = MappingContextResolver.Resolve(profile, new MappingContextInput(held));
        executor.ApplyContext(resolution);
        Assert.Equal("sprint", executor.ActiveContextId);
        var activeSnapshot = new InputSnapshot(
            new Dictionary<PhysicalInputId, InputValue>
            {
                [KeyId(InputKey.K)] = KeyValue(InputKey.K),
                [KeyId(InputKey.L)] = KeyValue(InputKey.L),
            },
            new Dictionary<PhysicalInputId, InputValue>(),
            2);
        executor.Apply(activeSnapshot, gamepad);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.True(gamepad.GetButtonState((uint)XboxButton.B));

        var baseResolution = MappingContextResolver.Resolve(profile, new MappingContextInput());
        executor.ApplyContext(baseResolution);
        Assert.Equal("base", executor.ActiveContextId);
        executor.Apply(snapshot, gamepad);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.False(gamepad.GetButtonState((uint)XboxButton.B));

        executor.ApplyContext(resolution);
        executor.Apply(activeSnapshot, gamepad);
        executor.Reset(gamepad);
        Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.False(gamepad.GetButtonState((uint)XboxButton.B));
        Assert.Equal("base", executor.ActiveContextId);

        // After reset the base mappings are active again.
        executor.Apply(snapshot, gamepad);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
    }

    private static InputValue KeyValue(InputKey key, bool pressed = true) =>
        new(KeyId(key), pressed, 0, timestampTicks: 1);

    private static HashSet<InputKey> MapContextResolverHeld(params InputKey[] keys) => new(keys);
}
