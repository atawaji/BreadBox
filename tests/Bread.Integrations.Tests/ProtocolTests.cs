namespace Bread.Integrations.Tests;

using System.Text;
using Bread.Integrations.Protocol;

public sealed class ProtocolTests
{
    private static string Encode(IntegrationWireMessage message)
    {
        Assert.True(IntegrationWireCodec.TryEncode(message, out var line), "expected the message to encode");
        return line;
    }

    private static IntegrationWireMessage Decode(string json)
    {
        Assert.True(
            IntegrationWireCodec.TryDecode(Encoding.UTF8.GetBytes(json), out var message, out var error),
            error is null ? "decode failed" : error.Code + ": " + error.Message);
        Assert.NotNull(message);
        return message!;
    }

    private static IntegrationWireError DecodeError(string json) =>
        DecodeError(Encoding.UTF8.GetBytes(json));

    private static IntegrationWireError DecodeError(byte[] bytes)
    {
        Assert.False(IntegrationWireCodec.TryDecode(bytes, out _, out var error));
        Assert.NotNull(error);
        return error!;
    }

    // ---------------------------------------------------------------- round trips / JSON shape

    [Fact]
    public void Hello_EncodesCamelCaseEnvelope_AndRoundTrips()
    {
        var line = Encode(IntegrationWireMessage.Hello("aim-assist", "Aim Assist", "1.2.0"));

        Assert.Equal(
            "{\"v\":1,\"type\":\"hello\",\"clientId\":\"aim-assist\",\"clientName\":\"Aim Assist\",\"clientVersion\":\"1.2.0\",\"protocolVersion\":1,\"capabilities\":[]}",
            line);

        var decoded = Decode(line);
        Assert.Equal(1, decoded.V);
        Assert.Equal(MessageTypes.Hello, decoded.Type);
        Assert.Equal("aim-assist", decoded.ClientId);
        Assert.Equal("Aim Assist", decoded.ClientName);
        Assert.Equal("1.2.0", decoded.ClientVersion);
        Assert.Equal(1, decoded.ProtocolVersion);
        Assert.NotNull(decoded.Capabilities);
        Assert.Empty(decoded.Capabilities);
    }

    [Fact]
    public void Hello_EncodesRequestedCapabilities_AndRoundTrips()
    {
        var line = Encode(IntegrationWireMessage.Hello(
            "aim-assist",
            "Aim Assist",
            capabilities: new[] { Capabilities.PadAnalogRight }));

        Assert.Contains("\"type\":\"hello\"", line, StringComparison.Ordinal);
        Assert.Contains("\"capabilities\":[\"pad.analog.right\"]", line, StringComparison.Ordinal);
        Assert.DoesNotContain("clientVersion", line, StringComparison.Ordinal);

        var decoded = Decode(line);
        Assert.Equal(MessageTypes.Hello, decoded.Type);
        Assert.Equal("aim-assist", decoded.ClientId);
        Assert.Equal("Aim Assist", decoded.ClientName);
        Assert.Null(decoded.ClientVersion);
        Assert.Equal(new[] { "pad.analog.right" }, decoded.Capabilities);
    }

    [Fact]
    public void StateSet_EncodesSeqAndControls_AndRoundTrips()
    {
        var controls = new Dictionary<string, double>
        {
            [Pad.RightStickX] = 0.5,
            [Pad.RightStickY] = -0.25,
        };

        var line = Encode(IntegrationWireMessage.StateSet(4, controls));

        Assert.Equal(
            "{\"v\":1,\"type\":\"state.set\",\"seq\":4,\"controls\":{\"Pad.RightStickX\":0.5,\"Pad.RightStickY\":-0.25}}",
            line);

        var decoded = Decode(line);
        Assert.Equal(MessageTypes.StateSet, decoded.Type);
        Assert.Equal(4, decoded.Seq);
        Assert.NotNull(decoded.Controls);
        Assert.Equal(2, decoded.Controls.Count);
        Assert.Equal(0.5, decoded.Controls[Pad.RightStickX]);
        Assert.Equal(-0.25, decoded.Controls[Pad.RightStickY]);
    }

    [Fact]
    public void StateRelease_EncodesMinimalEnvelope()
    {
        var line = Encode(IntegrationWireMessage.StateRelease());

        Assert.Equal("{\"v\":1,\"type\":\"state.release\"}", line);
        var decoded = Decode(line);
        Assert.Equal(MessageTypes.StateRelease, decoded.Type);
        Assert.Null(decoded.Seq);
        Assert.Null(decoded.Controls);
    }

    [Fact]
    public void StateGet_EncodesId_AndRoundTrips()
    {
        var line = Encode(IntegrationWireMessage.StateGet(3));

        Assert.Equal("{\"v\":1,\"type\":\"state.get\",\"id\":3}", line);
        var decoded = Decode(line);
        Assert.Equal(MessageTypes.StateGet, decoded.Type);
        Assert.Equal(3, decoded.Id);
    }

    [Fact]
    public void CapabilitiesRequest_EncodesCapabilities_AndRoundTrips()
    {
        var line = Encode(IntegrationWireMessage.CapabilitiesRequest(new[] { Capabilities.PadAnalogRight }));

        Assert.Equal("{\"v\":1,\"type\":\"capabilities.request\",\"capabilities\":[\"pad.analog.right\"]}", line);
        var decoded = Decode(line);
        Assert.Equal(MessageTypes.CapabilitiesRequest, decoded.Type);
        Assert.NotNull(decoded.Capabilities);
        Assert.Equal(new[] { "pad.analog.right" }, decoded.Capabilities);
    }

    [Fact]
    public void Ping_EncodesId_AndRoundTrips()
    {
        var line = Encode(IntegrationWireMessage.Ping(7));

        Assert.Equal("{\"v\":1,\"type\":\"ping\",\"id\":7}", line);
        var decoded = Decode(line);
        Assert.Equal(MessageTypes.Ping, decoded.Type);
        Assert.Equal(7, decoded.Id);
    }

