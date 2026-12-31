namespace Bread.Application.Tests;

using Bread.Application;
using Bread.Application.Integrations;
using Bread.Application.Settings;
using Bread.Core.Analog;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Core.Settings;
using Bread.Integrations.Protocol;

public class IntegrationsHostTests
{
    private static void AddDefaultDevices(HostFixture fixture)
    {
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
    }

    private static void AddTwoSlotDevices(HostFixture fixture)
    {
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(2));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(12));
    }

    private static BreadHostOptions CopyOptions(
        BreadHostOptions source,
        int? initialSlotCount = null,
        string? pipeName = null,
        bool? autoStart = null,
        string? targetProcess = null) => new()
    {
        PresetsFilePath = source.PresetsFilePath,
        GameProfilesFilePath = source.GameProfilesFilePath,
        MappingProfilesFilePath = source.MappingProfilesFilePath,
        TrajectoriesFilePath = source.TrajectoriesFilePath,
        MacrosFilePath = source.MacrosFilePath,
        MaxConcurrentMacros = source.MaxConcurrentMacros,
        EnableHidMasking = source.EnableHidMasking,
        HidShimOptions = source.HidShimOptions,
        SplitterOptions = source.SplitterOptions,
        EmulationManagerOptions = source.EmulationManagerOptions,
        InitialSlotCount = initialSlotCount ?? source.InitialSlotCount,
        DefaultPresetName = source.DefaultPresetName,
        GameProfilePollInterval = source.GameProfilePollInterval,
        IntegrationGrantsFilePath = source.IntegrationGrantsFilePath,
        IntegrationPipeName = pipeName ?? source.IntegrationPipeName,
        IntegrationsAutoStart = autoStart ?? source.IntegrationsAutoStart,
        IntegrationsTargetProcess = targetProcess ?? source.IntegrationsTargetProcess,
        IntegrationLeaseTtlMs = source.IntegrationLeaseTtlMs,
        IntegrationApprovalTimeoutMs = source.IntegrationApprovalTimeoutMs,
        IntegrationMaxStateMessagesPerSecond = source.IntegrationMaxStateMessagesPerSecond,
        IntegrationStateBurst = source.IntegrationStateBurst,
        IntegrationMaxConnections = source.IntegrationMaxConnections,
    };

    private static Dictionary<string, double> Controls(params (string Control, double Value)[] pairs) =>
        pairs.ToDictionary(pair => pair.Control, pair => pair.Value, StringComparer.Ordinal);

    private static string Contributor(string clientId) =>
        ControllerOutputService.IntegrationContributorPrefix + clientId;

    [Fact]
    public async Task ApplyFullPad_WhenEnabled_WritesSelectedSlotAndReleaseClears()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            Assert.True(host.IsIntegrationBridgeEnabled);
            Assert.Equal(1, host.IntegrationLatchedSlot);
            Assert.True(host.Integrations.IsEnabled);

            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            var result = host.ApplyContributorState(
                "client-a",
                new[] { Capabilities.PadFull },
                Controls(
                    (Pad.FaceSouth, 1.0),
                    (Pad.LeftTrigger, 1.0),
                    (Pad.DPadUp, 1.0),
                    (Pad.LeftStickX, 1.0)));

            Assert.True(result.Applied);
            Assert.Null(result.ErrorCode);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.Equal(255, gamepad.GetTriggerState((uint)XboxTrigger.Left));
            Assert.Equal((int)XboxDpadDirection.Up, gamepad.GetDpadState());
            Assert.Equal(short.MaxValue, gamepad.GetAxisState((uint)XboxAxis.X));
            Assert.True(slot.Output.GetButtonState(Contributor("client-a"), (uint)XboxButton.A));

            Assert.True(host.ReleaseContributorState("client-a"));
            Assert.False(host.ReleaseContributorState("client-a"));

            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.Equal(0, gamepad.GetTriggerState((uint)XboxTrigger.Left));
            Assert.Equal(0, gamepad.GetDpadState());
            Assert.Equal((short)0, gamepad.GetAxisState((uint)XboxAxis.X));
            Assert.Equal(0, slot.Output.ActiveContributorCount);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task ApplyAnalogRight_WhenEnabled_DrivesRightStickAndReleases()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            var result = host.ApplyContributorState(
                "client-analog",
                new[] { Capabilities.PadAnalogRight },
                Controls((Pad.RightStickX, 1.0), (Pad.RightStickY, 0.0)));

            Assert.True(result.Applied);
            Assert.True(gamepad.GetAxisState((uint)XboxAxis.Rx) > 0);
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Ry));
            Assert.Equal(AnalogSourceKind.External, host.AnalogRuntime.LastFrame.Motion.RightStick.Owner);
            Assert.True(host.AnalogRuntime.LastFrame.Motion.RightStick.Active);

            Assert.True(host.ReleaseContributorState("client-analog"));
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Rx));
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Ry));
            Assert.False(host.AnalogRuntime.LastFrame.Motion.RightStick.Active);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task ApplyAnalogRight_SecondClientGetsBusyAndFirstKeepsOwnership()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            var first = host.ApplyContributorState(
                "client-one",
                new[] { Capabilities.PadAnalogRight },
                Controls((Pad.RightStickX, 1.0)));
            Assert.True(first.Applied);
            Assert.True(gamepad.GetAxisState((uint)XboxAxis.Rx) > 0);

            var second = host.ApplyContributorState(
                "client-two",
                new[] { Capabilities.PadAnalogRight },
                Controls((Pad.RightStickX, -1.0)));
            Assert.False(second.Applied);
            Assert.Equal(ErrorCodes.AnalogRightBusy, second.ErrorCode);
            Assert.True(gamepad.GetAxisState((uint)XboxAxis.Rx) > 0);

            Assert.True(host.ReleaseContributorState("client-one"));
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Rx));

            var retry = host.ApplyContributorState(
                "client-two",
                new[] { Capabilities.PadAnalogRight },
                Controls((Pad.RightStickX, -1.0)));
            Assert.True(retry.Applied);
            Assert.True(gamepad.GetAxisState((uint)XboxAxis.Rx) < 0);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task ApplyFullPad_RefreshBySameClient_DoesNotPulseNeutral()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            Assert.True(host.ApplyContributorState(
                "client-refresh",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0))).Applied);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));

            var writesBefore = gamepad.ButtonWrites.Count;
            Assert.True(host.ApplyContributorState(
                "client-refresh",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0), (Pad.FaceEast, 1.0))).Applied);

            var writesAfter = gamepad.ButtonWrites.Skip(writesBefore).ToArray();
            Assert.DoesNotContain(writesAfter, write => write.Button == (uint)XboxButton.A && !write.Value);
            Assert.Contains(writesAfter, write => write.Button == (uint)XboxButton.B && write.Value);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.True(gamepad.GetButtonState((uint)XboxButton.B));
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task ApplyFullPad_WhileAnotherClientOwnsAnalogRight_ReturnsBusy()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            Assert.True(host.ApplyContributorState(
                "client-analog",
                new[] { Capabilities.PadAnalogRight },
                Controls((Pad.RightStickX, 1.0))).Applied);

            var blocked = host.ApplyContributorState(
                "client-full",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0)));
            Assert.False(blocked.Applied);
            Assert.Equal(ErrorCodes.AnalogRightBusy, blocked.ErrorCode);
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.True(gamepad.GetAxisState((uint)XboxAxis.Rx) > 0);
            Assert.True(host.ReleaseContributorState("client-analog"));
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Rx));

            var retry = host.ApplyContributorState(
                "client-full",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0)));
            Assert.True(retry.Applied);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task ApplyAnalogRight_WhileAnotherClientHoldsFullPad_ReturnsBusy()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            Assert.True(host.ApplyContributorState(
                "client-full",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0))).Applied);

            var blocked = host.ApplyContributorState(
                "client-analog",
                new[] { Capabilities.PadAnalogRight },
                Controls((Pad.RightStickX, 1.0)));
            Assert.False(blocked.Applied);
            Assert.Equal(ErrorCodes.AnalogRightBusy, blocked.ErrorCode);
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Rx));
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.False(host.ReleaseContributorState("client-analog"));

            // A second full-pad contributor is still allowed (full-pad contributors merge).
            Assert.True(host.ApplyContributorState(
                "client-full-two",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceEast, 1.0))).Applied);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.B));

            // Switching to analog-right is refused while any other full-pad client remains.
            var stillBlocked = host.ApplyContributorState(
                "client-full",
                new[] { Capabilities.PadAnalogRight },
                Controls((Pad.RightStickX, 1.0)));
            Assert.False(stillBlocked.Applied);
            Assert.Equal(ErrorCodes.AnalogRightBusy, stillBlocked.ErrorCode);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));

            Assert.True(host.ReleaseContributorState("client-full-two"));
            var allowed = host.ApplyContributorState(
                "client-full",
                new[] { Capabilities.PadAnalogRight },
                Controls((Pad.RightStickX, 1.0)));
            Assert.True(allowed.Applied);
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.True(gamepad.GetAxisState((uint)XboxAxis.Rx) > 0);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task Apply_SwitchingModes_ReleasesPreviousModeState()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            var fullPad = host.ApplyContributorState(
                "client-mode",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0)));
            Assert.True(fullPad.Applied);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));

            var analog = host.ApplyContributorState(
                "client-mode",
                new[] { Capabilities.PadAnalogRight },
                Controls((Pad.RightStickX, 1.0)));
            Assert.True(analog.Applied);
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.True(gamepad.GetAxisState((uint)XboxAxis.Rx) > 0);

            var fullPadAgain = host.ApplyContributorState(
                "client-mode",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceEast, 1.0)));
            Assert.True(fullPadAgain.Applied);
            Assert.Equal(0, gamepad.GetAxisState((uint)XboxAxis.Rx));
            Assert.True(gamepad.GetButtonState((uint)XboxButton.B));
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task Apply_WithoutWriteCapability_ReturnsCapabilityRequired()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));

            var result = host.ApplyContributorState(
                "client-read",
                new[] { Capabilities.StateRead },
                Controls((Pad.FaceSouth, 1.0)));

            Assert.False(result.Applied);
            Assert.Equal(ErrorCodes.CapabilityRequired, result.ErrorCode);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task Apply_WhenBridgeDisabled_ReturnsBridgeDisabled()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();

            var result = host.ApplyContributorState(
                "client-a",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0)));

            Assert.False(result.Applied);
            Assert.Equal(ErrorCodes.BridgeDisabled, result.ErrorCode);
            Assert.False(host.IsIntegrationBridgeEnabled);
            Assert.Null(host.IntegrationLatchedSlot);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task Apply_WhenTranslationPaused_ReturnsInvalidStateAndKeepsLatch()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            host.SetTranslationPaused(true);

            var result = host.ApplyContributorState(
                "client-a",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0)));

            Assert.False(result.Applied);
            Assert.Equal(ErrorCodes.InvalidState, result.ErrorCode);
            Assert.Equal("translation is paused.", result.Message);
            Assert.True(host.IsIntegrationBridgeEnabled);
            Assert.Equal(1, host.IntegrationLatchedSlot);

            host.SetTranslationPaused(false);
            var resumed = host.ApplyContributorState(
                "client-a",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0)));
            Assert.True(resumed.Applied);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task Apply_WhenEmulationStopped_ReturnsSlotUnavailableAndKeepsLatch()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            host.StopEmulation();

            var result = host.ApplyContributorState(
                "client-a",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0)));

            Assert.False(result.Applied);
            Assert.Equal(ErrorCodes.SlotUnavailable, result.ErrorCode);
            Assert.True(host.IsIntegrationBridgeEnabled);
            Assert.Equal(1, host.IntegrationLatchedSlot);
            Assert.False(host.GetIntegrationStateSnapshot().EmulationRunning);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task SelectedSlotChange_ReleasesStateDisablesBridgeAndClearsLatch()
    {
        using var fixture = new HostFixture();
        AddTwoSlotDevices(fixture);
        using var host = fixture.CreateHost(CopyOptions(fixture.Options, initialSlotCount: 2));
        try
        {
            Assert.True(host.SetSelectedSlot(1));
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            var slot1 = host.EmulationManager.Slots.Single(slot => slot.SlotNumber == 1);
            var slot2 = host.EmulationManager.Slots.Single(slot => slot.SlotNumber == 2);
            var gamepad1 = Assert.IsType<FakeVirtualGamepad>(slot1.Gamepad);

            Assert.True(host.ApplyContributorState(
                "client-a",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0))).Applied);
            Assert.True(gamepad1.GetButtonState((uint)XboxButton.A));

            Assert.True(host.SetSelectedSlot(2));
            await host.PendingIntegrationDisableTask;

            Assert.False(host.IsIntegrationBridgeEnabled);
            Assert.Null(host.IntegrationLatchedSlot);
            Assert.False(host.Integrations.IsEnabled);
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.A));
            Assert.Equal(0, slot1.Output.ActiveContributorCount);
            Assert.Equal(0, slot2.Output.ActiveContributorCount);

            var after = host.ApplyContributorState(
                "client-a",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0)));
            Assert.False(after.Applied);
            Assert.Equal(ErrorCodes.BridgeDisabled, after.ErrorCode);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task SlotCollectionChange_WhileEnabled_DisablesBridgeAndClearsLatch()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            Assert.True(host.ApplyContributorState(
                "client-a",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0))).Applied);

            host.StopEmulation();
            Assert.True(host.IsIntegrationBridgeEnabled);
            Assert.Equal(1, host.IntegrationLatchedSlot);

            Assert.True(host.AddSlot());
            await host.PendingIntegrationDisableTask;

            Assert.False(host.IsIntegrationBridgeEnabled);
            Assert.Null(host.IntegrationLatchedSlot);
            Assert.False(host.Integrations.IsEnabled);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task Disable_ReleasesStateAndClearsLatch()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);
            Assert.True(host.ApplyContributorState(
                "client-a",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0))).Applied);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));

            Assert.True(await host.SetIntegrationBridgeEnabledAsync(false));

            Assert.False(host.IsIntegrationBridgeEnabled);
            Assert.Null(host.IntegrationLatchedSlot);
            Assert.False(host.Integrations.IsEnabled);
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.Equal(0, slot.Output.ActiveContributorCount);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task Enable_RequiresRunningEmulationAndResumedTranslation()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            Assert.False(await host.SetIntegrationBridgeEnabledAsync(true));
            Assert.False(host.IsIntegrationBridgeEnabled);
            Assert.Null(host.IntegrationLatchedSlot);

            host.StartEmulation();
            host.SetTranslationPaused(true);
            Assert.False(await host.SetIntegrationBridgeEnabledAsync(true));
            Assert.False(host.IsIntegrationBridgeEnabled);
            Assert.Null(host.IntegrationLatchedSlot);

            host.SetTranslationPaused(false);
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            Assert.True(host.IsIntegrationBridgeEnabled);
            Assert.Equal(1, host.IntegrationLatchedSlot);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task Snapshot_ReflectsHostStateAndSurvivesDispose()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));

            var running = host.GetIntegrationStateSnapshot();
            Assert.True(running.BridgeEnabled);
            Assert.True(running.EmulationRunning);
            Assert.False(running.TranslationPaused);
            Assert.Equal(1, running.LatchedSlot);
            Assert.Equal(1, running.SelectedSlot);
            Assert.Equal(1, running.SlotCount);
            Assert.True(running.TargetProcessGateOpen);

            host.SetTranslationPaused(true);
            var paused = host.GetIntegrationStateSnapshot();
            Assert.True(paused.TranslationPaused);
            Assert.True(paused.BridgeEnabled);
            Assert.Equal(1, paused.LatchedSlot);
            host.SetTranslationPaused(false);

            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);
            Assert.True(host.ApplyContributorState(
                "client-a",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0))).Applied);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));

            host.Dispose();

            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.False(host.ReleaseContributorState("client-a"));
            var disposed = host.GetIntegrationStateSnapshot();
            Assert.False(disposed.BridgeEnabled);
            Assert.Null(disposed.LatchedSlot);
        }
        finally
        {
            host.Dispose();
        }
    }

    [Fact]
    public async Task FullPadContributor_UsesPriorityAndMagnitudeMerge()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            // Local contributor priority (100) beats the integration contributor (200) on a tie,
            // while a larger integration magnitude wins regardless of priority.
            slot.Output.SetAxis("local", (uint)XboxAxis.X, 8000);
            Assert.True(host.ApplyContributorState(
                "client-priority",
                new[] { Capabilities.PadFull },
                Controls((Pad.LeftStickX, 0.5))).Applied);
            Assert.Equal((short)16384, gamepad.GetAxisState((uint)XboxAxis.X));

            slot.Output.SetAxis("local", (uint)XboxAxis.X, 16384);
            Assert.Equal((short)16384, gamepad.GetAxisState((uint)XboxAxis.X));

            slot.Output.SetAxis("local", (uint)XboxAxis.X, 32767);
            Assert.Equal(short.MaxValue, gamepad.GetAxisState((uint)XboxAxis.X));

            slot.Output.SetButton("local", (uint)XboxButton.B, true);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.B));
            Assert.True(host.ReleaseContributorState("client-priority"));
            Assert.True(gamepad.GetButtonState((uint)XboxButton.B));
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task AutoStart_WhenEmulationStarts_EnablesBridgeAndLatchesSlot()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost(CopyOptions(
            fixture.Options,
            autoStart: true,
            targetProcess: "game.exe"));
        try
        {
            host.StartEmulation();
            await host.PendingIntegrationEnableTask;

            Assert.True(host.IsIntegrationBridgeEnabled);
            Assert.Equal(1, host.IntegrationLatchedSlot);
            Assert.True(host.Integrations.IsEnabled);
            Assert.Equal("game.exe", host.Integrations.GetStatus().TargetProcess);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task AutoStart_WithoutTargetProcess_DoesNotEnableBridge()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost(CopyOptions(fixture.Options, autoStart: true));
        try
        {
            host.StartEmulation();
            await host.PendingIntegrationEnableTask;

            Assert.False(host.IsIntegrationBridgeEnabled);
            Assert.Null(host.IntegrationLatchedSlot);
            Assert.False(host.Integrations.IsEnabled);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public void SetIntegrationsTargetProcess_UpdatesBridgeLive()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();

        host.SetIntegrationsTargetProcess("  game.exe  ");
        Assert.Equal("game.exe", host.Integrations.GetStatus().TargetProcess);

        host.SetIntegrationsTargetProcess(null);
        Assert.Equal(string.Empty, host.Integrations.GetStatus().TargetProcess);
    }

    [Fact]
    public void SettingsService_MapsIntegrationPreferencesToHostOptionsAndHost()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var baseOptions = fixture.Options;
        var settings = new AppSettings();
        settings.Integrations.AutoStart = true;
        settings.Integrations.TargetProcess = "game.exe";

        var options = SettingsService.CreateHostOptions(baseOptions, settings);

        Assert.Equal(baseOptions.IntegrationGrantsFilePath, options.IntegrationGrantsFilePath);
        Assert.Equal(baseOptions.IntegrationPipeName, options.IntegrationPipeName);
        Assert.Equal(baseOptions.IntegrationLeaseTtlMs, options.IntegrationLeaseTtlMs);
        Assert.Equal(baseOptions.IntegrationApprovalTimeoutMs, options.IntegrationApprovalTimeoutMs);
        Assert.Equal(baseOptions.IntegrationMaxStateMessagesPerSecond, options.IntegrationMaxStateMessagesPerSecond);
        Assert.Equal(baseOptions.IntegrationStateBurst, options.IntegrationStateBurst);
        Assert.Equal(baseOptions.IntegrationMaxConnections, options.IntegrationMaxConnections);
        Assert.True(options.IntegrationsAutoStart);
        Assert.Equal("game.exe", options.IntegrationsTargetProcess);

        Assert.Null(SettingsService.ApplyToHost(host, settings));
        Assert.Equal("game.exe", host.Integrations.GetStatus().TargetProcess);

        var previous = new AppSettings();
        var next = new AppSettings();
        next.Integrations.AutoStart = true;
        next.Integrations.TargetProcess = "game.exe";
        Assert.False(SettingsService.RequiresRestart(previous, next));
    }

    [Fact]
    public void BreadHostOptions_DefaultGrantsPath_UsesGrantStoreFileName()
    {
        var options = new BreadHostOptions();

        Assert.Equal(
            Path.Combine(BreadHostOptions.DefaultDataDirectory, "integrations", IntegrationGrantStore.FileName),
            options.IntegrationGrantsFilePath);
        Assert.EndsWith("integration-grants.json", options.IntegrationGrantsFilePath);
    }

    [Fact]
    public async Task SlotChange_ConcurrentEnable_KeepsHostFlagBridgeAndLatchConsistent()
    {
        using var fixture = new HostFixture();
        AddTwoSlotDevices(fixture);
        using var host = fixture.CreateHost(CopyOptions(fixture.Options, initialSlotCount: 2));
        try
        {
            Assert.True(host.SetSelectedSlot(1));
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));

            // The slot change clears the latch and queues the bridge disable; the enable is
            // issued on another task while that disable is still in flight.
            Assert.True(host.SetSelectedSlot(2));
            var enableTask = Task.Run(() => host.SetIntegrationBridgeEnabledAsync(true));

            var enabled = await enableTask.WaitAsync(TimeSpan.FromSeconds(10));
            await host.PendingIntegrationDisableTask.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.True(enabled);
            Assert.Equal(host.IsIntegrationBridgeEnabled, host.Integrations.IsEnabled);
            Assert.True(host.IsIntegrationBridgeEnabled);
            Assert.Equal(2, host.IntegrationLatchedSlot);
            var snapshot = host.GetIntegrationStateSnapshot();
            Assert.True(snapshot.BridgeEnabled);
            Assert.Equal(2, snapshot.LatchedSlot);

            var slot2 = host.EmulationManager.Slots.Single(slot => slot.SlotNumber == 2);
            var gamepad2 = Assert.IsType<FakeVirtualGamepad>(slot2.Gamepad);
            Assert.True(host.ApplyContributorState(
                "client-a",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0))).Applied);
            Assert.True(gamepad2.GetButtonState((uint)XboxButton.A));
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task PauseDuringBlockedEnable_RollsBackEnableAndLeavesHostAndBridgeConsistent()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var transport = new FakeExternalInputTransport
        {
            StartBlocker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        using var host = fixture.CreateHost(integrationTransport: transport);
        try
        {
            host.StartEmulation();

            var enableTask = host.SetIntegrationBridgeEnabledAsync(true);
            await transport.StartEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(host.IsIntegrationBridgeEnabled);
            Assert.Equal(1, host.IntegrationLatchedSlot);
            Assert.False(host.Integrations.IsEnabled);

            // Pausing releases contributed state and notifies the bridge, which raises Changed
            // while the bridge is still starting (IsEnabled is false). That notification must
            // not clear the in-flight host latch; the enable re-checks pause once it completes.
            host.SetTranslationPaused(true);
            Assert.True(host.IsIntegrationBridgeEnabled);
            Assert.Equal(1, host.IntegrationLatchedSlot);
            Assert.False(host.Integrations.IsEnabled);

            transport.StartBlocker.TrySetResult();
            var enabled = await enableTask.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.False(enabled);
            Assert.False(host.IsIntegrationBridgeEnabled);
            Assert.Null(host.IntegrationLatchedSlot);
            Assert.False(host.Integrations.IsEnabled);
            var snapshot = host.GetIntegrationStateSnapshot();
            Assert.False(snapshot.BridgeEnabled);
            Assert.Null(snapshot.LatchedSlot);
            Assert.True(snapshot.TranslationPaused);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task SlotChangeDuringBlockedEnable_RollsBackInFlightEnableAndQueuedDisableLeavesConsistentState()
    {
        using var fixture = new HostFixture();
        AddTwoSlotDevices(fixture);
        var transport = new FakeExternalInputTransport
        {
            StartBlocker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        using var host = fixture.CreateHost(
            CopyOptions(fixture.Options, initialSlotCount: 2),
            integrationTransport: transport);
        try
        {
            Assert.True(host.SetSelectedSlot(1));
            host.StartEmulation();

            var enableTask = host.SetIntegrationBridgeEnabledAsync(true);
            await transport.StartEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(host.IsIntegrationBridgeEnabled);
            Assert.Equal(1, host.IntegrationLatchedSlot);

            // The slot change clears the host latch while the enable is still starting and
            // queues its bridge disable behind the lifecycle gate the enable holds.
            Assert.True(host.SetSelectedSlot(2));
            Assert.False(host.IsIntegrationBridgeEnabled);
            Assert.Null(host.IntegrationLatchedSlot);

            transport.StartBlocker.TrySetResult();
            var enabled = await enableTask.WaitAsync(TimeSpan.FromSeconds(10));
            await host.PendingIntegrationDisableTask.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.False(enabled);
            Assert.False(host.IsIntegrationBridgeEnabled);
            Assert.Null(host.IntegrationLatchedSlot);
            Assert.False(host.Integrations.IsEnabled);
            var snapshot = host.GetIntegrationStateSnapshot();
            Assert.False(snapshot.BridgeEnabled);
            Assert.Null(snapshot.LatchedSlot);
            Assert.Equal(2, snapshot.SelectedSlot);
            Assert.Equal(2, snapshot.SlotCount);

            // The rolled-back enable does not poison a fresh enable on the new slot.
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            Assert.True(host.IsIntegrationBridgeEnabled);
            Assert.Equal(2, host.IntegrationLatchedSlot);
            Assert.True(host.Integrations.IsEnabled);
            Assert.Equal(2, transport.StartCount);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task TargetProcessChangeDuringBlockedEnable_KeepsInFlightLatchAndEnableCommits()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var transport = new FakeExternalInputTransport
        {
            StartBlocker = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        using var host = fixture.CreateHost(integrationTransport: transport);
        try
        {
            host.StartEmulation();

            var enableTask = host.SetIntegrationBridgeEnabledAsync(true);
            await transport.StartEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

            // SetIntegrationsTargetProcess raises Changed unconditionally while the bridge is
            // still starting; the in-flight latch must survive and the enable must commit.
            host.SetIntegrationsTargetProcess("game.exe");
            Assert.True(host.IsIntegrationBridgeEnabled);
            Assert.Equal(1, host.IntegrationLatchedSlot);

            transport.StartBlocker.TrySetResult();
            var enabled = await enableTask.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.True(enabled);
            Assert.True(host.IsIntegrationBridgeEnabled);
            Assert.Equal(1, host.IntegrationLatchedSlot);
            Assert.True(host.Integrations.IsEnabled);
            var snapshot = host.GetIntegrationStateSnapshot();
            Assert.True(snapshot.BridgeEnabled);
            Assert.Equal(1, snapshot.LatchedSlot);
            Assert.False(snapshot.TargetProcessGateOpen);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task FaultRaisedAfterStartCommit_SettlesWithHostFlagClearedAndBridgeDisabled()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var transport = new FakeExternalInputTransport();
        transport.AfterStartAsync = () =>
            transport.RaiseFaulted(new IOException("simulated listener fault"));
        using var host = fixture.CreateHost(integrationTransport: transport);
        try
        {
            host.StartEmulation();

            // The transport faults as its start returns, so the fault lands in the commit tail:
            // the enable either observes IsEnabled == false and rolls back, or it commits and
            // the bridge Changed reconciles the host state. Either way the settled state must
            // agree once both the enable and the fault handling have completed.
            var enableTask = host.SetIntegrationBridgeEnabledAsync(true);
            await enableTask.WaitAsync(TimeSpan.FromSeconds(10));
            await host.Integrations.PendingFaultTask.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.False(host.Integrations.IsEnabled);
            Assert.False(host.IsIntegrationBridgeEnabled);
            Assert.Null(host.IntegrationLatchedSlot);
            Assert.Equal(host.IsIntegrationBridgeEnabled, host.Integrations.IsEnabled);
            var snapshot = host.GetIntegrationStateSnapshot();
            Assert.False(snapshot.BridgeEnabled);
            Assert.Null(snapshot.LatchedSlot);

            var refused = host.ApplyContributorState(
                "client-a",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0)));
            Assert.False(refused.Applied);
            Assert.Equal(ErrorCodes.BridgeDisabled, refused.ErrorCode);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task ThrowingPropertyChangedSubscriber_DoesNotAbortEnableOrStrandLatch()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(BreadHost.IsIntegrationBridgeEnabled)
                    or nameof(BreadHost.IntegrationLatchedSlot))
                {
                    throw new InvalidOperationException("subscriber failure");
                }
            };

            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));

            Assert.True(host.IsIntegrationBridgeEnabled);
            Assert.Equal(1, host.IntegrationLatchedSlot);
            Assert.True(host.Integrations.IsEnabled);

            Assert.True(await host.SetIntegrationBridgeEnabledAsync(false));
            Assert.False(host.IsIntegrationBridgeEnabled);
            Assert.Null(host.IntegrationLatchedSlot);
            Assert.False(host.Integrations.IsEnabled);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task Snapshot_TargetProcessGateOpen_ReflectsBridgeGateState()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));

            fixture.Processes.ProcessNames.Add("game.exe");
            host.SetIntegrationsTargetProcess("game.exe");
            Assert.True(host.GetIntegrationStateSnapshot().TargetProcessGateOpen);

            // The poll timer closes the gate once the target process is gone.
            fixture.Processes.ProcessNames.Clear();
            fixture.Time.FireAll();
            Assert.False(host.GetIntegrationStateSnapshot().TargetProcessGateOpen);

            fixture.Processes.ProcessNames.Add("game.exe");
            fixture.Time.FireAll();
            Assert.True(host.GetIntegrationStateSnapshot().TargetProcessGateOpen);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task TransportFault_ReconcilesHostStateReleasesContributionAndAllowsReenable()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var transport = new FakeExternalInputTransport();
        using var host = fixture.CreateHost(integrationTransport: transport);
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            Assert.True(host.Integrations.IsEnabled);

            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);
            Assert.True(host.ApplyContributorState(
                "client-a",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0))).Applied);
            Assert.True(gamepad.GetButtonState((uint)XboxButton.A));

            // A listener fault disables the bridge on its own; the host must reconcile from
            // the bridge Changed notification instead of keeping a stale enable and latch.
            transport.RaiseFaulted(new IOException("simulated listener fault"));
            await host.Integrations.PendingFaultTask.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.False(host.Integrations.IsEnabled);
            Assert.False(host.IsIntegrationBridgeEnabled);
            Assert.Null(host.IntegrationLatchedSlot);
            var snapshot = host.GetIntegrationStateSnapshot();
            Assert.False(snapshot.BridgeEnabled);
            Assert.Null(snapshot.LatchedSlot);
            Assert.False(gamepad.GetButtonState((uint)XboxButton.A));
            Assert.Equal(0, slot.Output.ActiveContributorCount);

            var refused = host.ApplyContributorState(
                "client-a",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0)));
            Assert.False(refused.Applied);
            Assert.Equal(ErrorCodes.BridgeDisabled, refused.ErrorCode);

            // The fast path must not short-circuit on a stale host flag: re-enabling restarts.
            Assert.True(
                await host.SetIntegrationBridgeEnabledAsync(true),
                "enable failed: " + host.Integrations.GetStatus().LastError);
            Assert.True(host.IsIntegrationBridgeEnabled);
            Assert.True(host.Integrations.IsEnabled);
            Assert.Equal(1, host.IntegrationLatchedSlot);
            Assert.True(host.GetIntegrationStateSnapshot().BridgeEnabled);
            Assert.Equal(2, transport.StartCount);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task SettingsService_Save_AppliesAutoStartAndTargetLive()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            var service = new SettingsService(fixture.Temp.File("settings.json"));
            var candidate = new AppSettings();
            candidate.Integrations.AutoStart = true;
            candidate.Integrations.TargetProcess = "  game.exe  ";

            var result = service.Save(candidate, host);

            Assert.True(result.Success);
            Assert.False(result.RestartRequired);
            Assert.Equal("game.exe", host.Integrations.GetStatus().TargetProcess);

            host.StartEmulation();
            await host.PendingIntegrationEnableTask.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.True(host.IsIntegrationBridgeEnabled);
            Assert.Equal(1, host.IntegrationLatchedSlot);
            Assert.True(host.Integrations.IsEnabled);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task SetIntegrationsAutoStart_AndTargetProcess_DriveAutoStartGate()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.SetIntegrationsAutoStart(true);
            host.StartEmulation();
            await host.PendingIntegrationEnableTask.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(host.IsIntegrationBridgeEnabled);

            host.StopEmulation();
            host.SetIntegrationsTargetProcess("game.exe");
            host.StartEmulation();
            await host.PendingIntegrationEnableTask.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(host.IsIntegrationBridgeEnabled);
            Assert.Equal(1, host.IntegrationLatchedSlot);
            Assert.True(host.Integrations.IsEnabled);

            host.SetIntegrationsAutoStart(false);
            host.StopEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(false));
            host.StartEmulation();
            await host.PendingIntegrationEnableTask.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(host.IsIntegrationBridgeEnabled);
            Assert.False(host.Integrations.IsEnabled);
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task Release_ResolvesSlotBeforeRemovingEntry_AndSlotChangeReleasesEveryContributor()
    {
        using var fixture = new HostFixture();
        AddTwoSlotDevices(fixture);
        using var host = fixture.CreateHost(CopyOptions(fixture.Options, initialSlotCount: 2));
        try
        {
            Assert.True(host.SetSelectedSlot(1));
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            var slot1 = host.EmulationManager.Slots.Single(slot => slot.SlotNumber == 1);
            var gamepad1 = Assert.IsType<FakeVirtualGamepad>(slot1.Gamepad);

            Assert.True(host.ApplyContributorState(
                "client-a",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceSouth, 1.0))).Applied);
            Assert.True(host.ApplyContributorState(
                "client-b",
                new[] { Capabilities.PadFull },
                Controls((Pad.FaceEast, 1.0))).Applied);
            Assert.True(gamepad1.GetButtonState((uint)XboxButton.A));
            Assert.True(gamepad1.GetButtonState((uint)XboxButton.B));

            // Releasing one client removes only its own entry and releases only its contributor.
            Assert.True(host.ReleaseContributorState("client-a"));
            Assert.False(host.ReleaseContributorState("client-a"));
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.A));
            Assert.True(gamepad1.GetButtonState((uint)XboxButton.B));

            // The slot invalidation resolves the old slot and releases the remaining contributor
            // before its entry is dropped.
            Assert.True(host.SetSelectedSlot(2));
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.A));
            Assert.False(gamepad1.GetButtonState((uint)XboxButton.B));
            Assert.Equal(0, slot1.Output.ActiveContributorCount);
            Assert.False(host.ReleaseContributorState("client-b"));
            await host.PendingIntegrationDisableTask.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }
}
