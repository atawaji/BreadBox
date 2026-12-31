namespace Bread.Application.Tests;

using System.Diagnostics;
using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Input;
using Bread.Core.Macros;
using Bread.Core.Profiles;

public class BreadHostMacroTests
{
    private static PhysicalInputId KeyId(InputKey key) =>
        new("keyboard", InputKind.Key, (int)key, $"Key.{key}");

    private static void AddDefaultDevices(HostFixture fixture)
    {
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
    }

    private static ManualTimer AnalogTimer(HostFixture fixture) =>
        Assert.Single(fixture.Time.ActiveTimers, timer => timer.Period == TimeSpan.FromMilliseconds(8));

    private static MacroDefinition Macro(
        string id = "macro-a",
        string name = "Macro A",
        InputKey trigger = InputKey.None,
        MacroTriggerMode mode = MacroTriggerMode.Press,
        string? profileId = null,
        uint slotNumber = MacroDefinition.AnySlot,
        int repeatCount = 1,
        int maxRepetitions = 10,
        MacroStep[]? steps = null) => new()
    {
        Id = id,
        Name = name,
        TriggerKey = trigger,
        TriggerMode = mode,
        ProfileId = profileId,
        SlotNumber = slotNumber,
        RepeatCount = repeatCount,
        MaxRepetitions = maxRepetitions,
        Steps = steps is { Length: > 0 } ? steps.ToList() : new List<MacroStep> { KeyStep(InputKey.A, 50) },
    };

    private static MacroStep[] Steps(params MacroStep[] steps) => steps;

    private static MacroStep KeyStep(InputKey key, double durationMs, double delayMs = 0) => new()
    {
        Kind = MacroStepKind.KeyPress,
        Key = key,
        DurationMs = durationMs,
        DelayMs = delayMs,
    };

    private static MacroStep MouseClick(InputKey button, double durationMs) => new()
    {
        Kind = MacroStepKind.MouseButtonClick,
        Key = button,
        DurationMs = durationMs,
    };

    private static MacroStep MouseMove(double dx, double dy, double durationMs) => new()
    {
        Kind = MacroStepKind.MouseMove,
        DeltaX = dx,
        DeltaY = dy,
        DurationMs = durationMs,
    };

    private static string SemanticFor(XboxButton button) => button switch
    {
        XboxButton.A => "Pad.FaceSouth",
        XboxButton.B => "Pad.FaceEast",
        XboxButton.X => "Pad.FaceWest",
        XboxButton.Y => "Pad.FaceNorth",
        XboxButton.LeftBumper => "Pad.LeftShoulder",
        XboxButton.RightBumper => "Pad.RightShoulder",
        XboxButton.Back => "Pad.MenuBack",
        XboxButton.Start => "Pad.MenuStart",
        XboxButton.Guide => "Pad.SystemGuide",
        XboxButton.LeftThumb => "Pad.LeftStickClick",
        XboxButton.RightThumb => "Pad.RightStickClick",
        _ => throw new ArgumentOutOfRangeException(nameof(button)),
    };

    private static InputMapping KeyButton(string id, InputKey key, XboxButton button) =>
        new(
            id,
            KeyId(key),
            new TargetAction(TargetActionType.VirtualGamepadButton, (uint)button, button.ToString())
            {
                SemanticId = SemanticFor(button),
            },
            MappingDirection.KeyboardToGamepad);

    private static InputMapping MouseToButton(string id, InputKey mouseButton, XboxButton button) =>
        new(
            id,
            MouseControls.ButtonSource(mouseButton, MouseControls.DeviceId),
            new TargetAction(TargetActionType.VirtualGamepadButton, (uint)button, button.ToString())
            {
                SemanticId = SemanticFor(button),
            },
            MappingDirection.MouseToGamepad);

    private static MappingProfile Profile(string id, params InputMapping[] mappings)
    {
        var profile = new MappingProfile(
            id,
            id,
            AnsiKeyboardLayout.LayoutId,
            XboxControllerLayout.LayoutId);
        foreach (var mapping in mappings)
        {
            profile.AddOrUpdate(mapping);
        }

        return profile;
    }

    // ---------- Options ----------

