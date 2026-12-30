namespace Bread.Integrations.Tests;

using System.Text;
using System.Threading.Channels;
using Bread.Integrations.Client;
using Bread.Integrations.Protocol;

public sealed class ClientTests
{
    private static readonly string[] DefaultCapabilities =
    {
        Capabilities.PadAnalogRight,
        Capabilities.StateRead,
    };

    [Fact]
    public async Task Connect_HelloOk_ApprovesAndExposesGrantedAndBridgeStatus()
    {
        var (client, server) = CreateClient();
        var states = new List<IntegrationClientState>();
        client.StateChanged += c => states.Add(c.State);

        var connectTask = client.ConnectAsync();
        var hello = await server.ReadClientMessageAsync();

        Assert.Equal(MessageTypes.Hello, hello.Type);
        Assert.Equal(1, hello.V);
        Assert.Equal("aim-assist", hello.ClientId);
        Assert.Equal("Aim Assist", hello.ClientName);
        Assert.Null(hello.ClientVersion);
        Assert.Equal(IntegrationProtocol.ProtocolVersion, hello.ProtocolVersion);
        Assert.Equal(DefaultCapabilities, hello.Capabilities);

        server.SendMessage(HelloOk());
        await connectTask;

        Assert.Equal(IntegrationClientState.Approved, client.State);
        Assert.True(client.IsApproved);
        Assert.Equal(DefaultCapabilities, client.GrantedCapabilities);
        Assert.Null(client.LastErrorCode);
        Assert.Null(client.LastError);
        Assert.Null(client.PendingApproval);
        Assert.False(client.HasPendingCapabilityRequest);
        Assert.NotNull(client.BridgeStatus);
        Assert.True(client.BridgeStatus!.BridgeEnabled);
        Assert.True(client.BridgeStatus.EmulationRunning);
        Assert.False(client.BridgeStatus.TranslationPaused);
        Assert.Equal(1, client.BridgeStatus.LatchedSlot);
        Assert.Equal(2, client.BridgeStatus.SelectedSlot);
        Assert.Equal(4, client.BridgeStatus.SlotCount);
        Assert.True(client.BridgeStatus.TargetProcessGateOpen);
        Assert.Equal(new[] { IntegrationClientState.Connecting, IntegrationClientState.Approved }, states);
    }

    [Fact]
    public async Task Connect_ApprovalPendingThenApproved_WaitsForHelloOk()
    {
        var (client, server) = CreateClient();
        var connectTask = client.ConnectAsync();
        await server.ReadClientMessageAsync();

        server.SendMessage(IntegrationWireMessage.ApprovalPending(
            "aim-assist",
            "req-1",
            new[] { Capabilities.PadAnalogRight, Capabilities.StateRead },
            Array.Empty<string>()));

        await WaitUntilAsync(() => client.State == IntegrationClientState.PendingApproval);
        Assert.False(connectTask.IsCompleted);
        Assert.NotNull(client.PendingApproval);
        Assert.Equal("req-1", client.PendingApproval!.RequestId);
        Assert.Equal(
            new[] { Capabilities.PadAnalogRight, Capabilities.StateRead },
            client.PendingApproval.RequestedCapabilities);
        Assert.Empty(client.PendingApproval.AlreadyGranted);

        server.SendMessage(IntegrationWireMessage.ApprovalResultApproved(
            "req-1",
            new[] { Capabilities.PadAnalogRight, Capabilities.StateRead }));
        await WaitUntilAsync(() => client.GrantedCapabilities.Count == 2);
        Assert.False(connectTask.IsCompleted);
        Assert.Null(client.PendingApproval);
        Assert.Equal(IntegrationClientState.PendingApproval, client.State);

        server.SendMessage(HelloOk());
        await connectTask;

        Assert.Equal(IntegrationClientState.Approved, client.State);
        Assert.Equal(DefaultCapabilities, client.GrantedCapabilities);
    }

    [Theory]
    [InlineData(ApprovalReasons.Denied, IntegrationClientState.Denied)]
    [InlineData(ApprovalReasons.Revoked, IntegrationClientState.Revoked)]
    [InlineData(ApprovalReasons.Timeout, IntegrationClientState.Failed)]
    [InlineData(ApprovalReasons.BridgeDisabled, IntegrationClientState.Failed)]
    [InlineData(ApprovalReasons.Superseded, IntegrationClientState.Failed)]
    public async Task Connect_Denied_MapsReasonToStateAndThrows(string reason, IntegrationClientState expected)
    {
        var (client, server) = CreateClient();
        var connectTask = client.ConnectAsync();
        await server.ReadClientMessageAsync();

        server.SendMessage(IntegrationWireMessage.ApprovalPending(
            "aim-assist",
            "req-1",
            DefaultCapabilities,
            Array.Empty<string>()));
        await WaitUntilAsync(() => client.State == IntegrationClientState.PendingApproval);

        server.SendMessage(IntegrationWireMessage.ApprovalResultDenied("req-1", reason));

        var error = await Assert.ThrowsAsync<IntegrationClientException>(() => connectTask);
        Assert.Equal(reason, error.ErrorCode);
        Assert.Equal(expected, client.State);
        Assert.Equal(reason, client.LastErrorCode);
        Assert.Null(client.PendingApproval);
        Assert.Empty(client.GrantedCapabilities);
    }

    [Fact]
    public async Task Connect_ErrorBeforeHandshake_SetsFailedAndThrowsHostError()
    {
        var (client, server) = CreateClient();
        var connectTask = client.ConnectAsync();
        await server.ReadClientMessageAsync();

        server.SendMessage(IntegrationWireMessage.Error(ErrorCodes.BridgeDisabled, "The bridge is disabled."));

        var error = await Assert.ThrowsAsync<IntegrationClientException>(() => connectTask);
        Assert.Equal(ErrorCodes.BridgeDisabled, error.ErrorCode);
        Assert.Equal("The bridge is disabled.", error.Message);
        Assert.Equal(IntegrationClientState.Failed, client.State);
        Assert.Equal(ErrorCodes.BridgeDisabled, client.LastErrorCode);
        Assert.Equal("The bridge is disabled.", client.LastError);
    }

    [Fact]
    public async Task Connect_HostClosesBeforeHandshake_SetsFailedDisconnected()
    {
        var (client, server) = CreateClient();
        var connectTask = client.ConnectAsync();
        await server.ReadClientMessageAsync();

        server.CloseFromServer();

        var error = await Assert.ThrowsAsync<IntegrationClientException>(() => connectTask);
        Assert.Equal("disconnected", error.ErrorCode);
        Assert.Equal(IntegrationClientState.Failed, client.State);
        Assert.Equal("disconnected", client.LastErrorCode);
    }

