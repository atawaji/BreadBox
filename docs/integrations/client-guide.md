# Bread Integrations — Client Guide

How to connect a local tool to Bread and contribute controller state. The wire contract is
documented in [`protocol-v1.md`](protocol-v1.md); this guide covers the client library in
`src/Bread.Integrations.Client` and the sample console app in `samples/Bread.Integrations.Sample`.

## Overview

- Transport is a **local Windows named pipe** opened by Bread with `PipeOptions.CurrentUserOnly`.
  There is no network listener, no port and no shared secret; access is limited to the same
  interactive user by the pipe ACL.
- The pipe name is per user and derived from the Windows user name and profile path:
  `Bread.Integrations.v1.<16 hex chars>` (`BreadPipeName.ForCurrentUser()`). You normally do not
  pass a pipe name; the client computes it for you.
- The client library handles framing, JSON encoding/decoding, the handshake, approval wait,
  request/reply correlation and local validation. It targets `net10.0`.

## Referencing the library

Add a project reference to the client project; it pulls in the protocol project transitively:

```xml
<ProjectReference Include="..\..\src\Bread.Integrations.Client\Bread.Integrations.Client.csproj" />
```

Namespaces:

- `Bread.Integrations.Client` — `BreadIntegrationClient`, `BreadIntegrationClientOptions`,
  `IntegrationClientState`, `IntegrationClientException`, `IntegrationStateSnapshot`,
  `IntegrationBridgeStatusInfo`, `ApprovalPendingInfo`.
- `Bread.Integrations.Protocol` — `Capabilities`, `Pad`, `ErrorCodes`, `ApprovalReasons`,
  `IntegrationProtocol`, `BreadPipeName` and the wire types.

## Quick start

```csharp
using Bread.Integrations.Client;
using Bread.Integrations.Protocol;

var options = new BreadIntegrationClientOptions
{
    ClientId = "aim-assist",
    ClientName = "Aim Assist",
    ClientVersion = "1.2.0",
    RequestedCapabilities = new[] { Capabilities.PadAnalogRight },
};

await using var client = new BreadIntegrationClient(options);
client.StateChanged += c =>
{
    Console.WriteLine(c.State);
    if (c.State == IntegrationClientState.PendingApproval)
    {
        Console.WriteLine("Approve the request in Bread → Integrations.");
    }
};

await client.ConnectAsync(); // returns once hello.ok has arrived

using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1.0 / 60));
var controls = new Dictionary<string, double>(StringComparer.Ordinal)
{
    [Pad.RightStickX] = 0,
    [Pad.RightStickY] = 0,
};

try
{
    while (await timer.WaitForNextTickAsync())
    {
        var t = /* seconds since start */ 0.0;
        controls[Pad.RightStickX] = Math.Round(Math.Cos(t) * 0.35, 4);
        controls[Pad.RightStickY] = Math.Round(Math.Sin(t) * 0.35, 4);
        await client.SetStateAsync(controls);
    }
}
finally
{
    await client.ReleaseStateAsync(CancellationToken.None);
}
```

`await using` calls `DisposeAsync()`, which closes the pipe, fails pending requests and moves the
state to `Disconnected`.

## Options

`BreadIntegrationClientOptions` is validated in the `BreadIntegrationClient` constructor (and
again on `ConnectAsync`); an invalid value throws `ArgumentException`.

| property | default | rules |
|---|---|---|
| `ClientId` (required) | — | `^[a-z0-9][a-z0-9._-]{1,47}$` (2–48 chars). Grants are remembered per client id. |
| `ClientName` | `ClientId` | 1–80 characters, not blank, no control characters. |
| `ClientVersion` | `null` | Optional; 1–32 characters, no control characters. |
| `RequestedCapabilities` (required) | — | Non-empty, every entry a known v1 capability, no duplicates. |
| `PipeName` | `BreadPipeName.ForCurrentUser()` | When set, must match `^Bread\.Integrations\.v1\.[0-9a-f]{16}$`. |
| `ConnectTimeout` | 5 s | Positive. Time allowed for the pipe connection to open. |
| `RequestTimeout` | 10 s | Positive. Time allowed for a `state.get` or `ping` round trip. |

