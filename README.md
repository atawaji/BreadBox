# Bread - Virtual controllers for Windows 11

**Pre-release**

Bread turns physical keyboards, mice and XInput gamepads into virtual Xbox 360 controllers on Windows 11. It combines a low-latency Raw Input capture and translation pipeline, virtual controllers backed by HIDMaestro, a native WPF-UI desktop client, and an interactive 3D Visual Mapper for inspecting live input and creating bidirectional keyboard/gamepad mappings.

Bread is a clean-room .NET 10 rewrite inspired by the original Keyboard Splitter and is currently in pre-release. The UI-agnostic Core and Infrastructure layers can be reused independently of the WPF client.

## Highlights

- **Keyboard and mouse to virtual controller:** map up to four slots of physical keyboards and mice to HIDMaestro virtual Xbox 360 controllers.
- **Physical XInput input:** poll a real XInput gamepad for live visual feedback and gamepad-to-keyboard mappings through `xinput1_4.dll`.
- **Interactive 3D Visual Mapper:** native WPF `Viewport3D` models of a compact keyboard (no numpad) and controller (Xbox/DualSense), with orbit/pan/zoom, hover, selection, mapped-control highlights and live hardware highlighting including proportional trigger and stick travel.
- **Bidirectional runtime mappings:** while emulation is running, keyboard-to-gamepad mappings drive the first virtual controller and gamepad-to-keyboard mappings synthesize keys through `SendInput`.
- **Preset system:** legacy-compatible UTF-16 XML presets with buttons, triggers, axes, D-pad and custom functions, plus SOCD cleaning, chords, toggles, timed macros, a stuck-key watchdog and automatic device reconnect.
- **Game profiles:** automatically switch presets based on the running foreground/background process list.
- **Diagnostics and activity log:** live pipeline counters, Raw Input statistics, masking status, crash log and an in-app ring-buffer activity log.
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
- Starting emulation without the driver shows an actionable status message instead of failing silently.

### Presets

The Presets page edits the legacy-compatible preset list and bindings:

- The built-in `default` preset is always present, is never written to disk and is restored on load.
- Standard bindings cover buttons, triggers, axes, D-pad and custom functions.
- Advanced entries include SOCD mode (`None`, `Neutral`, `LastInputWins`, `FirstInputWins`), chords, toggles and timed macro steps.
- Create, rename, duplicate, delete, save and reload presets with validation and status feedback. Changes immediately refresh slot and game-profile pickers.

### Game Profiles

Create profiles that associate a process name with a preset or external preset file, enable/disable them, apply/deactivate manually, and save or reload. Bread polls running processes (2 seconds by default) and automatically applies a matching profile until that process exits. The active profile name is shown in the header.

### Diagnostics and Activity Log

The Diagnostics page shows a live snapshot of capture/emulation state, active profile, slot count, pipeline mode and channel counters (queued/processed/dropped, backpressure and movement drops, reconciled events, queue high-water mark), capture and translation-to-output latency (average/p95/max), stuck-key/reconnect/macro counters, Raw Input counters (including duplicates filtered and malformed packets), and masking availability. The collapsible **Activity log** in the status area shows timestamped color-coded host and UI messages (latest 400 entries) and can be cleared.

### Visual Mapper

The Visual Mapper renders real bundled 3D models natively with WPF `Viewport3D` (no extra graphics package):

- Switch **Controller Layout** (Xbox/DualSense); the scene rebuilds with the matching model. The 3D keyboard model is the bundled compact board with no numpad, so the ANSI/ISO selector is hidden until matching full-size and ISO models exist.
- Orbit with left-drag, pan with right-drag, zoom with the wheel, and use **Reset view** to restore the camera.
- Hover and select keyboard keys or controller controls to inspect them; mapped controls remain highlighted.
- With capture running, physical keyboard keys and XInput gamepad inputs highlight the equivalent control using layout-independent semantic IDs. Analog triggers and sticks reflect proportional travel.
- Click **Map K→G**, pick a keyboard key and then a controller control; click **Map G→K**, pick a controller control and then a keyboard key. Wrong-side clicks show a status error; **Cancel** returns to idle.
- Click **Detect input** and press any physical key or controller button to use it as the source; this also binds keys missing from the compact 3D model, such as numpad keys (when the keyboard backend reports them).
- Selecting a controller stick targets one axis at a time: use the **Stick target axis** selector to choose X or Y before clicking a stick. Both axes are tracked independently (`Pad.LeftStickX/Y`, `Pad.RightStickX/Y`), mapped highlights cover either axis, and **Clear mapping** removes only the mapping for the selected axis.
- The inspector shows the mapping summary and the selected/mapped target. **Clear mapping** removes the selected mapping, the clear-all action removes all mappings from the profile, and **Save profile** validates and atomically writes the profile to disk.