    [Fact]
    public async Task Connect_WhenAlreadyApproved_ThrowsInvalidOperation()
    {
        var (client, server) = await ConnectApprovedAsync();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => client.ConnectAsync());
        Assert.Contains("already connected", error.Message, StringComparison.Ordinal);
        Assert.Equal(IntegrationClientState.Approved, client.State);
        Assert.False(server.TryReadClientLine(out _));
    }

    [Fact]
    public async Task Connect_TransportFailure_SetsFailedAndThrowsDisconnected()
    {
        var options = new BreadIntegrationClientOptions
        {
            ClientId = "aim-assist",
            RequestedCapabilities = DefaultCapabilities,
            StreamFactory = _ => Task.FromException<Stream>(new IOException("pipe missing")),
        };
        await using var client = new BreadIntegrationClient(options);

        var error = await Assert.ThrowsAsync<IntegrationClientException>(() => client.ConnectAsync());
        Assert.Equal("disconnected", error.ErrorCode);
        Assert.Equal(IntegrationClientState.Failed, client.State);
        Assert.Equal("disconnected", client.LastErrorCode);
    }

    [Fact]
    public async Task Operations_BeforeApproval_ThrowNotApproved()
    {
        var (client, server) = CreateClient();

        var setError = await Assert.ThrowsAsync<IntegrationClientException>(
            () => client.SetStateAsync(new Dictionary<string, double> { [Pad.RightStickX] = 0.5 }));
        Assert.Equal("not-approved", setError.ErrorCode);

        var getError = await Assert.ThrowsAsync<IntegrationClientException>(() => client.GetStateAsync());
        Assert.Equal("not-approved", getError.ErrorCode);

        var pingError = await Assert.ThrowsAsync<IntegrationClientException>(() => client.PingAsync());
        Assert.Equal("not-approved", pingError.ErrorCode);

        await client.ReleaseStateAsync();
        Assert.False(server.TryReadClientLine(out _));
    }

    [Fact]
    public async Task SetStateAsync_WritesMonotonicSeqAndControls()
    {
        var (client, server) = await ConnectApprovedAsync();

        await client.SetStateAsync(new Dictionary<string, double>
        {
            [Pad.RightStickX] = 0.5,
            [Pad.RightStickY] = -0.25,
        });
        await client.SetStateAsync(new Dictionary<string, double>
        {
            [Pad.RightStickX] = -0.5,
        });

        var first = await server.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.StateSet, first.Type);
        Assert.Equal(1, first.Seq);
        Assert.NotNull(first.Controls);
        Assert.Equal(2, first.Controls!.Count);
        Assert.Equal(0.5, first.Controls[Pad.RightStickX]);
        Assert.Equal(-0.25, first.Controls[Pad.RightStickY]);

        var second = await server.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.StateSet, second.Type);
        Assert.Equal(2, second.Seq);
        Assert.NotNull(second.Controls);
        Assert.Single(second.Controls!);
        Assert.Equal(-0.5, second.Controls![Pad.RightStickX]);
        Assert.Equal(IntegrationClientState.Approved, client.State);
    }

    [Fact]
    public async Task SetStateAsync_InvalidControl_ThrowsInvalidStateAndWritesNothing()
    {
        var (client, server) = await ConnectApprovedAsync();

        var ungranted = await Assert.ThrowsAsync<IntegrationClientException>(
            () => client.SetStateAsync(new Dictionary<string, double> { [Pad.FaceSouth] = 1.0 }));
        Assert.Equal("invalid-state", ungranted.ErrorCode);
        Assert.Contains(Pad.FaceSouth, ungranted.Message, StringComparison.Ordinal);

        var outOfRange = await Assert.ThrowsAsync<IntegrationClientException>(
            () => client.SetStateAsync(new Dictionary<string, double> { [Pad.RightStickX] = 2.0 }));
        Assert.Equal("invalid-state", outOfRange.ErrorCode);

        Assert.False(server.TryReadClientLine(out _));
        Assert.Equal(IntegrationClientState.Approved, client.State);
    }

    [Fact]
    public async Task ReleaseStateAsync_WritesSilentStateRelease()
    {
        var (client, server) = await ConnectApprovedAsync();

        await client.ReleaseStateAsync();

        var release = await server.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.StateRelease, release.Type);
        Assert.Equal(IntegrationClientState.Approved, client.State);
    }

    [Fact]
    public async Task GetStateAsync_SendsStateGetAndMapsSnapshot()
    {
        var (client, server) = await ConnectApprovedAsync();
        var pending = client.GetStateAsync();

        var request = await server.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.StateGet, request.Type);
        Assert.Equal(1, request.Id);

        server.SendMessage(IntegrationWireMessage.StateResult(
            1,
            applied: true,
            bridgeEnabled: false,
            emulationRunning: true,
            translationPaused: true,
            latchedSlot: 3,
            selectedSlot: 2,
            slotCount: 4,
            targetProcessGateOpen: false,
            grantedCapabilities: new[] { Capabilities.PadFull, Capabilities.StateRead }));

        var snapshot = await pending;
        Assert.False(snapshot.BridgeEnabled);
        Assert.True(snapshot.EmulationRunning);
        Assert.True(snapshot.TranslationPaused);
        Assert.Equal(3, snapshot.LatchedSlot);
        Assert.Equal(2, snapshot.SelectedSlot);
        Assert.Equal(4, snapshot.SlotCount);
        Assert.False(snapshot.TargetProcessGateOpen);
        Assert.Equal(new[] { Capabilities.PadFull, Capabilities.StateRead }, snapshot.GrantedCapabilities);
    }

    [Fact]
    public async Task GetStateAsync_WithoutStateRead_ThrowsCapabilityRequired()
    {
        var (client, server) = await ConnectApprovedAsync(
            capabilities: new[] { Capabilities.PadAnalogRight },
            grantedCapabilities: new[] { Capabilities.PadAnalogRight });

        var error = await Assert.ThrowsAsync<IntegrationClientException>(() => client.GetStateAsync());
        Assert.Equal("capability-required", error.ErrorCode);
        Assert.False(server.TryReadClientLine(out _));
    }

    [Fact]
    public async Task GetStateAsync_HostError_FailsPendingWithHostCode()
    {
        var (client, server) = await ConnectApprovedAsync();
        var pending = client.GetStateAsync();
        await server.ReadClientMessageAsync();

        server.SendMessage(IntegrationWireMessage.Error(
            ErrorCodes.RateLimited,
            "Slow down.",
            seq: 1,
            requestType: MessageTypes.StateGet));

        var error = await Assert.ThrowsAsync<IntegrationClientException>(() => pending);
        Assert.Equal(ErrorCodes.RateLimited, error.ErrorCode);
        Assert.Equal("Slow down.", error.Message);
        Assert.Equal(ErrorCodes.RateLimited, client.LastErrorCode);
        Assert.Equal(IntegrationClientState.Approved, client.State);
    }

    [Fact]
    public async Task GetStateAsync_NoReply_TimesOutAndLeavesConnectionApproved()
    {
        var (client, server) = await ConnectApprovedAsync(
            configure: options => options.RequestTimeout = TimeSpan.FromMilliseconds(50));

        var pending = client.GetStateAsync();
        var request = await server.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.StateGet, request.Type);

        var error = await Assert.ThrowsAsync<IntegrationClientException>(() => pending);
        Assert.Equal("timeout", error.ErrorCode);
        Assert.Equal(IntegrationClientState.Approved, client.State);
    }

    [Fact]
    public async Task PingAsync_ResolvesOnMatchingPong()
    {
        var (client, server) = await ConnectApprovedAsync();

        var first = client.PingAsync();
        var request = await server.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.Ping, request.Type);
        Assert.Equal(1, request.Id);
        server.SendMessage(IntegrationWireMessage.Pong(1));
        await first;

        var second = client.PingAsync();
        var secondRequest = await server.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.Ping, secondRequest.Type);
        Assert.Equal(2, secondRequest.Id);
        server.SendMessage(IntegrationWireMessage.Pong(2));
        await second;

        Assert.Equal(IntegrationClientState.Approved, client.State);
        Assert.Null(client.LastErrorCode);
    }

    [Fact]
    public async Task PingAsync_NoReply_TimesOut()
    {
        var (client, server) = await ConnectApprovedAsync(
            configure: options => options.RequestTimeout = TimeSpan.FromMilliseconds(50));

        var pending = client.PingAsync();
        await server.ReadClientMessageAsync();

        var error = await Assert.ThrowsAsync<IntegrationClientException>(() => pending);
        Assert.Equal("timeout", error.ErrorCode);
    }

    [Fact]
    public async Task BridgeStatus_UpdatesAndRaisesStateChanged()
    {
        var (client, server) = await ConnectApprovedAsync();
        var notifications = 0;
        client.StateChanged += _ => Interlocked.Increment(ref notifications);

        server.SendMessage(IntegrationWireMessage.BridgeStatus(
            bridgeEnabled: false,
            emulationRunning: false,
            translationPaused: true,
            latchedSlot: 0,
            selectedSlot: 3,
            slotCount: 4,
            targetProcessGateOpen: false,
            seq: 7));

        await WaitUntilAsync(() => client.BridgeStatus?.SlotCount == 4 && client.BridgeStatus.SelectedSlot == 3);
        Assert.NotNull(client.BridgeStatus);
        Assert.False(client.BridgeStatus!.BridgeEnabled);
        Assert.False(client.BridgeStatus.EmulationRunning);
        Assert.True(client.BridgeStatus.TranslationPaused);
        Assert.Equal(0, client.BridgeStatus.LatchedSlot);
        Assert.Equal(3, client.BridgeStatus.SelectedSlot);
        Assert.False(client.BridgeStatus.TargetProcessGateOpen);
        Assert.True(Volatile.Read(ref notifications) >= 1);
        Assert.Equal(IntegrationClientState.Approved, client.State);
    }

    [Fact]
    public async Task ServerEofWhileApproved_SetsDisconnectedAndFailsPending()
    {
        var (client, server) = await ConnectApprovedAsync();
        var pending = client.GetStateAsync();
        await server.ReadClientMessageAsync();

        server.CloseFromServer();

        var error = await Assert.ThrowsAsync<IntegrationClientException>(() => pending);
        Assert.Equal("disconnected", error.ErrorCode);
        await WaitUntilAsync(() => client.State == IntegrationClientState.Disconnected);
        Assert.False(client.IsApproved);
        Assert.Equal("disconnected", client.LastErrorCode);
    }

    [Fact]
    public async Task RequestCapabilitiesAsync_PendingThenApproved_UpdatesGrantedSet()
    {
        var (client, server) = await ConnectApprovedAsync(
            capabilities: new[] { Capabilities.PadAnalogRight },
            grantedCapabilities: new[] { Capabilities.PadAnalogRight });

        var requestTask = client.RequestCapabilitiesAsync(new[] { Capabilities.PadFull, Capabilities.StateRead });
        var request = await server.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.CapabilitiesRequest, request.Type);
        Assert.Equal(new[] { Capabilities.PadFull, Capabilities.StateRead }, request.Capabilities);
        await requestTask;
        Assert.True(client.HasPendingCapabilityRequest);
        Assert.Equal(IntegrationClientState.Approved, client.State);

        server.SendMessage(IntegrationWireMessage.ApprovalPending(
            "aim-assist",
            "req-2",
            new[] { Capabilities.PadFull, Capabilities.StateRead },
            new[] { Capabilities.PadAnalogRight }));
        await WaitUntilAsync(() => client.PendingApproval is not null);
        Assert.Equal("req-2", client.PendingApproval!.RequestId);
        Assert.Equal(IntegrationClientState.Approved, client.State);

        server.SendMessage(IntegrationWireMessage.ApprovalResultApproved(
            "req-2",
            new[] { Capabilities.PadAnalogRight, Capabilities.PadFull, Capabilities.StateRead }));
        await WaitUntilAsync(() => !client.HasPendingCapabilityRequest);

        Assert.Null(client.PendingApproval);
        Assert.Equal(
            new[] { Capabilities.PadAnalogRight, Capabilities.PadFull, Capabilities.StateRead },
            client.GrantedCapabilities);
        Assert.Equal(IntegrationClientState.Approved, client.State);
    }

    [Fact]
    public async Task RequestCapabilitiesAsync_HostError_ClearsPendingFlagAndRecordsError()
    {
        var (client, server) = await ConnectApprovedAsync(
            capabilities: new[] { Capabilities.PadAnalogRight },
            grantedCapabilities: new[] { Capabilities.PadAnalogRight });

        await client.RequestCapabilitiesAsync(new[] { Capabilities.PadFull });
        var request = await server.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.CapabilitiesRequest, request.Type);
        Assert.True(client.HasPendingCapabilityRequest);

        server.SendMessage(IntegrationWireMessage.Error(
            ErrorCodes.BridgeDisabled,
            "The bridge was disabled.",
            requestType: MessageTypes.CapabilitiesRequest));

        await WaitUntilAsync(() => !client.HasPendingCapabilityRequest);
        Assert.Equal(ErrorCodes.BridgeDisabled, client.LastErrorCode);
        Assert.Equal(IntegrationClientState.Approved, client.State);
        Assert.Equal(new[] { Capabilities.PadAnalogRight }, client.GrantedCapabilities);
    }

    [Fact]
    public async Task RequestCapabilitiesAsync_AllAlreadyGranted_IsNoOp()
    {
        var (client, server) = await ConnectApprovedAsync();

        await client.RequestCapabilitiesAsync(DefaultCapabilities);

        Assert.False(client.HasPendingCapabilityRequest);
        Assert.False(server.TryReadClientLine(out _));
        Assert.Equal(IntegrationClientState.Approved, client.State);
    }

    [Theory]
    [InlineData(ApprovalReasons.Denied, "denied")]
    [InlineData(ApprovalReasons.Timeout, "timeout")]
    public async Task PostHandshakeDenial_OtherThanRevoked_KeepsApprovedAndRecordsError(string reason, string expectedCode)
    {
        var (client, server) = await ConnectApprovedAsync();
        await client.RequestCapabilitiesAsync(new[] { Capabilities.PadFull });
        await server.ReadClientMessageAsync();

        server.SendMessage(IntegrationWireMessage.ApprovalResultDenied("req-2", reason));

        await WaitUntilAsync(() => client.LastErrorCode == expectedCode);
        Assert.Equal(IntegrationClientState.Approved, client.State);
        Assert.Equal(DefaultCapabilities, client.GrantedCapabilities);
        Assert.False(client.HasPendingCapabilityRequest);
        Assert.Null(client.PendingApproval);
    }

    [Fact]
    public async Task PostHandshakeRevoked_SetsRevokedClearsGrantsAndFailsPending()
    {
        var (client, server) = await ConnectApprovedAsync();
        var pending = client.GetStateAsync();
        await server.ReadClientMessageAsync();

        server.SendMessage(IntegrationWireMessage.ApprovalResultDenied("req-3", ApprovalReasons.Revoked));

        var error = await Assert.ThrowsAsync<IntegrationClientException>(() => pending);
        Assert.Equal(ApprovalReasons.Revoked, error.ErrorCode);
        await WaitUntilAsync(() => client.State == IntegrationClientState.Revoked);
        Assert.Empty(client.GrantedCapabilities);
        Assert.Equal(ApprovalReasons.Revoked, client.LastErrorCode);
        Assert.False(client.HasPendingCapabilityRequest);

        var setError = await Assert.ThrowsAsync<IntegrationClientException>(
            () => client.SetStateAsync(new Dictionary<string, double> { [Pad.RightStickX] = 0.1 }));
        Assert.Equal("not-approved", setError.ErrorCode);
    }

    [Fact]
    public async Task OversizeServerLine_FailsConnectionWithFrameTooLarge()
    {
        var (client, server) = await ConnectApprovedAsync();

        server.SendRaw(new string('x', IntegrationProtocol.MaxLineBytes + 8) + "\n");

        await WaitUntilAsync(() => client.State == IntegrationClientState.Disconnected);
        Assert.Equal(ErrorCodes.FrameTooLarge, client.LastErrorCode);
        Assert.False(client.IsApproved);
    }

    [Fact]
    public async Task MalformedServerLine_FailsConnectionWithInvalidMessage()
    {
        var (client, server) = await ConnectApprovedAsync();

        server.SendLine("not a json object");

        await WaitUntilAsync(() => client.State == IntegrationClientState.Disconnected);
        Assert.Equal(ErrorCodes.InvalidMessage, client.LastErrorCode);
    }

    [Fact]
    public async Task UnknownHostMessageType_IsIgnoredForForwardCompatibility()
    {
        var (client, server) = await ConnectApprovedAsync();

        server.SendLine("{\"v\":1,\"type\":\"future.event\",\"detail\":\"new in v2\"}");

        var ping = client.PingAsync();
        var request = await server.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.Ping, request.Type);
        server.SendMessage(IntegrationWireMessage.Pong(request.Id!.Value));
        await ping;

        Assert.Equal(IntegrationClientState.Approved, client.State);
        Assert.Null(client.LastErrorCode);
    }

    [Fact]
    public async Task DisposeAsync_IsIdempotentDisconnectsAndFailsPending()
    {
        var (client, server) = await ConnectApprovedAsync();
        var pending = client.GetStateAsync();
        await server.ReadClientMessageAsync();

        await client.DisposeAsync();

        var error = await Assert.ThrowsAsync<IntegrationClientException>(() => pending);
        Assert.Equal("disconnected", error.ErrorCode);
        Assert.Equal(IntegrationClientState.Disconnected, client.State);

        await client.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(
            () => client.SetStateAsync(new Dictionary<string, double> { [Pad.RightStickX] = 0.5 }));
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.ConnectAsync());
    }

    [Fact]
    public async Task Reconnect_AfterDisconnect_ResetsSequenceAndGrants()
    {
        var first = new FakeServerStream();
        var second = new FakeServerStream();
        var streams = new Queue<FakeServerStream>();
        streams.Enqueue(first);
        streams.Enqueue(second);

        var options = new BreadIntegrationClientOptions
        {
            ClientId = "aim-assist",
            RequestedCapabilities = new[] { Capabilities.PadAnalogRight },
            StreamFactory = _ => Task.FromResult<Stream>(streams.Dequeue()),
            RequestTimeout = TimeSpan.FromMilliseconds(500),
        };
        await using var client = new BreadIntegrationClient(options);

        var firstConnect = client.ConnectAsync();
        await first.ReadClientMessageAsync();
        first.SendMessage(HelloOk(new[] { Capabilities.PadAnalogRight }));
        await firstConnect;

        await client.SetStateAsync(new Dictionary<string, double> { [Pad.RightStickX] = 0.1 });
        var firstState = await first.ReadClientMessageAsync();
        Assert.Equal(1, firstState.Seq);

        first.CloseFromServer();
        await WaitUntilAsync(() => client.State == IntegrationClientState.Disconnected);
        Assert.Empty(client.GrantedCapabilities);

        var secondConnect = client.ConnectAsync();
        var hello = await second.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.Hello, hello.Type);
        second.SendMessage(HelloOk(new[] { Capabilities.PadAnalogRight }));
        await secondConnect;

        Assert.Equal(IntegrationClientState.Approved, client.State);
        Assert.Equal(new[] { Capabilities.PadAnalogRight }, client.GrantedCapabilities);

        await client.SetStateAsync(new Dictionary<string, double> { [Pad.RightStickX] = 0.2 });
        var secondState = await second.ReadClientMessageAsync();
        Assert.Equal(1, secondState.Seq);
    }

    [Fact]
    public void Constructor_InvalidOptions_ThrowArgumentException()
    {
        Assert.Throws<ArgumentException>(() => new BreadIntegrationClient(new BreadIntegrationClientOptions
        {
            ClientId = "Bad ID",
            RequestedCapabilities = DefaultCapabilities,
        }));

        Assert.Throws<ArgumentException>(() => new BreadIntegrationClient(new BreadIntegrationClientOptions
        {
            ClientId = "aim-assist",
            RequestedCapabilities = Array.Empty<string>(),
        }));

        Assert.Throws<ArgumentException>(() => new BreadIntegrationClient(new BreadIntegrationClientOptions
        {
            ClientId = "aim-assist",
            RequestedCapabilities = new[] { "pad.unknown" },
        }));

        Assert.Throws<ArgumentException>(() => new BreadIntegrationClient(new BreadIntegrationClientOptions
        {
            ClientId = "aim-assist",
            RequestedCapabilities = new[] { Capabilities.PadFull, Capabilities.PadFull },
        }));

        Assert.Throws<ArgumentException>(() => new BreadIntegrationClient(new BreadIntegrationClientOptions
        {
            ClientId = "aim-assist",
            RequestedCapabilities = DefaultCapabilities,
            PipeName = "not-a-pipe",
        }));

        Assert.Throws<ArgumentException>(() => new BreadIntegrationClient(new BreadIntegrationClientOptions
        {
            ClientId = "aim-assist",
            RequestedCapabilities = DefaultCapabilities,
            ClientName = " ",
        }));
    }

    [Fact]
    public void Options_Defaults_AreApplied()
    {
        var options = new BreadIntegrationClientOptions
        {
            ClientId = "aim-assist",
            RequestedCapabilities = DefaultCapabilities,
        };

        Assert.Equal("aim-assist", options.EffectiveClientName);
        Assert.Equal(BreadPipeName.ForCurrentUser(), options.EffectivePipeName);
        Assert.Equal(TimeSpan.FromSeconds(5), options.ConnectTimeout);
        Assert.Equal(TimeSpan.FromSeconds(10), options.RequestTimeout);
    }

    [Fact]
    public async Task RequestCapabilitiesAsync_RejectsInvalidLists()
    {
        var (client, _) = await ConnectApprovedAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => client.RequestCapabilitiesAsync(Array.Empty<string>()));
        await Assert.ThrowsAsync<ArgumentException>(
            () => client.RequestCapabilitiesAsync(new[] { "pad.unknown" }));
        await Assert.ThrowsAsync<ArgumentException>(
            () => client.RequestCapabilitiesAsync(new[] { Capabilities.PadFull, Capabilities.PadFull }));
    }

    [Fact]
    public async Task SetStateAsync_ConcurrentWrites_SequenceMatchesWireOrder()
    {
        var (client, server) = await ConnectApprovedAsync();
        var firstWriteEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirstWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writeCalls = 0;
        server.BeforeWriteAsync = async ct =>
        {
            if (Interlocked.Increment(ref writeCalls) == 1)
            {
                firstWriteEntered.TrySetResult();
                await releaseFirstWrite.Task.WaitAsync(ct);
            }
        };

        // The first write holds the client's write lock inside the stream write.
        var first = client.SetStateAsync(new Dictionary<string, double> { [Pad.RightStickX] = 0.25 });
        await firstWriteEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // The second call is queued behind the write lock and has not written anything yet.
        var second = client.SetStateAsync(new Dictionary<string, double> { [Pad.RightStickX] = 0.5 });
        Assert.False(second.IsCompleted);

        releaseFirstWrite.TrySetResult();
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        await second.WaitAsync(TimeSpan.FromSeconds(5));

        var firstMessage = await server.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.StateSet, firstMessage.Type);
        Assert.Equal(1, firstMessage.Seq);
        Assert.Equal(0.25, firstMessage.Controls![Pad.RightStickX]);

        var secondMessage = await server.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.StateSet, secondMessage.Type);
        Assert.Equal(2, secondMessage.Seq);
        Assert.Equal(0.5, secondMessage.Controls![Pad.RightStickX]);
        Assert.Equal(IntegrationClientState.Approved, client.State);
    }

    [Fact]
    public async Task Reconnect_WhileOldReadLoopUnwinds_NewConnectionStaysApproved()
    {
        var first = new FakeServerStream();
        var second = new FakeServerStream();
        var streams = new Queue<FakeServerStream>();
        streams.Enqueue(first);
        streams.Enqueue(second);

        var options = new BreadIntegrationClientOptions
        {
            ClientId = "aim-assist",
            ClientName = "Aim Assist",
            RequestedCapabilities = DefaultCapabilities,
            StreamFactory = _ => Task.FromResult<Stream>(streams.Dequeue()),
            ConnectTimeout = TimeSpan.FromMilliseconds(500),
            RequestTimeout = TimeSpan.FromMilliseconds(500),
        };
        await using var client = new BreadIntegrationClient(options);

        // Read call 1 returns hello.ok, call 2 returns the revocation, and call 3 (the read after
        // the revocation, still on the old connection) is held until the test releases it.
        var oldReadBlocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseOldRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        first.BeforeReadAsync = async (call, _) =>
        {
            if (call == 3)
            {
                oldReadBlocked.TrySetResult();
                await releaseOldRead.Task.ConfigureAwait(false);
            }
        };

        var firstConnect = client.ConnectAsync();
        var firstHello = await first.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.Hello, firstHello.Type);
        var oldLoop = client.CurrentReadLoopTask;
        Assert.NotNull(oldLoop);
        first.SendMessage(HelloOk());
        await firstConnect.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(IntegrationClientState.Approved, client.State);

        // Post-handshake revocation is terminal for the old connection while its read loop keeps
        // running until the host closes or the client reconnects.
        first.SendMessage(IntegrationWireMessage.ApprovalResultDenied("req-3", ApprovalReasons.Revoked));
        await oldReadBlocked.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(IntegrationClientState.Revoked, client.State);
        Assert.Empty(client.GrantedCapabilities);
        Assert.False(oldLoop!.IsCompleted);

        var secondConnect = client.ConnectAsync();
        var secondHello = await second.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.Hello, secondHello.Type);
        second.SendMessage(HelloOk());
        await secondConnect.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(IntegrationClientState.Approved, client.State);
        Assert.False(oldLoop.IsCompleted);

        // Let the stale read loop finish. Its teardown must not touch the new connection.
        releaseOldRead.TrySetResult();
        await oldLoop.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(IntegrationClientState.Approved, client.State);
        Assert.True(client.IsApproved);
        Assert.Equal(DefaultCapabilities, client.GrantedCapabilities);
        Assert.Null(client.LastErrorCode);
        Assert.False(second.IsDisposed);

        await client.SetStateAsync(new Dictionary<string, double> { [Pad.RightStickX] = 0.4 });
        var state = await second.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.StateSet, state.Type);
        Assert.Equal(1, state.Seq);
        Assert.Equal(IntegrationClientState.Approved, client.State);
    }

    [Fact]
    public async Task StateChanged_OnWriteFailure_IsRaisedOutsideWriteLock()
    {
        var (client, server) = await ConnectApprovedAsync();
        var writeEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writeCalls = 0;
        server.BeforeWriteAsync = async ct =>
        {
            if (Interlocked.Increment(ref writeCalls) == 1)
            {
                writeEntered.TrySetResult();
                await releaseWrite.Task.WaitAsync(ct);
                throw new IOException("simulated write failure");
            }
        };

        var subscriberDone = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task? queuedWrite = null;
        client.StateChanged += c =>
        {
            if (c.State == IntegrationClientState.Disconnected && queuedWrite is not null)
            {
                WaitForQueuedWriteInSubscriber(client, queuedWrite, subscriberDone);
            }
        };

        var failingWrite = client.SetStateAsync(new Dictionary<string, double> { [Pad.RightStickX] = 0.1 });
        await writeEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Queued behind the write lock held by the failing write.
        queuedWrite = client.SetStateAsync(new Dictionary<string, double> { [Pad.RightStickX] = 0.2 });
        Assert.False(queuedWrite.IsCompleted);

        releaseWrite.TrySetResult();

        var error = await Assert.ThrowsAsync<IntegrationClientException>(() => failingWrite);
        Assert.Equal("disconnected", error.ErrorCode);

        // If StateChanged were raised while the write lock was held, the subscriber's wait for
        // the queued write would stall until its timeout and report false.
        Assert.True(await subscriberDone.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(IntegrationClientState.Disconnected, client.State);
    }

    [Fact]
    public async Task HostError_OnlyClearsPendingCapabilityFlagForCapabilitiesRequest()
    {
        var (client, server) = await ConnectApprovedAsync(
            capabilities: new[] { Capabilities.PadAnalogRight },
            grantedCapabilities: new[] { Capabilities.PadAnalogRight });

        await client.RequestCapabilitiesAsync(new[] { Capabilities.PadFull });
        await server.ReadClientMessageAsync();
        server.SendMessage(IntegrationWireMessage.ApprovalPending(
            "aim-assist",
            "req-2",
            new[] { Capabilities.PadFull },
            new[] { Capabilities.PadAnalogRight }));
        await WaitUntilAsync(() => client.PendingApproval is not null);
        Assert.True(client.HasPendingCapabilityRequest);

        // An unrelated error (a rejected state.set) must not clear the pending capability flag.
        server.SendMessage(IntegrationWireMessage.Error(
            ErrorCodes.RateLimited,
            "Slow down.",
            requestType: MessageTypes.StateSet));
        await WaitUntilAsync(() => client.LastErrorCode == ErrorCodes.RateLimited);
        Assert.True(client.HasPendingCapabilityRequest);
        Assert.Equal(IntegrationClientState.Approved, client.State);

        server.SendMessage(IntegrationWireMessage.Error(
            ErrorCodes.InvalidCapability,
            "Unknown capability.",
            requestType: MessageTypes.CapabilitiesRequest));
        await WaitUntilAsync(() => !client.HasPendingCapabilityRequest);
        Assert.Equal(ErrorCodes.InvalidCapability, client.LastErrorCode);
        Assert.Equal(IntegrationClientState.Approved, client.State);
    }

    [Fact]
    public async Task GrantedCapabilities_ReturnsReadOnlyView()
    {
        var (client, _) = await ConnectApprovedAsync();

        var granted = client.GrantedCapabilities;
        Assert.False(granted is string[]);
        var asList = Assert.IsAssignableFrom<IList<string>>(granted);
        Assert.Throws<NotSupportedException>(() => asList.Add(Capabilities.PadFull));
        Assert.Throws<NotSupportedException>(() => asList[0] = Capabilities.PadFull);
        Assert.Equal(DefaultCapabilities, granted);

        // The internal grant set is unchanged: a control outside the grants is still rejected.
        var error = await Assert.ThrowsAsync<IntegrationClientException>(
            () => client.SetStateAsync(new Dictionary<string, double> { [Pad.FaceSouth] = 1.0 }));
        Assert.Equal("invalid-state", error.ErrorCode);
        Assert.Equal(DefaultCapabilities, client.GrantedCapabilities);
    }

    [Fact]
    public async Task SetStateAsync_AllocatesSequenceInsideWriteLock_NotBefore()
    {
        var (client, server) = await ConnectApprovedAsync();
        var firstPaused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hookCalls = 0;
        client.BeforeWriteLockHook = () =>
        {
            if (Interlocked.Increment(ref hookCalls) == 1)
            {
                firstPaused.TrySetResult();
                return releaseFirst.Task;
            }

            return Task.CompletedTask;
        };

        // The first call is paused after validation and before it enters the write lock.
        var first = client.SetStateAsync(new Dictionary<string, double> { [Pad.RightStickX] = 0.25 });
        await firstPaused.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // The second call runs through the lock while the first is still paused. With the
        // sequence number allocated inside the lock it takes seq 1; an implementation that
        // allocated before the lock would give the paused first call seq 1 and the wire order
        // would be 2 then 1.
        var second = client.SetStateAsync(new Dictionary<string, double> { [Pad.RightStickX] = 0.5 });
        await second.WaitAsync(TimeSpan.FromSeconds(5));

        var firstOnWire = await server.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.StateSet, firstOnWire.Type);
        Assert.Equal(1, firstOnWire.Seq);
        Assert.Equal(0.5, firstOnWire.Controls![Pad.RightStickX]);

        releaseFirst.TrySetResult();
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        client.BeforeWriteLockHook = null;

        var secondOnWire = await server.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.StateSet, secondOnWire.Type);
        Assert.Equal(2, secondOnWire.Seq);
        Assert.Equal(0.25, secondOnWire.Controls![Pad.RightStickX]);
        Assert.Equal(IntegrationClientState.Approved, client.State);
    }

    [Fact]
    public async Task RequestCapabilitiesAsync_PausedAcrossReconnect_DoesNotLeaveNewConnectionFlagSet()
    {
        var first = new FakeServerStream();
        var second = new FakeServerStream();
        var streams = new Queue<FakeServerStream>();
        streams.Enqueue(first);
        streams.Enqueue(second);

        var options = new BreadIntegrationClientOptions
        {
            ClientId = "aim-assist",
            ClientName = "Aim Assist",
            RequestedCapabilities = new[] { Capabilities.PadAnalogRight },
            StreamFactory = _ => Task.FromResult<Stream>(streams.Dequeue()),
            ConnectTimeout = TimeSpan.FromMilliseconds(500),
            RequestTimeout = TimeSpan.FromMilliseconds(500),
        };
        await using var client = new BreadIntegrationClient(options);

        var firstConnect = client.ConnectAsync();
        await first.ReadClientMessageAsync();
        first.SendMessage(HelloOk(new[] { Capabilities.PadAnalogRight }));
        await firstConnect.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(IntegrationClientState.Approved, client.State);

        // Pause the capabilities.request write in flight on the old connection.
        var writeEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        first.BeforeWriteAsync = async _ =>
        {
            writeEntered.TrySetResult();
            await releaseWrite.Task.ConfigureAwait(false);
        };

        var oldRequest = client.RequestCapabilitiesAsync(new[] { Capabilities.PadFull });
        await writeEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(client.HasPendingCapabilityRequest);

        // Revoke the old connection, then reconnect while the old call is still paused.
        first.SendMessage(IntegrationWireMessage.ApprovalResultDenied("req-2", ApprovalReasons.Revoked));
        await WaitUntilAsync(() => client.State == IntegrationClientState.Revoked);
        Assert.False(client.HasPendingCapabilityRequest);

        var secondConnect = client.ConnectAsync();

        // Release the old write: its transport is disposed, so the old call fails cleanly and
        // releases the write lock for the new connection's hello.
        releaseWrite.TrySetResult();
        var oldError = await Assert.ThrowsAsync<IntegrationClientException>(() => oldRequest);
        Assert.Equal("disconnected", oldError.ErrorCode);

        var hello = await second.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.Hello, hello.Type);
        second.SendMessage(HelloOk(new[] { Capabilities.PadAnalogRight }));
        await secondConnect.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(IntegrationClientState.Approved, client.State);
        Assert.False(client.HasPendingCapabilityRequest);

        // A fresh capability request on the new connection still works.
        await client.RequestCapabilitiesAsync(new[] { Capabilities.PadFull });
        var request = await second.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.CapabilitiesRequest, request.Type);
        Assert.Equal(new[] { Capabilities.PadFull }, request.Capabilities);
        Assert.True(client.HasPendingCapabilityRequest);

        second.SendMessage(IntegrationWireMessage.ApprovalPending(
            "aim-assist",
            "req-3",
            new[] { Capabilities.PadFull },
            new[] { Capabilities.PadAnalogRight }));
        await WaitUntilAsync(() => client.PendingApproval is not null);
        Assert.Equal(IntegrationClientState.Approved, client.State);

        second.SendMessage(IntegrationWireMessage.Error(
            ErrorCodes.InvalidCapability,
            "Unknown capability.",
            requestType: MessageTypes.CapabilitiesRequest));
        await WaitUntilAsync(() => !client.HasPendingCapabilityRequest);
        Assert.Equal(IntegrationClientState.Approved, client.State);
    }

    [Fact]
    public async Task HostCloseMidLine_DiscardsPartialLineAndReportsDisconnected()
    {
        var (client, server) = await ConnectApprovedAsync();

        server.SendRaw("{\"v\":1,\"type\":\"bridge.status\",\"bridgeEnabled\":fa");
        server.CloseFromServer();

        await WaitUntilAsync(() => client.State == IntegrationClientState.Disconnected);
        Assert.Equal("disconnected", client.LastErrorCode);
        Assert.False(client.IsApproved);
    }

    [Fact]
    public async Task LineReader_DiscardsUnterminatedTrailingLineAtEof()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(
            "{\"v\":1,\"type\":\"pong\",\"id\":1}\n{\"v\":1,\"type\":\"po"));
        var reader = new IntegrationLineReader(stream, IntegrationProtocol.MaxLineBytes);

        var complete = await reader.ReadLineAsync(CancellationToken.None);
        Assert.Equal("{\"v\":1,\"type\":\"pong\",\"id\":1}", Encoding.UTF8.GetString(complete!));
        Assert.Null(await reader.ReadLineAsync(CancellationToken.None));
    }

    [Fact]
    public async Task LineReader_ReadsCrLfLineAndDiscardsUnterminatedTrailingBytes()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("{\"v\":1}\r\n{\"v\":1,\"type\":"));
        var reader = new IntegrationLineReader(stream, IntegrationProtocol.MaxLineBytes);

        var first = await reader.ReadLineAsync(CancellationToken.None);
        Assert.Equal("{\"v\":1}", Encoding.UTF8.GetString(first!));
        Assert.Null(await reader.ReadLineAsync(CancellationToken.None));
    }

    private static void WaitForQueuedWriteInSubscriber(
        BreadIntegrationClient client,
        Task queuedWrite,
        TaskCompletionSource<bool> done)
    {
        try
        {
            var queuedCompleted = false;
            try
            {
                queuedCompleted = queuedWrite.Wait(TimeSpan.FromSeconds(4));
            }
            catch (AggregateException)
            {
                // The queued write failed because the connection closed; it completed.
                queuedCompleted = true;
            }

            client.ReleaseStateAsync().Wait(TimeSpan.FromSeconds(4));
            done.TrySetResult(queuedCompleted);
        }
        catch (Exception ex)
        {
            done.TrySetException(ex);
        }
    }

    private static (BreadIntegrationClient Client, FakeServerStream Server) CreateClient(
        IReadOnlyList<string>? capabilities = null,
        Action<BreadIntegrationClientOptions>? configure = null)
    {
        var server = new FakeServerStream();
        var options = new BreadIntegrationClientOptions
        {
            ClientId = "aim-assist",
            ClientName = "Aim Assist",
            RequestedCapabilities = capabilities ?? DefaultCapabilities,
            StreamFactory = _ => Task.FromResult<Stream>(server),
            ConnectTimeout = TimeSpan.FromMilliseconds(500),
            RequestTimeout = TimeSpan.FromMilliseconds(500),
        };
        configure?.Invoke(options);
        return (new BreadIntegrationClient(options), server);
    }

    private static async Task<(BreadIntegrationClient Client, FakeServerStream Server)> ConnectApprovedAsync(
        IReadOnlyList<string>? capabilities = null,
        IReadOnlyList<string>? grantedCapabilities = null,
        Action<BreadIntegrationClientOptions>? configure = null)
    {
        var (client, server) = CreateClient(capabilities, configure);
        var connectTask = client.ConnectAsync();
        var hello = await server.ReadClientMessageAsync();
        Assert.Equal(MessageTypes.Hello, hello.Type);
        server.SendMessage(HelloOk(grantedCapabilities ?? capabilities ?? DefaultCapabilities));
        await connectTask;
        Assert.Equal(IntegrationClientState.Approved, client.State);
        return (client, server);
    }

    private static IntegrationWireMessage HelloOk(IReadOnlyList<string>? capabilities = null) =>
        IntegrationWireMessage.HelloOk(
            "aim-assist",
            "session-1",
            capabilities ?? DefaultCapabilities,
            bridgeEnabled: true,
            emulationRunning: true,
            translationPaused: false,
            latchedSlot: 1,
            selectedSlot: 2,
            slotCount: 4,
            targetProcessGateOpen: true,
            IntegrationLimits.Default);

    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 2000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 >= deadline)
            {
                Assert.Fail("Condition was not met within " + timeoutMs + " ms.");
            }

            await Task.Delay(10);
        }
    }
}

