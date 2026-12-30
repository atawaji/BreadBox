# Bread Integrations Protocol — v1

Wire contract between the Bread host and local integration clients. The reference
implementation lives in `src/Bread.Integrations.Protocol` (`IntegrationProtocol`,
`IntegrationControls`, `IntegrationWireMessage`, `IntegrationWireCodec`,
`BreadPipeName`).

## Transport

- Local Windows named pipe, single host server, up to **8** concurrent clients.
- The server opens the pipe with `PipeOptions.CurrentUserOnly`; clients connect to the same
  per-user name.
- Pipe name: `Bread.Integrations.v1.` followed by the first 16 lowercase hex characters of
  `SHA-256(UTF-8(userName + "\0" + userProfile))`, where `userName` is
  `Environment.UserName` and `userProfile` is the user profile folder
  (`Environment.SpecialFolder.UserProfile`). When the profile path is empty the hash input
  is just `userName`. Result matches `^Bread\.Integrations\.v1\.[0-9a-f]{16}$`.
- The host enforces `hello` within 5000 ms of connect and drops the connection when it is
  missing or invalid.

## Framing

- UTF-8, no BOM. One compact JSON object per line, terminated by `\n` (LF).
- Maximum line size: **8192 UTF-8 bytes** (terminator excluded). Larger lines fail with
  `frame-too-large` and are not parsed.
- Field names are camelCase and **case-sensitive** (`PropertyNameCaseInsensitive = false`).
- `null` fields are omitted when writing.
- Unknown extra fields are ignored. Unknown control ids and capability names are not
  rejected by the codec; the caller validates them (`invalid-state` / `invalid-capability`).
- Envelope: `v` (integer, required) and `type` (string, required).
  - Missing / non-integer `v`, missing / empty / non-string `type` → `invalid-message`.
  - `v != 1` → `protocol-version`.
  - Unknown `type` → `unsupported-type`.
- Decoding fails closed (`invalid-message`) on: empty line, UTF-8 BOM, invalid UTF-8, raw
  line break inside the line, non-object root, trailing content after the object, trailing
  commas, comments, duplicate property names anywhere in the document (the envelope, the
  `controls` map, any nested object, or objects inside arrays), or a field whose JSON type
  does not match the envelope (`"seq":"abc"`, `"id":true`, …).
- `TryEncode` refuses (returns `false`) a message whose encoded line exceeds 8192 bytes,
  contains a raw line break, or cannot be serialised (for example a non-finite control
  value).

## Message envelope

`IntegrationWireMessage` is one envelope shared by every type; only the fields listed
below are emitted for each type.

### Client → host

| type | fields | rules |
|---|---|---|
| `hello` | `v`, `type`, `clientId`, `clientName`, `clientVersion`?, `protocolVersion`, `capabilities` | First message. `clientId` matches `^[a-z0-9][a-z0-9._-]{1,47}$` (2–48 chars, else `invalid-client-id`). `clientName` 1–80 chars, not blank, no control characters. `clientVersion` optional, 1–32 chars. `protocolVersion` must equal 1 (`IntegrationProtocol.IsValidProtocolVersion`; anything else → `protocol-version`). `capabilities` lists the capabilities the client requests and must contain **at least one** entry; every name must be known and no name may repeat. Empty array, unknown capability, or duplicate → `invalid-capability` and the host closes the connection. |
| `state.set` | `v`, `type`, `seq`, `controls` | Requires a granted write capability and a successful handshake. `seq` is a per-client monotonic counter starting at **1**. Missing `seq` → `invalid-message`; `seq` < 1 → `invalid-state` (seq echoed). The host coalesces state so only the newest frame is applied and the lease (`leaseTtlMs`, 1000 ms) is refreshed by each accepted frame. `controls` is a map of control id → number (at most 24 entries). Accepted frames are silent; errors come back as `error`. |
| `state.release` | `v`, `type` | Releases every control this client contributes, clears its lease and discards any coalesced frame. Silent on success; stale staged frames from before the release are dropped. |
| `state.get` | `v`, `type`, `id` | Requires `state.read`. Reply is `state.result` with `id` and the bridge snapshot fields. |
| `capabilities.request` | `v`, `type`, `capabilities` | Requests additional capabilities after `hello.ok`. Host answers `approval.pending` then `approval.result`, or `error` (`invalid-capability`, `bridge-disabled`, `too-many-connections`, …). |
| `ping` | `v`, `type`, `id` | Host replies `pong` with the same `id`. |

### Host → client