## Capabilities

| capability | grants |
|---|---|
| `pad.analog.right` | Write `Pad.RightStickX` and `Pad.RightStickY` only. |
| `pad.full` | Write every known `Pad.*` control (all 21, including `Pad.SystemGuide`). Superset of `pad.analog.right`. |
| `state.read` | Call `GetStateAsync` (`state.get`). Grants no write controls. |

Unknown capabilities are rejected before connecting. `RequestCapabilitiesAsync` lets an
approved client ask for more (see below).

## Connection states

`IntegrationClientState`:

| state | meaning |
|---|---|
| `Disconnected` | Not connected. Initial state; also the state after a deliberate close or after the host closes a previously approved connection. |
| `Connecting` | Transport opening or `hello` sent; handshake not finished. |
| `PendingApproval` | The host sent `approval.pending` for the handshake and is waiting for the user. |
| `Approved` | `hello.ok` received; capabilities are granted and state may be sent. |
| `Denied` | The user declined the handshake request (`reason = "denied"`). Terminal for this connection. |
| `Revoked` | Granted capabilities were revoked (`reason = "revoked"`). Terminal for this connection. |
| `Failed` | Handshake failed: host error, `timeout`/`bridge-disabled`/`superseded`, protocol violation, transport failure or host close before the handshake resolved. Terminal for this connection. |

`StateChanged` is raised on state transitions, on approval updates (approved, pending, denied)
and on `bridge.status` / `state.get` updates. It is raised outside the client's locks, on the
thread that observed the change (the background read loop for host-driven changes). Subscriber
exceptions are swallowed so a bad handler cannot kill the read loop; keep handlers short and
marshal to your UI thread inside them if needed.

## Handshake and approval flow

1. `ConnectAsync` validates the options, sets `Connecting`, opens the pipe (named pipe or, in
   tests, the internal stream factory) and starts the background read loop.
2. The client sends `hello` with the requested capabilities.
3. The host answers one of:
   - `hello.ok` → state becomes `Approved`; `GrantedCapabilities` and `BridgeStatus` are
     populated from the message; `ConnectAsync` returns.
   - `approval.pending` → state becomes `PendingApproval`; `PendingApproval` exposes the
     `RequestId`, `RequestedCapabilities` and `AlreadyGranted`. `ConnectAsync` keeps waiting
     (there is no artificial cap; the host times the request out after 120 s and sends
     `approval.result` with `reason = "timeout"`). If the user approves, the host sends
     `approval.result` with `approved = true` and the full granted set, then `hello.ok`;
     the client updates `GrantedCapabilities` on the result and becomes `Approved` on
     `hello.ok`.
   - `approval.result` with `approved = false` → the client maps the reason and
     `ConnectAsync` throws `IntegrationClientException` with the reason as `ErrorCode`:

     | reason | state | `ErrorCode` |
     |---|---|---|
     | `denied` | `Denied` | `denied` |
     | `revoked` | `Revoked` | `revoked` |
     | `timeout` | `Failed` | `timeout` |
     | `bridge-disabled` | `Failed` | `bridge-disabled` |
     | `superseded` | `Failed` | `superseded` |

   - `error` (for example `bridge-disabled`, `too-many-connections`, `invalid-client-id`,
     `invalid-capability`, `internal-error`) → state `Failed`; `ConnectAsync` throws
     `IntegrationClientException` with the host code and message.
4. If the host closes the pipe before the handshake resolves, state becomes `Failed` with
   `LastErrorCode = "disconnected"` and `ConnectAsync` throws
   `IntegrationClientException("disconnected", …)`.
5. Cancelling the token passed to `ConnectAsync` (or disposing the client) while connecting or
   waiting for approval closes the transport and sets `Disconnected`; the cancellation
   exception propagates.

`ConnectAsync` throws `InvalidOperationException` if the client is already `Connecting`,
`PendingApproval` or `Approved`, and `ObjectDisposedException` after `DisposeAsync`.