/// <summary>
/// In-memory full-duplex stream standing in for the host pipe. Server-to-client bytes come
/// from <see cref="SendLine"/>/<see cref="SendRaw"/>; client-to-server bytes are split into
/// lines and exposed through <see cref="ReadClientMessageAsync"/>.
/// </summary>
internal sealed class FakeServerStream : Stream
{
    private readonly Channel<byte[]> _toClient = Channel.CreateUnbounded<byte[]>();
    private readonly Channel<string> _clientLines = Channel.CreateUnbounded<string>();
    private readonly object _gate = new();
    private readonly List<byte> _clientBytes = new();
    private byte[] _current = Array.Empty<byte>();
    private int _currentOffset;
    private int _readCalls;
    private int _writeCalls;

    /// <summary>
    /// Optional hook invoked at the start of every <see cref="ReadAsync"/> with the 1-based read
    /// call number. The hook may await a gate to hold the reader at that point.
    /// </summary>
    public Func<int, CancellationToken, Task>? BeforeReadAsync { get; set; }

    /// <summary>
    /// Optional hook invoked at the start of every <see cref="WriteAsync"/>. The hook may await a
    /// gate (to hold the write in flight) or throw (to simulate a write failure).
    /// </summary>
    public Func<CancellationToken, Task>? BeforeWriteAsync { get; set; }

