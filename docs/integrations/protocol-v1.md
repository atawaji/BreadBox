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
| `hello` | `v`, `type`, `clientId`, `clientName`, `clientVersion`?, `protocolVersion`, `capabilities` | First message. `clientId` matches `^[a-z0-9][a-z0-9._-]{1,47}$` (2–48 chars, else `invalid-client-id`). `clientName` 1–80 chars, not blank, no control characters, no Unicode format characters (general category `Format`, such as bidi overrides/isolates, zero-width characters, joiners and U+FEFF) and no line/paragraph separators (U+2028/U+2029); printable text, accented letters, CJK and emoji are accepted. `clientVersion` optional, 1–32 chars. `protocolVersion` must equal 1 (`IntegrationProtocol.IsValidProtocolVersion`; anything else → `protocol-version`). `capabilities` lists the capabilities the client requests and must contain **at least one** entry; every name must be known and no name may repeat. Empty array, unknown capability, or duplicate → `invalid-capability` and the host closes the connection. |
| `state.set` | `v`, `type`, `seq`, `controls` | Requires a granted write capability and a successful handshake. `seq` is a per-client monotonic counter starting at **1**. Missing `seq` → `invalid-message`; `seq` < 1 → `invalid-state` (seq echoed). The host coalesces state so only the newest frame is applied. Only an **accepted** frame refreshes the state lease (`leaseTtlMs`, 1000 ms, per connection); a rejected frame does not renew it. The host sweeps leases every 100 ms and an expired lease releases the client's contribution to neutral, so a stuck contribution lasts at most about **1.1 s** after the last accepted frame (1000 ms TTL + 100 ms sweep). `controls` is a map of control id → number (at most 24 entries). Accepted frames are silent; errors come back as `error`. |
| `state.release` | `v`, `type` | Releases every control this client contributes, clears its lease and discards any coalesced frame. Silent on success; stale staged frames from before the release are dropped. |
| `state.get` | `v`, `type`, `id` | Requires `state.read`. Reply is `state.result` with `id` and the bridge snapshot fields. |
| `capabilities.request` | `v`, `type`, `capabilities` | Requests additional capabilities after `hello.ok`. Host answers `approval.pending` then `approval.result`, or `error` (`invalid-capability`, `bridge-disabled`, `too-many-connections`, …). |
| `ping` | `v`, `type`, `id` | Host replies `pong` with the same `id`. Liveness only: a `ping` does **not** refresh the state lease. Keep sending accepted `state.set` frames at **≥ 1 Hz** while controlling and promptly after a reconnect. |

### Host → client

| type | fields | rules |
|---|---|---|
| `hello.ok` | `v`, `type`, `clientId`, `sessionId`, `capabilities`, `seq`?, `bridgeEnabled`, `emulationRunning`, `translationPaused`, `latchedSlot`, `selectedSlot`, `slotCount`, `targetProcessGateOpen`, `limits` | Handshake accepted. `capabilities` is the **full granted capability set** — the same field name as in `hello`, where it lists what the client *requested*; in `hello.ok` it is what the client now *holds*. `limits` is `{ "leaseTtlMs", "maxLineBytes", "maxStateMessagesPerSecond" }`. `latchedSlot` is `null` (and omitted on the wire) when no slot is latched (see the omission note under this table). |
| `approval.pending` | `v`, `type`, `clientId`, `requestId`, `requestedCapabilities`, `alreadyGranted` | A capability request from `clientId` is waiting for the user. The host holds at most 16 pending requests. |
| `approval.result` | `v`, `type`, `requestId`, `approved`, `grantedCapabilities`?, `reason`? | `approved=true` carries the complete effective granted set in `grantedCapabilities`. `approved=false` carries `reason` (see approval reasons). A revoked or superseded session **always** receives `approval.result` with `approved=false` before the connection closes, including sessions that were auto-approved from a stored grant and never had a pending request; such a message carries a host-generated `requestId` because no client request id exists. |
| `state.result` | `v`, `type`, `id`, `applied`, `seq`?, `grantedCapabilities`?, bridge snapshot fields? | Reply to `state.get` only (`id`, `applied`, plus `grantedCapabilities`, `bridgeEnabled`, `emulationRunning`, `translationPaused`, `latchedSlot`, `selectedSlot`, `slotCount`, `targetProcessGateOpen`). `state.set` and `state.release` are silent on success — they do not send `state.result`; failures are reported with `error`. `latchedSlot` is `null` (and omitted on the wire) when no slot is latched (see the omission note under this table). |
| `pong` | `v`, `type`, `id` | Reply to `ping`. |
| `bridge.status` | `v`, `type`, `seq`?, `bridgeEnabled`, `emulationRunning`, `translationPaused`, `latchedSlot`, `selectedSlot`, `slotCount`, `targetProcessGateOpen` | Unsolicited bridge state update. `latchedSlot` is `null` (and omitted on the wire) when no slot is latched (see the omission note under this table). |
| `error` | `v`, `type`, `code`, `message`, `seq`?, `requestType`? | `message` is capped at 200 characters. `requestType` echoes the `type` of the offending message when known. |