Transport failures before the handshake: a connect timeout throws
`IntegrationClientException("timeout", …)`; an I/O or access failure throws
`IntegrationClientException("disconnected", …)`. In both cases the state is `Failed`.

## Sending state (`SetStateAsync`)

```csharp
await client.SetStateAsync(new Dictionary<string, double>
{
    [Pad.RightStickX] = 0.5,
    [Pad.RightStickY] = -0.25,
});
```

- Requires `Approved`; otherwise throws `IntegrationClientException("not-approved")` without
  writing anything.
- The frame is validated locally with `IntegrationControls.Validate(GrantedCapabilities,
  controls)` before anything is written. Unknown control, control not covered by the granted
  capabilities, wrong family, non-finite value, out-of-range value or more than 24 entries
  throws `IntegrationClientException("invalid-state", message)` and **nothing is sent**.
- An empty dictionary is valid (a neutral state frame).
- Each call allocates the next sequence number (`1, 2, 3, …`, monotonic for the lifetime of the
  connection) and writes one `state.set` line **atomically under the internal write lock**, so
  the sequence order on the wire is exactly the write order even when several callers invoke
  `SetStateAsync` concurrently. A sequence number is consumed even if the write then fails; a
  failed write ends the connection, so the host never observes a gap.
- **Success has no reply.** `SetStateAsync` completes when the line has been flushed to the
  pipe. Host-side rejections (`invalid-state`, `slot-unavailable`, `analog-right-busy`,
  `bridge-disabled`, `rate-limited`, `capability-required`, …) arrive later as unsolicited
  `error` messages and are exposed through `LastErrorCode` / `LastError`; they do not change the
  connection state.
- If the write fails (I/O error, disposed stream, or the 1 s write timeout), the connection is
  closed (state `Disconnected`, or `Failed` before the handshake), pending requests fail, and
  the call throws `IntegrationClientException("disconnected")`.

### Lease and rate limit

- Every accepted `state.set` refreshes the client's lease. The host lease TTL is **1000 ms**
  (`leaseTtlMs` in `hello.ok`), so a client that wants continuous control must call
  `SetStateAsync` at **≥ 1 Hz**; the sample defaults to 60 Hz. When the lease expires or the
  client disconnects, the host stops applying that client's contributed controls.
- The host rate limit is **250 messages per second** with a burst of 250 per client
  (`maxStateMessagesPerSecond` in `hello.ok`). Frames over the limit are **coalesced**: the host
  keeps only the newest pending frame and flushes it once tokens return, so the newest state is
  the one applied. After more than **4 × `stateBurst`** (4 × 250 = 1000) consecutive
  rate-limited frames the host sends one `error` with `code = "rate-limited"`.
- A `state.set` the host rejects (for example `rate-limited`, `slot-unavailable`,
  `analog-right-busy`, `invalid-state` or `capability-required`) does not refresh the lease and
  does not advance the host's `seq`. `state.set` has no acknowledgement; rejections arrive
  asynchronously as `error` with `requestType: "state.set"` and the offending `seq`, exposed via
  `LastErrorCode` / `LastError`. This library allocates the next sequence number automatically on
  every `SetStateAsync` call and never reuses one, so after an error simply call `SetStateAsync`
  again with the current frame — no resynchronisation is needed. (The wire contract also lets a
  non-library client retry the same `seq` after a rejection; this client never does.)
- Call `ReleaseStateAsync()` when you stop controlling. It sends one silent `state.release`
  frame and clears the lease immediately. It is a no-op when the client is not approved and
  swallows a `disconnected` failure, so it is safe in `finally` blocks.

## Reading the snapshot (`GetStateAsync`)

- Requires `Approved` (else `IntegrationClientException("not-approved")`) and the `state.read`
  capability (else `IntegrationClientException("capability-required")`); nothing is written in
  either case.
- Sends `state.get` with a request id from the client's own counter (starting at 1) and awaits
  the matching `state.result`.
