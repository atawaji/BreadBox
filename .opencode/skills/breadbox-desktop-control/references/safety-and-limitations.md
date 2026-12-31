# Safety and limitations

## Why launch needs a profile backup

The Desktop app hard-codes its data directory to `%LocalAppData%\Bread`
(`BreadHostOptions.DefaultDataDirectory`). There is no CLI argument or environment variable to
redirect it. Launching `Bread.exe` therefore reads and may write the real user profile:

- `settings.json` / `settings.json.bak` (and possibly `bread-crash.log`)
- `splitter_presets.xml` and backups
- `trajectories.json`, macros, mapping profiles, game profiles
- `integrations/` grants and identity files

`start-bread.ps1` copies the whole `%LocalAppData%\Bread` tree to
`<session dir>\profile-backup` and writes `<session dir>\profile-manifest-before.json` (relative
path, length, SHA-256) before launching. It records a small settings snapshot (startup, input,
setup, update, hotkey flags) in `session.json`.

### Temporary `closeToTray=false` session override

After the backup, because Bread defaults to `general.closeToTray=true` (and the user's current
profile has it enabled), a normal WM_CLOSE can only hide the window to the tray while the
process keeps running. This was observed once while building the skill: the stop script timed
out after 15 s and a screenshot/settings check confirmed the app was hidden with
`closeToTray=true`; the same stop attempt on a later `-KeepCloseToTray` run exited cleanly
instead, and no crash log was written. Treat the closeToTray=true close path as unreliable
for automation. So, unless `-KeepCloseToTray` is passed, `start-bread.ps1` edits **the
working `settings.json` copy in `%LocalAppData%\Bread`** to `closeToTray=false` using a
targeted text replacement (the rest of the file content is preserved; the file is rewritten
with `ReadAllText`/`WriteAllText` as UTF-8 without BOM, so a pre-existing BOM/line-ending
change is not preserved byte-for-byte). The change is recorded in `session.json` under
`profileOverrides` and printed as `PROFILE_OVERRIDE=`; the pre-session backup still has the
original value. `stop-bread.ps1 -RestoreProfile` restores the backup and verifies with
SHA-256 (`PROFILE_MATCHES_BEFORE=True`). This is the only profile edit the start script
performs.

If `start-bread.ps1` fails before or during launch and Bread is not running, it rolls the
override back by archiving the working profile to
`<session dir>\profile-after-failed-launch-<timestamp>` and copying the backup back
(`PROFILE_OVERRIDE_REVERTED=True`). If Bread is still running, it prints
`PROFILE_OVERRIDE_REMAINS=general.closeToTray=false` and the `stop-bread.ps1 -RestoreProfile`
command to run after stopping it.

If you stop without `-RestoreProfile`, the override and any settings saved by the app remain
in the live profile; `stop-bread.ps1` prints a warning, and you can re-run
`stop-bread.ps1 -SessionDir <dir> -RestoreProfile` later while no Bread process is running.

When a task specifically tests `CloseToTray`, launch with `-KeepCloseToTray`. Then check the
stop output: if Bread hid to the tray instead of exiting, restore the window (via the
`Local\Bread.SingleInstance.Activate` event or the tray icon), go to Settings, uncheck "Close
to system tray (capture and hotkeys keep running)", click "Save settings", and then close/
WM_CLOSE again. That Settings path was exercised with UI Automation on this machine
(toggle checkbox, Save settings, inspect `settings.json`, WM_CLOSE exited gracefully,
`PROFILE_MATCHES_BEFORE=True`). The tray icon's own Exit item is the other app-supported
graceful exit, but the tray is not part of the main-window UI Automation tree and may not be
reachable when the taskbar is hidden — mark tray-only checks `not tested` if you cannot
exercise them, and never use `-Force` without explicit permission.

Tip: a hidden-to-tray instance can be asked to show its window without launching a second
app instance by signalling the named event `Local\Bread.SingleInstance.Activate` (the app's
documented single-instance activation path). `start-bread.ps1` still refuses to launch a
second instance while Bread is running.

`stop-bread.ps1 -RestoreProfile`:

1. Closes Bread with `CloseMainWindow` + WM_CLOSE to every top-level window, waiting up to
   `-TimeoutSeconds` for a graceful exit. With the session override applied, Bread exits
   normally (`GRACEFUL=True`).
2. Refuses to restore while any Bread process is still alive (other than the one it stopped
   and confirmed exited).
3. Moves the post-session `%LocalAppData%\Bread` to
   `<session dir>\profile-after-session-<timestamp>` (so nothing is destroyed; inspect it if
   you need to see what the app wrote).
4. Copies the backup back to `%LocalAppData%\Bread` (or leaves the directory absent if it did
   not exist before the session).
5. Re-hashes the restored files and compares them with the before-manifest
   (`PROFILE_MATCHES_BEFORE=True` means content matches, including the original
   `closeToTray=true`). The script exits with code 3 if `-RestoreProfile` ran but the
   comparison is not `True`.

It also refuses to restore if `session.json`'s `profile.path` is not the real Bread profile
directory or if the recorded backup directory is not inside the session directory. Moving
the current profile into the session directory falls back to copy-verify-remove if the
session directory is on a different drive.