Mappings are stored in `%LocalAppData%\Bread\mapping_profiles.json` (document schema version 3, adding analog calibration, arbitration, mouse-to-stick configuration and per-game/per-backend overrides) with stable semantic IDs such as `Key.S`, `Pad.FaceSouth`, `Pad.LeftStickX` and `Key.K`. Legacy schema-1/2 documents are upgraded on load with default analog settings, missing target semantic IDs are filled from labels, and newer document schema versions are rejected instead of being overwritten. Invalid mappings are rejected before saving; a missing or corrupt file falls back to an empty default profile.

### Analog Lab

The **Analog Lab** page tunes the active mapping profile's software analog pipeline and shows live output:

- **Software calibration:** choose a scope (**Default (all backends)** or a per-backend override such as `hidmaestro`) and an axis or trigger. Edit center, range min/max, inversion, deadzone, anti-deadzone, sensitivity, saturation, response curve, stick radial deadzone/anti-deadzone and circular/square boundary mode, or trigger threshold. Calibration is explicitly **software-only**: it transforms values inside Bread before they reach the virtual controller and never changes physical device firmware or Windows calibration. Per-backend overrides can be removed to fall back to the default calibration.
- **Calibration laboratory:** enter a raw sample and compare normalized input, circular-boundary output, square-boundary output and the selected boundary's output side by side. This is a software simulation of the calibration math, not a hardware measurement.
- **Response curves:** built-in `Linear`, `Exponential`, `Sqrt` and `Smooth` curves plus a `Custom` curve edited as `input,output; ...` control points (two or more, between 0 and 1, ascending input). Invalid text is reported inline and leaves the last valid curve applied. A sampled preview shows the curve shape.
- **Mouse to stick:** enable/disable, choose `Disabled`/`Raw`/`Processed` mode and target stick, tune X/Y sensitivity, multipliers, inversion, pixel deadzone, anti-deadzone, saturation, response curve, acceleration rate/exponent/ceiling and acceleration curve, smoothing, maximum X/Y speed, center decay, and separate hip-fire/ADS sensitivity. **Configuration scope** edits the profile default or a per-game override (game profiles appear automatically; the first edit creates an override, and **Remove game override** restores the default). **Simulate ADS** toggles hip-fire/ADS live, and temporary sensitivity can be applied with an optional duration or cleared.
- **Source arbitration:** per stick, choose `Priority`, `Blend` or `Exclusive` mode and set priorities/blend weights for Trajectory, Keyboard, Mouse and External sources. Defaults are Trajectory 300 > Keyboard 200 > External 150 > Mouse 100.
- **Live monitor:** while emulation runs, two stick visualizers and text readouts show calibrated output, raw 16-bit values, normalized input, the active owner/mode, and ADS/hip-fire state. The host-owned 8 ms analog loop advances center decay and scripted motion and republishes neutral frames after release.
- **Save profile** validates the whole mapping profile and persists all analog settings to `mapping_profiles.json`; validation errors are reported in the page status and activity log.

### Runtime mapping execution

While emulation is running, Bread evaluates enabled mappings in the active profile on every input-state change:

- **Keyboard → gamepad** mappings drive the first emulation slot's `IVirtualGamepad`. Buttons, D-pad and triggers write through the slot output service; stick-axis mappings and relative mouse movement feed the single `AnalogControlRuntime` pipeline instead of writing axes directly.
- **Analog pipeline:** `AnalogControlRuntime` combines mapped keyboard stick axes, mouse-to-stick output and typed `AnalogMotionEngine` commands through `AnalogSourceArbiter` (Priority/Blend/Exclusive per stick), applies software calibration (`AnalogCalibrationProfile` with axis/stick/trigger processing, response curves and circular/square boundaries) once, and publishes to `ControllerOutputService` under the `analog-motion` contributor. `BreadHost` owns the only update loop: while emulation runs it calls `Update`/`Publish` on an 8 ms `TimeProvider` timer with a monotonic timestamp; the engine and runtime never create threads or timers. Mouse deltas arrive from Raw Input and per-game mouse options are resolved by the active game profile name. Stopping emulation or disposing the host resets the pipeline and publishes neutral sticks.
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
| `splitter_presets.xml` | Presets used by controller slots | Legacy-compatible UTF-16 XML with `<preset_data>` / `<preset>` |
| `game_profiles.yaml` | Process-to-preset associations | YAML (`.yaml`/`.yml`) or JSON by extension |
| `mapping_profiles.json` | Visual Mapper profiles and mappings | JSON schema version 2 (v1 auto-migrated on load); camelCase; enum strings; atomic temp-file replace |
| `hidshim\rules.json` | Masking adapter rules and matched target PIDs | JSON generated by `HidShimMaskingService` |
| `bread-crash.log` | Unhandled WPF/task/AppDomain exceptions | Plain text, appended |