    public bool IsDisposed { get; private set; }

    public int ReadCallCount => Volatile.Read(ref _readCalls);

    public int WriteCallCount => Volatile.Read(ref _writeCalls);

    public override bool CanRead => true;

    public override bool CanWrite => true;

    public override bool CanSeek => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public void SendLine(string line) =>
        _toClient.Writer.TryWrite(Encoding.UTF8.GetBytes(line + "\n"));

    public void SendRaw(string text) =>
        _toClient.Writer.TryWrite(Encoding.UTF8.GetBytes(text));

    public void SendMessage(IntegrationWireMessage message)
    {
        if (!IntegrationWireCodec.TryEncode(message, out var line))
        {
            throw new InvalidOperationException("Test message did not encode.");
        }

        SendLine(line);
    }

    public void CloseFromServer() => _toClient.Writer.TryComplete();

    public bool TryReadClientLine(out string line) => _clientLines.Reader.TryRead(out line!);

    public async Task<string> ReadClientLineAsync(int timeoutMs = 2000)
    {
        using var timeout = new CancellationTokenSource(timeoutMs);
        return await _clientLines.Reader.ReadAsync(timeout.Token);
    }

    public async Task<IntegrationWireMessage> ReadClientMessageAsync(int timeoutMs = 2000)
    {
        var line = await ReadClientLineAsync(timeoutMs);
        Assert.True(
            IntegrationWireCodec.TryDecode(Encoding.UTF8.GetBytes(line), out var message, out _),
            "Client line did not decode: " + line);
        return message!;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.Length == 0)
        {
            return 0;
        }

