namespace Bread.Desktop.Tests;

using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Bread.Application;
using Bread.Application.Integrations;
using Bread.Application.Logging;
using Bread.Application.Settings;
using Bread.Application.Tests;
using Bread.Core.Settings;
using Bread.Desktop.Services;
using Bread.Desktop.ViewModels;

public class IntegrationsViewModelTests
{
    private sealed class NoopStartup : IStartupRegistration
    {
        public bool IsEnabled() => false;

        public bool SetEnabled(bool enabled, out string? error)
        {
            error = null;
            return true;
        }
    }

    private sealed class DispatchQueue : IDisposable
    {
        private readonly ConcurrentQueue<Action> _queue = new();

        public Action<Action> Dispatch => action => _queue.Enqueue(action);

        public int PendingCount => _queue.Count;

        public void Drain()
        {
            while (_queue.TryDequeue(out var action))
            {
                action();
            }
        }

        public void Dispose() => Drain();
    }

    private sealed class RawClient : IDisposable
    {
        private readonly NamedPipeClientStream _stream;
        private readonly StreamWriter _writer;
        private readonly StreamReader _reader;

        private RawClient(NamedPipeClientStream stream)
        {
            _stream = stream;
            _writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen: true)
            {
                NewLine = "\n",
            };
            _reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, 4096, leaveOpen: true);
        }

        public static async Task<RawClient> ConnectAsync(string pipeName)
        {
            var stream = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await stream.ConnectAsync(5000).WaitAsync(TimeSpan.FromSeconds(5));
                return new RawClient(stream);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        public void Send(string json)
        {
            _writer.Write(json + "\n");
            _writer.Flush();
        }

        public async Task<string?> ReadLineAsync(int timeoutMs = 5000)
        {
            return await _reader.ReadLineAsync().WaitAsync(TimeSpan.FromMilliseconds(timeoutMs));
        }

        public void Dispose()
        {
            _reader.Dispose();
            _writer.Dispose();
            _stream.Dispose();
        }
    }

    private static SettingsService CreateSettings(HostFixture fixture)
    {
        var service = new SettingsService(fixture.Temp.File("settings.json"));
        service.Load();
        return service;
    }

    private static bool Pump(DispatchQueue queue, Func<bool> condition, int timeoutMs = 10000)
    {
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            queue.Drain();
            if (condition())
            {
                return true;
            }

            if (stopwatch.ElapsedMilliseconds >= timeoutMs)
            {
                queue.Drain();
                return condition();
            }

            Thread.Sleep(5);
        }
    }

    private static string Hello(string clientId, string clientName, string capabilities) =>
        "{\"v\":1,\"type\":\"hello\",\"clientId\":\"" + clientId
        + "\",\"clientName\":\"" + clientName
        + "\",\"clientVersion\":\"1.0.0\",\"protocolVersion\":1,\"capabilities\":[" + capabilities + "]}";

    private static void SaveSettings(SettingsService service, BreadHost host, bool autoStart, string targetProcess)
    {
        var candidate = service.Current.Clone();
        candidate.Integrations.AutoStart = autoStart;
        candidate.Integrations.TargetProcess = targetProcess;
        var result = service.Save(candidate, host);
        Assert.True(result.Success, string.Join("; ", result.Errors));
    }

    [Fact]
    public void Constructor_ProjectsInitialStatusAndSettings()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        SaveSettings(settings, host, autoStart: true, targetProcess: "game.exe");
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();

        using var vm = new IntegrationsViewModel(host, status.Report, queue.Dispatch, settings);
        queue.Drain();

        Assert.False(vm.IsBridgeEnabled);
        Assert.False(vm.IsBusy);
        Assert.Equal("Off", vm.StateText);
        Assert.Equal(IntegrationsViewModel.SeverityNeutral, vm.StatusSeverity);
        Assert.Contains("Start emulation", vm.StateDetail);
        Assert.Equal(host.Integrations.PipeName, vm.PipeName);
        Assert.Equal("Protocol v1", vm.ProtocolVersionText);
        Assert.Equal("No slot latched", vm.TargetSlotText);
        Assert.Equal("game.exe", vm.TargetProcess);
        Assert.True(vm.AutoStart);
        Assert.True(vm.CanEditTargetProcess);
        Assert.True(vm.CanEditAutoStart);
        Assert.Equal("Enable bridge", vm.ToggleBridgeText);
        Assert.Empty(vm.ConnectedClients);
        Assert.False(vm.HasConnections);
        Assert.NotEmpty(vm.ConnectionsEmptyText);
        Assert.Empty(vm.PendingRequests);
        Assert.False(vm.HasPendingRequests);
        Assert.Empty(vm.Grants);
        Assert.False(vm.HasGrants);
        Assert.NotEmpty(vm.PendingEmptyText);
        Assert.NotEmpty(vm.GrantsEmptyText);
        Assert.True(vm.OpenIntegrationsDocsCommand.CanExecute(null));
        Assert.Equal("0 connected", vm.ConnectedClientsText);
        Assert.Equal("0 contributing", vm.AppliedClientsText);
        Assert.Equal("0 pending", vm.PendingCountText);
        Assert.Equal("0 granted", vm.GrantCountText);
        Assert.Equal("0", vm.AcceptedText);
        Assert.Equal("0", vm.CoalescedText);
        Assert.Equal("0", vm.RejectedText);
        Assert.Equal("0", vm.ExpiredLeasesText);
        Assert.Equal("0", vm.ApprovalsGrantedText);
        Assert.Equal("0", vm.ApprovalsDeniedText);
        Assert.False(vm.HasError);
        Assert.Equal("No errors reported.", vm.LastErrorText);
        // The saved target process is not running in the fixture, so its gate is closed.
        Assert.False(vm.IsGateOpen);
        Assert.Contains("game.exe", vm.GateStatusText);
        Assert.Contains("Closed", vm.GateStatusText);
        Assert.True(vm.ToggleBridgeCommand.CanExecute(null));
        Assert.True(vm.SaveTargetProcessCommand.CanExecute(null));
        Assert.True(vm.CopyPipeNameCommand.CanExecute(null));
        Assert.True(vm.RefreshCommand.CanExecute(null));
        Assert.False(vm.ApproveCommand.CanExecute(null));
        Assert.False(vm.DenyCommand.CanExecute(null));
        Assert.False(vm.RevokeCommand.CanExecute(null));
        Assert.Empty(status.Entries);
    }

    [Fact]
    public void ToggleBridge_WhenEmulationNotRunning_ReportsErrorAndStaysOff()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        using var vm = new IntegrationsViewModel(host, status.Report, queue.Dispatch, settings);

        vm.ToggleBridgeCommand.Execute(null);

        Assert.True(Pump(queue, () => !vm.IsBusy));
        Assert.False(vm.IsBridgeEnabled);
        Assert.Equal("Off", vm.StateText);
        Assert.True(status.Last.IsError);
        Assert.Contains("was not enabled", status.Last.Message);
        Assert.Contains("emulation is not running", status.Last.Message);
        Assert.True(vm.ToggleBridgeCommand.CanExecute(null));
        Assert.False(host.IsIntegrationBridgeEnabled);
    }

    [Fact]
    public void ToggleBridge_EnablesAndDisablesWithRunningEmulation()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        using var vm = new IntegrationsViewModel(host, status.Report, queue.Dispatch, settings);
        try
        {
            host.StartEmulation();

            vm.ToggleBridgeCommand.Execute(null);
            Assert.True(vm.IsBusy);
            Assert.False(vm.ToggleBridgeCommand.CanExecute(null));
            Assert.False(vm.SaveTargetProcessCommand.CanExecute(null));

            Assert.True(Pump(queue, () => !vm.IsBusy && vm.IsBridgeEnabled));
            Assert.Equal("Listening", vm.StateText);
            Assert.Equal(IntegrationsViewModel.SeveritySuccess, vm.StatusSeverity);
            Assert.Equal("Slot #1", vm.TargetSlotText);
            Assert.Equal("Disable bridge", vm.ToggleBridgeText);
            Assert.False(vm.CanEditTargetProcess);
            Assert.False(vm.SaveTargetProcessCommand.CanExecute(null));
            Assert.False(status.Last.IsError);
            Assert.Contains("enabled", status.Last.Message);
            Assert.True(host.IsIntegrationBridgeEnabled);

            // The button reads "Disable bridge": the click must end with the bridge disabled.
            Assert.Equal("Disable bridge", vm.ToggleBridgeText);

            vm.ToggleBridgeCommand.Execute(null);

            Assert.True(Pump(queue, () => !vm.IsBusy && !vm.IsBridgeEnabled));
            Assert.Equal("Off", vm.StateText);
            Assert.Equal("Enable bridge", vm.ToggleBridgeText);
            Assert.True(vm.CanEditTargetProcess);
            Assert.True(vm.SaveTargetProcessCommand.CanExecute(null));
            Assert.Equal("No slot latched", vm.TargetSlotText);
            Assert.False(status.Last.IsError);
            Assert.Contains("disabled", status.Last.Message);
            Assert.False(host.IsIntegrationBridgeEnabled);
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
    public async Task ToggleBridge_SnapshotDisablesWhenHostFlagClearedAndUiCopyIsStillStale()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        using var vm = new IntegrationsViewModel(host, status.Report, queue.Dispatch, settings);
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            Assert.True(Pump(queue, () => vm.IsBridgeEnabled && vm.StateText == "Listening"));

            // The host drops the bridge out of band (a transport fault or reconciliation):
            // its flag clears immediately and the VM's refresh is queued, but the queue is
            // left undrained so the UI copy still reads enabled on the caller thread.
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(false));
            Assert.False(host.IsIntegrationBridgeEnabled);
            Assert.True(vm.IsBridgeEnabled);
            Assert.Equal("Disable bridge", vm.ToggleBridgeText);
            Assert.True(queue.PendingCount > 0);

            // Clicking the button that says "Disable bridge" must take the disable branch, not
            // re-enable: the intent is snapshotted from the same state the label shows.
            vm.ToggleBridgeCommand.Execute(null);
            Assert.True(vm.IsBusy);

            Assert.True(Pump(queue, () => !vm.IsBusy));
            Assert.False(host.IsIntegrationBridgeEnabled);
            Assert.False(vm.IsBridgeEnabled);
            Assert.False(status.Last.IsError);
            Assert.Contains("disabled", status.Last.Message);
            Assert.Equal("Off", vm.StateText);
            Assert.Equal("Enable bridge", vm.ToggleBridgeText);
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
    public async Task Refresh_MapsClosedTargetProcessGateAndDisabledCopiesAreLocked()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        SaveSettings(settings, host, autoStart: false, targetProcess: "notepad.exe");
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        using var vm = new IntegrationsViewModel(host, status.Report, queue.Dispatch, settings);
        try
        {
            Assert.Equal("notepad.exe", vm.TargetProcess);
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            Assert.True(Pump(queue, () => vm.IsBridgeEnabled && vm.StateText == "Blocked"));

            Assert.Equal(IntegrationsViewModel.SeverityCaution, vm.StatusSeverity);
            Assert.False(vm.IsGateOpen);
            Assert.Contains("notepad.exe", vm.StateDetail);
            Assert.Contains("gate is closed", vm.StateDetail);
            // Gate-closed frames are not queued or replayed: the copy must not promise that
            // input already sent is applied later.
            Assert.Contains("Clients stay connected", vm.StateDetail);
            Assert.Contains("input they send while notepad.exe is running is applied", vm.StateDetail);
            Assert.DoesNotContain("input is applied once", vm.StateDetail);
            Assert.Contains("notepad.exe", vm.GateStatusText);
            Assert.Contains("Closed", vm.GateStatusText);
            Assert.Equal("Slot #1", vm.TargetSlotText);
            Assert.False(vm.CanEditTargetProcess);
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
    public async Task SaveTargetProcess_PersistsNormalizesAppliesAndRejectsOverlongInput()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        using var vm = new IntegrationsViewModel(host, status.Report, queue.Dispatch, settings);

        vm.TargetProcess = "  game.exe  ";
        vm.SaveTargetProcessCommand.Execute(null);

        Assert.False(status.Last.IsError);
        Assert.Contains("game.exe", status.Last.Message);
        Assert.Equal("game.exe", settings.Current.Integrations.TargetProcess);
        Assert.Equal("game.exe", vm.TargetProcess);
        Assert.Equal("game.exe", host.Integrations.GetStatus().TargetProcess);
        Assert.Contains("game.exe", vm.GateStatusText);
        Assert.Contains("game.exe", File.ReadAllText(settings.FilePath));

        vm.TargetProcess = new string('a', IntegrationsPreferences.MaxTargetProcessLength + 1);
        vm.SaveTargetProcessCommand.Execute(null);

        Assert.True(status.Last.IsError);
        Assert.Contains(IntegrationsPreferences.MaxTargetProcessLength.ToString(), status.Last.Message);
        Assert.Equal("game.exe", settings.Current.Integrations.TargetProcess);
        Assert.Equal("game.exe", vm.TargetProcess);
        Assert.Equal("game.exe", host.Integrations.GetStatus().TargetProcess);
        // A rejected value is reverted to the persisted target and is no longer a pending edit.
        Assert.False(vm.HasUnsavedTargetProcess);

        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            Assert.True(Pump(queue, () => vm.IsBridgeEnabled));

            Assert.False(vm.CanEditTargetProcess);
            Assert.False(vm.SaveTargetProcessCommand.CanExecute(null));
            vm.TargetProcess = "other.exe";
            vm.SaveTargetProcessCommand.Execute(null);
            Assert.Equal("game.exe", settings.Current.Integrations.TargetProcess);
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
    public void AutoStart_PersistsWithoutEnablingBridgeAndExternalSettingsChangesRefreshCopies()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        using var vm = new IntegrationsViewModel(host, status.Report, queue.Dispatch, settings);

        vm.TargetProcess = "game.exe";
        vm.SaveTargetProcessCommand.Execute(null);
        Assert.False(status.Last.IsError);

        vm.AutoStart = true;
        queue.Drain();

        Assert.True(settings.Current.Integrations.AutoStart);
        Assert.True(vm.AutoStart);
        Assert.False(status.Last.IsError);
        Assert.Contains("automatically", status.Last.Message);
        Assert.False(host.IsIntegrationBridgeEnabled);
        Assert.False(vm.IsBridgeEnabled);

        vm.AutoStart = false;
        queue.Drain();

        Assert.False(settings.Current.Integrations.AutoStart);
        Assert.False(vm.AutoStart);
        Assert.False(status.Last.IsError);

        // A save from elsewhere (for example the Settings page) refreshes the editable copies.
        SaveSettings(settings, host, autoStart: true, targetProcess: "other.exe");
        Assert.True(Pump(queue, () => vm.AutoStart && vm.TargetProcess == "other.exe"));
    }

    [Fact]
    public void TypedTargetProcess_SurvivesAutoStartToggleAndExternalSettingsSave()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        using var vm = new IntegrationsViewModel(host, status.Report, queue.Dispatch, settings);

        vm.TargetProcess = "typed-not-saved.exe";
        Assert.True(vm.HasUnsavedTargetProcess);

        // Toggling AutoStart saves settings; the unsaved target edit must survive.
        vm.AutoStart = true;
        queue.Drain();

        Assert.True(settings.Current.Integrations.AutoStart);
        Assert.Equal(string.Empty, settings.Current.Integrations.TargetProcess);
        Assert.Equal("typed-not-saved.exe", vm.TargetProcess);
        Assert.True(vm.HasUnsavedTargetProcess);
        Assert.False(status.Last.IsError);

        // A save from elsewhere (for example the Settings page) while the edit is still typed.
        SaveSettings(settings, host, autoStart: true, targetProcess: "from-settings.exe");
        queue.Drain();
        Assert.Equal("typed-not-saved.exe", vm.TargetProcess);
        Assert.True(vm.HasUnsavedTargetProcess);

        // Saving the target clears the dirty flag and persists the typed text.
        vm.SaveTargetProcessCommand.Execute(null);
        queue.Drain();

        Assert.False(vm.HasUnsavedTargetProcess);
        Assert.Equal("typed-not-saved.exe", settings.Current.Integrations.TargetProcess);
        Assert.Equal("typed-not-saved.exe", vm.TargetProcess);
        Assert.False(status.Last.IsError);

        // With no pending edit, external saves refresh the copy again.
        SaveSettings(settings, host, autoStart: true, targetProcess: "other.exe");
        Assert.True(Pump(queue, () => vm.TargetProcess == "other.exe"));
        Assert.False(vm.HasUnsavedTargetProcess);
    }

    [Fact]
    public void TargetProcess_TypingBackToPersistedValueIsNotAnUnsavedEdit()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        SaveSettings(settings, host, autoStart: false, targetProcess: "game.exe");
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        using var vm = new IntegrationsViewModel(host, status.Report, queue.Dispatch, settings);

        Assert.Equal("game.exe", vm.TargetProcess);
        Assert.False(vm.HasUnsavedTargetProcess);

        vm.TargetProcess = "away.exe";
        Assert.True(vm.HasUnsavedTargetProcess);

        // Back to exactly the persisted text: nothing is unsaved any more.
        vm.TargetProcess = "game.exe";
        Assert.False(vm.HasUnsavedTargetProcess);

        // Therefore later external saves refresh the box again.
        SaveSettings(settings, host, autoStart: false, targetProcess: "external.exe");
        Assert.True(Pump(queue, () => string.Equals(vm.TargetProcess, "external.exe", StringComparison.Ordinal)));
        Assert.False(vm.HasUnsavedTargetProcess);
    }

    [Fact]
    public void SaveTargetProcess_WhenStoreCannotWrite_KeepsTypedTextAndReportsError()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();

        // A directory at the settings-file path makes the store's write fail with an I/O
        // error (not a validation error): the service reports it as a failed save.
        var directoryPath = fixture.Temp.File("settings-dir");
        Directory.CreateDirectory(directoryPath);
        var settings = new SettingsService(directoryPath);
        settings.Load();
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        using var vm = new IntegrationsViewModel(host, status.Report, queue.Dispatch, settings);

        vm.TargetProcess = "retry-me.exe";
        Assert.True(vm.HasUnsavedTargetProcess);

        vm.SaveTargetProcessCommand.Execute(null);

        Assert.True(status.Last.IsError);
        Assert.Contains("could not be saved", status.Last.Message);
        // The typed text survives so the user can retry; it is still marked unsaved.
        Assert.Equal("retry-me.exe", vm.TargetProcess);
        Assert.True(vm.HasUnsavedTargetProcess);
        Assert.Equal(string.Empty, settings.Current.Integrations.TargetProcess);
        Assert.Equal(string.Empty, host.Integrations.GetStatus().TargetProcess);
        queue.Drain();
    }

    [Fact]
    public void SaveTargetProcess_PreservesPersistedAutoStartWhenItsCallbackHasNotRun()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        using var vm = new IntegrationsViewModel(host, status.Report, queue.Dispatch, settings);

        // Another saver changes AutoStart; the page's dispatched settings callback has not run
        // yet, so the VM's AutoStart copy still shows the previous value.
        SaveSettings(settings, host, autoStart: true, targetProcess: "from-settings.exe");
        Assert.True(queue.PendingCount > 0);
        Assert.False(vm.AutoStart);
        Assert.Equal(string.Empty, vm.TargetProcess);

        // Saving the target process clones the persisted settings: it must keep the persisted
        // AutoStart and target, not the stale copies on the page.
        vm.TargetProcess = "game.exe";
        vm.SaveTargetProcessCommand.Execute(null);

        Assert.False(status.Last.IsError);
        Assert.True(settings.Current.Integrations.AutoStart);
        Assert.Equal("game.exe", settings.Current.Integrations.TargetProcess);

        queue.Drain();
        Assert.True(vm.AutoStart);
        Assert.Equal("game.exe", vm.TargetProcess);
    }

    [Fact]
    public void CopyPipeName_WritesPipeNameToClipboardAndReportsSuccess()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        string? copied = null;
        using var vm = new IntegrationsViewModel(
            host,
            status.Report,
            queue.Dispatch,
            settings,
            text => copied = text);

        var exception = Record.Exception(() => vm.CopyPipeNameCommand.Execute(null));

        Assert.Null(exception);
        Assert.Equal(vm.PipeName, copied);
        var entry = Assert.Single(status.Entries);
        Assert.Equal(IntegrationsViewModel.PipeNameCopiedMessage, entry.Message);
        Assert.False(entry.IsError);
        queue.Drain();
    }

    [Fact]
    public void CopyPipeName_WhenClipboardThrows_ReportsFailureWithoutThrowing()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        using var vm = new IntegrationsViewModel(
            host,
            status.Report,
            queue.Dispatch,
            settings,
            _ => throw new InvalidOperationException("clipboard busy"));

        var exception = Record.Exception(() => vm.CopyPipeNameCommand.Execute(null));

        Assert.Null(exception);
        var entry = Assert.Single(status.Entries);
        Assert.Equal(IntegrationsViewModel.PipeNameCopyFailedPrefix + "clipboard busy", entry.Message);
        Assert.True(entry.IsError);
        queue.Drain();
    }

    [Fact]
    public async Task Grant_LastSeenTextRefreshesWhenConnectedClientSendsStateFrames()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        using var vm = new IntegrationsViewModel(host, status.Report, queue.Dispatch, settings);
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            Assert.True(Pump(queue, () => vm.IsBridgeEnabled));

            using var client = await RawClient.ConnectAsync(vm.PipeName);
            client.Send(Hello("seen-client", "Seen Client", "\"pad.analog.right\""));
            Assert.NotNull(await client.ReadLineAsync());
            Assert.True(Pump(queue, () => vm.PendingRequests.Count == 1));

            vm.ApproveCommand.Execute(vm.PendingRequests[0]);
            Assert.True(Pump(queue, () => !vm.IsBusy && vm.Grants.Count == 1));

            var first = Assert.Single(vm.Grants);
            var firstSeen = first.LastSeenUtc;
            var firstText = first.LastSeenText;
            Assert.StartsWith("Last seen ", firstText);
            Assert.Matches(
                @"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}$",
                firstText["Last seen ".Length..]);

            // The grant's identity (client id + capabilities) never changes; only LastSeenUtc
            // moves on each accepted frame. The host fixture's clock is the deterministic
            // ManualTimerProvider, so advance it by five seconds (past the second-resolution
            // text boundary) and send one state frame; the bridge stamps LastSeenUtc from
            // that clock and raises Changed, which must update the existing item in place.
            var changes = new List<string?>();
            first.PropertyChanged += (_, args) => changes.Add(args.PropertyName);
            fixture.Time.Advance(TimeSpan.FromSeconds(5));
            client.Send("{\"v\":1,\"type\":\"state.set\",\"seq\":1,\"controls\":{\"Pad.RightStickX\":0.5}}");

            var refreshed = Pump(
                queue,
                () => vm.Grants.Count == 1
                    && !string.Equals(vm.Grants[0].LastSeenText, firstText, StringComparison.Ordinal));

            Assert.True(
                refreshed,
                "Expected the grant's Last seen text to refresh after an accepted state frame. "
                + $"accepted={vm.AcceptedText} rejected={vm.RejectedText} lastError={vm.LastErrorText}");
            var second = Assert.Single(vm.Grants);
            Assert.Same(first, second);
            Assert.True(second.LastSeenUtc > firstSeen);
            Assert.NotEqual(firstText, second.LastSeenText);
            Assert.Contains(nameof(IntegrationGrantItemViewModel.LastSeenText), changes);
            Assert.Contains(nameof(IntegrationGrantItemViewModel.LastSeenUtc), changes);
            Assert.False(status.Last.IsError);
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
    public async Task Grant_StateFrameBurst_UpdatesGrantInPlaceWithoutCollectionReset()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        using var vm = new IntegrationsViewModel(host, status.Report, queue.Dispatch, settings);
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            Assert.True(Pump(queue, () => vm.IsBridgeEnabled));

            using var client = await RawClient.ConnectAsync(vm.PipeName);
            client.Send(Hello("burst-client", "Burst Client", "\"pad.analog.right\""));
            Assert.NotNull(await client.ReadLineAsync());
            Assert.True(Pump(queue, () => vm.PendingRequests.Count == 1));

            vm.ApproveCommand.Execute(vm.PendingRequests[0]);
            Assert.True(Pump(queue, () => !vm.IsBusy && vm.Grants.Count == 1));

            var first = Assert.Single(vm.Grants);
            var firstSeen = first.LastSeenUtc;
            var resetRaised = 0;
            var structuralRaised = 0;
            vm.Grants.CollectionChanged += (_, args) =>
            {
                if (args.Action == NotifyCollectionChangedAction.Reset)
                {
                    resetRaised++;
                }
                else
                {
                    structuralRaised++;
                }
            };

            // Three accepted state frames move LastSeenUtc without changing the grant's
            // identity: the row must be updated in place, never cleared or re-added.
            fixture.Time.Advance(TimeSpan.FromSeconds(1));
            for (var seq = 1; seq <= 3; seq++)
            {
                client.Send(
                    "{\"v\":1,\"type\":\"state.set\",\"seq\":" + seq + ",\"controls\":{\"Pad.RightStickX\":0.5}}");
            }

            Assert.True(
                Pump(
                    queue,
                    () => vm.AcceptedText == "3"
                        && vm.Grants.Count == 1
                        && vm.Grants[0].LastSeenUtc > firstSeen),
                $"Expected three accepted state frames. accepted={vm.AcceptedText} rejected={vm.RejectedText} "
                + $"coalesced={vm.CoalescedText} lastError={vm.LastErrorText}");

            Assert.Same(first, Assert.Single(vm.Grants));
            Assert.Equal(0, resetRaised);
            Assert.Equal(0, structuralRaised);
            Assert.False(status.Last.IsError);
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
    public async Task ChangedEvents_AreMarshalledThroughDispatch_AndDisposeUnsubscribes()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        var vm = new IntegrationsViewModel(host, status.Report, queue.Dispatch, settings);
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));

            // The property only changes once the queued callback runs.
            Assert.True(Pump(queue, () => vm.IsBridgeEnabled && vm.StateText == "Listening"));

            // Closing the target-process gate changes bridge state and queues a callback;
            // dispose before draining so that callback is already in flight at Dispose time.
            host.SetIntegrationsTargetProcess("gate-only.exe");
            Assert.True(queue.PendingCount > 0);

            vm.Dispose();
            vm.Dispose();
            Assert.Empty(vm.PendingRequests);
            Assert.Empty(vm.Grants);

            // The callback queued before Dispose still runs when drained; the guard inside it
            // must drop it without touching any property (no sleep needed to prove it).
            var changes = ViewModelTestHelpers.RecordPropertyChanged(vm);
            queue.Drain();
            Assert.Equal(0, queue.PendingCount);
            Assert.Empty(changes);

            // After Dispose the host event is unsubscribed: toggling the bridge queues nothing.
            var before = vm.IsBridgeEnabled;
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(false));
            Assert.Equal(0, queue.PendingCount);
            queue.Drain();

            Assert.Equal(before, vm.IsBridgeEnabled);
            Assert.Empty(changes);
            vm.Refresh();
            Assert.Empty(changes);
        }
        finally
        {
            vm.Dispose();
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }

    [Fact]
    public async Task PendingRequest_ApproveCreatesGrantAndRevokeRemovesIt()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        using var vm = new IntegrationsViewModel(host, status.Report, queue.Dispatch, settings);
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            Assert.True(Pump(queue, () => vm.IsBridgeEnabled));

            using var client = await RawClient.ConnectAsync(vm.PipeName);
            client.Send(Hello("test-client", "Test Client", "\"pad.analog.right\""));

            var pendingPayload = await client.ReadLineAsync();
            Assert.NotNull(pendingPayload);
            using (var doc = JsonDocument.Parse(pendingPayload!))
            {
                Assert.Equal("approval.pending", doc.RootElement.GetProperty("type").GetString());
                Assert.Equal("test-client", doc.RootElement.GetProperty("clientId").GetString());
            }

            Assert.True(Pump(queue, () => vm.PendingRequests.Count == 1));
            var item = Assert.Single(vm.PendingRequests);
            Assert.Equal("test-client", item.ClientId);
            Assert.Equal("Test Client", item.ClientName);
            Assert.Equal("Test Client (test-client)", item.ClientLabel);
            Assert.Equal("pad.analog.right", item.RequestedCapabilitiesText);
            Assert.Equal("No capabilities granted yet.", item.AlreadyGrantedText);
            Assert.StartsWith("Requested ", item.RequestedAtText);
            Assert.True(vm.HasPendingRequests);
            Assert.True(vm.ApproveCommand.CanExecute(item));

            vm.ApproveCommand.Execute(item);
            Assert.True(vm.IsBusy);

            Assert.True(Pump(queue, () => !vm.IsBusy && vm.PendingRequests.Count == 0 && vm.Grants.Count == 1));
            Assert.False(status.Last.IsError);
            Assert.Contains("Approved Test Client", status.Last.Message);
            Assert.False(vm.HasPendingRequests);
            Assert.True(vm.HasGrants);
            Assert.Equal("1 granted", vm.GrantCountText);
            Assert.Equal("1", vm.ApprovalsGrantedText);

            var grant = Assert.Single(vm.Grants);
            Assert.Equal("test-client", grant.ClientId);
            Assert.Equal("Test Client", grant.ClientName);
            Assert.Equal("pad.analog.right", grant.CapabilitiesText);
            Assert.StartsWith("Approved ", grant.ApprovedAtText);
            Assert.StartsWith("Last seen ", grant.LastSeenText);
            Assert.True(vm.RevokeCommand.CanExecute(grant));

            var approvalPayload = await client.ReadLineAsync();
            Assert.NotNull(approvalPayload);
            using (var doc = JsonDocument.Parse(approvalPayload!))
            {
                Assert.Equal("approval.result", doc.RootElement.GetProperty("type").GetString());
                Assert.True(doc.RootElement.GetProperty("approved").GetBoolean());
            }

            var helloPayload = await client.ReadLineAsync();
            Assert.NotNull(helloPayload);
            using (var doc = JsonDocument.Parse(helloPayload!))
            {
                Assert.Equal("hello.ok", doc.RootElement.GetProperty("type").GetString());
            }

            vm.RevokeCommand.Execute(grant);

            Assert.True(Pump(queue, () => !vm.IsBusy && vm.Grants.Count == 0));
            Assert.False(status.Last.IsError);
            Assert.Contains("Revoked access for Test Client", status.Last.Message);
            Assert.Equal("0 granted", vm.GrantCountText);
            Assert.Empty(vm.PendingRequests);

            var revokePayload = await client.ReadLineAsync();
            Assert.NotNull(revokePayload);
            using (var doc = JsonDocument.Parse(revokePayload!))
            {
                Assert.Equal("approval.result", doc.RootElement.GetProperty("type").GetString());
                Assert.False(doc.RootElement.GetProperty("approved").GetBoolean());
                Assert.Equal("revoked", doc.RootElement.GetProperty("reason").GetString());
            }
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
    public async Task PendingRequest_DenyRemovesRequestAndDisconnectsWaitingClient()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        using var vm = new IntegrationsViewModel(host, status.Report, queue.Dispatch, settings);
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            Assert.True(Pump(queue, () => vm.IsBridgeEnabled));

            using var client = await RawClient.ConnectAsync(vm.PipeName);
            client.Send(Hello("deny-client", "Deny Client", "\"pad.full\""));

            var pendingPayload = await client.ReadLineAsync();
            Assert.NotNull(pendingPayload);
            using (var doc = JsonDocument.Parse(pendingPayload!))
            {
                Assert.Equal("approval.pending", doc.RootElement.GetProperty("type").GetString());
            }

            Assert.True(Pump(queue, () => vm.PendingRequests.Count == 1));
            var item = Assert.Single(vm.PendingRequests);
            Assert.Equal("pad.full", item.RequestedCapabilitiesText);
            Assert.True(vm.DenyCommand.CanExecute(item));

            vm.DenyCommand.Execute(item);

            Assert.True(Pump(queue, () => !vm.IsBusy && vm.PendingRequests.Count == 0));
            Assert.False(status.Last.IsError);
            Assert.Contains("Denied Deny Client", status.Last.Message);
            Assert.Empty(vm.Grants);
            Assert.Equal("1", vm.ApprovalsDeniedText);

            var deniedPayload = await client.ReadLineAsync();
            Assert.NotNull(deniedPayload);
            using (var doc = JsonDocument.Parse(deniedPayload!))
            {
                Assert.Equal("approval.result", doc.RootElement.GetProperty("type").GetString());
                Assert.False(doc.RootElement.GetProperty("approved").GetBoolean());
                Assert.Equal("denied", doc.RootElement.GetProperty("reason").GetString());
            }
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
    public void SettingsViewModel_BuildCandidate_PreservesIntegrationsPreferences()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        SaveSettings(settings, host, autoStart: true, targetProcess: "game.exe");
        var settingsVm = new SettingsViewModel(settings, host, new NoopStartup());

        var candidate = settingsVm.BuildCandidate();

        Assert.True(candidate.Integrations.AutoStart);
        Assert.Equal("game.exe", candidate.Integrations.TargetProcess);
        Assert.Empty(candidate.Validate());

        var save = settings.Save(candidate, host);
        Assert.True(save.Success, string.Join("; ", save.Errors));
        Assert.True(settings.Current.Integrations.AutoStart);
        Assert.Equal("game.exe", settings.Current.Integrations.TargetProcess);
    }

    [Fact]
    public void MainViewModel_OwnsIntegrationsAndDisposesItWithTheHostState()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var candidate = settings.Current.Clone();
        candidate.Input.StartCaptureOnStartup = false;
        Assert.True(settings.Save(candidate, host).Success);
        var logHub = new LogHub(capacity: 50);

        var vm = new MainViewModel(host, logHub, settingsService: settings);
        try
        {
            Assert.NotNull(vm.Integrations);
            Assert.Equal(host.Integrations.PipeName, vm.Integrations.PipeName);
            Assert.False(vm.Integrations.IsBridgeEnabled);

            vm.Initialize();

            Assert.False(host.IsInputRunning);
            Assert.Contains("stay off at startup", vm.StatusMessage);
            Assert.False(vm.Integrations.IsBridgeEnabled);
            Assert.Equal("Off", vm.Integrations.StateText);
        }
        finally
        {
            var exception = Record.Exception(vm.Dispose);
            Assert.Null(exception);
        }

        // The host raising Changed after the view model's dispose must not throw.
        Assert.Null(Record.Exception(() => host.SetIntegrationsTargetProcess("other.exe")));
    }

    [Fact]
    public async Task ConnectedClients_ShowsWaitingThenApprovedIdentity_AndClearsOnRevoke()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        using var vm = new IntegrationsViewModel(host, status.Report, queue.Dispatch, settings);
        try
        {
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            Assert.True(Pump(queue, () => vm.IsBridgeEnabled && vm.StateText == "Listening"));
            Assert.Empty(vm.ConnectedClients);
            Assert.False(vm.HasConnections);

            using var client = await RawClient.ConnectAsync(vm.PipeName);
            client.Send(Hello("conn-client", "Conn Client", "\"pad.analog.right\""));
            Assert.NotNull(await client.ReadLineAsync());
            Assert.True(Pump(queue, () => vm.PendingRequests.Count == 1 && vm.ConnectedClients.Count == 1));

            var waiting = Assert.Single(vm.ConnectedClients);
            Assert.Equal("conn-client", waiting.ClientId);
            Assert.Equal("Conn Client", waiting.ClientName);
            Assert.Equal("Conn Client (conn-client)", waiting.ClientLabel);
            Assert.Equal("Waiting for approval", waiting.ApprovalStateText);
            Assert.Equal("No capabilities granted yet.", waiting.CapabilitiesText);
            Assert.StartsWith("Connected ", waiting.ConnectedAtText);
            Assert.True(waiting.HasIdentity);
            Assert.True(Path.IsPathFullyQualified(waiting.ExecutablePathText));
            Assert.EndsWith(".exe", waiting.ExecutablePathText, StringComparison.OrdinalIgnoreCase);
            Assert.Matches(@"^SHA-256: [0-9a-f]{64}$", waiting.ExecutableSha256Text);
            Assert.True(vm.HasConnections);

            var pending = Assert.Single(vm.PendingRequests);
            Assert.True(pending.HasIdentity);
            Assert.Equal(waiting.ExecutablePathText, pending.ExecutablePathText);
            Assert.Equal(waiting.ExecutableSha256Text, pending.ExecutableSha256Text);

            vm.ApproveCommand.Execute(pending);
            Assert.True(Pump(
                queue,
                () => !vm.IsBusy
                    && vm.Grants.Count == 1
                    && vm.ConnectedClients.Count == 1
                    && vm.ConnectedClients[0].ApprovalStateText == "Approved"));

            var approved = Assert.Single(vm.ConnectedClients);
            Assert.Equal("Approved", approved.ApprovalStateText);
            Assert.Equal("Capabilities: pad.analog.right", approved.CapabilitiesText);
            Assert.False(status.Last.IsError);
            Assert.Contains("Approved Conn Client", status.Last.Message);

            var grant = Assert.Single(vm.Grants);
            Assert.True(grant.HasIdentity);
            Assert.Equal("Executable: " + waiting.ExecutablePathText, grant.ExecutablePathText);
            Assert.Equal(waiting.ExecutableSha256Text, grant.ExecutableSha256Text);

            vm.RevokeCommand.Execute(grant);
            Assert.True(Pump(queue, () => !vm.IsBusy && vm.Grants.Count == 0 && vm.ConnectedClients.Count == 0));
            Assert.False(vm.HasConnections);
            Assert.Equal("0 connected", vm.ConnectedClientsText);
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
    public void GrantItem_ShowsLegacyIdentityAndUpdatesInPlaceWhenBoundToExecutable()
    {
        var now = new DateTimeOffset(2026, 12, 31, 10, 0, 0, TimeSpan.Zero);
        var legacy = new IntegrationGrantView(
            "legacy-client",
            "Legacy Client",
            new[] { "pad.full" },
            now,
            now,
            ClientIdentity: null);
        var item = new IntegrationGrantItemViewModel(legacy);

        Assert.Equal("Legacy Client (legacy-client)", item.ClientLabel);
        Assert.False(item.HasIdentity);
        Assert.Contains("Legacy grant", item.ExecutablePathText);
        Assert.Contains("re-approval", item.ExecutablePathText);
        Assert.Equal(string.Empty, item.ExecutableSha256Text);

        var identity = IntegrationClientIdentity.TryCreate(
            @"C:\Fake\bread-client.exe",
            new string('a', 64),
            123456);
        Assert.NotNull(identity);
        var bound = legacy with
        {
            ApprovedAtUtc = now.AddMinutes(5),
            ClientIdentity = identity,
        };
        var changes = new List<string?>();
        item.PropertyChanged += (_, args) => changes.Add(args.PropertyName);

        item.UpdateFrom(bound);

        Assert.True(item.HasIdentity);
        Assert.Equal(@"Executable: C:\Fake\bread-client.exe", item.ExecutablePathText);
        Assert.Equal("SHA-256: " + new string('a', 64), item.ExecutableSha256Text);
        Assert.Equal(bound.ApprovedAtUtc, item.ApprovedAtUtc);
        Assert.Contains(nameof(IntegrationGrantItemViewModel.HasIdentity), changes);
        Assert.Contains(nameof(IntegrationGrantItemViewModel.ExecutablePathText), changes);
        Assert.Contains(nameof(IntegrationGrantItemViewModel.ExecutableSha256Text), changes);

        // Re-applying the same identity raises nothing for the identity fields.
        changes.Clear();
        item.UpdateFrom(bound);
        Assert.DoesNotContain(nameof(IntegrationGrantItemViewModel.HasIdentity), changes);
        Assert.DoesNotContain(nameof(IntegrationGrantItemViewModel.ExecutablePathText), changes);
        Assert.DoesNotContain(nameof(IntegrationGrantItemViewModel.ExecutableSha256Text), changes);
    }

    [Fact]
    public void OpenIntegrationsDocsCommand_InvokesInjectedOpenerAndReportsSuccess()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        string? opened = null;
        using var vm = new IntegrationsViewModel(
            host,
            status.Report,
            queue.Dispatch,
            settings,
            docsOpener: target => opened = target);

        var exception = Record.Exception(() => vm.OpenIntegrationsDocsCommand.Execute(null));

        Assert.Null(exception);
        Assert.NotNull(opened);
        Assert.True(
            opened!.EndsWith(Path.Combine("docs", "integrations", "client-guide.md"), StringComparison.OrdinalIgnoreCase)
                || opened.StartsWith(AboutViewModel.RepositoryUrlValue + "/blob/main/", StringComparison.Ordinal),
            $"Unexpected docs target '{opened}'.");
        var entry = Assert.Single(status.Entries);
        Assert.Equal(IntegrationsViewModel.DocsOpenedMessage, entry.Message);
        Assert.False(entry.IsError);
    }

    [Fact]
    public void OpenIntegrationsDocsCommand_WhenOpenerThrows_ReportsFailureWithoutThrowing()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        using var vm = new IntegrationsViewModel(
            host,
            status.Report,
            queue.Dispatch,
            settings,
            docsOpener: _ => throw new InvalidOperationException("no handler"));

        var exception = Record.Exception(() => vm.OpenIntegrationsDocsCommand.Execute(null));

        Assert.Null(exception);
        var entry = Assert.Single(status.Entries);
        Assert.Equal(IntegrationsViewModel.DocsOpenFailedPrefix + "no handler", entry.Message);
        Assert.True(entry.IsError);
    }

    [Fact]
    public void PendingRequest_ApproveUnknownRequest_ReportsFailureAndNothingGranted()
    {
        using var fixture = new HostFixture();
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var status = new StatusRecorder();
        using var queue = new DispatchQueue();
        using var vm = new IntegrationsViewModel(host, status.Report, queue.Dispatch, settings);
        var stale = new IntegrationPendingItemViewModel(new IntegrationPendingRequest(
            "missing-request",
            "ghost-client",
            "Ghost Client",
            new[] { "pad.full" },
            Array.Empty<string>(),
            DateTimeOffset.UtcNow));

        vm.ApproveCommand.Execute(stale);

        Assert.True(Pump(queue, () => !vm.IsBusy));
        Assert.True(status.Last.IsError);
        Assert.Contains("Approval failed for Ghost Client", status.Last.Message);
        Assert.Contains("Nothing was granted", status.Last.Message);
        Assert.Empty(vm.Grants);

        vm.DenyCommand.Execute(stale);

        Assert.True(Pump(queue, () => !vm.IsBusy));
        Assert.True(status.Last.IsError);
        Assert.Contains("no longer pending", status.Last.Message);
        Assert.Contains("nothing was granted", status.Last.Message);
    }

    [Fact]
    public async Task MainViewModel_TrayStatusAndEventSurfacePendingIntegrationApprovals()
    {
        using var fixture = new HostFixture();
        ViewModelTestHelpers.AddDefaultDevices(fixture);
        using var host = fixture.CreateHost();
        var settings = CreateSettings(fixture);
        var candidate = settings.Current.Clone();
        candidate.Input.StartCaptureOnStartup = false;
        Assert.True(settings.Save(candidate, host).Success);
        var logHub = new LogHub(capacity: 50);
        using var queue = new DispatchQueue();
        var messages = new List<string>();
        var vm = new MainViewModel(host, logHub, dispatch: queue.Dispatch, settingsService: settings);
        vm.PendingApprovalRaised += (_, message) => messages.Add(message);
        try
        {
            Assert.DoesNotContain("Approvals:", vm.TrayStatusText);
            host.StartEmulation();
            Assert.True(await host.SetIntegrationBridgeEnabledAsync(true));
            Assert.True(Pump(queue, () => vm.Integrations.IsBridgeEnabled));

            using var client = await RawClient.ConnectAsync(vm.Integrations.PipeName);
            client.Send(Hello("wait-client", "Wait Client", "\"pad.full\""));
            Assert.NotNull(await client.ReadLineAsync());
            Assert.True(Pump(queue, () => vm.Integrations.PendingRequests.Count == 1));

            var message = Assert.Single(messages);
            Assert.Contains("Wait Client (wait-client)", message);
            Assert.Contains("waiting for approval", message);
            Assert.Contains("Approvals: 1", vm.TrayStatusText);

            vm.Integrations.DenyCommand.Execute(vm.Integrations.PendingRequests[0]);
            Assert.True(Pump(queue, () => !vm.Integrations.IsBusy && vm.Integrations.PendingRequests.Count == 0));

            Assert.DoesNotContain("Approvals:", vm.TrayStatusText);
            Assert.Single(messages);
        }
        finally
        {
            var exception = Record.Exception(vm.Dispose);
            Assert.Null(exception);
            if (host.IsEmulationStarted)
            {
                host.StopEmulation();
            }
        }
    }
}