| type | fields | rules |
|---|---|---|
| `hello.ok` | `v`, `type`, `clientId`, `sessionId`, `capabilities`, `seq`?, `bridgeEnabled`, `emulationRunning`, `translationPaused`, `latchedSlot`, `selectedSlot`, `slotCount`, `targetProcessGateOpen`, `limits` | Handshake accepted. `capabilities` is the **full granted capability set** — the same field name as in `hello`, where it lists what the client *requested*; in `hello.ok` it is what the client now *holds*. `limits` is `{ "leaseTtlMs", "maxLineBytes", "maxStateMessagesPerSecond" }`. `latchedSlot` is `null` (and omitted on the wire) when no slot is latched. |
| `approval.pending` | `v`, `type`, `clientId`, `requestId`, `requestedCapabilities`, `alreadyGranted` | A capability request from `clientId` is waiting for the user. The host holds at most 16 pending requests. |
| `approval.result` | `v`, `type`, `requestId`, `approved`, `grantedCapabilities`?, `reason`? | `approved=true` carries the complete effective granted set in `grantedCapabilities`. `approved=false` carries `reason` (see approval reasons). A revoked or superseded session **always** receives `approval.result` with `approved=false` before the connection closes, including sessions that were auto-approved from a stored grant and never had a pending request; such a message carries a host-generated `requestId` because no client request id exists. |
| `state.result` | `v`, `type`, `id`, `applied`, `seq`?, `grantedCapabilities`?, bridge snapshot fields? | Reply to `state.get` only (`id`, `applied`, plus `grantedCapabilities`, `bridgeEnabled`, `emulationRunning`, `translationPaused`, `latchedSlot`, `selectedSlot`, `slotCount`, `targetProcessGateOpen`). `state.set` and `state.release` are silent on success — they do not send `state.result`; failures are reported with `error`. `latchedSlot` is `null` (and omitted on the wire) when no slot is latched. |
| `pong` | `v`, `type`, `id` | Reply to `ping`. |
| `bridge.status` | `v`, `type`, `seq`?, `bridgeEnabled`, `emulationRunning`, `translationPaused`, `latchedSlot`, `selectedSlot`, `slotCount`, `targetProcessGateOpen` | Unsolicited bridge state update. `latchedSlot` is `null` (and omitted on the wire) when no slot is latched. |
| `error` | `v`, `type`, `code`, `message`, `seq`?, `requestType`? | `message` is capped at 200 characters. `requestType` echoes the `type` of the offending message when known. |

### Handshake flow

1. Client connects and sends `hello` within `helloTimeoutMs` (5000 ms).
2. Host validates `clientId`, `clientName`, `clientVersion`, `protocolVersion`, and every
   requested capability, then replies `hello.ok` (no approval needed) **or**
   `approval.pending` (user approval needed) **or** `error`.
3. On `approval.pending` the client waits for `approval.result` for the same `requestId`.
   The host times the request out after `approvalTimeoutMs` (120000 ms) with
   `reason = "timeout"`. `approval.result` with `approved=false` carries one of the approval
   reasons below.
4. Any message other than `hello` before a successful handshake → `hello-required`.
5. Any `state.set` after the handshake is rate-limited per client
   (`maxStateMessagesPerSecond` = 250, burst 250). Frames over the limit are **coalesced**:
   only the newest pending frame is kept and flushed by the lease sweep once tokens return;
   the client gets no per-frame reply. After more than **4 × `stateBurst`** consecutive
   rate-limited frames the host sends one `error` with `code = "rate-limited"`.
   Control validation failures → `invalid-state`; missing grant → `capability-required`.
6. `state.set` frames are applied whole or rejected whole; a rejected frame never applies a
   partial set of controls. A frame the host rejects (for example `slot-unavailable` or
   `analog-right-busy`) does **not** advance `seq` or renew the lease; the client may retry
   the same `seq` after the cause clears.
7. `state.set` and `state.release` succeed silently; only `state.get` produces
   `state.result`. Errors are always reported with `error`.

## Capabilities

| capability | grants |
|---|---|
| `pad.analog.right` | Write `Pad.RightStickX` and `Pad.RightStickY` only. |
| `pad.full` | Write every known `Pad.*` control (all 21, including `Pad.SystemGuide`). Superset of `pad.analog.right`. |
| `state.read` | `state.get` (bridge state snapshot). Grants no write controls. |

Unknown capability strings are rejected at `hello` / `capabilities.request` with
`invalid-capability` and grant nothing.

## Controls

Ids are the same semantic ids used by `Bread.Core` (`Pad.*`) and are case-sensitive.
A state frame is valid only when every key is a known control, allowed by the granted
capabilities, and within range.

| family | ids | range |
|---|---|---|
| Buttons | `Pad.FaceSouth`, `Pad.FaceEast`, `Pad.FaceWest`, `Pad.FaceNorth`, `Pad.LeftShoulder`, `Pad.RightShoulder`, `Pad.MenuBack`, `Pad.MenuStart`, `Pad.SystemGuide`, `Pad.LeftStickClick`, `Pad.RightStickClick` | exactly `0` or `1` |
| D-pad | `Pad.DPadUp`, `Pad.DPadDown`, `Pad.DPadLeft`, `Pad.DPadRight` | exactly `0` or `1` |
| Triggers | `Pad.LeftTrigger`, `Pad.RightTrigger` | `0` … `1` inclusive |
| Axes | `Pad.LeftStickX`, `Pad.LeftStickY`, `Pad.RightStickX`, `Pad.RightStickY` | `-1` … `1` inclusive |