    [Fact]
    public void HelloOk_EncodesBridgeSnapshotAndLimits_AndRoundTrips()
    {
        var line = Encode(IntegrationWireMessage.HelloOk(
            "aim-assist",
            "session-1",
            new[] { Capabilities.PadAnalogRight },
            bridgeEnabled: true,
            emulationRunning: true,
            translationPaused: false,
            latchedSlot: 1,
            selectedSlot: 2,
            slotCount: 4,
            targetProcessGateOpen: true,
            limits: IntegrationLimits.Default,
            seq: 12));

        Assert.Contains("\"type\":\"hello.ok\"", line, StringComparison.Ordinal);
        Assert.Contains("\"clientId\":\"aim-assist\"", line, StringComparison.Ordinal);
        Assert.Contains("\"sessionId\":\"session-1\"", line, StringComparison.Ordinal);
        Assert.Contains("\"capabilities\":[\"pad.analog.right\"]", line, StringComparison.Ordinal);
        Assert.Contains("\"bridgeEnabled\":true", line, StringComparison.Ordinal);
        Assert.Contains("\"emulationRunning\":true", line, StringComparison.Ordinal);
        Assert.Contains("\"translationPaused\":false", line, StringComparison.Ordinal);
        Assert.Contains("\"latchedSlot\":1", line, StringComparison.Ordinal);
        Assert.Contains("\"selectedSlot\":2", line, StringComparison.Ordinal);
        Assert.Contains("\"slotCount\":4", line, StringComparison.Ordinal);
        Assert.Contains("\"targetProcessGateOpen\":true", line, StringComparison.Ordinal);
        Assert.Contains(
            "\"limits\":{\"leaseTtlMs\":1000,\"maxLineBytes\":8192,\"maxStateMessagesPerSecond\":250}",
            line,
            StringComparison.Ordinal);

        var decoded = Decode(line);
        Assert.Equal(MessageTypes.HelloOk, decoded.Type);
        Assert.Equal("aim-assist", decoded.ClientId);
        Assert.Equal("session-1", decoded.SessionId);
        Assert.Equal(12, decoded.Seq);
        Assert.True(decoded.BridgeEnabled);
        Assert.True(decoded.EmulationRunning);
        Assert.False(decoded.TranslationPaused);
        Assert.Equal(1, decoded.LatchedSlot);
        Assert.Equal(2, decoded.SelectedSlot);
        Assert.Equal(4, decoded.SlotCount);
        Assert.True(decoded.TargetProcessGateOpen);
        Assert.NotNull(decoded.Limits);
        Assert.Equal(IntegrationLimits.Default, decoded.Limits);
    }

    [Fact]
    public void ApprovalPending_EncodesRequestAndAlreadyGranted_AndRoundTrips()
    {
        var line = Encode(IntegrationWireMessage.ApprovalPending(
            "aim-assist",
            "req-1",
            new[] { Capabilities.PadFull },
            new[] { Capabilities.StateRead }));

        Assert.Equal(
            "{\"v\":1,\"type\":\"approval.pending\",\"clientId\":\"aim-assist\",\"requestId\":\"req-1\",\"requestedCapabilities\":[\"pad.full\"],\"alreadyGranted\":[\"state.read\"]}",
            line);

        var decoded = Decode(line);
        Assert.Equal(MessageTypes.ApprovalPending, decoded.Type);
        Assert.Equal("aim-assist", decoded.ClientId);
        Assert.Equal("req-1", decoded.RequestId);
        Assert.Equal(new[] { "pad.full" }, decoded.RequestedCapabilities);
        Assert.Equal(new[] { "state.read" }, decoded.AlreadyGranted);
        Assert.Null(decoded.Approved);
    }

    [Fact]
    public void ApprovalResultApproved_EncodesGrantedCapabilities_AndRoundTrips()
    {
        var line = Encode(IntegrationWireMessage.ApprovalResultApproved("req-1", new[] { Capabilities.PadAnalogRight }));

        Assert.Equal(
            "{\"v\":1,\"type\":\"approval.result\",\"requestId\":\"req-1\",\"grantedCapabilities\":[\"pad.analog.right\"],\"approved\":true}",
            line);

        var decoded = Decode(line);
        Assert.Equal(MessageTypes.ApprovalResult, decoded.Type);
        Assert.Equal("req-1", decoded.RequestId);
        Assert.True(decoded.Approved);
        Assert.Equal(new[] { "pad.analog.right" }, decoded.GrantedCapabilities);
        Assert.Null(decoded.Reason);
    }

    [Fact]
    public void ApprovalResultDenied_EncodesReason_AndRoundTrips()
    {
        var line = Encode(IntegrationWireMessage.ApprovalResultDenied("req-2", ApprovalReasons.Denied));

        Assert.Equal(
            "{\"v\":1,\"type\":\"approval.result\",\"requestId\":\"req-2\",\"approved\":false,\"reason\":\"denied\"}",
            line);

        var decoded = Decode(line);
        Assert.Equal("req-2", decoded.RequestId);
        Assert.False(decoded.Approved);
        Assert.Equal(ApprovalReasons.Denied, decoded.Reason);
        Assert.Null(decoded.GrantedCapabilities);
    }

    [Fact]
    public void StateResult_AppliedReply_EncodesIdAppliedAndSeq()
    {
        var line = Encode(IntegrationWireMessage.StateResult(11, applied: true, seq: 5));

        Assert.Equal("{\"v\":1,\"type\":\"state.result\",\"seq\":5,\"id\":11,\"applied\":true}", line);
        var decoded = Decode(line);
        Assert.Equal(MessageTypes.StateResult, decoded.Type);
        Assert.Equal(11, decoded.Id);
        Assert.True(decoded.Applied);
        Assert.Equal(5, decoded.Seq);
        Assert.Null(decoded.BridgeEnabled);
        Assert.Null(decoded.GrantedCapabilities);
        Assert.DoesNotContain("grantedCapabilities", line, StringComparison.Ordinal);
    }

