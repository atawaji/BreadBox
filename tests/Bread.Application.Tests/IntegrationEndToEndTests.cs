namespace Bread.Application.Tests;

using Bread.Application;
using Bread.Core.Domain;
using Bread.Core.Emulation;
using Bread.Integrations.Client;
using Bread.Integrations.Protocol;

public class IntegrationEndToEndTests
{
    private static void AddDefaultDevices(HostFixture fixture)
    {
        fixture.Monitor.KeyboardsList.Add(TestDevices.CreateKeyboard(1));
        fixture.Monitor.MiceList.Add(TestDevices.CreateMouse(11));
    }

    private static BreadHostOptions CopyOptions(BreadHostOptions source, string? pipeName = null) => new()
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
        InitialSlotCount = source.InitialSlotCount,
        DefaultPresetName = source.DefaultPresetName,
        GameProfilePollInterval = source.GameProfilePollInterval,
        IntegrationGrantsFilePath = source.IntegrationGrantsFilePath,
        IntegrationPipeName = pipeName ?? source.IntegrationPipeName,
        IntegrationsAutoStart = source.IntegrationsAutoStart,
        IntegrationsTargetProcess = source.IntegrationsTargetProcess,
        IntegrationLeaseTtlMs = source.IntegrationLeaseTtlMs,
        IntegrationApprovalTimeoutMs = source.IntegrationApprovalTimeoutMs,
        IntegrationMaxStateMessagesPerSecond = source.IntegrationMaxStateMessagesPerSecond,
        IntegrationStateBurst = source.IntegrationStateBurst,
        IntegrationMaxConnections = source.IntegrationMaxConnections,
    };

    private static Dictionary<string, double> Controls(params (string Control, double Value)[] pairs) =>
        pairs.ToDictionary(pair => pair.Control, pair => pair.Value, StringComparer.Ordinal);

    private static BreadIntegrationClient CreateClient(
        string pipeName,
        string clientId,
        params string[] capabilities) =>
        new(new BreadIntegrationClientOptions
        {
            ClientId = clientId,
            RequestedCapabilities = capabilities,
            PipeName = pipeName,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            RequestTimeout = TimeSpan.FromSeconds(5),
        });

    private static async Task WaitUntilAsync(Func<bool> condition, string message, int timeoutMs = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 >= deadline)
            {
                throw new TimeoutException(message);
            }

            await Task.Delay(10);
        }
    }

    private static async Task ApprovePendingAsync(BreadHost host, string clientId)
    {
        await WaitUntilAsync(
            () => host.Integrations.GetPendingRequests().Any(request => request.ClientId == clientId),
            $"No pending approval request appeared for {clientId}.");
        var pending = host.Integrations.GetPendingRequests()
            .Single(request => request.ClientId == clientId);
        Assert.True(await host.Integrations.ApproveAsync(pending.RequestId));
    }

    [Fact]
    public async Task ApprovedClient_AppliesStateToHostAndReportsSnapshot()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));

            await using var client = CreateClient(
                fixture.Options.IntegrationPipeName,
                "e2e-pad",
                Capabilities.PadFull,
                Capabilities.StateRead);
            var connectTask = client.ConnectAsync();
            await ApprovePendingAsync(host, "e2e-pad");
            await connectTask.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.True(client.IsApproved);
            Assert.Contains(Capabilities.PadFull, client.GrantedCapabilities);

            await client.PingAsync();
            var snapshot = await client.GetStateAsync();
            Assert.True(snapshot.BridgeEnabled);
            Assert.True(snapshot.EmulationRunning);
            Assert.False(snapshot.TranslationPaused);
            Assert.Equal(1, snapshot.LatchedSlot);
            Assert.Equal(1, snapshot.SelectedSlot);
            Assert.Equal(1, snapshot.SlotCount);
            Assert.True(snapshot.TargetProcessGateOpen);

            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            await client.SetStateAsync(Controls(
                (Pad.FaceSouth, 1.0),
                (Pad.LeftTrigger, 1.0),
                (Pad.DPadUp, 1.0)));

            await WaitUntilAsync(
                () => gamepad.GetButtonState((uint)XboxButton.A)
                    && gamepad.GetTriggerState((uint)XboxTrigger.Left) == 255
                    && gamepad.GetDpadState() == (int)XboxDpadDirection.Up,
                "The approved client's state did not reach the virtual gamepad.");

            await client.ReleaseStateAsync();
            await WaitUntilAsync(
                () => !gamepad.GetButtonState((uint)XboxButton.A)
                    && gamepad.GetTriggerState((uint)XboxTrigger.Left) == 0
                    && gamepad.GetDpadState() == 0,
                "Releasing the client state did not clear the virtual gamepad.");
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
    public async Task DisconnectedClient_ReleasesContributedState()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));

            await using var client = CreateClient(
                fixture.Options.IntegrationPipeName,
                "e2e-disconnect",
                Capabilities.PadFull);
            var connectTask = client.ConnectAsync();
            await ApprovePendingAsync(host, "e2e-disconnect");
            await connectTask.WaitAsync(TimeSpan.FromSeconds(10));

            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);
            await client.SetStateAsync(Controls((Pad.FaceSouth, 1.0)));
            await WaitUntilAsync(
                () => gamepad.GetButtonState((uint)XboxButton.A),
                "The client state did not reach the virtual gamepad before disconnect.");

            await client.DisposeAsync();
            await WaitUntilAsync(
                () => !gamepad.GetButtonState((uint)XboxButton.A),
                "Disconnecting the client did not release its contributed state.");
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
    public async Task RevokedClient_ReleasesStateClosesConnectionAndRemovesGrant()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));

            await using var client = CreateClient(
                fixture.Options.IntegrationPipeName,
                "e2e-revoke",
                Capabilities.PadFull);
            var connectTask = client.ConnectAsync();
            await ApprovePendingAsync(host, "e2e-revoke");
            await connectTask.WaitAsync(TimeSpan.FromSeconds(10));

            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);
            await client.SetStateAsync(Controls((Pad.FaceSouth, 1.0)));
            await WaitUntilAsync(
                () => gamepad.GetButtonState((uint)XboxButton.A),
                "The client state did not reach the virtual gamepad before revoke.");

            Assert.True(File.Exists(fixture.Options.IntegrationGrantsFilePath));
            Assert.Contains(
                host.Integrations.GetGrants(),
                grant => grant.ClientId == "e2e-revoke");

            Assert.True(await host.Integrations.RevokeAsync("e2e-revoke"));

            await WaitUntilAsync(
                () => !gamepad.GetButtonState((uint)XboxButton.A),
                "Revoking the client did not release its contributed state.");
            await WaitUntilAsync(
                () => client.State == IntegrationClientState.Revoked,
                "The revoked client did not observe the revocation.");
            Assert.Equal(ApprovalReasons.Revoked, client.LastErrorCode);
            Assert.DoesNotContain(
                host.Integrations.GetGrants(),
                grant => grant.ClientId == "e2e-revoke");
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
    public async Task ApprovedGrant_PersistsAcrossHostRestart()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        var firstOptions = fixture.Options;
        var firstHost = fixture.CreateHost(firstOptions);
        try
        {
            firstHost.StartEmulation();
            Assert.True(await firstHost.SetIntegrationBridgeEnabledAsync(true));

            await using (var client = CreateClient(
                firstOptions.IntegrationPipeName,
                "e2e-persist",
                Capabilities.PadFull,
                Capabilities.StateRead))
            {
                var connectTask = client.ConnectAsync();
                await ApprovePendingAsync(firstHost, "e2e-persist");
                await connectTask.WaitAsync(TimeSpan.FromSeconds(10));
                Assert.True(client.IsApproved);
            }

            Assert.True(File.Exists(firstOptions.IntegrationGrantsFilePath));
            Assert.Contains(
                firstHost.Integrations.GetGrants(),
                grant => grant.ClientId == "e2e-persist");
        }
        finally
        {
            if (firstHost.IsEmulationStarted)
            {
                firstHost.StopEmulation();
            }

            firstHost.Dispose();
        }

        var secondOptions = CopyOptions(
            fixture.Options,
            BreadPipeName.ForUser(Environment.UserName, Guid.NewGuid().ToString("N")));
        using var secondHost = fixture.CreateHost(secondOptions);
        try
        {
            secondHost.StartEmulation();
            Assert.True(await secondHost.SetIntegrationBridgeEnabledAsync(true));

            await using var client = CreateClient(
                secondOptions.IntegrationPipeName,
                "e2e-persist",
                Capabilities.PadFull,
                Capabilities.StateRead);
            await client.ConnectAsync().WaitAsync(TimeSpan.FromSeconds(10));

            Assert.True(client.IsApproved);
            Assert.Empty(secondHost.Integrations.GetPendingRequests());

            var slot = Assert.Single(secondHost.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);
            await client.SetStateAsync(Controls((Pad.FaceSouth, 1.0)));
            await WaitUntilAsync(
                () => gamepad.GetButtonState((uint)XboxButton.A),
                "The persisted grant did not allow the client to drive the new host.");
        }
        finally
        {
            if (secondHost.IsEmulationStarted)
            {
                secondHost.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task AnalogRightBusy_IsReportedToSecondClientAndTransfersAfterRelease()
    {
        using var fixture = new HostFixture();
        AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));

            await using var first = CreateClient(
                fixture.Options.IntegrationPipeName,
                "e2e-analog-a",
                Capabilities.PadAnalogRight,
                Capabilities.StateRead);
            var firstConnect = first.ConnectAsync();
            await ApprovePendingAsync(host, "e2e-analog-a");
            await firstConnect.WaitAsync(TimeSpan.FromSeconds(10));

            await using var second = CreateClient(
                fixture.Options.IntegrationPipeName,
                "e2e-analog-b",
                Capabilities.PadAnalogRight,
                Capabilities.StateRead);
            var secondConnect = second.ConnectAsync();
            await ApprovePendingAsync(host, "e2e-analog-b");
            await secondConnect.WaitAsync(TimeSpan.FromSeconds(10));

            var slot = Assert.Single(host.EmulationManager.Slots);
            var gamepad = Assert.IsType<FakeVirtualGamepad>(slot.Gamepad);

            await first.SetStateAsync(Controls((Pad.RightStickX, 1.0)));
            await WaitUntilAsync(
                () => gamepad.GetAxisState((uint)XboxAxis.Rx) > 0,
                "The first analog-right client did not drive the right stick.");

            await second.SetStateAsync(Controls((Pad.RightStickX, -1.0)));
            await WaitUntilAsync(
                () => second.LastErrorCode == ErrorCodes.AnalogRightBusy,
                "The second analog-right client did not observe analog-right-busy.");
            Assert.True(gamepad.GetAxisState((uint)XboxAxis.Rx) > 0);

            await first.ReleaseStateAsync();
            await WaitUntilAsync(
                () => gamepad.GetAxisState((uint)XboxAxis.Rx) == 0,
                "Releasing the first client did not center the right stick.");

            await second.SetStateAsync(Controls((Pad.RightStickX, -1.0)));
            await WaitUntilAsync(
                () => gamepad.GetAxisState((uint)XboxAxis.Rx) < 0,
                "The second client could not take ownership after the release.");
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