`_REFERENCES/` in the repository is development-only reference material. It is ignored by git and is not needed to build or run Bread; the 3D models Bread uses are bundled under `src\Bread.Desktop\Assets\Models`.

### Compatibility guarantees

- Persisted numeric values stay identical to the legacy application: `XboxButton` flags, `XboxTrigger` (`0x10000` / `0x20000`), `XboxAxis`, `XboxCustomFunction`, `FunctionType`, `SlotInvalidationReason` and `KeyState`. Raw Input flags are translated to the same logical key model.
- `splitter_presets.xml` remains UTF-16 XML with `<preset_data>` / `<preset>` and numeric attributes. The built-in `default` preset is always kept first, is not written to disk and is restored on load.
- Corrupt preset files are backed up to `splitter_presets_backup.xml` and reported through `PresetManager.LoadFailed`; affected slots are invalidated with `SlotInvalidationReason.Presets_Parse_Failed`.
- Older presets without SOCD, chords, toggles or macros load with legacy behavior (`SocdMode.None`, empty additional collections).
- Legacy v1 preset files can still be imported with `PresetUpgrader.GetUpgradedPresets`; presets can also be exported/imported as JSON with `PresetJsonSerializer`.
- Mapping profiles saved with document schema 1 upgrade to schema 2 on load (`priority` defaults to 0, missing semantic IDs are filled from labels). Profiles whose own `schemaVersion` is newer than 2 are preserved as-is; documents with a newer top-level schema version are rejected with `InvalidDataException`.

## Architecture

| Project | Target | Purpose |
| --- | --- | --- |
| `Bread.Core` | `net10.0` (AnyCPU) | Domain contracts, preset/game-profile models and stores, input manager, translation pipeline, SOCD/chord/toggle/macro engines, watchdog/reconnect, normalized input state, visual mapping models, mapping persistence and the runtime `MappingExecutor`. No UI or Windows-only dependencies. |
| `Bread.Infrastructure` | `net10.0-windows10.0.26100.0` (x64/ARM64) | Windows Raw Input monitor/parser, XInput physical-gamepad polling and mapping, HIDMaestro virtual Xbox 360 controllers, `SendInput` keyboard output, optional hidshim-compatible masking adapter and diagnostics. |
| `Bread.Application` | `net10.0-windows10.0.26100.0` | `BreadHost` composition root, host options, diagnostics snapshot, in-memory `LogHub`, preset file loader, running-process source and mapping runtime/persistence wiring. |
| `Bread.Desktop` | `net10.0-windows10.0.26100.0` (x64 output) | WPF desktop client producing `Bread.exe`, built on WPF-UI 4.3.0: Fluent navigation shell with Controllers, Presets, Game Profiles, Masking, Diagnostics, Visual Mapper and Analog Lab pages. |
| `Bread.Launcher` | — | Reserved placeholder for a future launcher/elevation helper; not implemented. |
| `tests/Bread.Core.Tests` | `net10.0` | 304 xUnit tests for Core using fakes only, including calibration, response curves, arbitration, deterministic motion, mouse-to-stick and mapping execution. |
| `tests/Bread.Infrastructure.Tests` | `net10.0-windows10.0.26100.0` | 84 xUnit tests for Raw Input (including relative mouse deltas), XInput, HIDMaestro mapping/state and masking service. |
| `tests/Bread.Application.Tests` | `net10.0-windows10.0.26100.0` | 38 xUnit tests for `BreadHost`, analog runtime wiring/loop lifecycle, mapping persistence/runtime wiring, polling, logging and loaders. |
| `tests/Bread.Desktop.Tests` | `net10.0-windows10.0.26100.0` | 158 xUnit tests for view models, Visual Mapper live highlighting/mapping/persistence including stick X/Y targets, Analog Lab view model, drivers and visual models. |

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
       +--> MappingExecutor (active profile + InputStateStore)
               -> buttons/d-pad/triggers -> first slot ControllerOutputService
               -> axis intents -> AnalogControlRuntime
               -> WindowsKeyboardOutput (gamepad -> keyboard, SendInput)
       +--> AnalogControlRuntime (host 8 ms loop + Raw Input mouse deltas)
               -> AnalogMotionEngine / AnalogSourceArbiter
               -> software calibration (response curves, boundaries)
               -> ControllerOutputService ("analog-motion") -> first slot IVirtualGamepad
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