    [Fact]
    public void StateResult_SnapshotReply_EncodesBridgeFieldsAndGrantedCapabilities()
    {
        var line = Encode(IntegrationWireMessage.StateResult(
            12,
            applied: true,
            bridgeEnabled: true,
            emulationRunning: false,
            translationPaused: true,
            latchedSlot: 0,
            selectedSlot: 1,
            slotCount: 2,
            targetProcessGateOpen: false,
            grantedCapabilities: new[] { Capabilities.PadAnalogRight }));

        Assert.Contains("\"id\":12", line, StringComparison.Ordinal);
        Assert.Contains("\"applied\":true", line, StringComparison.Ordinal);
        Assert.Contains("\"grantedCapabilities\":[\"pad.analog.right\"]", line, StringComparison.Ordinal);
        Assert.Contains("\"bridgeEnabled\":true", line, StringComparison.Ordinal);
        Assert.Contains("\"emulationRunning\":false", line, StringComparison.Ordinal);
        Assert.Contains("\"translationPaused\":true", line, StringComparison.Ordinal);
        Assert.Contains("\"latchedSlot\":0", line, StringComparison.Ordinal);
        Assert.Contains("\"selectedSlot\":1", line, StringComparison.Ordinal);
        Assert.Contains("\"slotCount\":2", line, StringComparison.Ordinal);
        Assert.Contains("\"targetProcessGateOpen\":false", line, StringComparison.Ordinal);

        var decoded = Decode(line);
        Assert.True(decoded.BridgeEnabled);
        Assert.False(decoded.EmulationRunning);
        Assert.True(decoded.TranslationPaused);
        Assert.Equal(0, decoded.LatchedSlot);
        Assert.Equal(1, decoded.SelectedSlot);
        Assert.Equal(2, decoded.SlotCount);
        Assert.False(decoded.TargetProcessGateOpen);
        Assert.Equal(new[] { "pad.analog.right" }, decoded.GrantedCapabilities);
    }

    [Fact]
    public void Pong_EncodesId_AndRoundTrips()
    {
        var line = Encode(IntegrationWireMessage.Pong(9));

        Assert.Equal("{\"v\":1,\"type\":\"pong\",\"id\":9}", line);
        var decoded = Decode(line);
        Assert.Equal(MessageTypes.Pong, decoded.Type);
        Assert.Equal(9, decoded.Id);
    }

    [Fact]
    public void BridgeStatus_EncodesBridgeFields_AndRoundTrips()
    {
        var line = Encode(IntegrationWireMessage.BridgeStatus(
            bridgeEnabled: true,
            emulationRunning: true,
            translationPaused: false,
            latchedSlot: 3,
            selectedSlot: 3,
            slotCount: 4,
            targetProcessGateOpen: true,
            seq: 21));

        Assert.Contains("\"type\":\"bridge.status\"", line, StringComparison.Ordinal);
        Assert.Contains("\"seq\":21", line, StringComparison.Ordinal);
        Assert.Contains("\"latchedSlot\":3", line, StringComparison.Ordinal);
        Assert.Contains("\"targetProcessGateOpen\":true", line, StringComparison.Ordinal);

        var decoded = Decode(line);
        Assert.Equal(MessageTypes.BridgeStatus, decoded.Type);
        Assert.Equal(21, decoded.Seq);
        Assert.True(decoded.BridgeEnabled);
        Assert.True(decoded.EmulationRunning);
        Assert.False(decoded.TranslationPaused);
        Assert.Equal(3, decoded.LatchedSlot);
        Assert.Equal(3, decoded.SelectedSlot);
        Assert.Equal(4, decoded.SlotCount);
        Assert.True(decoded.TargetProcessGateOpen);
    }

    [Fact]
    public void Error_EncodesCodeMessageAndRequestType_AndBoundsMessage()
    {
        var line = Encode(IntegrationWireMessage.Error(
            ErrorCodes.InvalidState,
            "bad control",
            seq: 8,
            requestType: MessageTypes.StateSet));

        Assert.Equal(
            "{\"v\":1,\"type\":\"error\",\"seq\":8,\"code\":\"invalid-state\",\"message\":\"bad control\",\"requestType\":\"state.set\"}",
            line);

        var decoded = Decode(line);
        Assert.Equal(MessageTypes.Error, decoded.Type);
        Assert.Equal(ErrorCodes.InvalidState, decoded.Code);
        Assert.Equal("bad control", decoded.Message);
        Assert.Equal(8, decoded.Seq);
        Assert.Equal(MessageTypes.StateSet, decoded.RequestType);

        var longLine = Encode(IntegrationWireMessage.Error(ErrorCodes.InternalError, new string('x', 500)));
        var bounded = Decode(longLine);
        Assert.NotNull(bounded.Message);
        Assert.Equal(IntegrationProtocol.MaxErrorMessageLength, bounded.Message.Length);
    }

    // ---------------------------------------------------------------- structural failures

    [Theory]
    [InlineData("{\"V\":1,\"type\":\"ping\",\"id\":1}")]
    [InlineData("{\"v\":1,\"Type\":\"ping\",\"id\":1}")]
    public void Decode_WrongCaseEnvelopeFields_IsInvalidMessage(string json)
    {
        var error = DecodeError(json);
        Assert.Equal(ErrorCodes.InvalidMessage, error.Code);
    }