If restoration reports `PROFILE_MATCHES_BEFORE=False` or throws, stop and report the exact
output. Do not manually delete the profile.

## Launch side effects observed from source

`App.OnStartup` (`src/Bread.Desktop/App.xaml.cs`) performs, in order:

- Parses `--install-driver` first. **Never pass this switch**; it relaunches elevated for a
  driver install and can show UAC.
- Acquires the single-instance mutex. A second instance signals the primary and exits.
- Loads `%LocalAppData%\Bread\settings.json` (falls back to defaults on load failure).
- Composes `BreadHost.CreateDefault` (HidMaestro bus, Raw Input monitor, optional HID masking,
  XInput source, keyboard output). A composition failure shows a MessageBox and exits.
- Creates the window, registers global hotkeys when enabled, creates the tray icon.
- Calls `MainViewModel.Initialize()`: input capture starts if
  `input.startCaptureOnStartup` is true. On this machine's current profile it is `true`; while
  capture is active, keyboard/mouse input is observed and the app may behave like a running
  splitter. Do not send stray input to other apps while a QA session is active.
- Applies the persisted setup scenario and opens the setup wizard when setup is not complete.
- Runs an update check on startup when `Update.CheckOnStartup` is true (network access), and
  hides to tray if `General.StartMinimized` is true.
- Game-profile polling may run in the background (`GameProfilePollInterval`).

The app does not install the virtual controller driver or require UAC unless the UI action or
`--install-driver` is invoked. Hardware tests (driver installation, physical controller/mouse,
virtual gamepad output) remain outside what this skill can validate; mark them `not tested`
unless a real device is exercised.

## Screenshot modes and their meaning

| Mode | How | When to use |
|---|---|---|
| `window` | `PrintWindow(hwnd, ..., PW_RENDERFULLCONTENT)` into a bitmap sized to the outer window rect | Default; works even when the window is occluded; no need to steal focus. If blank/fails and the screen is visible, retry with `-Mode screen -BringToFront` or `-FallbackToScreen`. |
| `client` | `PrintWindow` with `PW_CLIENTONLY \| PW_RENDERFULLCONTENT` | Excludes frame/title bar; useful for content-only comparison. |
| `screen` | `Graphics.CopyFromScreen` over the window rectangle | Real pixels as composited on screen. Requires the window to be visible and ideally foreground (`-BringToFront`); may include overlapping windows. |
| `region` | `CopyFromScreen` of explicit `-X -Y -Width -Height` physical pixels | Arbitrary desktop crops (e.g. multiple windows/tray area). |
| `fullscreen` | `CopyFromScreen` over the virtual desktop | Full desktop evidence. |

The capture script samples pixels and prints `BLANK_WARNING` / `SAMPLED_COLORS`; a uniform image
is flagged. Always inspect the PNG with the image read tool before drawing conclusions.

The scripts attempt to request Per-Monitor-V2 DPI awareness
(`SetProcessDpiAwarenessContext(-4)`) before querying the window/screen, so coordinates and
sizes would be physical pixels and UIA `BoundingRectangle` values should line up with
`SetCursorPos`. `check-desktop.ps1` reports the actual thread awareness as `DPI_AWARENESS=`.

**Measured on this machine:** under `pwsh` 7.7.1 the host process starts `SystemAware`;
`SetProcessDpiAwarenessContext(-4)` returns false with error 5 (access denied) and the
awareness stays `SystemAware`. Under Windows PowerShell 5.1 a probe started `Unaware` and did
become `PerMonitorV2`, but all skill verification used `pwsh` at a 100% display scale, where
physical and logical pixels coincide. Non-100% scaling is unverified and may misalign
coordinates under `SystemAware`. If `DPI_AWARENESS` is not `PerMonitorV2` or clicks miss on a
scaled display, record the state and mark the check `blocked`/`not tested` rather than
assuming alignment.

## Display scale

`set-window.ps1` only moves/resizes the window. It cannot emulate 125%/150%/200% Windows
display scaling and will never change system settings. Capture `WINDOW_DPI` /
`WINDOW_SCALE_PERCENT` for each session. DPI-scale test matrices require separate sessions at
those scales with explicit user approval to change Windows display settings (and ideally a
display with enough room, e.g. 1920×1080 at 200% is effectively 960×540 DIP).

## What this skill does not cover

- Locked desktop / non-interactive service sessions (screen capture and input fail or produce
  black frames). `check-desktop.ps1` reports `USER_INTERACTIVE`, session id, and capability
  flags; if `RESULT=BLOCKED`, mark GUI checks `blocked`.
- Tray icon menus, toast notifications, UAC prompts, driver installers, physical hardware,
  audio, and other OS-shell UI (unless captured/inspected explicitly with `region`/`fullscreen`
  and `send-keys.ps1 -NoActivate` or targeted tooling; prefer not to interact with them).
- Changing app settings/presets/integration grants on the user's real profile unless the task
  explicitly authorizes it; if a test must change app data, back up first (start-bread does)
  and restore afterwards.
- Multiple simultaneous Bread instances: the single-instance mutex prevents a second interactive
  instance; scripts refuse to start when Bread is already running.
