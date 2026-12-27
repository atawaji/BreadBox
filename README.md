# Bread - Virtual controllers for Windows 11

Bread maps physical keyboards and mice to virtual Xbox 360 controllers. A clean-room
.NET 10 rewrite inspired by the legacy Keyboard Splitter, it contains a UI-agnostic backend
(Core + Infrastructure), an application composition root and a WPF desktop client.

> **Status:** active development. The backend and WPF client are functional and covered by
> 330+ tests, but the HIDMaestro driver and hidshim proxy integrations still need wider
> hardware validation (see [Known limitations and next steps](#known-limitations-and-next-steps)).

## Layout

| Project | Target | Purpose |
| --- | --- | --- |
| `Bread.Core` | `net10.0` (AnyCPU) | Domain contracts, preset and game-profile persistence, input management, translation pipeline, SOCD/chord/toggle/macro handling, watchdog/auto-reconnect and emulation orchestration. No UI or Windows-only dependencies. |
| `Bread.Infrastructure` | `net10.0-windows10.0.26100.0` (x64 / ARM64) | Windows Raw Input capture, HIDMaestro virtual Xbox 360 controllers, hidshim-style per-process HID masking and diagnostics. |
| `Bread.Application` | `net10.0-windows10.0.26100.0` | Composition root (`BreadHost`), host options, diagnostics snapshot, in-memory log hub, preset file loader and running-process source. |
| `Bread.Desktop` | `net10.0-windows10.0.26100.0` (x64 output) | WPF desktop client (`Bread.exe`) built on WPF-UI 4.3.0: Fluent shell with navigation pages for controller slots, preset editor, game profiles, HID masking rules, live diagnostics and the activity log. |
| `Bread.Launcher` | – | Reserved placeholder for a future launcher/elevation helper; nothing implemented yet. |
| `Bread.WinUI3` | – | Reserved placeholder (`Themes`, `ViewModels`, `Views`) for an optional WinUI 3 front end; not implemented yet. |
| `tests/Bread.Core.Tests` | `net10.0` | xUnit tests for Core using fakes only (no drivers or native DLLs required). |
| `tests/Bread.Infrastructure.Tests` | `net10.0-windows10.0.26100.0` | xUnit tests for the Raw Input parser/helpers, HIDMaestro state mapping, HIDMaestro gamepad state and HID masking service. |
| `tests/Bread.Application.Tests` | `net10.0-windows10.0.26100.0` | xUnit tests for the composition root, host defaults/polling, log hub and preset loader using the shared test doubles. |
| `tests/Bread.Desktop.Tests` | `net10.0-windows10.0.26100.0` | xUnit tests for all WPF view models (no window or dispatcher required). |

The solution file is `Bread.sln`.

## Build, test and run

```powershell
dotnet build Bread.sln -c Release
dotnet test Bread.sln -c Release --no-build

# Launch the WPF client (composes the real Windows host)
dotnet run --project src\Bread.Desktop\Bread.Desktop.csproj -c Release
```

`TreatWarningsAsErrors`, nullable reference types and implicit usings are enabled for all
modern projects through the root `Directory.Build.props`. The WPF project produces
`Bread.exe` together with `HIDMaestro.Core.dll` and the HIDMaestro license/notice
files in its output directory.

## Architecture

```
 WPF client (App.xaml.cs → BreadHost.CreateDefault → MainViewModel)
        │  commands + property changes, logs via LogHub
        ▼
 BreadHost (Application composition root, game-profile polling, diagnostics)
        │
        ├──────────────────────────────┐
        ▼                              ▼
 Raw Input monitor thread (IInputMonitor)
        │  InputEventArgs (per-device identity, never suppressed)
        ▼
   InputManager ──► Splitter (bounded channel, default capacity 2048, DropOldest)
        │                 │
        │                 ├─ per-slot mapping: buttons, triggers, axes, D-pad
        │                 ├─ SOCD cleaning (None / Neutral / LastInputWins / FirstInputWins)
        │                 ├─ chords, toggles and timed macros
        │                 └─ stuck-key watchdog + device auto-reconnect
        ▼
 EmulationManager (up to 4 slots, invalidation reasons preserved)
        │  IVirtualGamepad / IXInputBus
        ▼
 HidMaestroBus / HidMaestroGamepad (8 ms output pump, 100 ms keep-alive)
        │
        ▼
 HIDMaestro virtual Xbox 360 controller
```

Input translation runs by default on a dedicated worker reading a bounded channel, so the
Raw Input message thread never blocks on emulation. Pass
`SplitterOptions.ProcessInputSynchronously = true` for deterministic inline translation
(used by the legacy-style tests and available for troubleshooting). Pipeline counters are
exposed through `Splitter.Diagnostics`.

### Raw Input capture

`RawInputMonitor` owns a dedicated highest-priority thread with a message-only window
registered as `RIDEV_INPUTSINK | RIDEV_DEVNOTIFY` for keyboards and mice. Devices are
tracked by their Raw Input handle and interface path, so unplug/replug keeps the logical
`Keyboard_XX` / `Mouse_XX` strong name. The pure `RawInputParser` and `RawInputDevicePath`
helpers are unit-tested separately.

Raw Input cannot suppress input globally. `InputEventArgs.Handled` is informational only;
use the optional per-process HID masking described below when a game should not see the
physical keyboard and mouse. `RawInputMonitor.Diagnostics` exposes packet, event and device
counters.

### SOCD, watchdog and reconnect

- `Preset.SocdMode` selects `None` (legacy behavior), `Neutral`, `LastInputWins` or
  `FirstInputWins`. Cleaning applies to the X/Y/Rx/Ry axes and to the D-pad, including
  custom function bindings.
- The stuck-key watchdog synthesizes a key-up when a key stays logically pressed beyond
  `SplitterOptions.StuckKeyTimeout` (default 10 s). When the input monitor can report the
  physical key state (`IsPhysicallyDown`), keys that are physically released are released
  immediately and keys that are still physically held are never force-released.
- When an assigned keyboard or mouse is removed, the slot is invalidated with the existing
  `SlotInvalidationReason` and re-plugged automatically once all assigned devices are
  attached again. `Splitter.Diagnostics.PendingReconnectSlots` reports the pending state.

### Presets: chords, toggles and macros

`Preset` keeps the legacy `<button>`, `<trigger>`, `<axis>`, `<dpad>` and `<custom>` XML
entries and adds optional `<chord>`, `<toggle>` and `<macro>` entries:

```xml
<preset name="example" socd="LastInputWins">
  <chord button="8192" keys="LeftControl,Q" />
  <toggle button="16" />
  <macro key="M" toggle="true">
    <step function="Button_A" hold="40" delay="10" />
    <step function="Left_Trigger" hold="25" />
  </macro>
  <!-- Tab is the toggle key from the toggle entry; M is the macro key -->
</preset>
```

Keys reserved by a chord, toggle or macro are not translated through the regular
bindings. Macros run asynchronously with `TimeProvider` delays and are cancelled on
emulation stop or disposal. Presets can also be exported/imported as JSON through
`PresetJsonSerializer`.

### Game profiles and HID masking

- `GameProfile` / `GameProfileStore` associate process names with a preset name or an
  external preset file. Stores load and save JSON or YAML (`.yaml`/`.yml`).
- `IHidMaskingService` applies per-process hiding rules. `HidShimMaskingService` writes a
  JSON configuration with the rules and matching running process ids, then invokes a
  hidshim-style proxy (`apply --config "{config}"` / `clear --config "{config}"` by
  default). The proxy executable is resolved from `HidShimOptions.ExecutablePath`,
  `HIDSHIM_PATH`, the application directory, the current directory or `PATH`
  (`hidshim.exe`). Without a proxy the service still stores rules and reports
  `IsAvailable == false`.

### HIDMaestro backend

`HidMaestroBus` owns one shared `HMContext`, loads the bundled default profiles and creates
controllers through the existing `IXInputBus` / `IVirtualGamepad` abstractions. Each slot
uses a durable identity key (`bread-slot-{N}` by default) so the virtual
controller keeps its device paths across restarts. `HidMaestroGamepad` mirrors the
Xbox 360 state thread-safely and publishes it on a dedicated pump thread (8 ms cadence,
100 ms keep-alive); a pump failure marks the slot invalidated and raises `Disconnected`.
`HidMaestroGamepad.Diagnostics` reports submitted states, pump failures and the last submit
time, and `HidMaestroOutputTester` applies deterministic test patterns to verify buttons,
triggers, sticks and the D-pad on real hardware.

## Application layer (`Bread.Application`)

`BreadHost` is the UI-agnostic composition root. `BreadHost.CreateDefault`
composes the real Raw Input monitor, HIDMaestro bus, splitter pipeline, emulation manager,
game-profile store and (optionally) the hidshim masking service:

- **Data files:** presets default to `%LocalAppData%\Bread\splitter_presets.xml`
  (legacy UTF-16 XML) and game profiles to
  `%LocalAppData%\Bread\game_profiles.yaml`. Game profiles are polled every 2 s
  by default (`GameProfilePollInterval`), and a matching profile overrides each slot's
  preset until the process exits.
- **Device handling:** new slots start with 1 slot (`InitialSlotCount`) and auto-assign free
  keyboards/mice when devices appear. `AddSlot`, `RemoveSlot`, `ResetSlot`,
  `SelectDevicesForSlot` and `AutoAssignDevices` are disabled while emulation is running.
- **Host API:** `Start`/`Stop` control input capture, `StartEmulation`/`StopEmulation`
  control virtual controllers (starting emulation also starts capture), `ReloadPresets`/
  `SavePresets` and `ReloadProfiles`/`SaveProfiles` manage files, `ApplyGameProfile` /
  `RefreshActiveGameProfile` handle profile overrides, and `ApplyOutputTestPattern` /
  `ResetOutputTest` drive the HIDMaestro output tester. `GetDiagnostics()` returns a
  consistent snapshot for the UI, and `StateChanged` / `PresetsChanged` / `ProfilesChanged`
  / `PresetLoadFailed` notify subscribers.
- **Preset failures:** corrupt preset files are backed up and reported through
  `PresetLoadFailed` and `LastPresetError` (see compatibility notes below); corrupt profile
  files keep the previously loaded profiles and surface the parse error.
- **Logging and files:** `LogHub` is an in-memory `ILoggerFactory` ring buffer (500 entries
  by default, minimum level `Information`) that powers the activity log; `PresetFileLoader`
  wraps `FileNotFoundException` and `JsonException` with descriptive messages.
- **Emergency stop:** the legacy `EmergencyStop` handling stops emulation while input
  capture keeps running, so devices stay visible and emulation can be restarted.

## WPF client (`Bread.Desktop`)

The WPF client is a manual MVVM application (Core's `ObservableObject` plus small
`RelayCommand` types) that binds directly to the Application host and view models. Its
namespaces live under `Bread.Desktop` (the project still builds
`Bread.exe`) so they do not shadow WPF-UI's `Wpf.*` namespaces.

- **Fluent shell (WPF-UI 4.3.0):** `App.xaml` merges WPF-UI's `ThemesDictionary`
  (`Theme="Light"`), `ControlsDictionary` and the app-specific `Themes/Theme.xaml`
  (converters, badges, metric/empty-state text styles and the dark activity-log palette).
  `MainWindow` is a `ui:FluentWindow` (Mica backdrop, rounded corners, extended content
  into the title bar) hosting a `ui:TitleBar` and a left-mode `ui:NavigationView` with
  inline `ui:NavigationViewItem` entries for **Controllers**, **Presets**,
  **Game Profiles**, **Masking** and **Diagnostics**. Pages are parameterless
  `UserControl`s in `Views/Pages/`, created by the NavigationView and given the shell's
  data context on `Navigated`. The persistent action header above every page shows
  capture/emulation status pills, the active profile, Start/Stop Capture and
  Start/Stop Emulation; the navigation pane can be collapsed to its icon rail.
- **Startup/shutdown (`App.xaml.cs`):** creates a 400-entry `LogHub` and
  `BreadHost.CreateDefault`, shows `MainWindow`, then calls
  `MainViewModel.Initialize()` which starts Raw Input capture (best effort) and a 1 s
  diagnostics refresh timer. On exit the view model, host and log hub are disposed in order.
  Initialization failures show a message box and shut down cleanly. The same executable
  handles the `--install-driver` switch as a short-lived driver-install helper.
- **Virtual-controller driver notice:** when `IVirtualControllerDriver.IsDriverInstalled` is
  false, a warning `ui:InfoBar` under the header offers **Install driver**. The command installs directly
  when the app is already elevated, otherwise relaunches `Bread.exe
  --install-driver` with `runas` (UAC), then refreshes the driver state and updates the
  notice. If the user cancels or installation fails, the status strip explains what happened.
- **Controllers page:** up to 4 slot cards with keyboard/mouse pickers, preset picker, slot
  status/invalidation hints, reset, add/remove slots, auto-assign devices, and (while
  emulating) the HIDMaestro output test pattern buttons plus reset-output-test. Starting
  emulation without the driver shows an actionable status message instead of throwing.
- **Presets page:** preset list (built-in `default` is protected and never saved) and a
  two-column editor with button bindings, SOCD mode, and a read-only list of other mappings
  (triggers, axes, D-pad, custom functions, chords, toggles, macros) including step counts.
  Supports create, rename, duplicate, delete, save and reload with validation and status
  messages; preset changes immediately refresh slot pickers and game-profile options.
- **Game Profiles page:** create/remove profiles, edit process names, preset name or
  external preset file, enable/disable, apply/deactivate, save/reload, and an inline error
  banner for failed applies/reloads; the active profile name is shown in the header and
  empty states explain the next step (the settings pane shows an empty state until a
  profile is selected).
- **Masking page:** list of rules (target process, optional device instance filter,
  hide keyboards/mice), add/remove/clear/apply with per-rule validation, proxy availability
  and path display, and a rules summary that hides when no rules exist.
- **Diagnostics page:** compact three-card snapshot (Session, Translation pipeline, HID
  masking) of capture/emulation state, active profile, slot count, pipeline mode and
  channel counters, stuck-key/pending-reconnect/pressed-key/macro counters, Raw Input
  counters and masking availability/path/rule count, refreshed on host state changes,
  profile polling and once per second while the window is open.
- **Activity log:** collapsible dark panel (hidden by default) toggled from the status
  strip; color-coded, timestamped ring buffer of host and UI events (latest 400) with
  clear-log. Auto-scroll is deferred to a background dispatcher callback so adding a log
  entry from a command or `CollectionChanged` handler can never re-enter layout (the cause
  of the former `ItemsControl is inconsistent with its items source` crash). The log wraps
  long messages; the status strip shows the latest success or error message.
- **Threading:** `MainViewModel(host, logHub, dispatch?, installDriver?)` marshals host and
  log events onto the WPF dispatcher via `Application.Current.Dispatcher.BeginInvoke`; when
  no `Application` exists (unit tests) events run synchronously, so all view models are
  testable without a window. `installDriver` is injected for tests.

## Runtime requirements

- **64-bit Windows 11 (build 26100 or newer, x64 or ARM64):** `Bread.Infrastructure`,
  `Bread.Application`, the WPF client and their tests target
  `net10.0-windows10.0.26100.0`. `Bread.Core` stays AnyCPU.
- **Raw Input:** capture uses built-in Windows Raw Input; no filter driver is required.
- **HIDMaestro driver:** virtual controllers need the HIDMaestro driver.
  `HidMaestroBus` implements `IVirtualControllerDriver`; `HidMaestroBus.InstallDriver()`
  installs it and requires an elevated process. The WPF client's **Install driver** banner
  runs this in-process when elevated or via a UAC-elevated `--install-driver` helper
  otherwise. The bundled `HIDMaestro.Core.dll` is vendored under `third_party/HIDMaestro`
  with its MIT license and third-party notices, which are copied to the build output.
- **Optional hidshim proxy:** per-process HID masking is only available when a compatible
  proxy executable is supplied. Unit tests do not need drivers, elevation or a proxy.
  Starting emulation without the HIDMaestro driver reports an actionable error in the
  status strip and activity log instead of crashing the UI.

## Compatibility guarantees

- Persisted numeric values stay identical to the legacy application: `XboxButton` flags,
  `XboxTrigger` (`0x10000` / `0x20000`), `XboxAxis`, `XboxCustomFunction`, `FunctionType`,
  `SlotInvalidationReason` and the legacy `KeyState` mapping. Raw Input flags are translated
  to the same logical key model by `RawInputParser` / `KeysHelper`.
- `splitter_presets.xml` remains UTF-16 XML with `<preset_data>` / `<preset>` and numeric
  attributes. The built-in `default` preset is always kept first, never written to disk and
  replaced on load. Corrupted files are backed up to `splitter_presets_backup.xml` and
  reported through `PresetManager.LoadFailed`; slots passed to `PresetManager.Load` get
  invalidated with `SlotInvalidationReason.Presets_Parse_Failed`.
- Presets written by older versions (without `socd`, chords, toggles or macros) load with
  the legacy behavior: `SocdMode.None` and empty new collections.
- The legacy v1 preset file format can still be imported with `PresetUpgrader.GetUpgradedPresets`.

## Known limitations and next steps

- **Hardware validation:** the driver-install flow is wired through
  `IVirtualControllerDriver` / `--install-driver`, but a real driver installation and real
  controller lifecycle still need manual verification on a machine where the HIDMaestro
  driver can be installed (administrator rights); automated tests and the visual smoke run
  use fakes. The real hidshim proxy likewise stays untested here.
- **Optional WinUI 3 client:** `src/Bread.WinUI3` is an empty placeholder. A
  WinUI 3 front end would reuse `Bread.Application` and the existing view-model
  logic; it is intentionally out of scope for the WPF-first delivery.
- **Optional launcher:** `src/Bread.Launcher` is a placeholder; the WPF
  executable currently handles its own driver-install helper via `--install-driver`.
- **Real-hardware checks in CI:** Raw Input packet capture and virtual controller output
  cannot be exercised without physical devices; the parser, state mapping, pump logic and
  masking service are covered by unit tests with fakes.