    [Theory]
    [InlineData("{\"type\":\"ping\",\"id\":1}")]
    [InlineData("{\"v\":null,\"type\":\"ping\",\"id\":1}")]
    [InlineData("{\"v\":\"1\",\"type\":\"ping\",\"id\":1}")]
    [InlineData("{\"v\":1.0,\"type\":\"ping\",\"id\":1}")]
    [InlineData("{\"v\":1,\"type\":\"ping\",\"id\":1")]
    [InlineData("")]
    [InlineData("   ")]
    public void Decode_MissingOrMalformedVersion_IsInvalidMessage(string json)
    {
        var error = DecodeError(json);
        Assert.Equal(ErrorCodes.InvalidMessage, error.Code);
    }

    [Theory]
    [InlineData("{\"v\":2,\"type\":\"ping\",\"id\":1}")]
    [InlineData("{\"v\":0,\"type\":\"ping\",\"id\":1}")]
    [InlineData("{\"v\":-1,\"type\":\"ping\",\"id\":1}")]
    public void Decode_OtherProtocolVersion_IsProtocolVersion(string json)
    {
        var error = DecodeError(json);
        Assert.Equal(ErrorCodes.ProtocolVersion, error.Code);
    }

    [Theory]
    [InlineData("{\"v\":1,\"id\":1}")]
    [InlineData("{\"v\":1,\"type\":null,\"id\":1}")]
    [InlineData("{\"v\":1,\"type\":5,\"id\":1}")]
    [InlineData("{\"v\":1,\"type\":\"\",\"id\":1}")]
    public void Decode_MissingOrMalformedType_IsInvalidMessage(string json)
    {
        var error = DecodeError(json);
        Assert.Equal(ErrorCodes.InvalidMessage, error.Code);
    }

    [Fact]
    public void Decode_UnknownType_ReturnsUnsupportedTypeWithEnvelope()
    {
        Assert.False(IntegrationWireCodec.TryDecode(
            Encoding.UTF8.GetBytes("{\"v\":1,\"type\":\"nope\",\"id\":1}"),
            out var message,
            out var error));

        Assert.NotNull(error);
        Assert.Equal(ErrorCodes.UnsupportedType, error!.Code);
        Assert.NotNull(message);
        Assert.Equal("nope", message!.Type);
        Assert.Equal(1, message.V);
    }

    [Fact]
    public void Decode_OversizeLine_IsFrameTooLarge()
    {
        var json = "{\"v\":1,\"type\":\"ping\",\"id\":1,\"pad\":\"" + new string('x', IntegrationProtocol.MaxLineBytes) + "\"}";
        Assert.True(Encoding.UTF8.GetByteCount(json) > IntegrationProtocol.MaxLineBytes);

        var error = DecodeError(json);
        Assert.Equal(ErrorCodes.FrameTooLarge, error.Code);
    }

    [Theory]
    [InlineData("{\"v\":1,\"type\":\"ping\",\"id\":1} trailing")]
    [InlineData("{\"v\":1,\"type\":\"ping\",\"id\":1}{\"v\":1,\"type\":\"ping\",\"id\":2}")]
    [InlineData("{\"v\":1,\"type\":\"ping\",\"id\":1},{\"v\":1}")]
    [InlineData("{\"v\":1,\"type\":\"ping\",\"id\":1,}")]
    public void Decode_TrailingGarbageOrTrailingComma_IsInvalidMessage(string json)
    {
        var error = DecodeError(json);
        Assert.Equal(ErrorCodes.InvalidMessage, error.Code);
    }

    [Fact]
    public void Decode_DuplicateProperty_IsInvalidMessage()
    {
        var error = DecodeError("{\"v\":1,\"type\":\"ping\",\"type\":\"pong\",\"id\":1}");
        Assert.Equal(ErrorCodes.InvalidMessage, error.Code);
    }