    [Fact]
    public void Options_ValidateMacroPathAndConcurrencyLimit()
    {
        using var fixture = new HostFixture();
        var badPath = new BreadHostOptions
        {
            PresetsFilePath = fixture.Options.PresetsFilePath,
            GameProfilesFilePath = fixture.Options.GameProfilesFilePath,
            MappingProfilesFilePath = fixture.Options.MappingProfilesFilePath,
            TrajectoriesFilePath = fixture.Options.TrajectoriesFilePath,
            MacrosFilePath = " ",
            EmulationManagerOptions = fixture.Options.EmulationManagerOptions,
        };
        Assert.Throws<ArgumentException>(() => fixture.CreateHost(badPath));

        var badLimit = new BreadHostOptions
        {
            PresetsFilePath = fixture.Options.PresetsFilePath,
            GameProfilesFilePath = fixture.Options.GameProfilesFilePath,
            MappingProfilesFilePath = fixture.Options.MappingProfilesFilePath,
            TrajectoriesFilePath = fixture.Options.TrajectoriesFilePath,
            MacrosFilePath = fixture.Options.MacrosFilePath,
            MaxConcurrentMacros = 0,
            EmulationManagerOptions = fixture.Options.EmulationManagerOptions,
        };
        Assert.Throws<ArgumentOutOfRangeException>(() => fixture.CreateHost(badLimit));
    }

    // ---------- Library ----------

    [Fact]
    public void Library_SaveDeleteAndReloadRoundTrip()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using (var host = fixture.CreateHost())
        {
            var saved = new List<object>();
            host.MacrosChanged += (_, _) => saved.Add(new object());

            Assert.False(host.TrySaveMacro(new MacroDefinition { Id = "bad", Name = "", Steps = new List<MacroStep>() }, out var error));
            Assert.Contains("name", error, StringComparison.OrdinalIgnoreCase);

            var macro = Macro(id: "macro-a", name: "Combo", trigger: InputKey.F5, mode: MacroTriggerMode.Hold);
            Assert.True(host.TrySaveMacro(macro, out error), error);
            Assert.Equal(string.Empty, error);
            Assert.Single(saved);
            Assert.Single(host.Macros);
            Assert.True(File.Exists(fixture.Options.MacrosFilePath));

            Assert.False(host.TryDeleteMacro("missing", out error));
            Assert.Contains("not found", error, StringComparison.OrdinalIgnoreCase);
        }

        using (var reloaded = fixture.CreateHost())
        {
            var stored = Assert.Single(reloaded.Macros);
            Assert.Equal("macro-a", stored.Id);
            Assert.Equal("Combo", stored.Name);
            Assert.Equal(InputKey.F5, stored.TriggerKey);
            Assert.Equal(MacroTriggerMode.Hold, stored.TriggerMode);

            Assert.True(reloaded.TryDeleteMacro("macro-a", out var error), error);
            Assert.Empty(reloaded.Macros);
        }