        var call = Interlocked.Increment(ref _readCalls);
        if (BeforeReadAsync is { } readHook)
        {
            await readHook(call, cancellationToken).ConfigureAwait(false);
        }

        while (true)
        {
            if (_currentOffset < _current.Length)
            {
                var take = Math.Min(buffer.Length, _current.Length - _currentOffset);
                _current.AsMemory(_currentOffset, take).CopyTo(buffer);
                _currentOffset += take;
                return take;
            }

            if (!await _toClient.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return 0;
            }

            if (_toClient.Reader.TryRead(out var chunk))
            {
                _current = chunk;
                _currentOffset = 0;
            }
        }
    }

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _writeCalls);
        if (BeforeWriteAsync is { } writeHook)
        {
            await writeHook(cancellationToken).ConfigureAwait(false);
        }

        ObjectDisposedException.ThrowIf(IsDisposed, this);

        lock (_gate)
        {
            _clientBytes.AddRange(buffer.ToArray());
            while (true)
            {
                var newline = _clientBytes.IndexOf((byte)'\n');
                if (newline < 0)
                {
                    break;
                }

                var lineBytes = _clientBytes.GetRange(0, newline).ToArray();
                _clientBytes.RemoveRange(0, newline + 1);
                _clientLines.Writer.TryWrite(Encoding.UTF8.GetString(lineBytes));
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        IsDisposed = true;
        base.Dispose(disposing);
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();
}