    [Fact]
    public void Decode_DuplicatePropertyInNestedObjectOrArray_IsInvalidMessage()
    {
        var controlsDuplicate = DecodeError(
            "{\"v\":1,\"type\":\"state.set\",\"seq\":1,\"controls\":{\"Pad.RightStickX\":0.5,\"Pad.RightStickX\":0.75}}");
        Assert.Equal(ErrorCodes.InvalidMessage, controlsDuplicate.Code);

        var arrayDuplicate = DecodeError(
            "{\"v\":1,\"type\":\"hello\",\"clientId\":\"aim-assist\",\"clientName\":\"Aim\",\"protocolVersion\":1,\"capabilities\":[],\"extra\":[{\"a\":1,\"a\":2}]}");
        Assert.Equal(ErrorCodes.InvalidMessage, arrayDuplicate.Code);

        var deepDuplicate = DecodeError(
            "{\"v\":1,\"type\":\"hello.ok\",\"limits\":{\"leaseTtlMs\":1000,\"leaseTtlMs\":2000}}");
        Assert.Equal(ErrorCodes.InvalidMessage, deepDuplicate.Code);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"ping\"")]
    [InlineData("1")]
    [InlineData("null")]
    [InlineData("{\"v\":1,\"type\":\"ping\",\"id\":1}\n")]
    [InlineData("{\"v\":1,\r\n\"type\":\"ping\",\"id\":1}")]
    public void Decode_NonObjectRootOrEmbeddedLineBreak_IsInvalidMessage(string json)
    {
        var error = DecodeError(json);
        Assert.Equal(ErrorCodes.InvalidMessage, error.Code);
    }

    [Fact]
    public void Decode_InvalidUtf8OrBom_IsInvalidMessage()
    {
        var invalidUtf8 = new byte[] { (byte)'{', 0xFF, (byte)'}' };
        Assert.Equal(ErrorCodes.InvalidMessage, DecodeError(invalidUtf8).Code);

        var payload = Encoding.UTF8.GetBytes("{\"v\":1,\"type\":\"ping\",\"id\":1}");
        var withBom = new byte[payload.Length + 3];
        withBom[0] = 0xEF;
        withBom[1] = 0xBB;
        withBom[2] = 0xBF;
        payload.CopyTo(withBom, 3);
        Assert.Equal(ErrorCodes.InvalidMessage, DecodeError(withBom).Code);
    }

    [Theory]
    [InlineData("{\"v\":1,\"type\":\"state.set\",\"seq\":\"abc\",\"controls\":{}}")]
    [InlineData("{\"v\":1,\"type\":\"state.set\",\"seq\":1.5,\"controls\":{}}")]
    [InlineData("{\"v\":1,\"type\":\"state.set\",\"seq\":1,\"controls\":{\"Pad.FaceSouth\":\"x\"}}")]
    [InlineData("{\"v\":1,\"type\":\"ping\",\"id\":true}")]
    public void Decode_FieldTypeMismatch_IsInvalidMessage(string json)
    {
        var error = DecodeError(json);
        Assert.Equal(ErrorCodes.InvalidMessage, error.Code);
    }

    [Fact]
    public void Decode_UnknownExtraFields_AreIgnored()
    {
        var decoded = Decode("{\"v\":1,\"type\":\"ping\",\"id\":5,\"extra\":true,\"future\":{\"a\":1}}");
        Assert.Equal(MessageTypes.Ping, decoded.Type);
        Assert.Equal(5, decoded.Id);
    }

    [Fact]
    public void Decode_UnknownControlIdsAndCapabilities_AreLeftForCallerValidation()
    {
        var decoded = Decode("{\"v\":1,\"type\":\"state.set\",\"seq\":1,\"controls\":{\"Pad.Bogus\":1}}");
        Assert.NotNull(decoded.Controls);
        Assert.Contains(Pad.FaceSouth, IntegrationControls.AllControls);
        Assert.False(IntegrationControls.IsKnownControl("Pad.Bogus"));
        Assert.False(IntegrationProtocol.IsKnownCapability("future.capability"));
    }

    // ---------------------------------------------------------------- encode guards

    [Fact]
    public void TryEncode_RejectsLineOverMaxLineBytes()
    {
        var controls = new Dictionary<string, double>
        {
            ["Pad." + new string('a', IntegrationProtocol.MaxLineBytes)] = 1.0,
        };

        Assert.False(IntegrationWireCodec.TryEncode(IntegrationWireMessage.StateSet(1, controls), out var line));
        Assert.Equal(string.Empty, line);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void TryEncode_RejectsNonFiniteControlValue(double value)
    {
        var controls = new Dictionary<string, double> { [Pad.LeftStickX] = value };
        Assert.False(IntegrationWireCodec.TryEncode(IntegrationWireMessage.StateSet(1, controls), out _));
    }

    // ---------------------------------------------------------------- control validation

    [Fact]
    public void Validate_PadFull_AcceptsEveryKnownControlWithinRange()
    {
        var controls = new Dictionary<string, double>();
        foreach (var id in IntegrationControls.AllControls)
        {
            Assert.True(IntegrationControls.TryGetControlKind(id, out var kind));
            controls[id] = kind switch
            {
                ControlKind.Button or ControlKind.DPad => 1.0,
                ControlKind.Trigger => 0.5,
                ControlKind.Axis => -1.0,
                _ => 0.0,
            };
        }

        var result = IntegrationControls.Validate(new[] { Capabilities.PadFull }, controls);

        Assert.True(result.IsValid);
        Assert.Null(result.ErrorCode);
        Assert.Empty(result.RejectedControls);
        Assert.Equal(21, controls.Count);
    }

    [Theory]
    [InlineData(Pad.FaceSouth, 0.0)]
    [InlineData(Pad.FaceSouth, 1.0)]
    [InlineData(Pad.DPadLeft, 1.0)]
    [InlineData(Pad.LeftTrigger, 0.0)]
    [InlineData(Pad.LeftTrigger, 1.0)]
    [InlineData(Pad.LeftStickX, -1.0)]
    [InlineData(Pad.LeftStickX, 1.0)]
    [InlineData(Pad.RightStickY, 0.0)]
    public void Validate_PadFull_AcceptsBoundaryValues(string controlId, double value)
    {
        var result = IntegrationControls.Validate(
            new[] { Capabilities.PadFull },
            new Dictionary<string, double> { [controlId] = value });

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData(Pad.FaceSouth, 0.5)]
    [InlineData(Pad.FaceSouth, 2.0)]
    [InlineData(Pad.DPadUp, -0.1)]
    [InlineData(Pad.LeftTrigger, -0.01)]
    [InlineData(Pad.LeftTrigger, 1.01)]
    [InlineData(Pad.LeftStickX, 1.0001)]
    [InlineData(Pad.LeftStickX, -1.0001)]
    [InlineData(Pad.RightStickY, 1.5)]
    public void Validate_PadFull_RejectsOutOfRangeValues(string controlId, double value)
    {
        var result = IntegrationControls.Validate(
            new[] { Capabilities.PadFull },
            new Dictionary<string, double> { [controlId] = value });

        Assert.False(result.IsValid);
        Assert.Equal(ErrorCodes.InvalidState, result.ErrorCode);
        Assert.Equal(new[] { controlId }, result.RejectedControls);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Validate_PadFull_RejectsNonFiniteValues(double value)
    {
        var result = IntegrationControls.Validate(
            new[] { Capabilities.PadFull },
            new Dictionary<string, double> { [Pad.LeftStickX] = value });

        Assert.False(result.IsValid);
        Assert.Equal(ErrorCodes.InvalidState, result.ErrorCode);
        Assert.Equal(new[] { Pad.LeftStickX }, result.RejectedControls);
    }

    [Fact]
    public void Validate_UnknownControlId_RejectsWholeFrame()
    {
        var result = IntegrationControls.Validate(
            new[] { Capabilities.PadFull },
            new Dictionary<string, double>
            {
                [Pad.FaceSouth] = 1.0,
                ["Pad.Bogus"] = 1.0,
            });

        Assert.False(result.IsValid);
        Assert.Equal(ErrorCodes.InvalidState, result.ErrorCode);
        Assert.Equal(new[] { "Pad.Bogus" }, result.RejectedControls);
        Assert.NotNull(result.Message);
        Assert.Contains("Pad.Bogus", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_ReportsEveryRejectedControl_OrdinalSorted()
    {
        var result = IntegrationControls.Validate(
            new[] { Capabilities.PadFull },
            new Dictionary<string, double>
            {
                ["Zed"] = 1.0,
                [Pad.FaceSouth] = 1.0,
                ["Pad.Bogus"] = 1.0,
                [Pad.LeftStickX] = 9.0,
            });

        Assert.False(result.IsValid);
        Assert.Equal(new[] { "Pad.Bogus", Pad.LeftStickX, "Zed" }, result.RejectedControls);
    }

    [Fact]
    public void Validate_AnalogRight_AllowsOnlyRightStickAxes()
    {
        var valid = IntegrationControls.Validate(
            new[] { Capabilities.PadAnalogRight },
            new Dictionary<string, double>
            {
                [Pad.RightStickX] = 0.75,
                [Pad.RightStickY] = -0.5,
            });
        Assert.True(valid.IsValid);

        var leftStick = IntegrationControls.Validate(
            new[] { Capabilities.PadAnalogRight },
            new Dictionary<string, double> { [Pad.LeftStickX] = 0.5 });
        Assert.False(leftStick.IsValid);
        Assert.Equal(new[] { Pad.LeftStickX }, leftStick.RejectedControls);

        var button = IntegrationControls.Validate(
            new[] { Capabilities.PadAnalogRight },
            new Dictionary<string, double> { [Pad.FaceSouth] = 1.0 });
        Assert.False(button.IsValid);
        Assert.Equal(new[] { Pad.FaceSouth }, button.RejectedControls);
    }

    [Fact]
    public void Validate_PadFull_IsSupersetOfAnalogRight()
    {
        var controls = new Dictionary<string, double>
        {
            [Pad.FaceSouth] = 1.0,
            [Pad.RightStickX] = 0.25,
            [Pad.LeftTrigger] = 1.0,
        };

        var fullOnly = IntegrationControls.Validate(new[] { Capabilities.PadFull }, controls);
        var both = IntegrationControls.Validate(
            new[] { Capabilities.PadAnalogRight, Capabilities.PadFull },
            controls);

        Assert.True(fullOnly.IsValid);
        Assert.True(both.IsValid);
    }

    [Fact]
    public void Validate_NoGrant_RejectsEveryKey()
    {
        var controls = new Dictionary<string, double> { [Pad.RightStickX] = 0.5 };

        var noCapabilities = IntegrationControls.Validate(null, controls);
        var emptyCapabilities = IntegrationControls.Validate(Array.Empty<string>(), controls);
        var stateReadOnly = IntegrationControls.Validate(new[] { Capabilities.StateRead }, controls);
        var unknownCapability = IntegrationControls.Validate(new[] { "future.capability" }, controls);

        Assert.False(noCapabilities.IsValid);
        Assert.False(emptyCapabilities.IsValid);
        Assert.False(stateReadOnly.IsValid);
        Assert.False(unknownCapability.IsValid);
        Assert.Equal(new[] { Pad.RightStickX }, noCapabilities.RejectedControls);
        Assert.Equal(new[] { Pad.RightStickX }, stateReadOnly.RejectedControls);
        Assert.Equal(new[] { Pad.RightStickX }, unknownCapability.RejectedControls);
    }

    [Fact]
    public void Validate_MoreThanMaxControlsPerState_IsRejectedBeforePerKeyChecks()
    {
        var controls = new Dictionary<string, double>();
        for (var i = 0; i < IntegrationProtocol.MaxControlsPerState + 1; i++)
        {
            controls["Pad.Unknown" + i] = 1.0;
        }

        var result = IntegrationControls.Validate(new[] { Capabilities.PadFull }, controls);

        Assert.False(result.IsValid);
        Assert.Equal(ErrorCodes.InvalidState, result.ErrorCode);
        Assert.Empty(result.RejectedControls);
        Assert.NotNull(result.Message);
        Assert.Contains("24", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_EmptyOrNullControls_IsValid()
    {
        Assert.True(IntegrationControls.Validate(new[] { Capabilities.PadFull }, null).IsValid);
        Assert.True(IntegrationControls.Validate(null, null).IsValid);
        Assert.True(IntegrationControls.Validate(null, new Dictionary<string, double>()).IsValid);
    }

    [Fact]
    public void Validate_ControlIdsAreCaseSensitive()
    {
        var result = IntegrationControls.Validate(
            new[] { Capabilities.PadFull },
            new Dictionary<string, double> { ["pad.facesouth"] = 1.0 });

        Assert.False(result.IsValid);
        Assert.Equal(new[] { "pad.facesouth" }, result.RejectedControls);
    }

    // ---------------------------------------------------------------- naming and constants

    [Fact]
    public void PipeName_ForCurrentUser_IsDeterministicAndMatchesPattern()
    {
        var first = BreadPipeName.ForCurrentUser();
        var second = BreadPipeName.ForCurrentUser();

        Assert.Equal(first, second);
        Assert.Matches("^Bread\\.Integrations\\.v1\\.[0-9a-f]{16}$", first);
        Assert.True(BreadPipeName.IsValid(first));
        Assert.False(BreadPipeName.IsValid("Bread.Integrations.v1.ABCDEF0123456789"));
        Assert.False(BreadPipeName.IsValid("Bread.Integrations.v1."));
    }

    [Fact]
    public void PipeName_MatchesPinnedDerivationVector()
    {
        Assert.Equal("Bread.Integrations.v1.f728b62cc3f6bc73", BreadPipeName.ForUser("alice", @"C:\Users\alice"));
        Assert.Equal("Bread.Integrations.v1.2bd806c97f0e00af", BreadPipeName.ForUser("alice", null));
    }

    [Fact]
    public void PipeName_DiffersForDifferentInputs_AndEmptyProfileFallsBackToUserNameOnly()
    {
        var alice = BreadPipeName.ForUser("alice", @"C:\Users\alice");
        var bob = BreadPipeName.ForUser("bob", @"C:\Users\bob");
        var aliceOtherProfile = BreadPipeName.ForUser("alice", @"D:\Profiles\alice");
        var aliceNoProfile = BreadPipeName.ForUser("alice", string.Empty);
        var aliceNullProfile = BreadPipeName.ForUser("alice", null);

        Assert.NotEqual(alice, bob);
        Assert.NotEqual(alice, aliceOtherProfile);
        Assert.Equal(aliceNoProfile, aliceNullProfile);
        Assert.NotEqual(alice, aliceNoProfile);
        Assert.Equal(BreadPipeName.ForUser("alice", @"C:\Users\alice"), alice);
    }

    [Theory]
    [InlineData("aim-assist")]
    [InlineData("a1")]
    [InlineData("x.y_z-0")]
    [InlineData("ab")]
    [InlineData("0x")]
    public void ClientId_AcceptsValidIds(string clientId)
    {
        Assert.True(IntegrationProtocol.IsValidClientId(clientId));
    }

    [Theory]
    [InlineData("Aim")]
    [InlineData("-a")]
    [InlineData("a")]
    [InlineData("ab cd")]
    [InlineData(".a")]
    [InlineData("_a")]
    [InlineData("")]
    [InlineData(null)]
    public void ClientId_RejectsInvalidIds(string? clientId)
    {
        Assert.False(IntegrationProtocol.IsValidClientId(clientId));
    }

    [Fact]
    public void ClientId_LengthBounds_Are48AcceptedAnd49Rejected()
    {
        Assert.True(IntegrationProtocol.IsValidClientId(new string('a', 48)));
        Assert.False(IntegrationProtocol.IsValidClientId(new string('a', 49)));
        Assert.False(IntegrationProtocol.IsValidClientId("ab\n"));
    }

    [Fact]
    public void ClientNameAndVersion_EnforceLengthsAndControlCharacters()
    {
        Assert.True(IntegrationProtocol.IsValidClientName("Aim Assist"));
        Assert.True(IntegrationProtocol.IsValidClientName(new string('n', 80)));
        Assert.False(IntegrationProtocol.IsValidClientName(new string('n', 81)));
        Assert.False(IntegrationProtocol.IsValidClientName(string.Empty));
        Assert.False(IntegrationProtocol.IsValidClientName("   "));
        Assert.False(IntegrationProtocol.IsValidClientName(null));
        Assert.False(IntegrationProtocol.IsValidClientName("bad\tname"));

        Assert.True(IntegrationProtocol.IsValidClientVersion(null));
        Assert.True(IntegrationProtocol.IsValidClientVersion("1.2.0"));
        Assert.True(IntegrationProtocol.IsValidClientVersion(new string('v', 32)));
        Assert.False(IntegrationProtocol.IsValidClientVersion(new string('v', 33)));
        Assert.False(IntegrationProtocol.IsValidClientVersion(string.Empty));
        Assert.False(IntegrationProtocol.IsValidClientVersion("1.0\n"));
    }

    [Theory]
    // Unicode format characters (bidi overrides/isolates, zero-width, joiners) and line/
    // paragraph separators are rejected because they can disguise or split the displayed name.
    [InlineData("Aim\u202E Assist", false)]
    [InlineData("Aim\u202A Assist", false)]
    [InlineData("Aim\u2066 Assist", false)]
    [InlineData("Aim\u200B Assist", false)]
    [InlineData("Aim\u200D Assist", false)]
    [InlineData("Aim\uFEFF Assist", false)]
    [InlineData("Aim\u2028Assist", false)]
    [InlineData("Aim\u2029Assist", false)]
    // Ordinary ASCII, accented text, CJK and emoji remain valid display names.
    [InlineData("Aim Assist", true)]
    [InlineData("Aim Assist 2.0 (beta)", true)]
    [InlineData("\u00DCn\u00EFcode Client \u65E5\u672C", true)]
    [InlineData("Aim Assist \U0001F3AF", true)]
    public void ClientName_RejectsFormatCharactersAndSeparators_AllowsVisibleText(string name, bool expected)
    {
        Assert.Equal(expected, IntegrationProtocol.IsValidClientName(name));
    }

    [Fact]
    public void ProtocolConstants_HaveDocumentedValues()
    {
        Assert.Equal(1, IntegrationProtocol.ProtocolVersion);
        Assert.Equal(8192, IntegrationProtocol.MaxLineBytes);
        Assert.Equal(8, IntegrationProtocol.MaxConnections);
        Assert.Equal(5000, IntegrationProtocol.HelloTimeoutMs);
        Assert.Equal(120000, IntegrationProtocol.ApprovalTimeoutMs);
        Assert.Equal(1000, IntegrationProtocol.LeaseTtlMs);
        Assert.Equal(250, IntegrationProtocol.MaxStateMessagesPerSecond);
        Assert.Equal(250, IntegrationProtocol.StateBurst);
        Assert.Equal(24, IntegrationProtocol.MaxControlsPerState);
        Assert.Equal(1000, IntegrationProtocol.WriteTimeoutMs);
        Assert.Equal(16, IntegrationProtocol.MaxApprovalPending);
        Assert.Equal(TimeSpan.FromSeconds(5), IntegrationProtocol.HelloTimeout);
        Assert.Equal(TimeSpan.FromSeconds(120), IntegrationProtocol.ApprovalTimeout);
        Assert.Equal(TimeSpan.FromSeconds(1), IntegrationProtocol.LeaseTtl);
        Assert.Equal(TimeSpan.FromSeconds(1), IntegrationProtocol.WriteTimeout);
        Assert.Equal(200, IntegrationProtocol.MaxErrorMessageLength);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void IsValidProtocolVersion_AcceptsOnlyVersionOne(int? version, bool expected)
    {
        Assert.Equal(expected, IntegrationProtocol.IsValidProtocolVersion(version));
    }

    [Fact]
    public void CapabilityMessageTypeErrorAndApprovalConstants_HaveDocumentedValues()
    {
        Assert.Equal("pad.analog.right", Capabilities.PadAnalogRight);
        Assert.Equal("pad.full", Capabilities.PadFull);
        Assert.Equal("state.read", Capabilities.StateRead);
        Assert.Equal(3, Capabilities.All.Count);
        Assert.Contains("pad.full", Capabilities.All);
        Assert.True(Capabilities.IsKnown("state.read"));
        Assert.False(Capabilities.IsKnown("state.write"));

        Assert.Equal("hello", MessageTypes.Hello);
        Assert.Equal("state.set", MessageTypes.StateSet);
        Assert.Equal("state.release", MessageTypes.StateRelease);
        Assert.Equal("state.get", MessageTypes.StateGet);
        Assert.Equal("capabilities.request", MessageTypes.CapabilitiesRequest);
        Assert.Equal("ping", MessageTypes.Ping);
        Assert.Equal("hello.ok", MessageTypes.HelloOk);
        Assert.Equal("approval.pending", MessageTypes.ApprovalPending);
        Assert.Equal("approval.result", MessageTypes.ApprovalResult);
        Assert.Equal("state.result", MessageTypes.StateResult);
        Assert.Equal("pong", MessageTypes.Pong);
        Assert.Equal("bridge.status", MessageTypes.BridgeStatus);
        Assert.Equal("error", MessageTypes.Error);
        Assert.True(MessageTypes.IsClientToHost("hello"));
        Assert.True(MessageTypes.IsHostToClient("hello.ok"));
        Assert.False(MessageTypes.IsClientToHost("hello.ok"));
        Assert.False(MessageTypes.IsKnown("state.write"));

        Assert.Equal("invalid-message", ErrorCodes.InvalidMessage);
        Assert.Equal("frame-too-large", ErrorCodes.FrameTooLarge);
        Assert.Equal("unsupported-type", ErrorCodes.UnsupportedType);
        Assert.Equal("protocol-version", ErrorCodes.ProtocolVersion);
        Assert.Equal("invalid-client-id", ErrorCodes.InvalidClientId);
        Assert.Equal("invalid-capability", ErrorCodes.InvalidCapability);
        Assert.Equal("invalid-state", ErrorCodes.InvalidState);
        Assert.Equal("hello-required", ErrorCodes.HelloRequired);
        Assert.Equal("identity-unavailable", ErrorCodes.IdentityUnavailable);
        Assert.Equal("capability-required", ErrorCodes.CapabilityRequired);
        Assert.Equal("bridge-disabled", ErrorCodes.BridgeDisabled);
        Assert.Equal("rate-limited", ErrorCodes.RateLimited);
        Assert.Equal("slot-unavailable", ErrorCodes.SlotUnavailable);
        Assert.Equal("analog-right-busy", ErrorCodes.AnalogRightBusy);
        Assert.Equal("approval-timeout", ErrorCodes.ApprovalTimeout);
        Assert.Equal("too-many-connections", ErrorCodes.TooManyConnections);
        Assert.Equal("internal-error", ErrorCodes.InternalError);
        Assert.Equal(17, ErrorCodes.All.Count);

        Assert.Equal("denied", ApprovalReasons.Denied);
        Assert.Equal("revoked", ApprovalReasons.Revoked);
        Assert.Equal("timeout", ApprovalReasons.Timeout);
        Assert.Equal("bridge-disabled", ApprovalReasons.BridgeDisabled);
        Assert.Equal("superseded", ApprovalReasons.Superseded);
        Assert.Equal(5, ApprovalReasons.All.Count);
    }

    [Fact]
    public void ControlCatalog_CoversEveryPadFamily()
    {
        Assert.Equal(21, IntegrationControls.AllControls.Count);
        Assert.True(IntegrationControls.IsKnownControl(Pad.FaceSouth));
        Assert.True(IntegrationControls.IsKnownControl(Pad.SystemGuide));
        Assert.True(IntegrationControls.IsKnownControl(Pad.MenuBack));
        Assert.True(IntegrationControls.IsKnownControl(Pad.MenuStart));
        Assert.True(IntegrationControls.IsKnownControl(Pad.LeftStickClick));
        Assert.True(IntegrationControls.IsKnownControl(Pad.RightStickClick));
        Assert.True(IntegrationControls.IsKnownControl(Pad.DPadUp));
        Assert.True(IntegrationControls.IsKnownControl(Pad.LeftTrigger));
        Assert.True(IntegrationControls.IsKnownControl(Pad.RightStickY));
        Assert.False(IntegrationControls.IsKnownControl("Pad.LeftStick"));
        Assert.False(IntegrationControls.IsKnownControl("Key.A"));
        Assert.False(IntegrationControls.IsKnownControl(null));

        Assert.True(IntegrationControls.TryGetControlKind(Pad.FaceNorth, out var buttonKind));
        Assert.Equal(ControlKind.Button, buttonKind);
        Assert.True(IntegrationControls.TryGetControlKind(Pad.DPadRight, out var dpadKind));
        Assert.Equal(ControlKind.DPad, dpadKind);
        Assert.True(IntegrationControls.TryGetControlKind(Pad.RightTrigger, out var triggerKind));
        Assert.Equal(ControlKind.Trigger, triggerKind);
        Assert.True(IntegrationControls.TryGetControlKind(Pad.RightStickX, out var axisKind));
        Assert.Equal(ControlKind.Axis, axisKind);
        Assert.False(IntegrationControls.TryGetControlKind("Pad.Bogus", out _));
    }
}