        using (var third = fixture.CreateHost())
        {
            Assert.Empty(third.Macros);
        }
    }

    [Fact]
    public void Library_LoadsBackupWhenMainFileCorruptAndFallsBackEmptyWhenUnrecoverable()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using (var host = fixture.CreateHost())
        {
            Assert.True(host.TrySaveMacro(Macro(id: "first", name: "First"), out _));
            Assert.True(host.TrySaveMacro(Macro(id: "second", name: "Second"), out _));
        }

        // Backup holds the first save; main holds both. Corrupt the main file.
        File.WriteAllText(fixture.Options.MacrosFilePath, "{ corrupt");
        using (var recovered = fixture.CreateHost())
        {
            Assert.True(recovered.MacrosRecoveredFromBackup);
            var macro = Assert.Single(recovered.Macros);
            Assert.Equal("first", macro.Id);
        }

        File.WriteAllText(fixture.Options.MacrosFilePath, "{ corrupt");
        File.WriteAllText(MacroLibraryStore.GetBackupPath(fixture.Options.MacrosFilePath), "still corrupt");
        using (var fallback = fixture.CreateHost())
        {
            Assert.Empty(fallback.Macros);
            Assert.False(fallback.MacrosRecoveredFromBackup);
            Assert.True(fallback.TrySaveMacro(Macro(id: "fresh", name: "Fresh"), out var error), error);
            Assert.Single(fallback.Macros);
        }
    }

    [Fact]
    public void Library_ExportImportMergeAndReplace()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        host.MacrosChanged += (_, _) => { };
        Assert.True(host.TrySaveMacro(Macro(id: "a", name: "Alpha"), out _));
        Assert.True(host.TryExportMacros(out var json, out var error), error);
        Assert.Contains("Alpha", json, StringComparison.Ordinal);

        // Invalid import is rejected without touching the library.
        Assert.False(host.TryImportMacros("{ not json", replaceExisting: true, out var imported, out error));
        Assert.Equal(0, imported);
        Assert.Contains("could not be imported", error, StringComparison.OrdinalIgnoreCase);
        Assert.Single(host.Macros);

        // Replacing with an empty library is valid and clears the list.
        Assert.True(host.TryImportMacros(
            MacroLibraryStore.ToJson(new MacroLibraryDocument { Macros = new List<MacroDefinition>() }),
            replaceExisting: true,
            out imported,
            out error), error);
        Assert.Equal(0, imported);
        Assert.Empty(host.Macros);

        var incoming = MacroLibraryStore.ToJson(new MacroLibraryDocument
        {
            Macros = new List<MacroDefinition>
            {
                Macro(id: "a", name: "Alpha imported"),
                Macro(id: "b", name: "Beta"),
            },
        });
        Assert.True(host.TryImportMacros(incoming, replaceExisting: false, out imported, out error), error);
        Assert.Equal(2, imported);
        Assert.Equal(2, host.Macros.Count);

        // Merging an updated "a" and a new "c" replaces a and adds c, keeping b.
        var merged = MacroLibraryStore.ToJson(new MacroLibraryDocument
        {
            Macros = new List<MacroDefinition>
            {
                Macro(id: "a", name: "Alpha v2"),
                Macro(id: "c", name: "Gamma"),
            },
        });
        Assert.True(host.TryImportMacros(merged, replaceExisting: false, out imported, out error), error);
        Assert.Equal(2, imported);
        Assert.Equal(new[] { "Alpha v2", "Beta", "Gamma" }, host.Macros.Select(macro => macro.Name));

        Assert.True(host.TryImportMacros(
            MacroLibraryStore.ToJson(new MacroLibraryDocument
            {
                Macros = new List<MacroDefinition> { Macro(id: "z", name: "Zeta") },
            }),
            replaceExisting: true,
            out imported,
            out error), error);
        Assert.Equal(1, imported);
        Assert.Equal("Zeta", Assert.Single(host.Macros).Name);
        Assert.Equal("Zeta", Assert.Single(fixture.CreateHost().Macros).Name);
    }

    // ---------- Manual run / scope / pause / cancel ----------

    [Fact]
    public void TryStartMacro_RequiresEmulationValidDefinitionAndScope()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var macro = Macro(id: "macro-a", name: "Combo", slotNumber: 1);
        Assert.True(host.TrySaveMacro(macro, out _));

        Assert.False(host.TryStartMacro("macro-a", out var error));
        Assert.Equal("Start emulation before running a macro.", error);

        host.StartEmulation();
        Assert.False(host.TryStartMacro("missing", out error));
        Assert.Contains("not found", error, StringComparison.OrdinalIgnoreCase);

        host.SetSelectedSlot(1);
        var otherProfile = Profile("other-profile");
        host.SaveMappingProfile(otherProfile);
        Assert.True(host.TrySaveMacro(Macro(id: "bound", name: "Bound", profileId: "other-profile"), out _));
        Assert.False(host.TryStartMacro("bound", out error));
        Assert.Contains("not bound", error, StringComparison.OrdinalIgnoreCase);

        // Slot 1 macro is in scope on slot 1.
        Assert.True(host.TryStartMacro("macro-a", out error), error);
        Assert.Single(host.ActiveMacros);
    }

    [Fact]
    public void ManualMacro_DrivesMappedGamepadOutputThenReleases()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        try
        {
            var profile = host.ActiveMappingProfile;
            profile.AddOrUpdate(KeyButton("a-to-south", InputKey.A, XboxButton.A));
            host.SaveMappingProfile(profile);
            Assert.True(host.TrySaveMacro(Macro(id: "combo", name: "Combo", steps: Steps(KeyStep(InputKey.A, 100))), out var error), error);

            host.StartEmulation();
            var gamepad = Assert.IsType<FakeVirtualGamepad>(Assert.Single(host.EmulationManager.Slots).Gamepad);
            var timer = AnalogTimer(fixture);
            var runEvents = new List<MacroRunChangedEventArgs>();
            host.MacroRunChanged += (_, e) => runEvents.Add(e);

            Assert.True(host.TryStartMacro("combo", out error), error);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.Equal(MacroSchedulerEventKind.Started, runEvents[0].Events[0].Kind);
            Assert.Equal("combo", Assert.Single(host.ActiveMacros).MacroId);

            fixture.Time.Advance(TimeSpan.FromMilliseconds(50));
            timer.Fire();
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));

            fixture.Time.Advance(TimeSpan.FromMilliseconds(60));
            timer.Fire();
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.Empty(host.ActiveMacros);
            var stopped = Assert.Single(runEvents[^1].Events);
            Assert.Equal(MacroSchedulerEventKind.Stopped, stopped.Kind);
            Assert.Equal(MacroStopReason.Completed, stopped.Reason);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public void ManualMacro_MouseButtonOverlaySurvivesStalePhysicalEntry()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var mouse = fixture.Monitor.MiceList[0];
        var profile = host.ActiveMappingProfile;
        profile.AddOrUpdate(MouseToButton("lmb-to-b", InputKey.MouseLeftButton, XboxButton.B));
        host.SaveMappingProfile(profile);
        Assert.True(host.TrySaveMacro(Macro(id: "click", name: "Click", steps: Steps(MouseClick(InputKey.MouseLeftButton, 100))), out _));
        host.StartEmulation();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(Assert.Single(host.EmulationManager.Slots).Gamepad);
        var timer = AnalogTimer(fixture);

        // Physical press and release leaves an unpressed mouse entry in the snapshot.
        fixture.Monitor.RaiseInput(mouse, InputKey.MouseLeftButton, true);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.B));
        fixture.Monitor.RaiseInput(mouse, InputKey.MouseLeftButton, false);
        Assert.False(gamepad.GetButtonState((uint)XboxButton.B));

        Assert.True(host.TryStartMacro("click", out var error), error);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.B));

        fixture.Time.Advance(TimeSpan.FromMilliseconds(110));
        timer.Fire();
        Assert.False(gamepad.GetButtonState((uint)XboxButton.B));
        Assert.Empty(host.ActiveMacros);
    }

    [Fact]
    public void ManualMacro_MouseMoveStepFeedsAnalogRuntime()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var profile = host.ActiveMappingProfile;
        profile.MouseStick = new MouseStickOptions
        {
            TargetStick = AnalogStickId.Right,
            Deadzone = 0,
            CenterDecay = 0,
        };
        profile.AnalogCalibration = new AnalogCalibrationProfile
        {
            LeftStick = new AnalogStickCalibration { RadialDeadzone = 0 },
            RightStick = new AnalogStickCalibration { RadialDeadzone = 0 },
        };
        host.SaveMappingProfile(profile);
        Assert.True(host.TrySaveMacro(Macro(id: "sweep", name: "Sweep", steps: Steps(MouseMove(10000, 0, 100))), out _));
        host.StartEmulation();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(Assert.Single(host.EmulationManager.Slots).Gamepad);
        var timer = AnalogTimer(fixture);

        Assert.True(host.TryStartMacro("sweep", out var error), error);
        fixture.Time.Advance(TimeSpan.FromMilliseconds(50));
        timer.Fire();

        Assert.True(gamepad.GetAxisState((uint)XboxAxis.Rx) > 0, "Expected the macro mouse movement to drive the right stick.");
        Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.X));
    }

    [Fact]
    public void TriggerKeys_StartPressToggleAndHoldMacrosWithinScopeOnly()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var keyboard = fixture.Monitor.KeyboardsList[0];
        ConfigureProfile(host);
        static void ConfigureProfile(BreadHost host)
        {
            var active = host.ActiveMappingProfile;
            active.AddOrUpdate(new InputMapping(
                "a-button",
                new PhysicalInputId("keyboard", InputKind.Key, (int)InputKey.A, "Key.A"),
                new TargetAction(TargetActionType.VirtualGamepadButton, (uint)XboxButton.A, "A")
                {
                    SemanticId = "Pad.FaceSouth",
                },
                MappingDirection.KeyboardToGamepad));
            host.SaveMappingProfile(active);
        }

        Assert.True(host.TrySaveMacro(Macro(id: "press", name: "Press", trigger: InputKey.F5, mode: MacroTriggerMode.Press, steps: Steps(KeyStep(InputKey.A, 100))), out _));
        Assert.True(host.TrySaveMacro(Macro(id: "toggle", name: "Toggle", trigger: InputKey.F6, mode: MacroTriggerMode.Toggle, steps: Steps(KeyStep(InputKey.A, 1_000))), out _));
        Assert.True(host.TrySaveMacro(Macro(id: "hold", name: "Hold", trigger: InputKey.F7, mode: MacroTriggerMode.Hold, steps: Steps(KeyStep(InputKey.A, 1_000))), out _));
        Assert.True(host.TrySaveMacro(Macro(id: "other", name: "Other", trigger: InputKey.F8, profileId: "elsewhere"), out _));
        Assert.True(host.TrySaveMacro(Macro(id: "otherslot", name: "OtherSlot", trigger: InputKey.F9, slotNumber: 2), out _));

        host.StartEmulation();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(Assert.Single(host.EmulationManager.Slots).Gamepad);
        var timer = AnalogTimer(fixture);
        var reasons = new List<MacroStopReason>();
        host.MacroRunChanged += (_, e) =>
        {
            foreach (var runEvent in e.Events)
            {
                if (runEvent.Reason is { } reason)
                {
                    reasons.Add(reason);
                }
            }
        };

        fixture.Monitor.RaiseInput(keyboard, InputKey.F5, true);
        Assert.Equal("press", Assert.Single(host.ActiveMacros).MacroId);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));

        // Hold-triggered macro starts on key down and stops on release.
        fixture.Monitor.RaiseInput(keyboard, InputKey.F7, true);
        Assert.Equal(2, host.ActiveMacros.Count);
        fixture.Monitor.RaiseInput(keyboard, InputKey.F7, false);
        Assert.Equal("press", Assert.Single(host.ActiveMacros).MacroId);
        Assert.Contains(MacroStopReason.TriggerReleased, reasons);

        // Toggle starts and stops on consecutive presses.
        fixture.Monitor.RaiseInput(keyboard, InputKey.F6, true);
        Assert.Equal(2, host.ActiveMacros.Count);
        fixture.Monitor.RaiseInput(keyboard, InputKey.F6, false);
        fixture.Monitor.RaiseInput(keyboard, InputKey.F6, true);
        Assert.Equal("press", Assert.Single(host.ActiveMacros).MacroId);
        Assert.Contains(MacroStopReason.ToggledOff, reasons);
        fixture.Monitor.RaiseInput(keyboard, InputKey.F6, false);

        // Out-of-scope triggers never start.
        fixture.Monitor.RaiseInput(keyboard, InputKey.F8, true);
        fixture.Monitor.RaiseInput(keyboard, InputKey.F9, true);
        Assert.Equal("press", Assert.Single(host.ActiveMacros).MacroId);

        // Press macro completes on the timer.
        fixture.Time.Advance(TimeSpan.FromMilliseconds(200));
        timer.Fire();
        Assert.Empty(host.ActiveMacros);
        Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.Contains(MacroStopReason.Completed, reasons);
    }

    [Fact]
    public void PauseResumeAndCancelDriveOverlayAndErrors()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var profile = host.ActiveMappingProfile;
        profile.AddOrUpdate(KeyButton("a-south", InputKey.A, XboxButton.A));
        host.SaveMappingProfile(profile);
        Assert.True(host.TrySaveMacro(Macro(id: "run", name: "Run", steps: Steps(KeyStep(InputKey.A, 100))), out _));
        host.StartEmulation();
        var gamepad = Assert.IsType<FakeVirtualGamepad>(Assert.Single(host.EmulationManager.Slots).Gamepad);

        Assert.False(host.TryPauseMacro("run", out var error));
        Assert.Contains("not running", error, StringComparison.OrdinalIgnoreCase);
        Assert.False(host.TryResumeMacro("run", out error));

        Assert.True(host.TryStartMacro("run", out error), error);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.False(host.TryStartMacro("run", out error));
        Assert.Contains("already running", error, StringComparison.OrdinalIgnoreCase);

        Assert.True(host.TryPauseMacro("run", out error), error);
        Assert.True(Assert.Single(host.ActiveMacros).IsPaused);
        Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.False(host.TryPauseMacro("run", out error));
        Assert.Contains("already paused", error, StringComparison.OrdinalIgnoreCase);

        Assert.True(host.TryResumeMacro("run", out error), error);
        Assert.False(Assert.Single(host.ActiveMacros).IsPaused);
        Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.False(host.TryResumeMacro("run", out error));
        Assert.Contains("not paused", error, StringComparison.OrdinalIgnoreCase);

        Assert.True(host.CancelActiveMacro("run"));
        Assert.Empty(host.ActiveMacros);
        Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
        Assert.False(host.CancelActiveMacro("run"));
    }

    [Fact]
    public void ConcurrencyLimit_BlocksExtraRunsAndCancelNullStopsAll()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var options = new BreadHostOptions
        {
            PresetsFilePath = fixture.Options.PresetsFilePath,
            GameProfilesFilePath = fixture.Options.GameProfilesFilePath,
            MappingProfilesFilePath = fixture.Options.MappingProfilesFilePath,
            TrajectoriesFilePath = fixture.Options.TrajectoriesFilePath,
            MacrosFilePath = fixture.Options.MacrosFilePath,
            MaxConcurrentMacros = 1,
            GameProfilePollInterval = fixture.Options.GameProfilePollInterval,
            EmulationManagerOptions = fixture.Options.EmulationManagerOptions,
        };
        using var host = fixture.CreateHost(options);
        Assert.Equal(1, host.MaxConcurrentMacros);
        Assert.True(host.TrySaveMacro(Macro(id: "a", name: "A", steps: Steps(KeyStep(InputKey.A, 500))), out _));
        Assert.True(host.TrySaveMacro(Macro(id: "b", name: "B", steps: Steps(KeyStep(InputKey.B, 500))), out _));
        host.StartEmulation();

        Assert.True(host.TryStartMacro("a", out var error), error);
        Assert.False(host.TryStartMacro("b", out error));
        Assert.Contains("Concurrent macro limit (1) reached.", error);
        Assert.Single(host.ActiveMacros);

        Assert.True(host.CancelActiveMacro());
        Assert.Empty(host.ActiveMacros);
        Assert.True(host.TryStartMacro("b", out error), error);
    }

    [Fact]
    public void RunLifecycle_CancelsOnEmulationStopSlotChangeProfileChangeDeviceRemovalAndDispose()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        try
        {
            var profile = host.ActiveMappingProfile;
            profile.AddOrUpdate(KeyButton("a-south", InputKey.A, XboxButton.A));
            host.SaveMappingProfile(profile);
            host.SaveMappingProfile(Profile("second-profile"));
            Assert.True(host.TrySaveMacro(Macro(id: "run", name: "Run", steps: Steps(KeyStep(InputKey.A, 5_000))), out _));
            host.StartEmulation();
            var gamepad = Assert.IsType<FakeVirtualGamepad>(Assert.Single(host.EmulationManager.Slots).Gamepad);
            var reasons = new List<MacroStopReason>();
            host.MacroRunChanged += (_, e) =>
            {
                foreach (var runEvent in e.Events)
                {
                    if (runEvent.Reason is { } reason)
                    {
                        reasons.Add(reason);
                    }
                }
            };

            // Emulation stop.
            Assert.True(host.TryStartMacro("run", out var error), error);
            host.StopEmulation();
            Assert.Empty(host.ActiveMacros);
            Assert.Contains(MacroStopReason.EmulationStopped, reasons);
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));

            // Selected slot change.
            Assert.True(host.AddSlot());
            Assert.True(host.SelectDevicesForSlot(2, TestDevices.CreateKeyboard(2), TestDevices.CreateMouse(12)));
            host.StartEmulation();
            Assert.True(host.TryStartMacro("run", out error), error);
            Assert.True(host.SetSelectedSlot(2));
            Assert.Empty(host.ActiveMacros);
            Assert.Contains(MacroStopReason.ScopeChanged, reasons);
            Assert.True(host.SetSelectedSlot(1));

            // Profile assignment change on the selected slot.
            Assert.True(host.TryStartMacro("run", out error), error);
            Assert.True(host.AssignMappingProfileToSlot(1, "second-profile"));
            Assert.Empty(host.ActiveMacros);
            Assert.Contains(MacroStopReason.ScopeChanged, reasons);
            Assert.True(host.AssignMappingProfileToSlot(1, "default"));

            // Device removal for the selected slot.
            Assert.True(host.TryStartMacro("run", out error), error);
            var slotKeyboard = host.EmulationManager.Slots.First().Keyboard;
            fixture.Monitor.RaiseDeviceChanged(slotKeyboard, isRemoved: true);
            Assert.Empty(host.ActiveMacros);
            Assert.Contains(MacroStopReason.DeviceRemoved, reasons);

            // Editing or deleting a macro cancels its active run.
            host.StopEmulation();
            Assert.True(host.SelectDevicesForSlot(1, fixture.Monitor.KeyboardsList[0], fixture.Monitor.MiceList[0]));
            host.StartEmulation();
            Assert.True(host.TryStartMacro("run", out error), error);
            Assert.True(host.TrySaveMacro(Macro(id: "run", name: "Run v2", steps: Steps(KeyStep(InputKey.A, 5_000))), out error), error);
            Assert.Empty(host.ActiveMacros);
            Assert.Contains(MacroStopReason.Replaced, reasons);

            Assert.True(host.TryStartMacro("run", out error), error);
            Assert.True(host.TryDeleteMacro("run", out error), error);
            Assert.Empty(host.ActiveMacros);
            Assert.Contains(MacroStopReason.Cancelled, reasons);
        }
        finally
        {
            host.Dispose();
        }

        // Dispose with an active run must not throw and must release outputs.
        using var fixture2 = new HostFixture();
        AddDefaultDevices(fixture2);
        var host2 = fixture2.CreateHost();
        Assert.True(host2.TrySaveMacro(Macro(id: "run", name: "Run", steps: Steps(KeyStep(InputKey.A, 5_000))), out _));
        host2.StartEmulation();
        Assert.True(host2.TryStartMacro("run", out var startError), startError);
        host2.Dispose();
        Assert.False(host2.IsMacroRecording);
    }

    // ---------- Recording ----------

    [Fact]
    public void Recording_RequiresStoppedEmulationAndCapturesWithoutSaving()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var keyboard = fixture.Monitor.KeyboardsList[0];
        var mouse = fixture.Monitor.MiceList[0];
        var changed = 0;
        host.MacroRecordingChanged += (_, _) => changed++;

        host.StartEmulation();
        Assert.False(host.TryStartMacroRecording(out var error));
        Assert.Equal("Stop emulation before recording a macro.", error);
        host.StopEmulation();

        Assert.True(host.TryStartMacroRecording(out error), error);
        Assert.True(host.IsMacroRecording);
        Assert.False(host.TryStartMacroRecording(out error));
        Assert.Contains("already active", error, StringComparison.OrdinalIgnoreCase);

        fixture.Monitor.RaiseInput(keyboard, InputKey.A, true);
        fixture.Time.Advance(TimeSpan.FromMilliseconds(40));
        fixture.Monitor.RaiseInput(keyboard, InputKey.A, false);
        fixture.Monitor.RaiseInput(mouse, InputKey.MouseLeftButton, true);
        fixture.Time.Advance(TimeSpan.FromMilliseconds(20));
        fixture.Monitor.RaiseInput(mouse, InputKey.MouseLeftButton, false);
        fixture.Monitor.RaiseMouseMovement(mouse, 10, -4, fixture.Time.Timestamp + Ms(10));
        Assert.True(host.MacroRecordingStepCount >= 2);
        Assert.True(host.MacroRecordingElapsedMs >= 40);

        fixture.Time.Advance(TimeSpan.FromMilliseconds(50));
        var draft = host.StopMacroRecording();
        Assert.NotNull(draft);
        Assert.False(host.IsMacroRecording);
        Assert.Equal(0, host.LastMacroRecordingDroppedEvents);
        Assert.Contains(draft!.Steps, step => step.Kind == MacroStepKind.KeyPress && step.Key == InputKey.A);
        Assert.Contains(draft.Steps, step => step.Kind == MacroStepKind.MouseButtonClick && step.Key == InputKey.MouseLeftButton);
        Assert.Contains(draft.Steps, step => step.Kind == MacroStepKind.MouseMove && step.DeltaX == 10 && step.DeltaY == -4);
        Assert.Empty(draft.Validate());

        // The draft is not auto-saved.
        Assert.Empty(host.Macros);
        Assert.False(File.Exists(fixture.Options.MacrosFilePath));
        Assert.Equal(2, changed);

        // Cancel discards.
        Assert.True(host.TryStartMacroRecording(out error), error);
        fixture.Monitor.RaiseInput(keyboard, InputKey.B, true);
        fixture.Monitor.RaiseInput(keyboard, InputKey.B, false);
        Assert.True(host.CancelMacroRecording());
        Assert.False(host.IsMacroRecording);
        Assert.Null(host.StopMacroRecording());
        Assert.False(host.CancelMacroRecording());
    }

    private static long Ms(double milliseconds) => (long)(milliseconds * Stopwatch.Frequency / 1000.0);

    [Fact]
    public void Recording_IgnoresDevicesOutsideSelectedSlotScope()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var otherKeyboard = TestDevices.CreateKeyboard(2);
        var otherMouse = TestDevices.CreateMouse(12);
        fixture.Monitor.KeyboardsList.Add(otherKeyboard);
        fixture.Monitor.MiceList.Add(otherMouse);
        using var host = fixture.CreateHost();
        var ownKeyboard = fixture.Monitor.KeyboardsList[0];
        var ownMouse = fixture.Monitor.MiceList[0];
        Assert.True(host.SelectDevicesForSlot(1, ownKeyboard, ownMouse));
        Assert.True(host.TryStartMacroRecording(out var error), error);

        fixture.Monitor.RaiseInput(otherKeyboard, InputKey.A, true);
        fixture.Monitor.RaiseInput(otherKeyboard, InputKey.A, false);
        fixture.Monitor.RaiseInput(otherMouse, InputKey.MouseRightButton, true);
        fixture.Monitor.RaiseInput(otherMouse, InputKey.MouseRightButton, false);
        fixture.Monitor.RaiseMouseMovement(otherMouse, 50, 50, fixture.Time.Timestamp);
        Assert.Equal(0, host.MacroRecordingStepCount);

        fixture.Monitor.RaiseInput(ownKeyboard, InputKey.C, true);
        fixture.Monitor.RaiseInput(ownKeyboard, InputKey.C, false);
        fixture.Time.Advance(TimeSpan.FromMilliseconds(10));
        var draft = host.StopMacroRecording();
        Assert.NotNull(draft);
        Assert.All(draft!.Steps.Where(step => step.Kind == MacroStepKind.KeyPress), step => Assert.Equal(InputKey.C, step.Key));
        Assert.DoesNotContain(draft.Steps, step => step.Kind == MacroStepKind.MouseButtonClick || step.Kind == MacroStepKind.MouseMove);
    }

    [Fact]
    public void Recording_IgnoresZeroDeltaMouseMovement()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var mouse = fixture.Monitor.MiceList[0];
        Assert.True(host.TryStartMacroRecording(out var error), error);

        fixture.Monitor.RaiseMouseMovement(mouse, 0, 0, fixture.Time.Timestamp + Ms(5));
        fixture.Monitor.RaiseMouseMovement(mouse, 6, -3, fixture.Time.Timestamp + Ms(10));
        fixture.Monitor.RaiseMouseMovement(mouse, 0, 0, fixture.Time.Timestamp + Ms(15));
        fixture.Time.Advance(TimeSpan.FromMilliseconds(20));

        var draft = host.StopMacroRecording();
        Assert.NotNull(draft);
        var move = Assert.Single(draft!.Steps, step => step.Kind == MacroStepKind.MouseMove);
        Assert.Equal(6, move.DeltaX);
        Assert.Equal(-3, move.DeltaY);
        Assert.DoesNotContain(draft.Steps, step => step.Kind == MacroStepKind.MouseMove && step.DeltaX == 0 && step.DeltaY == 0);
    }

    [Fact]
    public void Recording_IsCancelledWhenEmulationStartsAndCannotStartWhileRunning()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var keyboard = fixture.Monitor.KeyboardsList[0];
        var recordingEvents = 0;
        host.MacroRecordingChanged += (_, _) => recordingEvents++;

        Assert.True(host.TryStartMacroRecording(out var error), error);
        fixture.Monitor.RaiseInput(keyboard, InputKey.A, true);
        fixture.Monitor.RaiseInput(keyboard, InputKey.A, false);
        Assert.True(host.IsMacroRecording);

        host.StartEmulation();
        Assert.False(host.IsMacroRecording);
        Assert.Null(host.StopMacroRecording());
        Assert.Equal(2, recordingEvents);

        Assert.False(host.TryStartMacroRecording(out error));
        Assert.Equal("Stop emulation before recording a macro.", error);

        // While a recording is active the trigger path is not active either.
        host.StopEmulation();
        Assert.True(host.TrySaveMacro(Macro(id: "trig", name: "Trig", trigger: InputKey.F5, steps: Steps(KeyStep(InputKey.A, 10))), out _));
        Assert.True(host.TryStartMacroRecording(out error), error);
        fixture.Monitor.RaiseInput(keyboard, InputKey.F5, true);
        fixture.Monitor.RaiseInput(keyboard, InputKey.F5, false);
        Assert.Empty(host.ActiveMacros);
        Assert.Equal(1, host.MacroRecordingStepCount);
    }

    [Fact]
    public void Recording_CapsDurationAndExposesDroppedCountAfterStop()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var keyboard = fixture.Monitor.KeyboardsList[0];
        Assert.True(host.TryStartMacroRecording(out var error), error);

        fixture.Monitor.RaiseInput(keyboard, InputKey.A, true, fixture.Time.Timestamp);
        fixture.Monitor.RaiseInput(keyboard, InputKey.A, false, fixture.Time.Timestamp + Ms(20));
        fixture.Time.Advance(TimeSpan.FromMilliseconds(MacroRecorder.MaxRecordingDurationMs + 1000));
        fixture.Monitor.RaiseInput(keyboard, InputKey.B, true, fixture.Time.Timestamp);
        fixture.Monitor.RaiseInput(keyboard, InputKey.B, false, fixture.Time.Timestamp + Ms(10));
        Assert.True(host.MacroRecordingDroppedEvents >= 1);

        var draft = host.StopMacroRecording();
        Assert.NotNull(draft);
        Assert.True(host.LastMacroRecordingDroppedEvents >= 1);
        Assert.DoesNotContain(draft!.Steps, step => step.Key == InputKey.B);
        Assert.Equal(0, host.MacroRecordingDroppedEvents);
    }
}
