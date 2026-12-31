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

`await using` calls `DisposeAsync()`, which cancels any automatic reconnect cycle, writes a
best-effort `state.release` before closing an approved connection (bounded by the 1 s write
timeout; none is sent while `PendingApproval`), closes the pipe, fails pending requests and
moves the state to `Disconnected`.

Under the default options (`AutoReconnect = false`) the snippet is complete. Keep calling
`SetStateAsync` at least once per second while you are controlling: the snippet sends 60
frames per second, which keeps the 1 s host lease alive. The keepalive `ping` is a liveness
check only and does **not** renew the lease. If you set `AutoReconnect = true`, `SetStateAsync`
throws `IntegrationClientException("not-approved")` while the client is `Reconnecting` (or
`Connecting` during a reconnect attempt): catch it, skip the frame and keep the loop ticking;
once `Reconnected` is raised the state is `Approved` again and the next tick's
`SetStateAsync` resumes sending. Call `SetStateAsync` promptly after a reconnect because the
lease belongs to one connection and is not carried over (the sample's `aim` mode does this;
see [Sample console app](#sample-console-app)).

## Options

`BreadIntegrationClientOptions` is validated in the `BreadIntegrationClient` constructor (and
again on `ConnectAsync`); an invalid value throws `ArgumentException`.

| property | default | rules |
|---|---|---|
| `ClientId` (required) | — | `^[a-z0-9][a-z0-9._-]{1,47}$` (2–48 chars). Grants are stored one per client id, not per executable, and the host binds each grant to the executable identity (full image path, SHA-256 digest and size) that requested it: a different executable presenting the same client id must be approved again, and approving it replaces the grant and supersedes the older session of that id (two executables claiming one client id cannot both be approved). Because the executable's SHA-256 is part of the identity, every rebuild of your executable changes its hash and triggers a fresh approval prompt (expected); keep a stable client id per tool and expect the prompt after each build while prototyping. Grants written before identity binding existed never auto-approve and require one re-approval. |
| `ClientName` | `ClientId` | 1–80 characters, not blank, no control characters, no Unicode format characters (bidi overrides/isolates, zero-width characters, joiners, U+FEFF) and no line/paragraph separators (U+2028/U+2029); printable ASCII, accented text, CJK and emoji are accepted. |
| `ClientVersion` | `null` | Optional; 1–32 characters, no control characters. |
| `RequestedCapabilities` (required) | — | Non-empty, every entry a known v1 capability, no duplicates. |
| `PipeName` | `BreadPipeName.ForCurrentUser()` | When set, must match `^Bread\.Integrations\.v1\.[0-9a-f]{16}$`. |
| `ConnectTimeout` | 5 s | Positive. Time allowed for the pipe connection to open. |
| `RequestTimeout` | 10 s | Positive. Time allowed for a `state.get`, `ping` or keepalive `ping` round trip. |
| `KeepAliveInterval` | 15 s | Zero or positive. Interval between automatic keepalive `ping` frames while `Approved`; zero disables the keepalive loop. The keepalive `ping` is liveness only — the host replies `pong` but does **not** renew the state lease, so callers must keep calling `SetStateAsync` at ≥ 1 Hz while controlling and again promptly after a reconnect. |
| `AutoReconnect` | `false` | When true, unexpected (reconnectable) connection failures are retried automatically in the background with exponential backoff. Terminal outcomes are never retried. Off by default; the sample's `aim` mode enables it by default (`--no-auto-reconnect` disables it). |
| `ReconnectInitialDelay` | 1 s | Positive. Delay before the first automatic reconnect attempt. |
| `ReconnectMaxDelay` | 30 s | At least `ReconnectInitialDelay`; upper bound for the exponential backoff. |
| `ReconnectMaxAttempts` | `0` | Zero or positive. Maximum automatic reconnect attempts after one connection loss; zero retries until re-established, a permanent failure is reported, or the client is disposed. |

## Capabilities

| capability | grants |
|---|---|
| `pad.analog.right` | Write `Pad.RightStickX` and `Pad.RightStickY` only. |
| `pad.full` | Write every known `Pad.*` control (all 21, including `Pad.SystemGuide`). Superset of `pad.analog.right`. |
| `state.read` | Call `GetStateAsync` (`state.get`). Grants no write controls. |

Unknown capabilities are rejected before connecting. `RequestCapabilitiesAsync` lets an
approved client ask for more (see below).

`pad.full` and `pad.analog.right` may both be stored on one grant. The `analog-right-busy`
exclusivity is arbitrated only between clients; a single client holding both capabilities
always takes the `pad.full` path, so the combination is harmless.

## Connection states

`IntegrationClientState`:

| state | meaning |
|---|---|
| `Disconnected` | Not connected. Initial state; also the state after a deliberate close, after the host closes a previously approved connection (without `AutoReconnect`), or when the `AutoReconnect` attempt limit is exhausted. |
| `Connecting` | Transport opening or `hello` sent; handshake not finished. |
| `PendingApproval` | The host sent `approval.pending` for the handshake and is waiting for the user. |
| `Approved` | `hello.ok` received; capabilities are granted and state may be sent. |
| `Denied` | The user declined the handshake request (`reason = "denied"`). Terminal for this connection. |
| `Revoked` | Granted capabilities were revoked (`reason = "revoked"`). Terminal for this connection. |
| `Failed` | Handshake failed: host error, `timeout`/`bridge-disabled`/`superseded`, protocol violation, transport failure or host close before the handshake resolved. Terminal for this connection. |
| `Reconnecting` | The connection was lost unexpectedly and `AutoReconnect` is enabled: the client is waiting for the next backoff delay or retry attempt. Not approved; operations that need `Approved` throw `IntegrationClientException("not-approved")` and `ReleaseStateAsync` is a no-op. |

`StateChanged` is raised on state transitions, on approval updates (approved, pending, denied)
and on `bridge.status` / `state.get` updates. It is raised outside the client's locks, on the
thread that observed the change (the background read loop for host-driven changes). Subscriber
exceptions are swallowed so a bad handler cannot kill the read loop; keep handlers short and
marshal to your UI thread inside them if needed.

Two more events are raised only while `AutoReconnect` is enabled (never when it is `false`):
`Reconnecting` is raised by the reconnect loop once it starts after an unexpected connection
loss and again after each failed reconnect attempt before the next backoff wait (between a
failed attempt and the next `Reconnecting` event the state passes through `Failed`, with
`StateChanged` raised for both transitions);
`Reconnected` is raised after an automatic reconnect attempt completes the handshake
(`hello.ok`), at which point the state is `Approved`. Like `StateChanged`, they are raised
outside the client's locks on the thread that observed the change.

The state lease belongs to one connection and is not carried over to a new one: after
`Reconnected` (or any fresh approval) call `SetStateAsync` promptly to control again. While
`Reconnecting`, `SetStateAsync` throws `IntegrationClientException("not-approved")`; catch and
skip the frame until the state is `Approved` again (the sample's `aim` mode does this).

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
     `invalid-capability`, `identity-unavailable`, `internal-error`) → state `Failed`;
     `ConnectAsync` throws `IntegrationClientException` with the host code and message. A
     host `error` before `hello.ok` is a terminal handshake outcome for that manual
     `ConnectAsync` call: even with `AutoReconnect = true` it does not start a reconnect
     cycle (inside an already active reconnect cycle, a retryable code such as
     `too-many-connections` or `internal-error` is retried by the loop).

   Before consulting stored grants, the host resolves the connecting process's executable
   identity (full image path, SHA-256 digest and size). If it cannot be resolved the host
   replies `error` with `code = "identity-unavailable"` and closes the pipe (fail closed; no
   stored grant is consulted), so `ConnectAsync` throws with that code and the state is
   `Failed`. Resolution is fail-closed by design: Bread must be able to open the client process
   and open, read and hash its image file. An elevated or higher-integrity client (for example
   a client started from an administrator shell while Bread runs unelevated), or a protected
   process, whose process handle or image cannot be opened, read or hashed from Bread's
   integrity level therefore fails this way — run the client at the same integrity level as
   Bread. A stored grant auto-approves only the same executable (matching path, digest and
   size); a grant bound to a different executable — or a legacy grant written before identity
   binding, which carries no identity — prompts for approval again, and approving it rebinds
   the grant to the current executable. Grants are stored one per client id, not per
   executable: approving another executable that claims the same client id replaces the stored
   grant and supersedes the older session of that id (the older session receives `superseded`,
   its state is released and it is closed), so two executables presenting one client id cannot
   both be approved. Because the executable's SHA-256 is part of the identity, every rebuild
   of your executable changes its hash and triggers a fresh approval prompt — expected under
   this design; keep a stable client id per tool and expect the prompt after each build while
   prototyping. After the user denies a client id, the host enforces a short deny cooldown
   (30 s by default, configurable on the host): another `hello` or `capabilities.request` from
   the same client id during the cooldown is answered immediately with `approval.result`
   `approved = false`, `reason = "denied"` without prompting the user again. For a `hello`
   that denial ends the handshake as `Denied` / `denied` like any other denial. The cooldown is
   keyed by client id only, not by executable: any same-user process claiming that client id
   during the window receives the same immediate `denied` result and can keep the real client
   in cooldown (low impact: same user, time-boxed).
4. If the host closes the pipe before the handshake resolves, state becomes `Failed` with
   `LastErrorCode = "disconnected"` and `ConnectAsync` throws
   `IntegrationClientException("disconnected", …)`.
5. Cancelling the token passed to `ConnectAsync` (or disposing the client) while connecting or
   waiting for approval closes the transport and sets `Disconnected`; the cancellation
   exception propagates. This also covers the transport open itself: an in-flight open is
   cancelled through a token linked to the connection, and a transport stream that still
   arrives late is disposed and the call fails with `IntegrationClientException("disconnected")`.

`ConnectAsync` throws `InvalidOperationException` if the client is already `Connecting`,
`PendingApproval` or `Approved`, and `ObjectDisposedException` after `DisposeAsync`. Calling it
while `Reconnecting` is allowed: it cancels the pending backoff and connects immediately (see
[Connection loss and reconnection](#connection-loss-and-reconnection)).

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

- Only an accepted `state.set` refreshes the client's lease. The host lease TTL is **1000 ms**
  (`leaseTtlMs` in `hello.ok`), so a client that wants continuous control must call
  `SetStateAsync` at **≥ 1 Hz** while controlling; the sample defaults to 60 Hz. A keepalive
  `ping` does not renew the lease (see [Liveness](#liveness-pingasync-and-keepalive)). A 100 ms
  sweep by the host releases expired leases to neutral, so a stuck contribution (for example a
  stuck right stick) is released within at most about **1.1 s** after the last accepted frame
  (1000 ms TTL + 100 ms sweep). When the lease expires or the client disconnects, the host
  stops applying that client's contributed controls. The lease belongs to one connection and is
  not carried over to a new one: refresh with `SetStateAsync` promptly after `Reconnected` or
  any new approval.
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
- An `error` message carries no correlation id; the client matches it by `requestType`
  (ordinal comparison with the type of the request it belongs to). An `error` with
  `requestType = "state.get"` fails pending `GetStateAsync` calls with
  `IntegrationClientException(code, message)`; an `error` answering a different request
  type (for example `state.set`) does not fail a pending `state.get`, while an `error`
  without `requestType` fails every pending request except `ping`s (so pending
  `GetStateAsync` calls fail, pending `PingAsync` calls do not). Every `error` records
  `LastErrorCode`/`LastError`. The connection stays `Approved` unless the host closes it.
- No reply within `RequestTimeout` throws `IntegrationClientException("timeout")`; the pending
  request is discarded (a late `state.result` for that id is ignored). Cancelling the caller's
  token propagates `OperationCanceledException`.
- If the host closes the pipe while the request is pending, the call throws
  `IntegrationClientException("disconnected")`.

## Liveness (`PingAsync` and keepalive)

`PingAsync` requires `Approved`, sends `ping` with the next request id and completes when the
matching `pong` arrives. The same timeout (`IntegrationClientException("timeout")`) and
disconnect (`"disconnected"`) behaviour as `GetStateAsync` applies; a host `error` answering
the ping (`requestType = "ping"`) fails it with the host error code, while an `error` for a
different request type or without `requestType` does not fail a pending ping.

While the connection is `Approved` and `KeepAliveInterval` is positive (default 15 s), the
client also runs an automatic keepalive loop: it sends a `ping` with the next request id every
interval and waits up to `RequestTimeout` for the matching `pong`. A keepalive ping that times
out, receives a host `error` answering the ping (`requestType = "ping"`), or fails to write
ends the connection as an unexpected (non-deliberate) failure: the state leaves `Approved` (to
`Disconnected` with `LastErrorCode` set to `timeout` or the host error code, or to
`Reconnecting` when `AutoReconnect` is enabled), pending requests fail, and `StateChanged` is
raised. An unrelated host `error` received while the ping is waiting (for example a rejected
`state.set` with `requestType = "state.set"`, or an error with no `requestType`) only records
`LastErrorCode`/`LastError`; it does not fail the pending ping, the ping can still complete
with its `pong`, and the approved connection stays up. The loop stops when the connection
leaves `Approved` and runs per connection; set `KeepAliveInterval = TimeSpan.Zero` to disable
it.

The keepalive `ping` is liveness only: the host answers `pong` (or, if the host is gone, the
ping fails and the connection is handled as lost) and does **not** refresh the state lease.
Being `Approved` with a healthy keepalive therefore does not keep contributed controls applied:
callers must keep calling `SetStateAsync` at ≥ 1 Hz while controlling and again promptly
after a reconnect.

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
    record the reason and a description. While the host's post-denial cooldown is active for
    this client id (30 s by default after a denial), the host answers `capabilities.request`
    immediately with `reason = "denied"` and no pending request, so `HasPendingCapabilityRequest`
    is cleared again by that result; wait for the cooldown to elapse before asking again. The
    cooldown is keyed by client id only: any same-user process claiming that client id during
    the window receives the same immediate `denied` result and can keep the id in cooldown
    (low impact: same user, time-boxed).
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
| `timeout` | client | `ConnectTimeout` expired opening the pipe, `RequestTimeout` expired waiting for `state.result`/`pong`, or a keepalive `ping` went unanswered. |
| `disconnected` | client | Transport could not be opened or was lost, write failed, host closed the pipe, or client disposed while waiting. |
| `denied`, `revoked`, `timeout`, `bridge-disabled`, `superseded` | host approval reason | Handshake (or post-handshake revocation) resolved with `approved = false`. |
| `invalid-message`, `frame-too-large`, `protocol-version`, `invalid-client-id`, `invalid-capability`, `identity-unavailable`, `hello-required`, `rate-limited`, `slot-unavailable`, `analog-right-busy`, `approval-timeout`, `too-many-connections`, `internal-error`, `unsupported-type` | host `error` message or local read-loop failure | Host-side error codes from the protocol; see `protocol-v1.md`. |

`identity-unavailable` is returned when Bread cannot open the connecting process or open, read
and hash its image file — for example an elevated or higher-integrity client, or a protected
process. `approval-timeout` is defined in the protocol error-code set, but the host reports an
approval timeout as `approval.result` with `approved = false` and `reason = "timeout"` (mapped
to `Failed` / `timeout` during the handshake; see
[Handshake and approval flow](#handshake-and-approval-flow)), not as an `error` message.

Other exception types:

- `ArgumentException` — invalid options in the constructor, or an invalid capability list passed
  to `RequestCapabilitiesAsync`.
- `InvalidOperationException` — `ConnectAsync` while already connecting, pending approval or
  approved. (A manual `ConnectAsync` while `Reconnecting` is allowed and cancels the backoff.)
- `ObjectDisposedException` — any member other than `DisposeAsync` after disposal.
- `OperationCanceledException` — the caller's token was cancelled (the connection is closed if
  the cancellation happened mid-connect or mid-write).

## Connection loss and reconnection

- By default (`AutoReconnect = false`) there is **no automatic reconnect**: the client stays in
  `Disconnected` (or the terminal `Denied`/`Revoked`/`Failed`) and you observe `StateChanged`
  and call `ConnectAsync` again yourself.
- With `AutoReconnect = true` the client retries an unexpected connection loss in the
  background. A reconnect cycle starts after a fresh, reconnectable transport-level failure:
  an unexpected loss of an approved connection (host close/EOF, I/O or write failure,
  keepalive timeout, keepalive `error` answering the ping) or a reconnectable failure while
  opening the transport or before the handshake completes (connect timeout, host not
  listening, the host closing the pipe before `hello.ok`). A manual `ConnectAsync` that
  fails with such a transport-level error while `AutoReconnect` is enabled throws as usual
  and then also leaves the client in `Reconnecting` while the cycle retries in the
  background. A host `error` before `hello.ok` is different: the handshake already ends in
  `Failed`, so a manual `ConnectAsync` that receives one throws and ends in `Failed` without
  starting a cycle, even for retryable codes such as `too-many-connections` or
  `internal-error`. (Inside an active reconnect cycle, a retry that receives a retryable
  host error is treated as a failed attempt and the loop keeps retrying.)
- Terminal outcomes are **never** retried automatically: handshake or capability denials
  (`denied`, `revoked`, `superseded`, `bridge-disabled`) and malformed-protocol, identity or
  invalid-request failures (`invalid-client-id`, `invalid-capability`, `protocol-version`,
  `invalid-message`, `frame-too-large`, `unsupported-type`, `identity-unavailable`,
  `hello-required`). The state stays `Denied`/`Revoked`/`Failed`, the error is recorded in
  `LastErrorCode`/`LastError`, the cycle ends and no `Reconnecting` event is raised for it.
- While a cycle is active the state is `Reconnecting` and `Reconnecting` is raised: once when
  the cycle actually starts (the event is raised by the reconnect loop, so disposing the
  client in the same instant before the loop starts never produces a stray `Reconnecting`),
  and again after each failed reconnect attempt before the next backoff wait. The state is
  briefly `Connecting` during each attempt. When an attempt fails with a retryable error the
  state first moves to `Failed` (raising `StateChanged`) and then back to `Reconnecting`
  (raising `StateChanged` and `Reconnecting` again) before the next backoff wait. When an
  attempt completes the handshake (`hello.ok`) the state becomes `Approved` and `Reconnected`
  is raised; the host lease is per connection and starts fresh, so resume `SetStateAsync`
  promptly (and expect `not-approved` whenever the state is not `Approved`). Each attempt is a
  full connection with the same options and sends `hello` again, so the host re-checks the
  stored grant against the executable identity (it normally auto-approves; if the grant was
  revoked or removed in the meantime the host prompts for approval or refuses the connection,
  which ends the cycle when the result is terminal).
- Backoff: the first attempt waits `ReconnectInitialDelay`; after each failed attempt the
  delay is `ReconnectInitialDelay × 2^failedAttempts`, capped at `ReconnectMaxDelay`.
- When `ReconnectMaxAttempts` is positive and that many consecutive attempts fail with a
  reconnectable error, the cycle ends and the state becomes `Disconnected` with
  `LastErrorCode`/`LastError` holding the last failure (for example `disconnected`, `timeout`,
  `too-many-connections`). Zero (the default) keeps retrying until the connection is
  re-established, a permanent failure is reported, or the client is disposed.
- Calling `ConnectAsync` manually while `Reconnecting` cancels the pending backoff and
  connects immediately with the caller's token; it still throws `InvalidOperationException`
  while `Connecting`, `PendingApproval` or `Approved`.
- `DisposeAsync` cancels any reconnect cycle, moves `Reconnecting` to `Disconnected`, and
  awaits the cancelled loop for up to about one second. Disposing an
  approved connection first writes a best-effort `state.release` bounded by the 1 s write
  timeout; a connection in `PendingApproval` sends no release.
- Clean host close (EOF) or an I/O error while `Approved` → state `Disconnected` (or
  `Reconnecting` when `AutoReconnect` is enabled), `GrantedCapabilities` is cleared, pending
  `GetStateAsync`/`PingAsync` calls fail with `IntegrationClientException("disconnected")`,
  and `LastErrorCode` is set (for example `disconnected`, `invalid-message`,
  `frame-too-large`). A keepalive `ping` that times out or fails ends the connection the same
  way with `LastErrorCode = "timeout"` or the host error code.
- A host line that cannot be decoded fails the connection: the state becomes `Disconnected`
  after the handshake (or `Failed` before it) and `LastErrorCode` carries the codec code
  (`invalid-message`, `frame-too-large`, `protocol-version`). These codes are not
  reconnectable, so the cycle ends.
- An unterminated trailing line left when the host closes the pipe is **discarded**, matching
  the host transport: a close mid-line reads as a clean disconnect (`LastErrorCode =
  "disconnected"`), not a truncated-message protocol error. Complete lines received before it
  are still processed.
- A host line longer than **8192 UTF-8 bytes** fails the connection with
  `LastErrorCode = "frame-too-large"`; the reader never buffers beyond the cap.
- A host message with an unknown `type` (`unsupported-type` from the codec) is ignored for
  forward compatibility; the connection stays open.
- A post-handshake denial (`denied`, `revoked`, `superseded`, `bridge-disabled`) or a terminal
  host `error` (`invalid-message`, `frame-too-large`, `protocol-version`, `unsupported-type`,
  `identity-unavailable`, `hello-required`) recorded while the connection stays open is
  preserved when the host then closes the pipe: a denial other than `revoked` moves the
  client to the terminal `Denied` state, `revoked` stays `Revoked`, and a terminal error
  code moves to `Failed`; `LastErrorCode`/`LastError` keep the recorded error, grants are
  cleared and no reconnect cycle starts even with `AutoReconnect = true`. A retryable
  recorded error (for example `rate-limited`) does not turn a later transport loss into a
  terminal outcome: the close is handled as an ordinary reconnectable loss. Terminal states
  `Denied`, `Revoked` and `Failed` are preserved when the host then closes the pipe.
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
- `DisposeAsync` is idempotent: it cancels any reconnect cycle, sends a best-effort
  `state.release` only when the connection is `Approved` (bounded by the 1 s write timeout),
  closes the transport, fails pending requests and waits up to about one second for the read
  loop and any reconnect loop to exit.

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
| `--keepalive <seconds>` | `15` (client default) | Sets the client's `KeepAliveInterval` (non-negative integer seconds; `0` disables the keepalive ping loop). When omitted the client default of 15 s applies. A missing, negative or non-integer value is a usage error (exit 2). |
| `--no-auto-reconnect` | — | `aim` enables automatic reconnect (`AutoReconnect = true`) by default; this flag disables it. |
| `--pipe <name>` | per-user pipe | Override the pipe name. |
| `--help` | — | Print usage and exit 0. |

Modes:

- `aim` — requires `pad.analog.right` or `pad.full`. Every tick at `--hz` it sends
  `Pad.RightStickX = round(cos(t) * 0.35, 4)` and
  `Pad.RightStickY = round(sin(t) * 0.35, 4)` with `t` in seconds since the loop started,
  prints `applied N frames` once per second, and sends `state.release` in a `finally` block
  before exiting. `aim` enables automatic reconnect (`AutoReconnect = true`) by default; pass
  `--no-auto-reconnect` to disable it. While the client is not approved (for example
  `Reconnecting`, or `Connecting` during a reconnect attempt) a tick's `SetStateAsync` throws
  `IntegrationClientException("not-approved")`: the sample catches it, skips the frame without
  counting it in `applied N frames`, and keeps the loop cadence. A `disconnected` write failure
  while auto-reconnect is active is skipped the same way. After `Reconnected` the state is
  `Approved` again and the next tick's `SetStateAsync` resumes automatically; the loop never
  retries `ConnectAsync` itself. The sample prints `state: X` on every state change, plus
  `reconnecting…` when `Reconnecting` is raised and `reconnected` when `Reconnected` is raised.
- `state` — requires `state.read`. Calls `GetStateAsync` once and prints every snapshot field.
- `ping` — calls `PingAsync` once and prints the round-trip time in milliseconds.

Exit codes: `0` success (including Ctrl+C or the `--duration` time elapsing in `aim` mode);
`1` integration/connection failure or a terminal outcome; `2` for usage errors (unknown
argument, bad or missing value such as a malformed or negative `--keepalive`, a mode whose
capability was not requested, or invalid client options).

In `state` and `ping` modes a failure prints `error {code}: {message}` and exits `1`. In `aim`
mode the loop keeps running across automatic reconnects and the run ends with exit `1` on a
terminal outcome: `Denied`, `Revoked`, a non-reconnectable `Failed`, or `Disconnected` with no
active reconnect (for example a write failure with `--no-auto-reconnect`, or
`ReconnectMaxAttempts` exhausted). When `LastErrorCode` is set the sample prints
`error {code}: {message}`; otherwise it prints a clear disconnected/terminal-state line. On a
clean end (duration elapsed or Ctrl+C) it prints the final `applied N frames` line, calls
`ReleaseStateAsync(CancellationToken.None)` in `finally` (a no-op when not approved) and exits
`0`.

Examples:

```
dotnet run --project samples/Bread.Integrations.Sample -c Release -- --client-id aim-assist --client-name "Aim Assist" --capability pad.analog.right --mode aim --hz 60
dotnet run --project samples/Bread.Integrations.Sample -c Release -- --client-id aim-assist --capability pad.analog.right --capability state.read --mode state
dotnet run --project samples/Bread.Integrations.Sample -c Release -- --client-id aim-assist --mode ping
dotnet run --project samples/Bread.Integrations.Sample -c Release -- --client-id aim-assist --mode aim --hz 60 --duration 10
dotnet run --project samples/Bread.Integrations.Sample -c Release -- --client-id aim-assist --mode aim --hz 60 --no-auto-reconnect
dotnet run --project samples/Bread.Integrations.Sample -c Release -- --client-id aim-assist --mode aim --keepalive 5
```

While the sample waits for approval it prints:

```
state: PendingApproval
waiting for approval in Bread → Integrations (pad.analog.right)…
```

Approve it in Bread → Integrations. The grant is stored for the client id and bound to that
client executable's identity (full image path, SHA-256 digest and size): later runs of the
same executable reconnect without prompting until the grant is revoked. Grants are stored one
per client id, not per executable: approving a different executable that presents the same
client id replaces the stored grant and supersedes the earlier session. Because the
executable's SHA-256 is part of the identity, every rebuild of the sample changes its hash and
triggers a fresh approval prompt — expected under this design; keep a stable `--client-id`
per tool and expect the prompt after each build while prototyping. With the default
`--mode aim` auto-reconnect, a lost host or bridge connection prints `reconnecting…` and later
`reconnected`, and the send loop resumes on its own.
