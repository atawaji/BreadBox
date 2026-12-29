# Bread - Virtual controllers for Windows 11

**Pre-release**

Bread turns physical keyboards, mice and XInput gamepads into virtual Xbox 360 controllers on Windows 11. It combines a low-latency Raw Input capture and translation pipeline, virtual controllers backed by HIDMaestro, a native WPF-UI desktop client, an interactive 3D Visual Mapper for inspecting live input and creating keyboard, mouse and gamepad mappings against a chosen controller slot and mapping profile, multi-device per-slot assignments with reusable groups and configurations, and a live Controller Testing Studio with simulation-only replay and report export. An in-app About page carries the build version, links, model credits and offline third-party notices.

Bread is a clean-room .NET 10 rewrite inspired by the original Keyboard Splitter and is currently in pre-release. The UI-agnostic Core and Infrastructure layers can be reused independently of the WPF client.

## Highlights

- **Keyboard and mouse to virtual controller:** map up to four slots of physical keyboards and mice to HIDMaestro virtual Xbox 360 controllers.
- **Physical XInput input:** poll a real XInput gamepad for live visual feedback and gamepad-to-keyboard mappings through `xinput1_4.dll`.
- **Multiple devices per slot:** assign multiple keyboards and mice to each virtual controller (slots 1-4), enable or disable each assignment independently of presets, mark devices shared across slots or keep them exclusive, layer device-specific mapping profiles over the slot preset, and save reusable device groups and assignment configurations. Overlapping contributors targeting one virtual control merge deterministically.
- **Controller Testing Studio:** inspect any slot on a live 3D Xbox or DualSense controller with button, D-pad, trigger and stick highlighting; read identity, connection status, update rate, raw/normalized axes, virtual output, active physical inputs, physical-vs-virtual comparison and per-control attribution; record bounded in-memory input events, replay only as a simulation and export JSON or Markdown test reports.
- **Interactive 3D Visual Mapper:** native WPF `Viewport3D` models of a compact keyboard (no numpad), a mouse (left/right/middle/side buttons, vertical wheel and movement) and a controller (Xbox/DualSense), with orbit/pan/zoom, hover, selection, mapped-control highlights, live hardware highlighting (including proportional trigger and stick travel), undo/redo, conflict preview, clipboard copy/paste and a searchable binding list that also serves as the non-3D editor.
- **Unified mouse mapping:** mouse buttons, wheel and movement map to controller buttons, D-pad, triggers or either stick through the same validated mapping profile, persistence and `MappingExecutor` as keyboard input; mouse movement drives `MouseToStickProcessor` and the analog pipeline.
- **Explicit editing targets:** the presets editor and Visual Mapper always show the selected controller slot and the active preset/mapping profile, let you switch either target, prompt before discarding unsaved edits and keep edits scoped to the selected target. Runtime input drives the selected slot, not only slot 1.
- **Bidirectional runtime mappings:** while emulation is running, keyboard/mouse-to-gamepad mappings drive the selected virtual controller and gamepad-to-keyboard mappings synthesize keys through `SendInput`.
- **Preset system:** legacy-compatible UTF-16 XML presets with buttons, triggers, axes, D-pad and custom functions, plus SOCD cleaning, chords, toggles, timed macros, a stuck-key watchdog and automatic device reconnect. Presets are validated with blocking errors and advisory warnings, track unsaved changes against the saved file, support resetting to the saved copy, save atomically with a recoverable backup, and can be exchanged as versioned JSON or imported from legacy XML/JSON.
- **Circular motion and full rotation:** per-stick circular transitions (Off by default) with shortest-path/clockwise/counter-clockwise direction, duration or angular speed, easing, bounded interruption policies and an optional held/toggle enable key; separate full 360° rotation bindings with their own direction.
- **Game profiles:** automatically switch presets based on running processes, executable paths and launchers, with priority/tie-break resolution, per-slot application, validation diagnostics, atomic saves with backup recovery and missing external-preset fallback.
- **Mapping contexts:** layers inside a mapping profile activated by held modifiers, toggle chords or documented host states, with priority conflict resolution, live active-context/effective-mapping readout and base restoration on cancel, focus loss or deactivation.
- **Profile composition:** reusable mapping groups and software analogue configurations, single-parent inheritance with override/disable precedence, resolved preview with diagnostics and runtime fallback, and versioned JSON exchange with compare, atomic saves, backups and legacy mapping-document migration.
- **Trajectory editor and playback:** author per-stick analog paths on a timestamped waypoint timeline (linear and cubic Bézier segments, loop, forward/reverse/ping-pong, profile binding, press/hold/toggle activation, interrupt and cancel keys, built-in templates, scale/rotate/mirror, duration retiming) with validated persistence, backup recovery and JSON exchange.
- **Motion timeline and macro studio:** an opt-in bounded diagnostic timeline that records input, mouse movement, mapping decisions, analog positions, controller outputs and trajectory transitions with filters and redacted JSON export; plus a full input macro studio with opt-in recording, editable key/mouse/move/delay steps, bounded repetitions, profile and slot bindings, press/toggle/hold triggers, JSON library exchange and a concurrent scheduler with pause, resume and guaranteed cancellation.
- **Diagnostics and activity log:** live pipeline counters, Raw Input statistics, masking status, crash log and an in-app ring-buffer activity log.
- **Settings, global hotkeys and tray/background:** a persisted Settings page (validation before write, atomic `settings.json` with `.bak` recovery, explicit live versus next-launch/restart effects), system-wide hotkeys registered with Windows, minimize/close to the system tray while capture and hotkeys keep running, optional start minimized and per-user Windows startup registration, System/Light/Dark theme, and a single-instance guard that restores the running window on a second launch.
- **Optional masking adapter:** a rules UI and configuration persistence layer for a hidshim-compatible CLI helper (see [HID masking and hidshim](#hid-masking-and-hidshim) for the current public-tool compatibility status).

## Requirements

- **OS:** 64-bit Windows 11, build 26100 or newer (x64 or ARM64; the WPF client builds x64 by default).
- **Runtime/build:** .NET 10 SDK (includes the .NET 10 Desktop Runtime). The built WPF executable is framework-dependent.
- **Virtual controllers:** HIDMaestro virtual-controller driver, installed once from Bread with administrator rights. `HIDMaestro.Core.dll` and its notices are already bundled in the build output.
- **Physical gamepad (optional):** any XInput-compatible controller. Standard XInput does not expose the Guide button.
- **Masking helper (optional, not bundled):** a custom hidshim-compatible CLI helper is required for the Masking page; see [HID masking and hidshim](#hid-masking-and-hidshim).

## Quick start

### Build and test

```powershell
dotnet build Bread.sln -c Release
dotnet test Bread.sln -c Release --no-build
```

Run the desktop client:

```powershell
.\src\Bread.Desktop\bin\x64\Release\net10.0-windows10.0.26100.0\Bread.exe
```

Or from source:

```powershell
dotnet run --project src\Bread.Desktop\Bread.Desktop.csproj -c Release
```

### First run

1. Start `Bread.exe`. Input capture starts automatically so connected devices appear in the Controllers page.
2. If the virtual-controller driver is not installed, click **Install driver** in the warning bar and accept the UAC prompt. Bread relaunches itself with `--install-driver` to perform the installation elevated.
3. Confirm a keyboard and mouse are assigned to slot 1 (Bread auto-assigns free devices; you can also choose devices per slot).
4. Click **Start Emulation**. A virtual Xbox 360 controller appears, for example in `joy.cpl`.
5. Press keys or use the **Controller output test** buttons on the slot card to verify buttons, triggers, sticks and the D-pad.

Closing Bread or stopping emulation releases virtual controllers and all produced outputs. If starting emulation reports a permissions error, run Bread as administrator.

## Using Bread

### Controllers

The Controllers page manages up to four emulation slots:

- Assign a keyboard and mouse, choose a preset and view slot status/invalidation hints.
- Add/remove slots, auto-assign free devices and reset a slot while emulation is stopped.
- While emulating, drive deterministic test patterns (buttons, triggers, sticks, D-pad) and reset the output test.
- Each slot card shows the live circular-motion state for both sticks (for example `On (turning)` or `Off (instant)`) beside a 100×100 live stick preview that follows the currently emitted left/right stick position.
- Starting emulation without the driver shows an actionable status message instead of failing silently.

### Devices

The Devices page manages multi-device assignments independently from presets:

- **Add a device to a slot:** choose a controller slot (1-4), a connected or previously known keyboard/mouse, an optional device-specific mapping layer profile, and whether the binding is shareable, then **Add device**. The device list comes from live capture and the persisted assignment history.
- **Per-slot assignments:** each slot card lists every assigned device with its kind and sharing state. Toggle **Enabled** to gate that binding's routing without touching the slot preset; toggle **Shared** to allow or block use in other slots; pick a **Layer** profile to overlay that device's mappings on the slot preset; use **Remove** to unassign it. A device already bound to another slot can only be added when its existing binding is shared, all holders are marked shared while in use by multiple slots, and unsharing fails while another slot still uses the device.
- **Device groups:** name a set of devices, save it, then assign the whole group to a slot atomically. Exclusive devices in a group refuse a second slot and leave the assignment unchanged.
- **Reusable assignment configurations:** capture the current bindings of selected slots as a named configuration, then apply it later. Application validates sharing atomically before replacing bindings.
- **Routing and overlap resolution:** explicit assignment bindings control routing when present; otherwise the legacy slot keyboard/mouse selection still applies. Multiple devices targeting the same virtual button or D-pad direction are logically ORed, triggers take the highest value, and opposing axes choose the largest absolute magnitude with ties broken by contributor priority and then ordinal contributor name. Per-device layer profiles use their own contributor so a device layer and the slot preset can coexist.
- Assignments, groups and configurations persist to `mapping_profiles.json` (schema version 7). Slot reset removes that slot's bindings; removing a slot prunes its bindings.

### Controller Testing

The Controller Testing page inspects one virtual controller slot at a time:

- **Identity and status:** select slot 1-4; the header shows the controller name, identity, controller layout, connection status, update rate (sliding 1-second window) and a `LIVE` or `SIMULATED REPLAY` badge.
- **3D controller:** the Xbox or DualSense model follows the published frame layout and highlights buttons, D-pad directions, analog trigger travel and stick deflection vectors from the virtual output. Click a control to inspect its semantic ID, current virtual value and physical attribution; selection follows the same control across layout changes.
- **Readouts:** connection status and virtual mask summary, virtual output rows (buttons, D-pad, triggers, sticks), raw and normalized stick/trigger axes, active physical inputs with device and input ID, a physical-input-vs-virtual-output comparison table, and per-virtual-control attribution rows showing source, source ID and device key.
- **Recording and replay:** **Start recording** captures published frames for the selected slot into memory (bounded to 20,000 events and 120 seconds, with truncation reported); **Stop recording** keeps the last recording, **Cancel recording** discards the in-progress one and **Clear recording** drops the saved one. Replay plays the recording back only in this page as simulated frames — it switches to the recording slot, never writes to a virtual controller or game, and stops when replay ends or the slot changes. With no live frames flowing (for example emulation stopped and no physical input), a recording can complete with zero events and replay remains gated.
- **Report export:** the export section provides path fields and **Browse** save dialogs for JSON and Markdown reports, with **Export JSON** and **Export Markdown** actions. Reports include every live slot snapshot (falling back to the displayed frame), identity, layout, connection state, update rate, virtual/physical state, comparison, attribution and up to the first 1,000 events of the last recording with an explicit simulation-only note; missing parent folders are created.

### Presets

The Presets page edits the legacy-compatible preset list and bindings:

- The built-in `default` preset is always present, is never written to disk and is restored on load.
- Standard bindings cover buttons, triggers, axes, D-pad and custom functions.
- Advanced entries include SOCD mode (`None`, `Neutral`, `LastInputWins`, `FirstInputWins`), chords, toggles and timed macro steps.
- Each custom preset includes the shared **Circular motion** editor for the left and right sticks, plus separate **Full 360° rotation** key bindings. Circular and full-rotation settings are stored per preset in the same legacy UTF-16 XML preset file; older presets load with circular motion Off.
- Create, rename, duplicate, delete, save and reload presets with validation and status feedback. Changes immediately refresh slot and game-profile pickers.
- **Validation and change tracking:** every selected preset is checked live. Errors (invalid keys, non-positive macro hold, negative macro delay, conflicting chord key sets) block saving and are listed with the failing preset; warnings (unused `None` mappings, single-key chords, long macros) are advisory and do not block saving. The editor summarises unsaved changes against the saved file, lists them, and **Reset to saved** reverts a custom preset to its saved copy.
- **JSON exchange:** **Export selected JSON** writes the selected preset as a versioned `bread-preset` document; **Import JSON / XML** accepts that format, legacy single-preset JSON and legacy UTF-16 XML, rejects malformed or future-format files, skips invalid presets with an explicit count, renames duplicates/protected names to unique custom names and selects the first imported preset.
- **Editing targets:** the Presets page shows the selected controller slot, preset and mapping profile, and lets you pick the controller slot and the mapping profile assigned to it. Switching slots while the preset editor has unsaved changes asks before discarding.
- **Copying bindings between presets and profiles:** **Copy preset bindings** / **Paste preset bindings** copy a preset's binding collections in-session; pasting over the built-in `default` preset creates a unique custom copy. **Copy preset to profile** replaces the selected profile's keyboard-to-gamepad mappings (preserving mouse mappings and chord/circular settings) and persists it. **Copy profile to preset** writes the profile's keyboard mappings into a custom preset in place (mouse mappings are skipped, chords and circular settings kept, built-in presets refused, unsaved custom preset changes confirmed first).

### Circular motion and full 360° rotation

Circular motion is controlled independently for each stick. Both the **Presets** tab and the **Visual Mapper** tab embed the same shared editor bound to the same saved preset object, so editing either view changes the same setting and applies live while emulation is running.

- **Off (default):** stick output is instant, matching legacy behavior. Off bypasses normalization and otherwise follows the calibration boundary mode.
- **On:** defaults need no extra setup — shortest path, 120 ms for a half turn (other angles scale proportionally), linear easing. Center→direction and direction→center are straight radial moves over 60 ms; direction→direction transitions follow the selected arc from the currently emitted position. Exactly opposite directions under shortest path travel clockwise. Releasing all direction keys returns to center from the current position, and opposing keys follow the preset's SOCD mode.
- **Advanced settings (hidden until opened):** direction (`ShortestPath`, `Clockwise`, `CounterClockwise`), timing by half-turn duration or angular speed (degrees/s), easing (`Linear`, `EaseIn`, `EaseOut`, `EaseInOut`, `Custom` with acceleration/deceleration 0–1), interruption policy (`Replace` default, `Queue` with bounded capacity 1–64, `Cancel`), and an optional enable key with `Held` or `Toggle` mode. A bound enable key gates circular motion while closed; releasing it or resetting cancels/re-centres or releases the gate as appropriate.
- **Full 360° rotation:** a separate bindable action with its own stick, key and clockwise/counter-clockwise direction. Turning circular motion On never implies a full rotation. Rotations are bindable in the preset editor, and Visual Mapper also exposes semantic full-rotation targets (`Pad.LeftStickRotateClockwise`, `Pad.LeftStickRotateCounterClockwise`, `Pad.RightStickRotateClockwise`, `Pad.RightStickRotateCounterClockwise`). A full rotation completes one turn and then settles on the held direction or center; a new direction cancels it. If the emitted stick position is centered when a rotation starts, it begins at radius 1.0 on the right (0°); otherwise it starts from the current requested direction angle.
- **Lifecycle and determinism:** circular synthesis uses a monotonic clock with deterministic output for identical inputs/timestamps, respects calibration deadzones, saturation, radial/square boundary limits and normalization, and never queues unbounded work. Stopping emulation, disconnecting an input device, changing the game profile or preset, or shutting down immediately cancels motion, clears physical-key gate state and centers output. Resetting also clears the in-memory diagnostics buffer.
- **Opt-in diagnostics:** requested and emitted stick positions are recorded only after enabling **Circular motion diagnostics** on the Diagnostics page. The buffer is bounded (4096 samples, oldest trimmed), session-only, and cleared whenever the option is toggled or **Clear** is pressed.

### Game Profiles

Create profiles that associate process names, executable paths and launcher processes with a preset or external preset file, enable/disable them, apply/deactivate manually, and save or reload. Bread polls running processes (2 seconds by default) and resolves a winning profile for each controller slot through the pure `ProfileResolver`:

- **Matching:** `Processes` matches process names (case-insensitive, optional `.exe`), `Executables` matches full paths or bare file names against a process's executable path when Windows exposes it (a configured full path never falls back to a name-only match), and `Launchers` matches launcher processes that also activate the profile. A profile with no target entries can only be applied manually.
- **Priority and conflicts:** higher `Priority` wins; equal priorities keep the earlier profile in list order. Disabled profiles never match. When a higher-priority profile appears it replaces the lower one; when it exits the next matching profile applies; when none match, each slot's base preset returns with no stale mapping left behind.
- **Per-slot application:** `Slots` restricts a profile to slot numbers 1-4; an empty list applies to every slot. Switching a profile cancels circular/analog motion and centers outputs while emulation is running.
- **Preset recovery:** a profile's `PresetFile` resolves relative to the profiles file, then the presets directory. If the file is missing or corrupt it falls back to `PresetName` when that preset exists; otherwise the previous active state is kept and `LastProfileError` explains why.
- **Validation and persistence:** the Game Profiles page shows live errors (blank/duplicate names, invalid/duplicate slots, blank entries) and warnings (no targets, same priority across profiles, overlapping process entries, no preset). Errors block saving; warnings are advisory. Saves are atomic, keep the previous file as `game_profiles.yaml.bak` (or `.json.bak`), and loading a corrupt main file recovers from a valid backup without overwriting an invalid one. JSON documents carry `schemaVersion: 1` and reject newer versions; legacy profile files without the new fields load with priority 0, all slots and empty extended lists.

The active profile name is shown in the header.

### Diagnostics and Activity Log

The Diagnostics page shows a live snapshot of capture/emulation state, active profile, slot count, pipeline mode and channel counters (queued/processed/dropped, backpressure and movement drops, reconciled events, queue high-water mark), capture and translation-to-output latency (average/p95/max), stuck-key/reconnect/macro counters, Raw Input counters (including duplicates filtered and malformed packets), masking availability, and the opt-in circular-motion diagnostics buffer. The collapsible **Activity log** in the status area shows timestamped color-coded host and UI messages (latest 400 entries) and can be cleared.

### Settings, global hotkeys and system tray

The **Settings** page edits `%LocalAppData%\Bread\settings.json` (schema version 1). Every control maps to a field with an explicit consumer - no inert controls or UI-only preferences. Edits stay in the form until **Save settings**; validation runs before anything is written, invalid values are listed and no file or registry change happens, and **Revert edits** reloads the persisted copy. A successful save reports whether performance fields require a restart.

| Section | Fields (range) | Runtime effect |
| --- | --- | --- |
| General | Start with Windows, Start minimized, Minimize to tray, Close to tray, Theme (`System`/`Light`/`Dark`), Language (`en-US` only) | Window/tray behavior and theme apply immediately on save; Start minimized applies at the next launch; Start with Windows writes or removes `Bread` under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (quoted `Bread.exe` path, no elevation). |
| Performance | Processing mode (`Asynchronous`/`Synchronous`/`Conservative`), input queue capacity (16-65536), movement queue capacity (4-4096), stuck-key timeout seconds (1-120) | Consumed when the host pipeline is next composed; saving a change requires restarting Bread. |
| Input | Mouse movement dead zone (0-12), Start input capture on startup | Dead zone applies live through `BreadHost.SetMouseMoveDeadZone` when the composed Raw Input monitor supports it (warning shown otherwise); capture-on-startup applies at the next launch. |
| Game profiles | Automatic game-profile switching, poll interval seconds (1-60) | Applied live; disabling automatic switching clears the active game profile and stops polling. |
| Diagnostics | Refresh interval milliseconds (250-5000) | Applied live to the Desktop activity/diagnostics timer. |
| Global hotkeys | Enable global hotkeys plus one chord per action (leave empty to unbind) | Registered with `RegisterHotKey` when settings are saved; per-action registration failures are reported in the status line without aborting other bindings. |

**Global hotkeys.** Configurable actions are Start / stop emulation, Pause / resume translation, Emergency stop (release all controls), Next preset, Previous preset, Next controller slot, Toggle masking, Cancel running macros and Show / hide window. Gestures are modifier(s) plus one non-modifier key, for example `Ctrl+Alt+F9`, `Win+Shift+S` or `F10`; parsing is case/space-insensitive, modifiers must include Ctrl, Alt, Shift or Win, and the canonical spelling (`Ctrl+Alt+F9`) is what gets persisted and compared, so duplicate chords are rejected regardless of input order or spacing. Hotkeys use `MOD_NOREPEAT`; hotkeys are global, so they also work while the window is hidden in the tray. Pausing releases virtual controls and resuming restores translation; emergency stop cancels macros, stops emulation and releases every output. Actions that cannot run (for example masking with no rules or helper, or pausing while emulation is stopped) report a status message instead of failing silently.

**Tray and background.** Bread keeps a system tray icon with the current status as its tooltip and a menu containing the status line, **Open Bread**, **Start Emulation**, **Stop Emulation**, **Pause Translation**, **Emergency Stop (release controls)** and **Exit**. Critical errors surface as a tray balloon. Capture, translation, global hotkeys and the tray icon keep running when the window is hidden. When **Close to tray** is enabled the window close button hides the window instead of exiting; use **Exit** in the tray menu for a real exit. When **Minimize to tray** is enabled minimizing hides the window to the tray instead of leaving a taskbar button. **Start minimized** shows Bread in the tray at the next launch (the main window is hidden after initialization). Double-clicking the tray icon or choosing **Open Bread** restores the window.

**Single instance.** A per-session named mutex ensures one interactive Bread instance owns the tray, hotkeys and capture. Launching `Bread.exe` again signals the running primary instance to restore and activate its window (even from the tray or when started minimized), then exits with code 0. A second instance never registers hotkeys or starts capture.

**Startup registration ordering and rollback.** Saving validates the form first; if the Start with Windows checkbox changed, the registry value is written or removed first. If that registry update fails the save aborts without touching `settings.json`. Then the settings are persisted; if persistence fails the previous registry state is restored. Settings are applied to the host only after a successful save.

**Persistence contract.** `settings.json` is written atomically (temp file, flush, replace) with the previous valid file kept as `settings.json.bak`. Loading validates the document; an invalid or future-schema main file recovers from a valid backup, and if no valid document is available Bread falls back to defaults and logs the load error. Unknown hotkey action names, invalid gestures, duplicate chords, out-of-range numeric fields, unsupported themes and languages other than `en-US` are rejected. Settings are never written until the first successful save; a fresh profile runs on built-in defaults (theme System, queues 2048/64, stuck-key timeout 10 s, dead zone 0, capture on startup, automatic profile switching with a 2 s poll, diagnostics 1000 ms, hotkeys enabled with no bindings, minimize/close to tray enabled).

**Not present in schema 1.** Mouse/controller tuning pages, preset/macro defaults, masking and update preferences are not part of `settings.json` in this phase; only the fields above exist in the schema and UI.

### Visual Mapper

The Visual Mapper renders real bundled 3D models natively with WPF `Viewport3D` (no extra graphics package). The page holds **three models**: the compact keyboard, the mouse and the controller.

**Models and layout**
- The controller is always visible. On wide windows all three models are shown together; on narrow windows a **Source model shown: Keyboard / Mouse** switch chooses which source model sits beside the controller.
- Switch **Controller Layout** (Xbox/DualSense); the scene rebuilds with the matching model. The 3D keyboard model is the bundled compact board with no numpad, so the ANSI/ISO selector is hidden and the model is labelled as compact. Keys missing from the model (such as numpad keys) stay bindable through the binding list, clipboard or **Detect input**.
- Orbit with left-drag, pan with right-drag, zoom with the wheel, and use **Reset view** to restore the camera.
- Hover and select keyboard keys, mouse controls or controller controls to inspect them; mapped controls remain highlighted.
- With capture running, physical keyboard keys, mouse buttons/wheel/movement and XInput gamepad inputs highlight the equivalent control on all three models using layout-independent semantic IDs. Analog triggers and sticks reflect proportional travel.

**Editing targets**
- The header always shows **Editing Controller N — profile '…' — preset '…'**. The controller (slot) selector, **Mapping profile** selector and read-only preset label are visible at the top.
- Edits apply only to the selected slot's active mapping profile. Switching controller or mapping profile while edits are unsaved prompts before discarding; on confirmation the discarded edits are rolled back on the old target. A host-side target change is adopted on the same terms.
- Runtime mappings and the analog pipeline drive the selected slot; switching slots while emulation is running releases the previous slot's outputs and applies the new slot's profile immediately.

**Mapping**
- Click **Map K→G**, pick a keyboard key and then a controller control; click **Map G→K**, pick a controller control and then a keyboard key; click **Map Mouse→G**, pick a mouse control and then a controller control. Wrong-side clicks show a status error; **Cancel** returns to idle.
- **Mouse:** selectable controls cover left, right, middle, side buttons (button 4/5) and wheel up/down, matching what standard Raw Input reports. Horizontal wheel controls are hidden unless **Show controls unavailable on a standard mouse (horizontal wheel)** is enabled. **Mouse movement** can only target a controller stick, writing mappings for both stick axes (`Mouse.MoveX`/`Mouse.MoveY` → `Pad.LeftStickX/Y` or right stick) and routing through the analog pipeline's mouse-to-stick processor. Mouse buttons and wheel target controller buttons, D-pad, triggers or sticks like keyboard input, sharing the same validation, conflict detection, persistence and `MappingExecutor`.
- **Mouse device:** choose `All mice` or a specific mouse in the **Mouse device** selector. A specific mouse is matched by stable device key rather than enumeration order; live button/wheel highlights, movement vectors and the binding list's pressed detection follow only the selected mouse, and the `All mice` option listens to every mouse. Readings reset to idle when input stops.
- **Vector readout:** the mouse model shows a live movement vector with X/Y components, direction label and end coordinates, plus live button and wheel highlighting.
- **Mouse model layout:** the **Mouse model layout** list lets each profile hide controls the selected mouse does not expose or point a control at a different mesh part when detection is incomplete; **Reset layout** clears overrides and hidden flags. The corrections are saved in the profile's `mouseLayout`.
- Click **Detect input** and press any physical key, mouse control or controller button to use it as the source; this also reaches controls missing from the 3D models.
- Selecting a controller stick targets one axis at a time: use the **Stick target axis** selector to choose X or Y before clicking a stick. Both axes are tracked independently (`Pad.LeftStickX/Y`, `Pad.RightStickX/Y`), mapped highlights cover either axis, and **Clear mapping** removes only the mapping for the selected axis. Full-rotation targets are also available for programs that bind a key directly to a 360° turn.

**Editing tools and non-3D fallback**
- **Undo** / **Redo** cover mapping changes, layout corrections and edits made through the list (bounded history of 100 snapshots).
- The **Bindings** list is a searchable, keyboard-accessible non-3D editor of every keyboard/mouse-to-controller mapping: search by source, target or direction, filter by **All / Assigned / Unassigned**, select rows, **Copy selected** / **Paste**, **Clear selected** and **Clear all** (with confirmation). Copy/paste uses the same validated mapping records as the 3D clicks.
- **Conflict preview** lists validation errors and controller targets shared by more than one input before saving; **No conflicts** is shown when clean.
- **Mapping contexts** (below the binding workspace) edit layers inside the active profile: add or remove contexts, set name, priority (0-100, higher wins, ties keep declaration order), enabled state, activation mode (**Hold modifiers**, **Toggle on chord** or **Application state**), modifier keys (comma-separated key names such as `LeftShift, LeftControl`, with inline errors that keep the last valid chord), and required host states (**Emulation running**, **Capture running**, **Game profile active**). Each context holds its own keyboard-to-controller mappings; a mapping with the same source overrides the base mapping while the context is active, and a disabled row blocks the inherited mapping for that source. The **Live context** panel shows the host-resolved active context and effective mappings (plus any same-priority conflict diagnostics) and offers **Cancel active context**, which clears toggles and restores base mappings immediately; window focus loss and stopping emulation also restore base. Context edits participate in unsaved-change tracking, undo/redo and discard rollback, and are persisted with the profile.
- **Profile composition** (below the contexts card) edits reusable libraries, inheritance and exchange inside the same profile:
  - **Mapping groups:** create named groups, add/remove keyboard-to-controller mappings and toggle mappings (a disabled mapping blocks earlier layers for the same source), save to the library, assign to the active profile and reorder assigned groups. Groups resolve in list order before the profile's own mappings; a later enabled mapping with the same source overrides, and group-versus-group same-source overrides emit a warning diagnostic.
  - **Analogue configurations:** create software calibration presets, edit left/right stick radial deadzone and anti-deadzone plus trigger thresholds, capture the active profile's inline calibration, save, select for the active profile or remove. A profile inherits the nearest `analogConfigId` in its parent chain; otherwise it deep-clones its inline calibration. Calibration is software-only and validation runs before saving.
  - **Parent profile:** single-parent inheritance resolved root ancestor first; circular, missing or self references are error diagnostics, not crashes.
  - **Resolved preview:** shows the inheritance chain, resolved mappings, applied analogue configuration and error/warning diagnostics. If the active composition has errors, runtime keeps the authored profile while the preview lists what is wrong.
  - **File exchange:** path field with **Export**, **Compare**, **Import** and **Backup profiles** buttons. Export writes the versioned wrapper (`{"format":"bread-mapping-composition","schemaVersion":2,...}`) containing profiles, groups, analogue configurations, device assignments, device groups, assignment configurations and slot state; Import validates, merges, applies slot state and persists; legacy schema-1 wrappers and current `mapping_profiles.json` documents are accepted for migration (schema-1 wrappers load with empty device data); future versions and unsupported formats are rejected. Compare lists differences without changing state. Corrupt main files recover from the `.bak` backup automatically, and **Backup profiles** copies the current file to `.bak`. Library group/analogue edits save immediately; parent/group/config references belong to the active profile and save with **Save profile**. Composition references participate in unsaved-change tracking, undo/redo and discard rollback.
- The **Circular motion** panel on the right edits the selected saved preset's per-stick circular-motion settings and full-rotation bindings through the same shared editor as the Presets tab.
- The inspector shows the mapping summary and the selected/mapped target. **Clear mapping** removes the selected mapping, **Clear all** removes all mappings after confirmation, and **Save profile** validates, saves the mapping profile and synchronises the selected slot's custom preset from the profile's keyboard mappings. Built-in presets are never overwritten.

Mappings are stored in `%LocalAppData%\Bread\mapping_profiles.json` (document schema version 7, adding `deviceAssignments`, `deviceGroups` and `deviceAssignmentConfigurations` for multi-device routing, reusable groups and assignment configurations to the schema-6 reusable mapping-group and analogue-configuration libraries and per-profile `parentProfileId`, `mappingGroupIds` and `analogConfigId` inheritance references, schema-5 mapping contexts, schema-4 selected controller slot, per-slot mapping-profile assignments and per-profile mouse layout, alongside schema-3 analog calibration, arbitration, mouse-to-stick configuration and per-game/per-backend overrides) with stable semantic IDs such as `Key.S`, `Mouse.Left`, `Mouse.WheelUp`, `Mouse.MoveX`, `Pad.FaceSouth`, `Pad.LeftStickX` and `Key.K`. Legacy schema-1 through schema-6 documents are upgraded on load; schema-6 documents load with empty device assignments, groups and configurations, and missing target semantic IDs are filled from labels. Newer document schema versions are rejected instead of being overwritten. Invalid mappings, mouse layout overrides or slot assignments are rejected before saving; a missing or corrupt file recovers from `mapping_profiles.json.bak` when valid, otherwise falls back to an empty default profile. The mapping profile JSON is the shared preset/profile model: legacy XML presets are untouched and bridged at the edges by `PresetMappingAdapter`.

### About page

The **About** page in the main navigation shows the application name, the **pre-release** label, the build version, and click-only links to the author's GitHub (`https://github.com/atawaji`) and the project repository. Links open in the default browser only when clicked; nothing is fetched or opened automatically. The page lists:

- bundled 3D model credits (Keyboard – DAT, Xbox One/DualSense – Larf, Mouse – CaptGalaxyStar with its source link and credit-only licence note),
- reference projects with their licences,
- runtime and build dependencies, including HIDMaestro, WPF-UI and the Microsoft.Extensions packages,
- offline copies of the HIDMaestro MIT licence and its third-party notices (also shipped next to `Bread.exe` under `HIDMaestro\`).

### Analog Lab

The **Analog Lab** page tunes the active mapping profile's software analog pipeline and shows live output:

- **Software calibration:** choose a scope (**Default (all backends)** or a per-backend override such as `hidmaestro`) and an axis or trigger. Edit center, range min/max, inversion, deadzone, anti-deadzone, sensitivity, saturation, response curve, stick radial deadzone/anti-deadzone and circular/square boundary mode, or trigger threshold. Calibration is explicitly **software-only**: it transforms values inside Bread before they reach the virtual controller and never changes physical device firmware or Windows calibration. Per-backend overrides can be removed to fall back to the default calibration.
- **Calibration laboratory:** enter a raw sample and compare normalized input, circular-boundary output, square-boundary output and the selected boundary's output side by side. This is a software simulation of the calibration math, not a hardware measurement.
- **Response curves:** built-in `Linear`, `Exponential`, `Sqrt` and `Smooth` curves plus a `Custom` curve edited as `input,output; ...` control points (two or more, between 0 and 1, ascending input). Invalid text is reported inline and leaves the last valid curve applied. A sampled preview shows the curve shape.
- **Mouse to stick:** enable/disable, choose `Disabled`/`Raw`/`Processed` mode and target stick, tune X/Y sensitivity, multipliers, inversion, pixel deadzone, anti-deadzone, saturation, response curve, acceleration rate/exponent/ceiling and acceleration curve, smoothing, maximum X/Y speed, center decay, and separate hip-fire/ADS sensitivity. **Configuration scope** edits the profile default or a per-game override (game profiles appear automatically; the first edit creates an override, and **Remove game override** restores the default). **Simulate ADS** toggles hip-fire/ADS live, and temporary sensitivity can be applied with an optional duration or cleared.
- **Source arbitration:** per stick, choose `Priority`, `Blend` or `Exclusive` mode and set priorities/blend weights for Trajectory, Keyboard, Mouse and External sources. Defaults are Trajectory 300 > Keyboard 200 > External 150 > Mouse 100.
- **Live monitor:** while emulation runs, two stick visualizers and text readouts show calibrated output, raw 16-bit values, normalized input, the active owner/mode, and ADS/hip-fire state. The host-owned 8 ms analog loop advances center decay and scripted motion and republishes neutral frames after release.
- **Save profile** validates the whole mapping profile and persists all analog settings to `mapping_profiles.json`; validation errors are reported in the page status and activity log.

### Trajectories

The **Trajectories** page authors per-stick analog motion paths and plays them through the analog pipeline:

- **Waypoint timeline:** 2–64 waypoints with time (0.05–120 s total), X/Y stick position (-1..1) and linear or cubic Bézier segment with relative in/out control handles. Rows can be added, removed, moved and edited live; the draft validates continuously with a duration summary and error list.
- **Controls and templates:** name, target stick (left/right), loop, playback direction (Forward/Reverse/PingPong), optional profile binding, activation key with Press/Hold/Toggle trigger mode, and optional interrupt/cancel keys. Transforms scale, rotate, mirror X/Y and retime the whole path; built-in templates cover circle sweep, figure eight, flick-and-back, slow pan and slalom sweep.
- **Library:** save, delete (confirmed) and select saved trajectories; the library is stored in `trajectories.json` (schema v1) with atomic save, `.bak` backup and automatic corrupt-file recovery. The Core store reads/writes camelCase JSON and rejects malformed or future-format documents without overwriting the existing library; `BreadHost` exposes `Trajectories`, `TrySaveTrajectory`, `TryDeleteTrajectory`, `TryPlayTrajectory` and `CancelActiveTrajectory` for other front ends.
- **Playback and cancellation:** a saved and validated trajectory starts from its activation key (in scope for the active profile) or the page's manual play button while emulation is running. Active playback is shown with its phase, waypoint progress and stop reason. Cancelling, releasing a Hold trigger, toggling off, interrupting, replacing, stopping emulation, disconnecting the device, switching profile/preset or disposing the host all stop playback and release the stick through the normal arbitration pipeline. Playback samples the path deterministically at 120 Hz inside the existing `AnalogControlRuntime` update loop; it never creates its own thread.

### Motion timeline

The **Timeline** page is the opt-in diagnostic recorder for the whole motion pipeline:

- **Explicit recording only:** recording starts with **Start recording** and stops with **Stop recording**; nothing is collected while idle. The recorder is non-blocking — if another thread holds the gate, the event is counted as dropped instead of delaying input — and is bounded by both a 4096-event capacity and a 300 s maximum capture duration by default, evicting oldest events with counters for drops and evictions.
- **Categories:** Input (keyboard/mouse button transitions), MouseMovement (raw/coalesced deltas), MappingDecision (activated mappings and context), AnalogPosition (requested vs emitted stick values), ControllerOutput (digital outputs) and TrajectoryTransition (start/progress/completion/interruption/cancellation phases).
- **Filtering and inspection:** filter by category, device, input, virtual control, profile and free-text search; select a row for full detail including the analog requested/emitted comparison. Live stats show recording state, duration, recorded/returned counts, drops and evictions.
- **Export:** writes a redacted JSON snapshot by default (device identifiers omitted) unless **Include device identifiers** is checked; the export is UTF-8 JSON and capped at 8192 events. Status and errors are surfaced on the page and in the activity log.

### Macro Studio

The **Macros** page is the §19 input macro studio (separate from legacy preset timed macro steps, which remain unchanged):

- **Opt-in recording:** **Start recording** captures only the selected slot's keyboard and mouse-button transitions and mouse movement while emulation is stopped, bounded to 30 s / 512 steps with dropped-event and elapsed counters shown live. **Stop recording** loads the captured steps into the draft for review and editing without saving; **Cancel recording** discards them; starting emulation cancels an active recording. No unrelated input is collected.
- **Editable draft timeline:** name (≤80 chars), generated macro id, repeat count (1–100) bounded by max repetitions (1–100), optional profile binding, slot binding (Any or 1–4), trigger key (keyboard only; None for manual), trigger mode (Press/Toggle/Hold), and a step list of KeyPress, MouseButtonClick, MouseMove and Delay steps. Each step has duration (hold/spread/wait), a post-step delay, and relative X/Y movement for MouseMove; steps can be added, removed, reordered up/down and duplicated, up to 512 steps, 60 s per step/delay, ±10,000 movement and 600 s total base duration. Live validation lists blocking errors and the draft duration.
- **Library and exchange:** **Save macro** validates and persists to `macros.json` (schema v1, atomic save, `.bak` backup, corrupt-main recovery); **New**, **Duplicate** and confirmed **Delete** manage the library; unsaved-change discards prompt before switching. **Export macro library** / **Import macro library** write and read versioned JSON with a path picker; import either upserts by id or replaces the whole library, validates every definition and leaves the library unchanged on malformed input.
- **Scheduler and scope:** running requires emulation active, a saved valid macro and matching scope (profile id and slot, where Any/0 matches all). Manual **Run selected macro** runs once; saved triggers fire from the selected slot's input through Press/Toggle/Hold modes. Concurrency is capped by `BreadHostOptions.MaxConcurrentMacros` (default 2, range 1–8); additional starts beyond the cap are refused with an explicit error. Running macros are listed with step/repeat progress and state.
- **Pause, resume and guaranteed cancellation:** each active run can be paused, resumed and cancelled immediately, or **Cancel all** clears every run. The host cancels affected runs on stop emulation, profile/slot scope changes, device removal, macro edit/save (replaced), macro deletion, Hold-trigger release and dispose, releasing held keys/buttons through the slot output. The scheduler never creates its own thread; every active run advances on the host's existing update loop with monotonic timestamps, and no macro executes silently without emulation and a validated initiating action.

### Runtime mapping execution

While emulation is running, Bread evaluates enabled mappings in the active profile on every input-state change:

- **Keyboard/mouse → gamepad** mappings drive the selected emulation slot's `IVirtualGamepad` (slot 1 by default; selecting another controller slot retargets runtime output immediately). Buttons, D-pad and triggers write through the slot output service; stick-axis mappings and relative mouse movement feed the single `AnalogControlRuntime` pipeline instead of writing axes directly. Mouse movement mappings are skipped by the discrete executor and resolved per stick by the analog runtime from live mouse deltas of the selected mouse device(s).
- **Analog pipeline:** `AnalogControlRuntime` combines mapped keyboard stick axes, legacy preset axes, mouse-to-stick output (including mapped mouse movement, per-mouse state and coalesced bounded deltas) and typed `AnalogMotionEngine` commands through `AnalogSourceArbiter` (Priority/Blend/Exclusive per stick), applies the per-stick circular-motion synthesizer before arbitration, applies software calibration (`AnalogCalibrationProfile` with axis/stick/trigger processing, response curves and circular/square boundaries) once, and publishes to the selected slot's `ControllerOutputService` under the `analog-motion` contributor. `BreadHost` owns the only update loop: while emulation runs it calls `Update`/`Publish` on an 8 ms `TimeProvider` timer with a monotonic timestamp; the engine and runtime never create threads or timers. Mouse deltas arrive from Raw Input and per-game mouse options are resolved by the active game profile name. Stopping emulation or disposing the host resets the pipeline and publishes neutral sticks.
- **Gamepad → keyboard** mappings synthesize keys through `WindowsKeyboardOutput` (`SendInput`), tracking only keys it pressed so it releases exactly those keys afterward.
- Every virtual controller write — presets, runtime mappings, macros and output tests — goes through the slot's `ControllerOutputService` (`IEmulationSlot.Output`). Contributors merge deterministically: buttons/D-pad directions OR together, triggers take the maximum, and axes take the greatest absolute magnitude; when two mappings target the same control, the higher mapping `priority` wins, then greater magnitude, then ordinal mapping id. Writes are diffed before touching the gamepad.
- The current input snapshot is re-applied once when emulation starts, so inputs already held when emulation begins take effect immediately.
- Stopping emulation or shutting down Bread releases all produced outputs. Mappings stay inactive while emulation is stopped.
- On Windows, `SendInput` is subject to UIPI: a non-elevated Bread cannot inject keys into an elevated target window. Run both at the same privilege level if needed.
- `XInputGamepadSource` follows the first connected XInput slot (0–3). If both a physical controller and Bread's virtual controller are connected, verify the physical pad is the slot used for gamepad-to-keyboard mappings.

## HID masking and hidshim

> **Important compatibility note:** Bread's Masking page currently speaks a simple CLI protocol that **no public hidshim release implements**. The well-known public project named `hidshim` is a proxy DLL for individual 32-bit DirectInput games, not a `hidshim.exe` command-line service. The two are not interchangeable.

### What the Masking page expects

`HidShimMaskingService` persists rules to `%LocalAppData%\Bread\hidshim\rules.json` (including the matched running process IDs) and invokes a helper named `hidshim.exe` with:

```text
hidshim.exe apply --config "<path-to-rules.json>"
hidshim.exe clear --config "<path-to-rules.json>"
```

It searches for the helper in this order:

1. `HidShimOptions.ExecutablePath` (when configured in code),
2. the `HIDSHIM_PATH` environment variable,
3. the application directory or current directory,
4. `PATH`.

Without that helper, the Masking page shows **No hidshim-compatible CLI helper was found**, disables **Apply rules**, and still allows editing/saving rules. There is no public `hidshim.exe` matching this protocol at the time of writing; the page is an adapter awaiting a compatible helper (or a future integration with the real proxy DLL below).

### What the public hidshim actually is

Different open-source projects use the name hidshim for different tools. Bread's masking adapter expects a CLI helper; the masking tool with the same name is [**mattruggio/hidshim**](https://github.com/mattruggio/hidshim) by Matt Ruggio (MIT): a proxy `hid.dll` that hides HID devices from a single **32-bit** Windows process. It is aimed at DirectInput-era 32-bit games that crash or misbehave when they enumerate too many HID collections.

- It is **not** an executable or background service.
- It is installed per game by copying `hid.dll` and `hid-shim.ini` beside the target game executable.
- It uses an **allow list** (`AllowDevices=VID:PID,...`), hiding every HID device not listed; there is no block list.
- DirectInput supplies keyboards and mice from its system keyboard/mouse objects, which do not pass through this HID enumeration, so hidshim's own README notes keyboard and mouse keep working regardless.
- Changes take effect the next time the game starts.

An unrelated repository also named `janeblower/hidshim` is a virtual Xbox 360 pad driver/SDK, not a masking tool.

### Setting up the real hidshim manually

If you want to use the real hidshim with a compatible 32-bit DirectInput game, use its own tools; Bread's Masking page will not drive it:

1. Download `hidshim-<version>-i386.zip` from the [mattruggio/hidshim releases page](https://github.com/mattruggio/hidshim/releases/latest) and extract it anywhere.
2. In PowerShell, from the extracted folder:

   ```powershell
   Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
   Get-ChildItem -Recurse | Unblock-File
   ```

3. Find connected HID device IDs:

   ```powershell
   .\scripts\Show-HidDevices.ps1
   ```

4. Edit `src\hid-shim.ini` and list the devices the game is allowed to see, for example:

   ```ini
   [Filter]
   Enabled=1
   AllowDevices=046D:C216
   ```

   Leave `AllowDevices` empty to hide all HID devices, or set `Enabled=0` to turn hidshim into a pass-through logger while diagnosing.

5. Install it into the game's directory (the folder containing the game executable, not the executable itself):

   ```powershell
   .\scripts\Use-HidShim.ps1 -Install -TargetDir 'C:\Program Files (x86)\Vendor\Game'
   ```

   Accept the UAC prompt if the game folder is protected. Use `-Status` to inspect an installation and `-Remove` to uninstall it.

6. Start the game and check the proof-of-load log:

   ```powershell
   Get-Content "$env:LOCALAPPDATA\hidshim\hid-shim.log" -Tail 20
   ```

Removing the shim is safe: delete the two files (or use `Use-HidShim.ps1 -Remove`). Bread's own Raw Input capture for the Visual Mapper and emulation works independently of hidshim.

## Files and data locations

Bread stores user data under `%LocalAppData%\Bread`:

| File | Purpose | Format |
| --- | --- | --- |
| `splitter_presets.xml` | Presets used by controller slots, including per-stick circular motion and full-rotation bindings | Legacy-compatible UTF-16 XML with `<preset_data schemaVersion="2">` / `<preset>` (older files load with circular motion Off and are migrated to schema 2 on save); atomic temp-file replace with flush-to-disk |
| `game_profiles.yaml` | Process-to-preset associations with priority, slots, executables and launchers | YAML (`.yaml`/`.yml`) or JSON by extension; JSON carries `schemaVersion`; atomic temp-file replace keeping `game_profiles.yaml.bak` / `.json.bak` as backup |
| `mapping_profiles.json` | Visual Mapper profiles, mappings, mapping contexts, reusable mapping groups/analogue configurations, profile inheritance references, mouse layout, selected slot, per-slot profile assignments, device assignments, device groups and reusable assignment configurations | JSON schema version 7 (legacy schemas auto-migrated on load); camelCase; enum strings; atomic temp-file replace; valid backup kept as `mapping_profiles.json.bak` and recovered when the main file is corrupt |
| `trajectories.json` | Saved analog trajectory library | JSON schema version 1; camelCase; atomic temp-file replace; `.bak` backup recovery |
| `macros.json` | Saved macro studio library | JSON schema version 1; camelCase; atomic temp-file replace; `.bak` backup recovery |
| `settings.json` | Application settings: General (startup/tray/theme/language), Performance, Input, Game-profile polling, Diagnostics refresh and Global hotkeys | JSON schema version 1; camelCase; enum strings; atomic temp-file replace; valid previous file kept as `settings.json.bak`; invalid/future-schema documents reject and recover from the backup or defaults |
| `hidshim\rules.json` | Masking adapter rules and matched target PIDs | JSON generated by `HidShimMaskingService` |
| `bread-crash.log` | Unhandled WPF/task/AppDomain exceptions | Plain text, appended |

**Start with Windows** writes `Bread` (REG_SZ, quoted path to the running `Bread.exe` or `dotnet` + assembly when hosted) under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` and removes it when unchecked; no machine-wide key or admin rights are used.

`_REFERENCES/` in the repository is development-only reference material. It is ignored by git and is not needed to build or run Bread; the 3D models Bread uses are bundled under `src\Bread.Desktop\Assets\Models`.

### Compatibility guarantees

- Persisted numeric values stay identical to the legacy application: `XboxButton` flags, `XboxTrigger` (`0x10000` / `0x20000`), `XboxAxis`, `XboxCustomFunction`, `FunctionType`, `SlotInvalidationReason` and `KeyState`. Raw Input flags are translated to the same logical key model.
- `splitter_presets.xml` remains UTF-16 XML with `<preset_data>` / `<preset>` and numeric attributes. The built-in `default` preset is always kept first, is not written to disk and is restored on load.
- Preset files are written atomically through `PresetRepository`; the previous valid file is kept as `splitter_presets_backup.xml`. On load, a corrupt main file with a valid backup recovers the backup (`LastLoadRecoveredFromBackup` / `PresetLoadFailedEventArgs.RecoveredFromBackup`); with no valid backup the corrupt file is copied to the backup path, built-ins are restored and affected slots are invalidated with `SlotInvalidationReason.Presets_Parse_Failed`. An existing invalid backup is never overwritten by a later failed load.
- Preset XML rejects DTDs, rejects documents whose root `schemaVersion` is newer than supported, and migrates version 1 files to version 2 on load. Older presets without SOCD, chords, toggles or macros load with legacy behavior (`SocdMode.None`, empty additional collections).
- Legacy v1 preset files can still be imported with `PresetUpgrader.GetUpgradedPresets`. `PresetExchange` is the versioned JSON exchange format (`{"format":"bread-preset","schemaVersion":1,"presets":[...]}`); it also accepts legacy single-preset JSON and legacy UTF-16 XML and refuses future exchange versions. `PresetJsonSerializer` and `PresetData` remain the compatibility codecs.
- Mapping profiles saved with document schema 1 upgrade to schema 2 on load (`priority` defaults to 0, missing semantic IDs are filled from labels); schema 2 and 3 documents upgrade to schema 4 with default analog settings, empty `mouseLayout` and slot 1 selected with no explicit slot assignments; schema 4 documents upgrade to schema 5 with an empty `contexts` list (base mappings only); schema 5 documents upgrade to schema 6 with empty `mappingGroups`/`analogConfigs` libraries and no `parentProfileId`, `mappingGroupIds` or `analogConfigId` references; schema 6 documents upgrade to schema 7 with empty `deviceAssignments`, `deviceGroups` and `deviceAssignmentConfigurations`. Legacy slot keyboard/mouse selections remain valid; explicit device assignment bindings control routing when present and otherwise the legacy selection matches. Context validation rejects blank/duplicate ids or names, priority outside 0-100, missing or duplicate modifiers on hold/toggle contexts, invalid modifier keys, application-state contexts without a required state, duplicate sources inside one context and invalid mappings, while disabling context mappings is a valid way to block an inherited source. Context resolution is pure and deterministic: active contexts sort by priority descending then declaration order, the highest active layer wins per normalized source, same-priority same-source conflicts produce diagnostics, and focus loss, explicit cancellation or deactivation restores the base mappings. Composition validation rejects blank/duplicate library ids or names, invalid group mappings and invalid reusable calibrations; circular, missing or self parent/group/analogue references are reported as errors. Resolution applies the parent chain root-ancestor-first, then per profile the listed groups in list order and then own mappings, with later enabled mappings overriding the same normalized source, disabled child mappings blocking inherited sources, group-vs-group conflicts emitting warnings, and the nearest referenced analogue configuration winning (otherwise the inline calibration is deep-cloned). A composition with errors leaves the runtime on the authored profile while the preview shows diagnostics. Profiles with a newer own `schemaVersion` are preserved as-is; documents with a newer top-level schema version are rejected with `InvalidDataException`.
- Legacy `splitter_presets.xml` files are never rewritten by the mapping-profile migration; `PresetMappingAdapter` converts presets to and from mappings when copying between presets and mapping profiles, preserving mouse mappings, chords and circular settings on the profile side.
- `settings.json` is versioned (`schemaVersion: 1`) and validated against fixed ranges before saving or loading: input queue 16-65536, movement queue 4-4096, stuck-key timeout 1-120 s, mouse dead zone 0-12, profile poll 1-60 s, diagnostics refresh 250-5000 ms, themes `System`/`Light`/`Dark`, language `en-US`, known hotkey action names and valid non-duplicate chords. Saves use atomic temp-file replace and keep the previous valid file as `settings.json.bak`; a corrupt/invalid main file recovers from a valid backup (logging the recovery), otherwise defaults load with a logged error; unknown/future schema versions are rejected. Hotkey chords persist in canonical form (`Ctrl+Alt+F9`) and bindings whose action was removed or is unknown fail validation instead of being silently dropped. No earlier settings file exists to migrate; a fresh profile runs on built-in defaults without creating the file until the first save.

## Architecture

| Project | Target | Purpose |
| --- | --- | --- |
| `Bread.Core` | `net10.0` (AnyCPU) | Domain contracts, preset/game-profile models and stores, input manager, multi-device assignment model (`DeviceAssignmentSet`, device groups and reusable configurations), translation pipeline with per-device contributors, SOCD/chord/toggle/macro engines, watchdog/reconnect, normalized input state, visual mapping models, mapping persistence, the runtime `MappingExecutor`, trajectory models/playback/library store, the bounded `MotionTimelineRecorder`, macro studio models/recorder/scheduler/library store, and the `Bread.Core.Testing` controller test models, state reader, update-rate tracker, bounded recorder, simulation-only replay player and report exporter. No UI or Windows-only dependencies. |
| `Bread.Infrastructure` | `net10.0-windows10.0.26100.0` (x64/ARM64) | Windows Raw Input monitor/parser, XInput physical-gamepad polling and mapping, HIDMaestro virtual Xbox 360 controllers, `SendInput` keyboard output, optional hidshim-compatible masking adapter and diagnostics. |
| `Bread.Application` | `net10.0-windows10.0.26100.0` | `BreadHost` composition root, host options, diagnostics snapshot, in-memory `LogHub`, preset file loader, running-process source, mapping runtime/persistence wiring, multi-device assignment/routing and device-layer executors, and controller test frame publishing with physical-input attribution. |
| `Bread.Desktop` | `net10.0-windows10.0.26100.0` (x64 output) | WPF desktop client producing `Bread.exe`, built on WPF-UI 4.3.0: Fluent navigation shell with Controllers, Devices, Controller Testing, Presets, Game Profiles, Masking, Diagnostics, Visual Mapper, Analog Lab, Trajectories, Timeline, Macros, Settings and About pages, plus global hotkeys, system tray/background behavior, theme application, single-instance guard and per-user startup registration. |
| `Bread.Launcher` | — | Reserved placeholder for a future launcher/elevation helper; not implemented. |
| `tests/Bread.Core.Tests` | `net10.0` | 513 xUnit tests for Core using fakes only, including calibration, response curves, arbitration, deterministic motion, mouse controls/layout, mouse-to-stick, mapping profile schema v7 document and preset/profile adapter, mapping composition resolution/exchange, and mapping execution, multi-device assignment validation/sharing/groups/configurations and per-device contributors, controller test models/recorder/replay/report/update-rate/state reader, application settings validation/normalization/atomic store/backup recovery and canonical hotkey parsing/conflict equality, discrete input-state timestamp injection, plus preset locking/cloning/comparison, validation diagnostics, XML schema v2 migration/DTD/future-version rejection, atomic repository save/backup recovery and JSON preset exchange, trajectory models/playback/library exchange, motion timeline recording/filtering/export bounds, and macro models/recorder/scheduler/library validation. |
| `tests/Bread.Infrastructure.Tests` | `net10.0-windows10.0.26100.0` | 84 xUnit tests for Raw Input (including relative mouse deltas), XInput, HIDMaestro mapping/state and masking service. |
| `tests/Bread.Application.Tests` | `net10.0-windows10.0.26100.0` | 119 xUnit tests for `BreadHost`, analog runtime wiring/loop lifecycle, selected-slot runtime routing and slot assignments, multi-device assignment/routing, overlap resolution, device layers and controller test frame/attribution publishing, mouse movement events and coalescing, mapping persistence/runtime wiring, composition library/import/export/preview and runtime fallback, trajectory playback/trigger/cancel wiring, timeline recording/export, macro library/scheduler/recorder/cancellation wiring, settings service load/save/live host application/host-options composition/restart detection, translation pause/release and emulation-stop reset, polling, logging and loaders. |
| `tests/Bread.Desktop.Tests` | `net10.0-windows10.0.26100.0` | 280 xUnit tests for view models, Visual Mapper live highlighting/mapping/persistence (keyboard, mouse, controller, stick X/Y, full-rotation targets, layout correction, undo/redo, clipboard, conflicts), mapping contexts and profile composition (groups, analogue configurations, inheritance preview, exchange), multi-device Devices page assignments/groups/configurations/share gating, Controller Testing Studio view model (readouts, highlighting, attribution, recording/replay/export), editing-target selection and discard prompts, Presets↔profile copying, preset validation/change summary/reset and JSON exchange, About page, Analog Lab view model, Trajectory editor view model, Timeline view model, Macro Studio view model, Settings view model validation/startup-first save/rollback/hotkey entry points/hotkey status and live diagnostics interval, drivers and visual models. |

### Runtime flow

```text
WPF client (App.xaml.cs -> BreadHost.CreateDefault -> MainViewModel)
       |
       v
BreadHost (composition root, device/profile polling, diagnostics)
       |
       +--> RawInputMonitor (dedicated thread, message-only window)
       |       InputEventArgs -> InputManager -> InputStateStore
       |                                        |
       |                                        v
       |                                  Splitter pipeline
       |                                  (bounded channel, SOCD,
       |                                   chords/toggles/macros,
       |                                   watchdog/reconnect)
       |                                        |
       |                                        v
       |                                  EmulationManager (up to 4 slots)
       |                                        |
       |                                        v
       |                                  HidMaestroBus / HidMaestroGamepad
       |                                  (virtual Xbox 360 controllers)
       |
       +--> XInputGamepadSource (16 ms polling, first connected slot)
       |       -> GamepadInputSnapshot -> InputStateStore
       |
       +--> MappingExecutor (active profile of the selected slot + InputStateStore)
               -> buttons/d-pad/triggers -> selected slot ControllerOutputService
               -> axis intents -> AnalogControlRuntime
               -> WindowsKeyboardOutput (gamepad -> keyboard, SendInput)
       +--> AnalogControlRuntime (host 8 ms loop + Raw Input mouse deltas)
               -> AnalogMotionEngine / AnalogSourceArbiter
               -> software calibration (response curves, boundaries)
               -> ControllerOutputService ("analog-motion") -> selected slot IVirtualGamepad
```

#### Pipeline modes and tradeoffs

| Mode | Discrete queue | Movement queue | Stuck-key timeout / sweep | Tradeoff |
| --- | --- | --- | --- | --- |
| `Synchronous` | none (inline, config compatibility values 64/64) | none | 10 s / 1 s | Lowest, deterministic latency; translation and output run on the capture callback thread, so a slow gamepad call can delay Raw Input delivery. Use for troubleshooting. |
| `Asynchronous` | 2048 | 64 | 10 s / 1 s | Balanced default. Decouples capture from translation; under overload discrete state is reconciled (latest state wins, intermediate taps collapsed) and excess mouse movement is dropped and counted. |
| `Performance` | 4096 | 256 | 5 s / 250 ms | Largest queues absorb bursts of rapid input; worst-case queueing latency is higher if the worker stalls. |
| `LowLatency` | 64 | 16 | 2 s / 100 ms | Smallest queues and fastest watchdog. Under overload, transitions are reconciled sooner (collapsing intermediate presses) and movement is dropped more aggressively. |
| `Conservative` | 512 | 32 | 30 s / 2 s | Long timeout avoids false stuck-key releases for slow or unusual input, at the cost of holding a genuinely missed key-up longer. |

`FullMode`/`DropOldest` is retained only for configuration compatibility and no longer selects channel eviction behavior; all asynchronous modes use write-drop plus per-key reconciliation.

- **Physical gamepads:** `XInputGamepadSource` applies standard stick deadzones (7849 / 8689) and a trigger threshold of 30, then emits change-only snapshots using semantic IDs (`Pad.FaceSouth`, `Pad.DPadUp`, `Pad.LeftTrigger`, `Pad.LeftStickX`, …). The hardware backend uses `xinput1_4.dll`; no extra driver is needed.
- **Virtual controllers:** `HidMaestroBus` owns one shared `HMContext`, loads bundled profiles and creates controllers through `IVirtualGamepad` / `IXInputBus`. `HidMaestroGamepad` submits state on an 8 ms pump with 100 ms keep-alive; pump failures mark the slot invalidated and raise `Disconnected`. `HidMaestroOutputTester` drives deterministic hardware test patterns.
- **Application host:** `BreadHost` owns `InputStateStore`, `ActiveMappingProfile`, `MappingProfileStore` and `MappingExecutor`. It wires keyboard input updates and gamepad snapshots to the executor, re-applies state when emulation starts, and resets outputs on stop/shutdown. Its API includes `Start`/`Stop` (capture), `StartEmulation`/`StopEmulation`, preset/profile/mapping save/reload, game-profile override handling, output test controls, diagnostics and state-change notifications.
- **Threading/testability:** WPF events marshal to the dispatcher and run synchronously when no WPF `Application` exists, so all view models are testable headlessly. Tests inject fake gamepad readers, keyboard output and time sources; automated tests never send real keystrokes.

### Bundled 3D models

OBJ meshes and `info.json` metadata are bundled under `src\Bread.Desktop\Assets\Models` for Keyboard, XboxOne, DualSense and Mouse. The mapper maps model bindings to semantic control IDs; controller control codes are stable non-zero FNV-1a hashes of semantic IDs. Live highlighting resolves semantic IDs first and falls back to native codes, keeping highlights consistent across Xbox and DualSense layouts. The Mouse model is a credit-only reference asset (`info.json` records author CaptGalaxyStar and the source page; the original source supplied no explicit licence text). It is bundled in `Assets\Models\Mouse`; the app has no runtime dependency on `_REFERENCES/`.

## Validation status

Bread pre-release has been validated on Windows 11 with the following results:

- **Automated (unit/mocked):** Release build completes with **0 warnings and 0 errors**; **996 tests pass** (`Core 513`, `Application 119`, `Infrastructure 84`, `Desktop 280`). Phase 1 coverage includes contributor output merging, mapping schema v1→v2 migration/validation/editor rollback, priority conflict resolution and stick axes, async Splitter backpressure reconciliation/movement isolation/device removal/shutdown, and Raw Input duplicate/malformed packet handling. These use fakes and synthetic events; they are not hardware verification. Phase 2 coverage includes mapping schema v2→v3 migration with default analog settings and per-game/per-backend override persistence/validation, stick X/Y mapper targeting and highlights, software calibration (center/range/invert/deadzone/anti-deadzone/sensitivity/saturation/response curves, circular vs square boundaries, trigger threshold), response curve parsing/preview, source arbitration modes/priorities/weights, deterministic `AnalogMotionEngine` commands and timestamp rejection, bounded mouse-to-stick processing (smoothing, acceleration, ADS/hip-fire, temporary sensitivity, raw mode, center decay), host-owned analog update loop lifecycle and idle decay, Raw Input relative mouse deltas, and Analog Lab view model persistence/validation/live refresh. Phase 3 coverage includes deterministic circular-motion synthesis (shortest/clockwise/counter-clockwise arcs, radial center transitions, easing/timing modes, bounded queueing/replacement/cancellation interruption, SOCD interaction, enable-key held/toggle gating, full 360° rotation and cancellation), circular/full-rotation preset persistence and legacy Off defaults, Visual Mapper full-rotation semantic targets, runtime calibration/normalization behavior in On and Off states including square boundaries, immediate cancel/center on stop/device removal/profile/preset change/dispose, opt-in bounded diagnostics, shared Presets/Visual Mapper editor persistence, protected-preset read-only behavior, desktop diagnostics toggle, and slot-card circular state plus live stick preview. Phase 4 coverage includes the mouse control catalog and layout overrides, keyboard/mouse shared validation and conflict handling, mapping profile document schema v4 with selected slot/slot-profile assignments/mouse layout and legacy migration, preset/profile conversion preserving mouse mappings/chords/circular settings, `MouseToGamepad` execution and per-mouse analog movement (bounded coalescing and state filtering), selected-slot runtime routing, `BreadHost` slot assignment and selected-slot persistence, Visual Mapper mouse device selection/live filtering/vector readout, three-model visibility (wide shows all three, narrow switches source), mouse-to-stick movement mapping, binding list search/filters, copy/paste, undo/redo, clear-all confirmation, conflict preview, layout correction, Presets target selection and preset↔profile copy commands with discard confirmation and rollback, About page links/credits/notices, and MainViewModel target propagation. Phase 5A preset-architecture coverage includes immutable built-in presets with deep cloning/comparison, detailed validation diagnostics (blocking errors versus advisory warnings), preset XML schema 2 with v1 migration, DTD rejection and future-version rejection, atomic repository saves with backup retention and recovery, and versioned JSON export/import with duplicate renaming, invalid-preset skipping and malformed/future-format rejection. Phase 5B game-profile coverage includes priority/tie-break/slot-aware `ProfileResolver` selection, executable-path and launcher matching, per-slot host switching with base-preset restoration, external-preset fallback to the presets directory and named preset, profile JSON/YAML extended-field round trips with future-schema rejection, validation errors versus warnings, atomic saves/backup recovery and the Game Profiles view model's extended fields and save blocking. Phase 5C mapping-context coverage includes the pure `MappingContextResolver` (modifier-held override and restore, priority ordering and same-priority diagnostics, disabled context mappings blocking inherited sources, application-state activation only when all required states are present), `MappingContextController` toggle edge detection with cancel/focus-loss/deactivate reset, profile context validation, mapping-profile schema 5 round trip with legacy schema 4 loading without contexts, `MappingExecutor` context switching releasing stale outputs, host wiring for live modifier/toggle/application-state contexts with cancel, focus-loss and emulation-stop restoration, and the Visual Mapper context editor view model (add/remove, field edits, modifier parse errors, mapping add/replace/remove, live active-context/effective-mapping readout, undo/redo and persistence). Phase 5D profile-composition coverage includes reusable mapping-group and analogue-configuration libraries, single-parent chain resolution with group ordering and own-mapping overrides, disabled child mappings blocking inherited sources, group-conflict warnings and missing/circular reference diagnostics, analogue configuration inheritance (nearest ancestor wins, otherwise inline calibration is deep-cloned and validated), mapping-profile schema 6 round trip with legacy schema 1-5 migration, versioned `bread-mapping-composition` exchange with legacy import, comparison, `.bak` backup and corrupt-main recovery, host runtime fallback to the authored profile on composition errors, and the Visual Mapper composition view model (group/analogue create-edit-save-remove, assignment/reordering, parent and analogue selectors, preview diagnostics, export/compare/import/backup status handling). Phase 6A trajectory coverage includes waypoint/Bezier/duration validation, transforms, sampling bounds, deterministic playback directions/loop/triggers, interrupt/cancel keys, replacement and reset cessation, atomic trajectory library save/backup recovery and JSON exchange rejection, host playback/cancellation wiring across emulation stop, profile/preset changes and dispose, and the Trajectory editor view model (draft edits, transforms, templates, validation errors, save/delete/confirm, manual play and cancel). Phase 6B timeline coverage includes explicit opt-in recording, bounded capacity/duration eviction and non-blocking drop accounting, category/device/input/control/profile/search filtering, redacted vs device-identifier JSON export and cap enforcement, host start/stop/clear/export wiring, and the Timeline view model filter/selection/export states. Phase 6C macro coverage includes macro/step validation and duration limits, 30 s capped recording with dropped-step accounting, scheduler concurrency limits, repeat bounds, pause/resume/cancel and scope/trigger semantics (Press/Toggle/Hold), library atomic save/backup recovery and JSON upsert/replace import validation, host cancellation on stop/profile/device/edit/delete/dispose with key release, and the Macro Studio view model draft/step editing, recording, save/delete/duplicate, library exchange, active-run actions and command gating. Phase 7 coverage includes multi-device assignment validation and stable device identities, explicit sharing/exclusive rules, group and configuration atomic assignment, schema-7 round trips with legacy schema-6 loading and future-schema rejection, host routing/overlap resolution and per-device mapping layers, composition schema-2 exchange, the Devices page view model, controller test frame/state-reader/update-rate/bounded-recorder/simulated-replay/report-exporter behavior, host attribution for visual and preset sources, and the Controller Testing view model readouts, highlighting, recording/replay/export gating and slot lifecycle. Phase 8 coverage includes settings schema validation (ranges, theme/language, unknown hotkey actions, duplicate/invalid chords), canonical hotkey parsing/normalization and conflict equality, default values, settings store round trip, atomic save with `.bak` creation and corrupt-main backup recovery, fail-closed recovery to defaults, `SettingsService` live host application (dead zone, automatic switching, profile poll interval), restart detection, host-options composition from persisted performance settings, `BreadHost.SetTranslationPaused`/`SetAutomaticProfileSwitching`/`SetGameProfilePollIntervalSeconds` and emulation-stop pause reset, startup registration ordering (registry first, abort on registry failure, rollback on save failure), hotkey entry points (toggle window/emulation, pause/resume, emergency stop, preset/slot stepping, masking/cancel errors), capture-off startup, and live diagnostics interval updates. These use fakes, synthetic events and view-model tests; they are not hardware verification.
- **Desktop UI:** 3D Visual Mapper rendering, layout selectors, mapping summary, `Clear mapping`/`Save profile` actions and profile persistence were smoke-tested in earlier phases. All navigation pages (including Visual Mapper, Presets and About) are opened and checked in the real Desktop app at the end of Phase 4; no crash log was written. Phase 5A re-checked the real Desktop Presets tab with a fresh data folder: reset-to-saved disabled on the built-in preset, JSON exchange path and import/export buttons present, change summary showing the built-in read-only state, and existing preset editor controls intact. Phase 5B re-checked the real Desktop Game Profiles tab: adding a profile exposed Priority, Slots, Executables and Launchers editors plus live Validation diagnostics (0 errors, 2 warnings for a new profile with no targets or preset). Phase 5C re-checked the real Desktop Visual Mapper tab with a fresh data folder: the Mapping contexts card exposes Add/Remove context, Selected context fields, Context mappings editor and Live context/Effective mappings/Resolution diagnostics readouts; **Add context** created `Context 1` (Hold modifiers on LeftAlt, priority 10), **Save profile** persisted `schemaVersion: 5` with a non-empty `contexts` array to `mapping_profiles.json`, and no crash log was written. Phase 5D re-checked the real Desktop Visual Mapper tab with a fresh data folder: the Profile composition card exposes mapping group library/editor, assigned groups, parent/analogue selectors, analogue configuration editor, resolved composition preview with diagnostics, and file exchange controls; **New group** then **Save group** persisted a `mappingGroups` entry at `schemaVersion: 6` to `mapping_profiles.json`, **Export** wrote the `bread-mapping-composition` schema-1 wrapper to the default path, **Compare** reported no differences, **Backup profiles** created `mapping_profiles.json.bak`, and no crash log was written. Phase 6A checked the real Desktop Trajectories tab: the page renders the waypoint editor, transforms, templates, activation/trigger controls, library and exchange controls, and playback status. Phase 6B checked the real Desktop Timeline tab: Start/Stop/Clear/Export, category/device/input/control/profile filters, search and the empty state render and respond. Phase 6C checked the real Desktop Macros tab with a fresh data folder: Start recording shows REC and recording state, Stop with no input reports zero captured steps, Add step appends rows, Save macro writes `macros.json` and reports `1 saved macro`, Duplicate creates an unsaved copy and a second Save reports `2 saved macros`, Export macro library writes `bread-macros.json`, and Delete opens the `Bread` confirmation dialog and removes the selected macro (`1 saved macro` remains); no crash log was written and the temporary data/export files were removed after verification. Phase 7 checked the real Desktop Devices and Controller Testing tabs with a fresh data folder. The Devices tab rendered the add-device card (slot, device, layer, Shareable, Add device), per-slot assignment cards with empty state, Device groups (named group field, device checklist showing connected keyboards/mice, Assign groups to slot) and Reusable assignment configurations controls. The Controller Testing tab rendered the slot selector, controller identity, `LIVE` badge, update rate, connection status, 3D Xbox controller view, Selected control panel, virtual output rows, raw/normalized stick and trigger axes, active physical inputs, physical-vs-virtual comparison, attribution table, recording/cancel/clear controls, simulation-only replay controls and JSON/Markdown export paths with Browse/Export buttons. Start recording then Stop with no live physical input (emulation stopped, synthetic input not observed by Raw Input capture) completed with zero events and kept replay disabled; **Export JSON** and **Export Markdown** wrote the generated report files to the chosen temporary paths. No crash log was written in the real or isolated profile. Phase 8 checked the real Desktop app with a fresh real user profile (real `%LocalAppData%\Bread` and HKCU `Run\Bread` were absent before and cleaned/restored after): the Settings page rendered Save settings/Revert edits, the Settings file path, General, Performance, Input, Game profiles, Diagnostics and Global hotkeys sections; saving an out-of-range input queue (15) was rejected with `Input queue capacity must be between 16 and 65536.` and no `settings.json` or registry value was written; saving a valid form (Light theme, dead zone 4, diagnostics refresh 750 ms, queues 4096/128, stuck timeout 12 s, `alt + ctrl + f9` normalized to `Ctrl+Alt+F9`, `Ctrl+Alt+F10`) wrote schema-1 `settings.json`, reported `Performance changes take effect the next time Bread starts.` and `2 global hotkey(s) active.`, and switched the theme live to Light then back to Dark; `Ctrl+Alt+F10` hid and restored the window, `Ctrl+Alt+F9` started emulation and a second press stopped it; with Close to tray enabled the close button hid the window while the process stayed alive and `Ctrl+Alt+F10` restored it; launching a second `Bread.exe` exited with code 0 and restored the hidden primary window; toggling Start with Windows on/off wrote and removed the quoted `Bread.exe` value under HKCU `Run` matching the settings file; Start minimized relaunched the app hidden in the tray, `Ctrl+Alt+F10` restored the window, and the Settings page showed persisted values and checks after restart; the final close exited with code 0 and no crash log was written. The real profile and registry value were restored to their previous absent state.
- **Real hardware:** HIDMaestro driver installation, virtual Xbox 360 controller creation/teardown, physical XInput gamepad input/highlighting, bidirectional runtime mappings (`keyboard → virtual gamepad` and `gamepad → SendInput keyboard`) and mapping persistence were verified manually on real devices.
- **Not validated / pending:** Phase 4 mouse model live reading against physical mice (button/wheel highlighting, movement vector, multi-mouse identity, reconnect persistence), mouse-to-stick movement feel and selected-slot runtime routing with real controllers/games have not been validated on real hardware; automated coverage uses synthetic mouse/keyboard snapshots and view-model calls (`Raw Input` does not observe `keybd_event`-style synthetic injection). Phase 1 pipeline latency targets (8 ms stick pump, ≤8 ms added processing delay), stale-event/focus-loss/disconnect behavior under real load, and the new diagnostics counters have not been measured on real hardware/games. Phase 2 analog output, calibration curves, mouse-to-stick feel, arbitration under real gameplay and the Analog Lab page's interactive XAML layout have not been validated on real hardware; all analog verification so far is software/mock simulation and makes no hardware-calibration claim (calibration is software-only by design). Phase 3 circular arcs, easing feel, enable-key timing, full-rotation feel and slot-card previews under real gameplay/hardware have not been validated with a physical controller or in a game; automated/UI verification uses deterministic timestamps and fakes. Phase 5 mapping-context activation in live gameplay (held-modifier layers, toggle chords and application-state layers with real window focus changes) and composed-profile runtime behavior on real controllers/games have not been validated on hardware; their automated coverage uses synthetic input snapshots and host fakes. Phase 5B game-profile matching against real executable paths/launcher processes has only been exercised with synthetic process snapshots. HID masking integration with a real helper is pending. The public `mattruggio/hidshim` project uses a per-game proxy-DLL/INI model rather than the CLI protocol expected by the Masking page, so that page remains an experimental adapter until a compatible helper or a real-hidshim integration is added. Phase 7 multi-device routing, exclusive/shared assignments, device groups/configurations and per-device layers have not been exercised with real keyboards/mice across live gameplay, and the Devices page add/remove/group/configuration actions were only verified by automated view-model/host tests (the real-app pass used an empty fresh profile with connected devices listed by capture). Controller Testing recording/replay with live physical frames, real virtual-controller update frequency/latency measurement, 3D highlighting and physical-input attribution against real controller output, and hardware report comparisons remain pending a hardware session; the real-app pass exercised the page render, empty-state/zero-event recording behavior and JSON/Markdown export, while frame/highlight/recording behavior is covered by synthetic frame tests. Phase 8 tray icon visuals and tray context-menu item interaction were not clicked/mouse-verified in the real notification area (hide/restore via tray behavior, hotkeys, single-instance activation, Start minimized, theme application and Run-key registration/removal were verified); actual Windows sign-in launch from the Run key, hotkey conflicts with third-party software, and global hotkeys over elevated/secure-desktop windows remain pending a manual system session. `Bread.Launcher` remains a placeholder.

## Troubleshooting

- **Emulation will not start / driver missing:** use **Install driver** and accept UAC. If it still fails, run `Bread.exe` as administrator and read the Activity log. The elevated helper can also be run directly:
  ```powershell
  .\src\Bread.Desktop\bin\x64\Release\net10.0-windows10.0.26100.0\Bread.exe --install-driver
  $LASTEXITCODE
  ```
- **Mappings do not fire:** mappings only execute while emulation is running; start emulation after saving the profile. Releasing emulation releases all produced outputs.
- **Gamepad mappings do not reach an elevated game:** run Bread at the same privilege level as the target, or lower the target's elevation if appropriate.
- **No physical controller highlighting:** confirm the controller appears in `joy.cpl`, close other remappers (Steam Input, reWASD, DS4Windows, x360ce, etc.), and check that capture is running.
- **Unexpected UI exception:** check `%LocalAppData%\Bread\bread-crash.log` and the Activity log.
- **Reset saved data:** close Bread and remove or back up the relevant file under `%LocalAppData%\Bread` (`splitter_presets.xml`, `game_profiles.yaml`, `mapping_profiles.json`, `settings.json`, or `hidshim\rules.json`). If `settings.json` is invalid, rename it and Bread recovers from `settings.json.bak` or defaults.
- **A global hotkey does not fire:** another application may already own the chord. The Settings page shows which registered and which failed with the Windows error; change the chord and save again. Global hotkeys are disabled while the **Enable global hotkeys** checkbox is off.
- **Bread stays in the tray after clicking the close button:** **Close to system tray** is enabled in Settings (default). Restore with the tray icon/double-click, the **Show / hide window** hotkey if bound, or by launching Bread again; use **Exit** in the tray menu to quit for real.

## Credits and acknowledgements

Bread is a clean-room rewrite; the projects under `_REFERENCES/` were used for research, architecture, UI/UX and asset study. `_REFERENCES/` is gitignored and not required at runtime. Thanks to:

### Reference projects

- **[3D Controller Overlay +](https://github.com/Khyretos/3dco-plus)** — MIT License, Copyright (c) 2024 Larf and 2024–2026 Khyretos (fork maintainer). A continuation of **[3D Controller Overlay](https://github.com/larfingshnew/3d-controller-overlay)** by **Larf**. Bread's bundled Keyboard, Xbox One and DualSense OBJ models and `info.json` metadata come from its model assets. Model credits preserved from the metadata: Xbox One and DualSense models credit **Larf**; the DAT Keyboard model credits **DAT** ([@gitardat](https://www.youtube.com/@gitardat), [@mikudatomusic](https://www.youtube.com/@mikudatomusic)). The bundled mouse model is credited to **CaptGalaxyStar** ([source page](https://www.cgtrader.com/items/6950150/download-page)); it is a credit-only reference model redistributed with author credit because the original source supplied no explicit licence text.
- **Mouse 3D model** by **CaptGalaxyStar** — credit-only reference model under `src\Bread.Desktop\Assets\Models\Mouse` with author and source recorded in `info.json`; the original source page supplied no explicit licence text.
- **[Gamepad Mapping](https://github.com/Maxim00191/Gamepad-Mapping)** — MIT License, Copyright (c) 2026 Maxim (Maxim00191). Reference for visual gamepad mapping and template/profile organization.
- **[Karabiner GUI](https://github.com/calkes314/KarabinerGUI)** — MIT License, Copyright (c) 2026 Calum Kessler. Reference for interactive keyboard editor interaction and visual layout handling.
- **[Xbox 360 SVG Controller](https://github.com/ChetasLua/xbox360-svg-controller)** — MIT License, Copyright (c) 2026 Chetas Lua. Reference for controller visuals and button/travel presentation.
- **[PadForge](https://github.com/hifihedgehog/PadForge)** — Creative Commons Attribution-NonCommercial-ShareAlike 4.0 International, Copyright (c) 2025–2026 PadForge Contributors. Used as an architecture and virtual-controller design reference; no PadForge source or assets are bundled with Bread.
- **[Controller2Key](https://github.com/applepiget/Controller2Key)** — by applepiget. Reference for controller-to-keyboard mapping workflows; the reference snapshot had no license file, and no source code or assets were copied into Bread.
- **keyboard-main** — interactive Three.js/Vite 3D mechanical keyboard reference (no upstream metadata was recorded in the reference snapshot; its bundled `img2threejs` skill references [hoainho/img2threejs](https://github.com/hoainho/img2threejs)). Used for keyboard visual/interaction reference only; no code or assets were copied into Bread.

### Runtime and build dependencies

- **[HIDMaestro](https://github.com/hifihedgehog/HIDMaestro)** — MIT License, Copyright (c) hifihedgehog and contributors. `HIDMaestro.Core.dll` is vendored under `third_party\HIDMaestro` with its license and third-party notices (including usbip-win2 notices) copied to the build output. Bread uses HIDMaestro to create virtual Xbox 360 controllers.
- **[WPF-UI](https://github.com/lepoco/wpfui)** — MIT License, Copyright (c) lepoco and contributors. NuGet package version 4.3.0 powers the Fluent window, navigation, controls and theming.
- **Microsoft.Extensions.Logging / DependencyInjection abstractions** — MIT License, NuGet packages.
- **xUnit and Microsoft.NET.Test.Sdk** — test-only dependencies under their respective licenses.
- **hidshim** by Matt Ruggio — [mattruggio/hidshim](https://github.com/mattruggio/hidshim), MIT License, Copyright (c) 2026 Matt Ruggio. Optional external masking tool, not bundled and not CLI-compatible with Bread's current Masking adapter.
- **Windows Raw Input, XInput (`xinput1_4.dll`) and `SendInput`** — built-in Windows APIs.

### Product attribution

Bread itself is a clean-room rewrite inspired by the original **Keyboard Splitter** application. The app icon was provided by the project owner (`_ASSETS\icon.jpg`).

## License

Third-party components retain their respective licenses and notices. See `third_party\HIDMaestro\LICENSE` and `third_party\HIDMaestro\THIRD-PARTY-NOTICES.txt`, plus the NuGet package licenses restored with the solution.