OBJ meshes and `info.json` metadata are bundled under `src\Bread.Desktop\Assets\Models` for Keyboard, XboxOne and DualSense. The mapper maps model bindings to semantic control IDs; controller control codes are stable non-zero FNV-1a hashes of semantic IDs. Live highlighting resolves semantic IDs first and falls back to native codes, keeping highlights consistent across Xbox and DualSense layouts.

## Validation status

Bread pre-release has been validated on Windows 11 with the following results:

- **Automated (unit/mocked):** Release build completes with **0 warnings and 0 errors**; **584 tests pass** (`Core 304`, `Application 38`, `Infrastructure 84`, `Desktop 158`). Phase 1 coverage includes contributor output merging, mapping schema v1→v2 migration/validation/editor rollback, priority conflict resolution and stick axes, async Splitter backpressure reconciliation/movement isolation/device removal/shutdown, and Raw Input duplicate/malformed packet handling. These use fakes and synthetic events; they are not hardware verification. Phase 2 coverage includes mapping schema v2→v3 migration with default analog settings and per-game/per-backend override persistence/validation, stick X/Y mapper targeting and highlights, software calibration (center/range/invert/deadzone/anti-deadzone/sensitivity/saturation/response curves, circular vs square boundaries, trigger threshold), response curve parsing/preview, source arbitration modes/priorities/weights, deterministic `AnalogMotionEngine` commands and timestamp rejection, bounded mouse-to-stick processing (smoothing, acceleration, ADS/hip-fire, temporary sensitivity, raw mode, center decay), host-owned analog update loop lifecycle and idle decay, Raw Input relative mouse deltas, and Analog Lab view model persistence/validation/live refresh.
- **Desktop UI:** 3D Visual Mapper rendering, layout selectors, mapping summary, `Clear mapping`/`Save profile` actions and profile persistence were smoke-tested; no crash log was written.
- **Real hardware:** HIDMaestro driver installation, virtual Xbox 360 controller creation/teardown, physical XInput gamepad input/highlighting, bidirectional runtime mappings (`keyboard → virtual gamepad` and `gamepad → SendInput keyboard`) and mapping persistence were verified manually on real devices.
- **Not validated / pending:** Phase 1 pipeline latency targets (8 ms stick pump, ≤8 ms added processing delay), stale-event/focus-loss/disconnect behavior under real load, and the new diagnostics counters have not been measured on real hardware/games. Phase 2 analog output, calibration curves, mouse-to-stick feel, arbitration under real gameplay and the Analog Lab page's interactive XAML layout have not been validated on real hardware or interactively smoke-tested; all analog verification so far is software/mock simulation and makes no hardware-calibration claim (calibration is software-only by design). HID masking integration with a real helper is pending. The public `mattruggio/hidshim` project uses a per-game proxy-DLL/INI model rather than the CLI protocol expected by the Masking page, so that page remains an experimental adapter until a compatible helper or a real-hidshim integration is added. `Bread.Launcher` remains a placeholder.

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
- **Reset saved data:** close Bread and remove or back up the relevant file under `%LocalAppData%\Bread` (`splitter_presets.xml`, `game_profiles.yaml`, `mapping_profiles.json`, or `hidshim\rules.json`).

## Credits and acknowledgements

Bread is a clean-room rewrite; the projects under `_REFERENCES/` were used for research, architecture, UI/UX and asset study. `_REFERENCES/` is gitignored and not required at runtime. Thanks to:

### Reference projects

- **[3D Controller Overlay +](https://github.com/Khyretos/3dco-plus)** — MIT License, Copyright (c) 2024 Larf and 2024–2026 Khyretos (fork maintainer). A continuation of **[3D Controller Overlay](https://github.com/larfingshnew/3d-controller-overlay)** by **Larf**. Bread's bundled Keyboard, Xbox One and DualSense OBJ models and `info.json` metadata come from its model assets. Model credits preserved from the metadata: Xbox One and DualSense models credit **Larf**; the DAT Keyboard model credits **DAT** ([@gitardat](https://www.youtube.com/@gitardat), [@mikudatomusic](https://www.youtube.com/@mikudatomusic)).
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
