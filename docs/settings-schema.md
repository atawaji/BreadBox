# Bread settings schema

Reference for `%LocalAppData%\Bread\settings.json` (schema version 1) and the related
integrations grant store. The settings store is implemented in
`src/Bread.Core/Settings/SettingsStore.cs` and `AppSettings.cs`; runtime application lives in
`src/Bread.Application/Settings/SettingsService.cs`. For the integration feature itself see
[`README.md`](../README.md#integrations-local-bridge) and the
[protocol](integrations/protocol-v1.md) / [client guide](integrations/client-guide.md).

## File format

- Path: `%LocalAppData%\Bread\settings.json` (the Settings page shows the resolved path).
- JSON, UTF-8 without BOM, indented; property names are written in **camelCase** and read
  case-insensitively. Enum values are written as strings (`"Asynchronous"`, `"Stable"`, ...).
- Comments and trailing commas are accepted on read; unknown extra properties are ignored.
- `schemaVersion` must be `1`. Any other value is a validation error (future versions are
  rejected, never rewritten).
- A fresh profile has no file until the first successful save (or a wizard driver-install
  checkpoint); until then built-in defaults apply.

Minimal defaults document (a fresh profile without saved changes):

```json
{
  "schemaVersion": 1,
  "general": {
    "startWithWindows": false,
    "startMinimized": false,
    "minimizeToTray": true,
    "closeToTray": true,
    "theme": "System",
    "language": "en-US",
    "uiMode": "Simple"
  },
  "performance": {
    "processingMode": "Asynchronous",
    "inputQueueCapacity": 2048,
    "movementQueueCapacity": 64,
    "stuckKeyTimeoutSeconds": 10
  },
  "input": {
    "mouseMoveDeadZone": 0,
    "startCaptureOnStartup": true
  },
  "profiles": {
    "automaticSwitchingEnabled": true,
    "pollIntervalSeconds": 2
  },
  "diagnostics": {
    "refreshIntervalMs": 1000,
    "developerMode": false
  },
  "update": {
    "channel": "Stable",
    "checkOnStartup": true
  },
  "hotkeys": {
    "enabled": true,
    "bindings": {}
  },
  "setup": {
    "completed": false,
    "scenario": "keyboard-mouse",
    "targetProcess": "",
    "keyboardBlockingEnabled": false,
    "integrationsEnabled": false,
    "resumeStep": 0
  },
  "integrations": {
    "autoStart": false,
    "targetProcess": ""
  }
}
```

## Fields

Validation (`AppSettings.Validate`) runs before saving and after parsing on load. Null
sections are replaced with defaults before validation. Normalization runs after validation
and trims `setup.targetProcess` and `integrations.targetProcess`, canonicalizes `uiMode`,
clamps `setup.resumeStep`, and canonicalizes hotkey gestures/keys.

| Field | Default | Allowed values / range | Runtime consumer |
| --- | --- | --- | --- |
| `general.startWithWindows` | `false` | boolean | Shell writes/removes `Bread` under `HKCU\...\Run`. |
| `general.startMinimized` | `false` | boolean | Next launch (tray start). |
| `general.minimizeToTray` | `true` | boolean | Shell window behavior. |
| `general.closeToTray` | `true` | boolean | Shell window close behavior. |
| `general.theme` | `"System"` | `System`, `Light`, `Dark` | Shell theme. Selecting a value in Settings previews it immediately; saving persists and re-applies it. |
| `general.language` | `"en-US"` | `en-US` only in this build | UI language. |
| `general.uiMode` | `"Simple"` | `Simple`, `Expert` | Shell navigation density (live). |
| `performance.processingMode` | `"Asynchronous"` | `Synchronous`, `Asynchronous`, `Performance`, `LowLatency`, `Conservative` | Next host composition (restart). |
| `performance.inputQueueCapacity` | `2048` | 16-65536 | Next host composition (restart). |
| `performance.movementQueueCapacity` | `64` | 4-4096 | Next host composition (restart). |
| `performance.stuckKeyTimeoutSeconds` | `10` | 1-120 | Next host composition (restart). |
| `input.mouseMoveDeadZone` | `0` | 0-12 | Live via `BreadHost.SetMouseMoveDeadZone` when the monitor supports it. |
| `input.startCaptureOnStartup` | `true` | boolean | Next launch. |
| `profiles.automaticSwitchingEnabled` | `true` | boolean | Live via `BreadHost.SetAutomaticProfileSwitching`. |
| `profiles.pollIntervalSeconds` | `2` | 1-60 | Live via `BreadHost.SetGameProfilePollIntervalSeconds`. |
| `diagnostics.refreshIntervalMs` | `1000` | 250-5000 | Live Desktop activity/diagnostics timer. |
| `diagnostics.developerMode` | `false` | boolean | Reveals/hides Diagnostics Lab navigation. |
| `update.channel` | `"Stable"` | `Stable`, `Preview` | Install & Update page, startup check and `Bread.Launcher check-update`. |
| `update.checkOnStartup` | `true` | boolean | Startup release-feed check. |
| `hotkeys.enabled` | `true` | boolean | Global hotkey registration. |
| `hotkeys.bindings` | `{}` | map of known `HotkeyAction` name to gesture text | Per-action `RegisterHotKey`; unknown actions, invalid gestures and duplicate chords fail validation; gesture text persists in canonical form (for example `Ctrl+Alt+F9`). |
| `setup.completed` | `false` | boolean | First-run wizard open/gate. |
| `setup.scenario` | `"keyboard-mouse"` | `keyboard-mouse`, `gamepad-passthrough`, `custom` | Applied to the host (`gamepad-passthrough` enables physical gamepad passthrough). |
| `setup.targetProcess` | `""` | string, ≤ 260 characters (trimmed) | Wizard answer only; used to seed `integrations.targetProcess` on migration. |
| `setup.keyboardBlockingEnabled` | `false` | boolean | Wizard answer only; keyboard blocking has no active effect yet. |
| `setup.integrationsEnabled` | `false` | boolean | Wizard answer only; used to seed `integrations.autoStart` on migration. |
| `setup.resumeStep` | `0` | 0-6 | Wizard resume step after a driver-install checkpoint (clamped on normalize). |
| `integrations.autoStart` | `false` | boolean | Next emulation start: enables the bridge when emulation starts and `integrations.targetProcess` is non-empty. |
| `integrations.targetProcess` | `""` | string, ≤ 260 characters (trimmed) | Live target-process gate filter via `BreadHost.SetIntegrationsTargetProcess`; empty keeps the gate open to every process. |

Validation messages for the integrations section:

- `Integrations target process must be 260 characters or fewer.` — longer than
  `IntegrationsPreferences.MaxTargetProcessLength` (260).

`setup.targetProcess` has its own `Setup target process must be 260 characters or fewer.`
check while the wizard edits it. Other Bread data stores (presets, mapping profiles,
trajectories, macros, game profiles, masking rules and the integrations grant store) are
separate files, not part of `settings.json`; see the README file table.

## Who writes which section

| Section | Edited by | Notes |
| --- | --- | --- |
| `general` | Settings page, View mode switch | The Simple/Expert switch persists `general.uiMode`. |
| `performance`, `input`, `profiles`, `diagnostics`, `update`, `hotkeys` | Settings page | Saving validates the whole document first. |
| `setup` | First-run setup wizard (and driver-install resume checkpoint) only | Settings page saves preserve it; the Integrations page and Settings page carry a cloned copy through unchanged. |
| `integrations` | Integrations page (`Save target process`, auto-start toggle) | Settings page saves preserve it. `autoStart` persists immediately; `targetProcess` persists when **Save target process** succeeds. Neither requires a restart. |

The integrations bridge enabled/latched state and approved grants are **not** in
`settings.json`: the bridge always starts off and is enabled manually (or by auto-start),
and grants live in the separate grant store below.

## Validation, save and recovery contract

- **Save order:** validate → if errors, refuse and write nothing → clone and normalize → write
  `settings.json.tmp` (UTF-8, no BOM, flushed to disk) → copy the existing main file to
  `settings.json.bak` (overwrite) → move the temp file over `settings.json`.
- **Load order:** if the file is missing, return built-in defaults without creating a file or
  touching disk. Otherwise read and deserialize, apply the legacy upgrade rules below,
  validate, normalize, and return.
- **Invalid or unreadable main file:** IO, access, JSON or validation errors recover from
  `settings.json.bak` when that file is valid (`LastLoadRecoveredFromBackup = true`, the
  recovery reason is in `LastLoadError`). If the backup is also invalid or absent, built-in
  defaults are returned and `LastLoadError` explains why. Loading never overwrites the main
  file, so an invalid file is not clobbered by a fallback load.
- **Save failures:** `SettingsService.Save` returns `Success = false` with the errors; invalid
  candidates change nothing on disk or in memory. A failed settings save in the shell also
  restores the previous **Start with Windows** registry state.

## Legacy upgrade rules

These run on every load, keyed on the raw JSON before validation:

- **No `general.uiMode` property** → `general.uiMode = "Expert"`. Only a fresh profile (no
  file) starts in `Simple`; saved profiles written before the Simple/Expert split keep the
  full navigation.
- **No `setup` object** → `setup.completed = true`. Profiles written before the wizard
  existed do not open it; only a fresh profile starts incomplete.
- **No `integrations` object** → seed from the wizard answers:
  `integrations.autoStart = setup.integrationsEnabled` and
  `integrations.targetProcess = setup.targetProcess`. A document that already contains an
  `integrations` object (including one written by a current save on a fresh profile) keeps
  its own values.
- Section and property presence checks match names case-insensitively and require the section
  value to be a JSON object.

There is no earlier settings schema version to migrate; schema version 1 is the first.

## Runtime application

`SettingsService` exposes the validated `Current` snapshot and raises `Changed` after a
successful save.

- **Next composition:** `SettingsService.CreateHostOptions(baseOptions, settings)` copies
  every path/option from the base options and overrides the splitter options from
  `performance`, the game-profile poll interval, and
  `IntegrationsAutoStart` / `IntegrationsTargetProcess`.
- **Live on save:** `SettingsService.ApplyToHost(host, settings)` applies the mouse dead zone
  (reporting a warning when the monitor cannot change it live), automatic profile switching,
  profile poll interval, `host.SetIntegrationsTargetProcess(settings.Integrations.TargetProcess)`
  and `host.SetIntegrationsAutoStart(settings.Integrations.AutoStart)`.
- **Restart:** `SettingsService.RequiresRestart` is true only when a `performance` field
  changed (processing mode, input/movement queue capacity or stuck-key timeout). Nothing else
  requires a restart.
- **Auto-start timing:** `SetIntegrationsAutoStart` takes effect on the next emulation start;
  it does not start or stop an already running emulation, and it only auto-enables the bridge
  when `integrations.targetProcess` is non-whitespace.

## Integrations grant store

Approved integration clients are persisted separately so a settings reset does not silently
re-grant access, and revoking a grant does not touch user preferences.

- **Path:** `%LocalAppData%\Bread\integrations\integration-grants.json` by default
  (`BreadHostOptions.IntegrationGrantsFilePath`).
- **Format:** JSON schema version `1`, camelCase, indented, comments/trailing commas
  accepted on read. Top-level `schemaVersion` and `grants`; each entry has `clientId`,
  `clientName`, `capabilities`, `approvedAtUtc`, `lastSeenUtc` and, for identity-bound grants,
  the optional `executablePath`, `executableSha256` and `executableSizeBytes` (null fields are
  omitted on write). Capabilities are canonicalized to the known v1 set; timestamps are UTC.
  The schema version stays `1`; the identity fields are additive.
- **Executable identity:** `executablePath` is the normalized full image path (≤ 1024
  characters, no control characters), `executableSha256` is 64 hex characters stored lowercase,
  and `executableSizeBytes` is the image size (1 byte to 512 MB). A grant is written with all
  three fields or with none of them.
- **One grant per `clientId`:** the store is keyed by `clientId`, not by executable. Approving
  a client replaces the entry for that `clientId` (including a grant previously bound to another
  executable) and rebinds it to the newly approved executable; revoking removes the entry by
  `clientId`.
- **Validation on load:** a missing file means zero grants and no error. A wrong
  `schemaVersion` or a duplicate `clientId` makes the document invalid. Entries with an
  invalid `clientId` or an empty capability set after canonicalization are skipped; an
  invalid `clientName` falls back to the `clientId`. Entries are ordered by ordinal
  `clientId`. An entry that omits all three identity fields is a legacy grant: it still loads
  and is listed, but never auto-approves. An entry with partial or invalid identity fields
  loads the same way — as a grant without identity, never as a load failure — and never
  auto-approves. Re-approving the client rebinds the grant to its current executable identity.
- **Atomic save and recovery:** writes go to a unique temp file (`integration-grants.json.tmp-<guid>`),
  flushed to disk, then the valid existing main file is copied to
  `integration-grants.json.bak` and the temp file moves over the main path. An invalid main
  file is never copied over a valid backup. On an unreadable/invalid main file the store
  recovers from a valid `.bak` (`LastLoadRecoveredFromBackup`/`LastLoadError`), otherwise it
  loads with no grants and records `LastLoadError`. Load runs once; a missing directory is
  created only on save.
- **Last seen:** `lastSeenUtc` is updated **in memory only** (`TouchLastSeen` never writes the
  file). The bridge touches it while handling valid `state.set` frames for that client (including
  coalesced/rate-limited frames; frames rejected before that point — missing or bad `seq`,
  missing write capability, invalid controls — do not update it) and persists pending updates
  with `TrySave` at most once per `LastSeenPersistInterval` (default 30 s). Pending updates are
  flushed when the bridge is disabled or stops (`FlushLastSeen`). A failed write stays dirty for
  a later retry and records the error.
- **Operations and save failures:** **Approve** upserts the client's grant (capabilities,
  timestamps and executable identity) for that `clientId` and saves. If the save fails the
  in-memory change is rolled back (the previous entry is restored, or a new entry is removed),
  `LastSaveError` is set and the bridge records the failure in its `LastError`: nothing is
  granted (fail closed) and the pending request stays pending for retry. **Revoke** removes the
  grant by `clientId` and saves; when the save fails the in-memory removal is **kept**
  (`LastSaveError` and the bridge's `LastError` are set) and the session is still revoked, so
  the on-disk grant can reappear after a host restart until a later save succeeds. **`TrySave`**
  (used for the throttled `lastSeenUtc` flush) writes the current in-memory entries unchanged;
  a failure leaves the updates pending for a later retry and records the error.
- **Deny cooldown:** the post-denial cooldown is held in memory by the bridge, not in the grants
  file. It is keyed by `clientId` only (`IntegrationBridgeOptions.DenyCooldown`, default 30 s,
  zero disables) and is cleared on approve, revoke, auto-approve and bridge disable/stop. A
  same-user process that claims a cooled-down `clientId` receives the same immediate `denied`
  result and can trigger or extend the real client's cooldown; the impact is low (same user,
  time-boxed).