Validation rules (`IntegrationControls.Validate`):

- `null` or empty `controls` is valid (a neutral state).
- More than 24 entries → `invalid-state` (checked before per-key checks; `RejectedControls`
  is empty).
- Unknown id → `invalid-state`, whole frame rejected.
- `NaN`, `+Infinity`, `-Infinity` → `invalid-state`.
- Out-of-range value or wrong family → `invalid-state`.
- Capability check: `pad.full` allows all 21 controls; `pad.analog.right` allows only the
  right stick axes; neither grants any key (every key rejected). `state.read` and unknown
  capability strings grant nothing.
- On failure the result carries `ErrorCode = "invalid-state"`, a message and every rejected
  control id sorted ordinally.

## Error codes

| code | meaning |
|---|---|
| `invalid-message` | Line was not a single valid envelope object (encoding, JSON, envelope fields, field types, duplicates). |
| `frame-too-large` | Line exceeded 8192 UTF-8 bytes. |
| `unsupported-type` | `type` is not a defined v1 message type. |
| `protocol-version` | `v` is not 1. |
| `invalid-client-id` | `clientId` does not match `^[a-z0-9][a-z0-9._-]{1,47}$`. |
| `invalid-capability` | Capability name is unknown or not allowed in this context. |
| `invalid-state` | `state.set` failed control validation, or its `seq` is less than 1. |
| `hello-required` | Non-`hello` message before a successful handshake. |
| `capability-required` | Client lacks the capability the operation needs. |
| `bridge-disabled` | Host integrations bridge is disabled. |
| `rate-limited` | Client exceeded the state message rate limit. |
| `slot-unavailable` | No virtual controller slot is available. |
| `analog-right-busy` | Another client currently owns the right stick contribution. |
| `approval-timeout` | Approval request timed out. |
| `too-many-connections` | Host already has 8 connected clients. |
| `internal-error` | Unexpected host-side failure. |

## Approval denial reasons

| reason | meaning |
|---|---|
| `denied` | User declined the request. |
| `revoked` | A previously granted capability was revoked. |
| `timeout` | Request timed out. |
| `bridge-disabled` | Bridge disabled before the request resolved. |
| `superseded` | A newer approval request replaced this one. |

## Limits

| constant | value |
|---|---|
| `protocolVersion` | 1 |
| `maxLineBytes` | 8192 |
| `maxConnections` | 8 |
| `helloTimeoutMs` | 5000 |
| `approvalTimeoutMs` | 120000 |
| `leaseTtlMs` | 1000 |
| `maxStateMessagesPerSecond` | 250 |
| `stateBurst` | 250 |
| `maxControlsPerState` | 24 |
| `writeTimeoutMs` | 1000 |
| `maxApprovalPending` | 16 |
| `maxClientNameLength` | 80 |
| `maxClientVersionLength` | 32 |
| `maxErrorMessageLength` | 200 |

## Examples

Client hello:

```json
{"v":1,"type":"hello","clientId":"aim-assist","clientName":"Aim Assist","clientVersion":"1.2.0","protocolVersion":1,"capabilities":["pad.analog.right"]}
```

Approval pending (host asks the user; echoes the requesting client):

```json
{"v":1,"type":"approval.pending","clientId":"aim-assist","requestId":"req-1","requestedCapabilities":["pad.full"],"alreadyGranted":["state.read"]}
```

Host acceptance:

```json
{"v":1,"type":"hello.ok","clientId":"aim-assist","sessionId":"session-1","capabilities":["pad.analog.right"],"bridgeEnabled":true,"emulationRunning":true,"translationPaused":false,"latchedSlot":1,"selectedSlot":1,"slotCount":4,"targetProcessGateOpen":true,"limits":{"leaseTtlMs":1000,"maxLineBytes":8192,"maxStateMessagesPerSecond":250}}
```

State frame (silent on success — no `state.result`), and a `state.get` reply:

```json
{"v":1,"type":"state.set","seq":4,"controls":{"Pad.RightStickX":0.5,"Pad.RightStickY":-0.25}}
{"v":1,"type":"state.get","id":11}
{"v":1,"type":"state.result","id":11,"applied":true,"grantedCapabilities":["state.read"],"bridgeEnabled":true,"emulationRunning":true,"translationPaused":false,"latchedSlot":1,"selectedSlot":1,"slotCount":4,"targetProcessGateOpen":true}
```

Error:

```json
{"v":1,"type":"error","seq":5,"code":"invalid-state","message":"state rejected: Pad.FaceSouth (not granted); 1 control(s) rejected.","requestType":"state.set"}
```