- Returns `IntegrationStateSnapshot`:

  | property | meaning |
  |---|---|
  | `BridgeEnabled` | Whether the host integrations bridge is enabled. |
  | `EmulationRunning` | Whether virtual controller emulation is running. |
  | `TranslationPaused` | Whether input translation is paused. |
  | `LatchedSlot` | Slot latched by the emulation manager (`int?`). |
  | `SelectedSlot` | Slot selected for integrations (`int?`). |
  | `SlotCount` | Number of controller slots the host exposes. |
  | `TargetProcessGateOpen` | Whether the target-process gate is open. |
  | `GrantedCapabilities` | Complete effective granted set reported by the host (falls back to the current grant set if the reply omits it). |

- If the reply omits a bridge field, the last known `BridgeStatus` value is used, then the
  type default (`false`, `null`, `0`).
- An `error` message carries no correlation id, so **any** `error` while a `state.get` is
  pending fails every pending request with `IntegrationClientException(code, message)` and
  records `LastErrorCode`. The connection stays `Approved` unless the host closes it.
- No reply within `RequestTimeout` throws `IntegrationClientException("timeout")`; the pending
  request is discarded (a late `state.result` for that id is ignored). Cancelling the caller's
  token propagates `OperationCanceledException`.
- If the host closes the pipe while the request is pending, the call throws
  `IntegrationClientException("disconnected")`.

## Liveness (`PingAsync`)

`PingAsync` requires `Approved`, sends `ping` with the next request id and completes when the
matching `pong` arrives. The same timeout (`IntegrationClientException("timeout")`), error
(`error` code) and disconnect (`"disconnected"`) behaviour as `GetStateAsync` applies.

## Bridge status pushes

The host may send `bridge.status` at any time. The client updates `BridgeStatus` and raises
`StateChanged`. `BridgeStatus` is also populated from `hello.ok` and is `null` until the first
of those messages arrives.

## Requesting more capabilities (`RequestCapabilitiesAsync`)

- The list must be non-empty, contain only known capabilities and no duplicates; otherwise
  `ArgumentException` is thrown. Requires `Approved` (else `IntegrationClientException("not-approved")`).
- If every requested capability is already granted, the call is a no-op: nothing is sent and
  `HasPendingCapabilityRequest` stays `false`.
- Otherwise the client sends `capabilities.request`, sets `HasPendingCapabilityRequest = true`
  and **keeps `State == Approved`** so existing grants keep working while the user decides. The
  flag is set before the frame is written (and cleared if that write fails). It belongs to the
  current connection: `HasPendingCapabilityRequest` is `false` when no connection is active, a
  reconnect starts with a fresh `false` flag, and a request still in flight from a previous
  connection can never set the new connection's flag.
- The host answers `approval.pending` (stored in `PendingApproval`, state stays `Approved`),
  then `approval.result`:
  - `approved = true` → `GrantedCapabilities` is replaced with the full granted set from the
    message; `PendingApproval` is cleared and `HasPendingCapabilityRequest` becomes `false`.
  - `approved = false` with `reason = "revoked"` → state becomes `Revoked`, `GrantedCapabilities`
    is cleared, `PendingApproval`/`HasPendingCapabilityRequest` are cleared, pending requests
    fail with `IntegrationClientException("revoked")`, and `LastErrorCode` is `revoked`.
  - `approved = false` with any other reason (`denied`, `timeout`, `bridge-disabled`,
    `superseded`) → the connection **stays `Approved`** with the previous grants,
    `PendingApproval`/`HasPendingCapabilityRequest` are cleared and `LastErrorCode`/`LastError`
    record the reason and a description.
- An `error` reply whose `requestType` is `capabilities.request` (for example
  `invalid-capability`) clears `HasPendingCapabilityRequest` and records `LastErrorCode`; state
  stays `Approved`. An unrelated `error` (for example one for a rejected `state.set`) records
  `LastErrorCode` but leaves `HasPendingCapabilityRequest` set.

## Errors and `IntegrationClientException`

Everything the client throws for protocol or connection failures is
`IntegrationClientException` with `ErrorCode` and `Message`. `ErrorCode` is one of:

| code | source | meaning |
|---|---|---|
| `not-approved` | client | Operation requires an `Approved` connection. |
| `invalid-state` | client or host | Control map failed validation (client-side before sending) or the host rejected a `state.set`. |
| `capability-required` | client or host | Missing `state.read` for `state.get` (client-side) or host-side grant check. |
| `timeout` | client | `ConnectTimeout` expired opening the pipe, or `RequestTimeout` expired waiting for `state.result`/`pong`. |
| `disconnected` | client | Transport could not be opened or was lost, write failed, host closed the pipe, or client disposed while waiting. |
| `denied`, `revoked`, `timeout`, `bridge-disabled`, `superseded` | host approval reason | Handshake (or post-handshake revocation) resolved with `approved = false`. |
| `invalid-message`, `frame-too-large`, `protocol-version`, `invalid-client-id`, `invalid-capability`, `hello-required`, `rate-limited`, `slot-unavailable`, `analog-right-busy`, `approval-timeout`, `too-many-connections`, `internal-error`, `unsupported-type` | host `error` message or local read-loop failure | Host-side error codes from the protocol; see `protocol-v1.md`. |

Other exception types:

- `ArgumentException` — invalid options in the constructor, or an invalid capability list passed
  to `RequestCapabilitiesAsync`.
- `InvalidOperationException` — `ConnectAsync` while already connecting, pending approval or
  approved.
- `ObjectDisposedException` — any member other than `DisposeAsync` after disposal.
- `OperationCanceledException` — the caller's token was cancelled (the connection is closed if
  the cancellation happened mid-connect or mid-write).

## Connection loss and reconnection

- There is **no automatic reconnect** in v1. Observe `StateChanged` and call `ConnectAsync`
  again yourself.
- Clean host close (EOF) or an I/O error while `Approved` → state `Disconnected`,
  `GrantedCapabilities` is cleared, pending `GetStateAsync`/`PingAsync` calls fail with
  `IntegrationClientException("disconnected")`, and `LastErrorCode` is set (for example
  `disconnected`, `invalid-message`, `frame-too-large`).
- A host line that cannot be decoded fails the connection: the state becomes `Disconnected`
  after the handshake (or `Failed` before it) and `LastErrorCode` carries the codec code
  (`invalid-message`, `frame-too-large`, `protocol-version`).
- An unterminated trailing line left when the host closes the pipe is **discarded**, matching
  the host transport: a close mid-line reads as a clean disconnect (`LastErrorCode =
  "disconnected"`), not a truncated-message protocol error. Complete lines received before it
  are still processed.
- A host line longer than **8192 UTF-8 bytes** fails the connection with
  `LastErrorCode = "frame-too-large"`; the reader never buffers beyond the cap.
- A host message with an unknown `type` (`unsupported-type` from the codec) is ignored for
  forward compatibility; the connection stays open.
- Terminal states `Denied`, `Revoked` and `Failed` are preserved when the host then closes the
  pipe.
- Reconnecting on the same instance after `Disconnected`, `Denied`, `Revoked` or `Failed` is
  supported: `ConnectAsync` resets the sequence counter, the request id counter, the grant set,
  `LastErrorCode`/`LastError`, `BridgeStatus` and `PendingApproval`, and starts a new connection.
- Every connection attempt runs in its own connection context (transport, cancellation source,
  read loop, sequence counter and pending requests). If you reconnect while the previous
  connection's read loop is still unwinding (for example immediately after a post-handshake
  `revoked`, or after `ConnectAsync` has already thrown for a denial), the old loop is detached:
  it can no longer change the state, cancel or dispose the new transport, or fail the new
  connection's pending requests.
- A `state.result` or `pong` with an id that is not pending (for example a late reply after a
  timeout) is ignored. A second `hello.ok` on the same connection or a host message with a
  client-to-host type is a protocol violation and fails the connection with `invalid-message`.

## Threading notes

- Every `await` inside the library uses `ConfigureAwait(false)`; the read loop runs on the
  thread pool (`Task.Run`) and never captures a `SynchronizationContext`. Using the client from
  a WPF/WinForms UI thread will not deadlock, but continuations after your own `await
  client.ConnectAsync()` still resume on your UI context because that is your code's await.