**Omitted fields (`latchedSlot` and the other bridge fields).** When no slot is latched the host
writes `latchedSlot` as `null`, which is omitted on the wire because null fields are not written.
Omission therefore does not mean "no slot": the reference client (`Bread.Integrations.Client`)
treats an omitted bridge field as unchanged and reuses the last known `BridgeStatus` value,
falling back to the type default (`false`, `null`, `0`) only when nothing was known yet. In
particular an omitted `latchedSlot` does not clear a previously reported non-null value; a host
unlatch that omits the field is not visible as a change in the reference client's `LatchedSlot`
until another non-null slot is reported.

### Handshake flow

1. Client connects and sends `hello` within `helloTimeoutMs` (5000 ms).
2. Host resolves the **executable identity** of the connecting process before it validates
   or consults any stored grant: the normalized full image path, the lowercase hex SHA-256
   digest of the image file and the image size in bytes. When the identity cannot be
   resolved — for example an elevated or protected client whose process handle or image cannot be
   opened, read or hashed from Bread's integrity level — the host fails closed: it replies
   `error` with `code = "identity-unavailable"`, `requestType = "hello"` and closes the
   connection. No stored grant is consulted for an unidentified process. See
   [Executable identity and trust boundaries](#executable-identity-and-trust-boundaries).
3. Host validates `clientId`, `clientName`, `clientVersion`, `protocolVersion`, and every
   requested capability, then replies `hello.ok` (no approval needed) **or**
   `approval.pending` (user approval needed) **or** `error`.
4. On `approval.pending` the client waits for `approval.result` for the same `requestId`.
   The host times the request out after `approvalTimeoutMs` (120000 ms) with
   `reason = "timeout"`. `approval.result` with `approved=false` carries one of the approval
   reasons below.
5. Any message other than `hello` before a successful handshake → `hello-required`.
6. Any `state.set` after the handshake is rate-limited per client
   (`maxStateMessagesPerSecond` = 250, burst 250). Frames over the limit are **coalesced**:
   only the newest pending frame is kept and flushed by the lease sweep once tokens return;
   the client gets no per-frame reply. After more than **4 × `stateBurst`** consecutive
   rate-limited frames the host sends one `error` with `code = "rate-limited"`.
   Control validation failures → `invalid-state`; missing grant → `capability-required`.
7. `state.set` frames are applied whole or rejected whole; a rejected frame never applies a
   partial set of controls. A frame the host rejects (for example `slot-unavailable` or
   `analog-right-busy`) does **not** advance `seq` or renew the lease; the client may retry
   the same `seq` after the cause clears.
8. `state.set` and `state.release` succeed silently; only `state.get` produces
   `state.result`. Errors are always reported with `error`.

**Lease and keepalive.** The state lease belongs to one connection and is refreshed only by an
accepted `state.set` frame from that connection; a rejected frame does not renew it.
`state.release`, a disconnect and a new connection all clear it — the lease is not carried across
connections and nothing is restored automatically after a new `hello`. The host sweeps leases
every 100 ms (`LeaseSweepInterval`): an expired lease (1000 ms after the last accepted frame)
releases the client's contributed controls to neutral on the next sweep, so a stuck contribution
is removed at most about **1.1 s** after the last accepted frame (1000 ms TTL + 100 ms sweep). A
`ping` is a liveness check only: the host answers `pong` and does **not** renew the lease. Clients
must keep sending accepted `state.set` frames at **≥ 1 Hz** while they need control (the reference
sample defaults to 60 Hz) and resume promptly after a reconnect.

### Identity binding and stored grants

- Every connection carries the resolved executable identity (step 2 above) for its whole
  lifetime; `capabilities.request` approval requests are bound to the identity recorded at
  `hello`. The session's identity is fixed for the connection and cannot be changed by later
  messages.
- A stored grant auto-approves `hello` **only** when it is bound to the same executable:
  equal full image path (case-insensitive), equal SHA-256 digest and equal image size. A
  different executable that presents the same `clientId` is treated as a new client and
  requires user approval.
- Grants are stored **one per `clientId`**, not per executable: the grant store is keyed by
  `clientId`, and a grants document with a duplicate `clientId` is invalid. Because a grant is
  bound to one executable identity, two executables that present the same `clientId` cannot both
  hold a grant — approving the second replaces the grant for that `clientId`, rebinds it to the
  second executable and supersedes the first session (see below). Because the executable SHA-256
  is part of the identity, every rebuild of an executable changes its hash and triggers a fresh
  approval prompt; keep a stable `clientId` per tool and expect the prompt after each build while
  prototyping.
- Legacy grants written before identity binding existed (no identity fields) still load and
  are listed for the user, but they **never** auto-approve. The client is prompted again and
  approving it rebinds the grant to the current executable identity.
- Approval overwrites the stored grant for the `clientId` with the effective capability set
  and the newly approved executable identity; if the grant cannot be written the approval
  fails closed and nothing is granted or changed (the pending request stays pending for retry).
- The grants file stays schema version **1**; the identity is stored as additive optional
  fields on each grant (`executablePath`, `executableSha256` and
  `executableSizeBytes`). Entries that omit all three fields are legacy grants. An entry
  with partial or invalid identity fields is kept as a grant without identity (it never
  auto-approves). Writing is skipped for null fields.
- A `hello` that needs approval from the same client id as an already approved session does
  not disturb that approved session while the newcomer waits. Approving the newcomer
  supersedes every other session of that client id (the old session gets
  `approval.result` with `approved=false`, `reason="superseded"`, its contributed controls
  are released, then it is closed) before the newcomer's `hello.ok` is sent. A client that
  reconnects with a matching stored grant supersedes older sessions of its client id
  immediately.
- `LastSeenUtc` updates on stored grants are persisted at most once per
  `lastSeenPersistInterval` (default 30 s); pending updates are flushed when the bridge is
  disabled or stops.
- Revoking a grant removes it from memory and from the grants file, releases the client's
  contributed state, sends `approval.result` (`approved=false`, `reason="revoked"`) and
  closes the connection. The file write is best effort: if the grants file cannot be
  written, the in-memory grant is still removed and the session is still revoked and closed
  (the failure is recorded in the bridge's last error), but the old on-disk grant can
  reappear after a host restart until a later save succeeds.

### Executable identity and trust boundaries

- The host identifies a pipe peer by the client process ID reported by Windows for the
  connected pipe (`GetNamedPipeClientProcessId`), that process's image path
  (`QueryFullProcessImageNameW`), and the SHA-256 digest and byte size of the image file at
  that path. The identity therefore names the executable **file on disk**, not the code
  loaded in memory. The process handle opened for the peer is held for the lifetime of the
  connection, so the process ID cannot be recycled to another process while that connection
  is open.
- The pipe is created with `PipeOptions.CurrentUserOnly`, and grants live in the current
  user's profile. The identity check defends against other programs that run as the same
  user; it does not protect against the user themself, an administrator, malware already
  running as that user, or another machine.
- Resolution chain: `GetNamedPipeClientProcessId` → `OpenProcess(ProcessQueryLimitedInformation)`
  → `QueryFullProcessImageNameW` → open the image for read with `FileShare.ReadWrite |
  FileShare.Delete` and read/hash it. The image must be 1 byte to
  `IntegrationClientIdentity.MaxExecutableSizeBytes` (512 MB), and its length must not change
  while it is being hashed. Any failure in that chain yields no identity: the host fails closed
  with `error` `identity-unavailable` (`requestType = "hello"`), closes the connection and
  consults no stored grant.
- Resolving an identity reads and hashes the peer's executable image up to
  `IntegrationClientIdentity.MaxExecutableSizeBytes` (512 MB) on **every accepted
  connection**, before its `hello` is processed (accepted connection attempts that hash a
  large image pay that I/O and latency cost before any handshake reply). An image that is
  larger than 512 MB, unreadable, or changes length while it is being hashed fails closed
  with `identity-unavailable`.
- Fail-closed also covers an elevated or higher-integrity client (or a protected process): if
  Bread's integrity level cannot open the process handle or open, read or hash the image, the
  connection is refused with `identity-unavailable` even when the client presents a valid
  `clientId` or a matching stored grant. Run clients at the same integrity level as Bread — avoid
  testing from an administrator shell unless Bread is elevated the same way. This fail-closed
  behaviour is the intended default.
- The approval prompt, the connected-clients card and the grants list show the executable
  **path and SHA-256** only (no size; a legacy grant or a connection without a recorded identity
  shows an explanatory line instead). The image size is part of the bound identity and is
  compared on auto-approve, but it is not displayed in the UI. The image is hashed again on each
  new connection, and a stored grant auto-approves only when path, digest and size all match.
  Remaining time-of-check/time-of-use windows are inherent to identifying a file under a
  same-user attacker: a user-level writer that can replace the image at an approved path
  (or race the read, which is opened with read/write/delete sharing) between the hash and a
  later read or launch is outside what this check can detect. Because the hash is of the
  file rather than the loaded image, the guarantee is "same executable file on disk", not
  "same code in memory".

### Deny cooldown

- When the user denies a request, the host remembers the denial for `denyCooldown` (default
  30 s; zero disables the cooldown).
- During the cooldown, a `hello` that would need approval for that client id is answered
  immediately with `approval.result` (`approved=false`, `reason="denied"`, host-generated
  `requestId`) and the connection is closed; no pending request is created and the user is
  not prompted again.
- During the cooldown, a post-handshake `capabilities.request` for that client id is
  answered immediately with `approval.result` (`approved=false`, `reason="denied"`,
  host-generated `requestId`); the approved session stays open with its existing grants
  and no pending request is created.
- The cooldown is cleared when the client is approved, when its grant is revoked, when it
  is auto-approved from a matching stored grant, and when the bridge is disabled or stops.
- The cooldown is keyed by `clientId` only — not by executable — and lives in memory in the
  bridge (it is not stored in the grants file). Any process running as the same user that claims
  a cooled-down `clientId` receives the same immediate `denied` result, and a denial provoked by
  one executable (a new prompt the user declines) applies to every client using that `clientId`,
  so such a process can trigger or extend the real client's cooldown. The impact is low:
  same-user only and time-boxed by the 30 s default (`denyCooldown`; zero disables).

## Capabilities

| capability | grants |
|---|---|
| `pad.analog.right` | Write `Pad.RightStickX` and `Pad.RightStickY` only. |
| `pad.full` | Write every known `Pad.*` control (all 21, including `Pad.SystemGuide`). Superset of `pad.analog.right`. |
| `state.read` | `state.get` (bridge state snapshot). Grants no write controls. |

Unknown capability strings are rejected at `hello` / `capabilities.request` with
`invalid-capability` and grant nothing.

`pad.full` and `pad.analog.right` may both be stored on one grant (for example when a client that
already holds `pad.analog.right` requests `pad.full`). Runtime exclusivity (`analog-right-busy`)
arbitrates only between clients: a single client holding both always takes the `pad.full` path.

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
| `identity-unavailable` | Host could not resolve the connecting process's executable identity (for example the process cannot be opened, or its image cannot be read or hashed, from Bread's integrity level — an elevated or protected client); the connection is refused (fail closed) and no stored grant is consulted. |
| `capability-required` | Client lacks the capability the operation needs. |
| `bridge-disabled` | Host integrations bridge is disabled. |
| `rate-limited` | Client exceeded the state message rate limit. |
| `slot-unavailable` | No virtual controller slot is available. |
| `analog-right-busy` | Another client currently owns the right stick contribution. |
| `approval-timeout` | Defined protocol error code constant, but the host does not emit an `error` with this code. An approval timeout is reported as `approval.result` with `approved=false` and `reason="timeout"`; do not expect an `error` with this code from the host. |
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

Lease note: `leaseTtlMs` is 1000 ms and the host sweeps leases every 100 ms
(`LeaseSweepInterval`), so a stuck contribution is released to neutral at most about **1.1 s**
after the last accepted `state.set` (1000 ms TTL + 100 ms sweep). Only accepted `state.set`
frames renew the lease; a keepalive `ping` does not renew it.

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