- Request completion sources use `TaskCreationOptions.RunContinuationsAsynchronously`, so
  awaiting callers are never resumed inline on the read loop.
- All public properties are safe to read from any thread; `GrantedCapabilities` returns a
  read-only view, so a caller cannot mutate the client's grant set through it.
- Writes to the pipe are serialized by an internal write lock. The `state.set` sequence number
  is allocated inside that lock, atomically with the write, so concurrent `SetStateAsync` calls
  reach the wire with strictly increasing sequence numbers that match wire order
  (`1, 2, 3, …`).
- `StateChanged` is raised outside the client's internal locks on the thread that observed the
  change, and never while the raising thread holds the write lock (a write failure releases the
  lock before the event is raised). The read loop can still raise it on another thread while a
  caller is inside a write. Subscribers must marshal to their UI thread if needed; a handler
  that calls `SetStateAsync` or `ReleaseStateAsync` synchronously will not deadlock on the write
  lock (the call still fails with `not-approved` if the transition left `Approved`), but avoid
  re-entering the client in ways that assume the state is unchanged.
- `SetStateAsync` is fire-and-forget on the wire: awaiting it only waits for the local write,
  not for the host to apply the frame. Keep one loop per client (for example a
  `PeriodicTimer`) so the sequence order matches the order you intended.
- `DisposeAsync` is idempotent, closes the transport, fails pending requests and waits up to
  about one second for the read loop to exit.

## Sample console app

`samples/Bread.Integrations.Sample` exercises the client against a running Bread host.

```
dotnet run --project samples/Bread.Integrations.Sample -c Release -- [options]
```

| option | default | meaning |
|---|---|---|
| `--client-id <id>` | `bread-sample` | Client id sent in `hello`. |
| `--client-name <name>` | `Bread Sample` | Display name shown in the approval prompt. |
| `--capability <cap>` | `pad.analog.right` | Capability to request; repeat for several. |
| `--mode aim\|state\|ping` | `aim` | `aim` streams right-stick motion, `state` prints one snapshot, `ping` prints the round-trip time. |
| `--hz <1-250>` | `60` | `aim` refresh rate; values outside 1–250 are clamped. |
| `--duration <seconds>` | `0` | `aim` run time; `0` runs until Ctrl+C. |
| `--pipe <name>` | per-user pipe | Override the pipe name. |
| `--help` | — | Print usage and exit 0. |

Modes:

- `aim` — requires `pad.analog.right` or `pad.full`. Every tick at `--hz` it sends
  `Pad.RightStickX = round(cos(t) * 0.35, 4)` and
  `Pad.RightStickY = round(sin(t) * 0.35, 4)` with `t` in seconds since the loop started,
  prints `applied N frames` once per second, and sends `state.release` in a `finally` block
  before exiting.
- `state` — requires `state.read`. Calls `GetStateAsync` once and prints every snapshot field.
- `ping` — calls `PingAsync` once and prints the round-trip time in milliseconds.

Exit codes: `0` success (including Ctrl+C), `1` when an `IntegrationClientException` is thrown
(prints `error {code}: {message}`), `2` for usage errors (unknown argument, bad value, a mode
whose capability was not requested, or invalid client options).

Examples:

```
dotnet run --project samples/Bread.Integrations.Sample -c Release -- --client-id aim-assist --client-name "Aim Assist" --capability pad.analog.right --mode aim --hz 60
dotnet run --project samples/Bread.Integrations.Sample -c Release -- --client-id aim-assist --capability pad.analog.right --capability state.read --mode state
dotnet run --project samples/Bread.Integrations.Sample -c Release -- --client-id aim-assist --mode ping
dotnet run --project samples/Bread.Integrations.Sample -c Release -- --client-id aim-assist --mode aim --hz 60 --duration 10
```

While the sample waits for approval it prints:

```
state: PendingApproval
waiting for approval in Bread → Integrations (pad.analog.right)…
```

Approve it in Bread → Integrations; the grant is remembered for the client id on later runs.
