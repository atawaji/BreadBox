---
name: BreadBox Desktop Control
description: Safely build/launch, screenshot, inspect and drive the native Windows WPF BreadBox app (Bread.exe) using PowerShell, Win32 and UI Automation. Use for GUI smoke tests, application test operation, visual QA screenshots, clicking controls, sending keys, resizing the window, reading the UI control tree, and restoring the %LocalAppData%\Bread profile afterwards.
---

# BreadBox Desktop Control

This skill gives the Director, QA, and Visual QA a real desktop-control path for the native WPF
BreadBox app on this Windows machine. The in-app `browser` tools only drive Chromium in the
LarpCode Review pane; they do **not** control or capture BreadBox.

The scripts use PowerShell + Win32 (`PrintWindow`, `CopyFromScreen`, `MoveWindow`,
`keybd_event`/`SendInput`) + UI Automation (`UIAutomationClient`).

Validated by real execution on this machine (interactive session 1, 1920×1080 @100%,
`pwsh` 7.7.1 with `DPI_AWARENESS=SystemAware`, Release `Bread.exe`): Release build + full
test run, `start-bread.ps1`/`stop-bread.ps1` with backup + hash-verified profile restore
(including override rollback after a failed launch), `window`/`client`/`screen` captures, UI
Automation tree (including truncation flags), `ui-act` `get`/`invoke`/`click`/`toggle`/
`focus`/`setvalue` (with VALUE read-back), resize to 1100×740, Maximized + `-BringToFront`,
Minimized + hidden-to-tray `-State Normal` restore, the `closeToTray=false` session override
and `-KeepCloseToTray` paths, and `send-keys.ps1` with `ESC`, `TAB` and `-Text` (script ran
without error; typed-text delivery was not independently asserted).

Unverified by execution (treat as `not tested` until actually attempted): end-to-end receipt
of `send-keys -Text` and key tokens other than `ESC`/`TAB`; `ui-act` `select`/`expand`/
`collapse`/`scroll-into-view` (`scroll-into-view` returned the expected unsupported error on
a Button); capture `region`/`fullscreen`/`-FallbackToScreen`; display scales other than 100%;
locked/non-interactive desktop; tray-icon automation; `stop-bread.ps1 -Force`, the
hidden-to-tray timeout error branch, and the exit-code-3 restore-mismatch path. If a script
errors, record that exact error and mark the affected check `blocked`/`not tested`; never
convert a failed or unavailable check into a pass.

## Non-negotiable safety rules

1. **Ask/confirm before launching if the user has not authorized a GUI run.** Launch only with
   user permission. `Application Test Operator` and `Visual QA` need authorization to launch
   and exercise the app.
2. **Always launch through `start-bread.ps1`.** It refuses to launch if Bread is already
   running, backs up `%LocalAppData%\Bread` into a session directory, records the settings,
   launches `Bread.exe`, waits for its main window, and writes `session.json`.
3. **Never change Windows display scale, install drivers, approve UAC, or alter system
   settings from a script.** Changing display scaling is a system setting requiring explicit
   user permission; the skill can only report the current DPI/scale (`DPI_AWARENESS` from
   `check-desktop.ps1`; `WINDOW_DPI` / `WINDOW_SCALE_PERCENT` from the window scripts). Never
   pass `--install-driver` (it triggers UAC/elevation).
4. **Close through `stop-bread.ps1` and restore the profile** (`-RestoreProfile`) at the end of
   the session. The app uses the real user profile (`%LocalAppData%\Bread`) because the
   Desktop app has no profile-path override. `stop-bread.ps1` sends WM_CLOSE and waits for a
   graceful exit; use `-Force` only with explicit permission, then restore. With
   `general.closeToTray=true` (Bread's default and the current user setting), a WM_CLOSE can
   only hide the window to the tray while the process keeps running (observed once on this
   machine); a later `-KeepCloseToTray` test happened to exit cleanly, so treat the
   closeToTray=true close path as unreliable for automation. Therefore `start-bread.ps1`
   applies a **temporary session-only override** `closeToTray=false` after backing up the
   profile (printed as `PROFILE_OVERRIDE=` and recorded in `session.json` under
   `profileOverrides`; the backup still holds the original `true`, and `stop-bread.ps1
   -RestoreProfile` verifies the restore by hash). Pass `-KeepCloseToTray` to `start-bread.ps1`
   when the task specifically tests the user's real Close-to-tray behavior; if
   `stop-bread.ps1` then reports the window was hidden to the tray, restore it (the
   `Local\Bread.SingleInstance.Activate` event or the tray icon), close via Settings > uncheck
   "Close to system tray" > "Save settings", then re-run `stop-bread.ps1` (or use the tray
   icon's Exit item). If you stop without `-RestoreProfile`, the override/app changes remain
   in the live profile (the script prints a warning and you can re-run `stop-bread.ps1
   -SessionDir ... -RestoreProfile` later while no Bread process is running).
5. One Bread launch at a time (the app has a single-instance mutex). Do not touch the tray,
   UAC/driver actions, or real user presets/settings during a smoke test unless the task
   explicitly says so. Capture evidence paths for every claim.
6. Observed app side effects on startup (from source): loads `%LocalAppData%\Bread\settings.json`,
   may start input capture if `input.startCaptureOnStartup` is true, registers global hotkeys
   if enabled, creates a tray icon, runs an update check on startup if enabled, applies the
   persisted setup scenario, and can open the first-run wizard. Generic windows automation
   cannot guarantee hardware behavior (virtual controller driver/HID/hotkeys); mark hardware
   checks `not tested` unless actually exercised with real devices.

## Quick start (run from repository root)

```powershell
# 0) Optional read-only environment probe (never launches Bread)
pwsh -NoProfile -ExecutionPolicy Bypass -File .opencode/skills/breadbox-desktop-control/scripts/check-desktop.ps1

# 1) Build first if the executable is stale or missing (load breadbox-build for details)
pwsh -NoProfile -ExecutionPolicy Bypass -File .opencode/skills/breadbox-build/scripts/build-bread.ps1

# 2) Launch with automatic profile backup. Prints SESSION_DIR, PROCESS_ID, window info.
pwsh -NoProfile -ExecutionPolicy Bypass -File .opencode/skills/breadbox-desktop-control/scripts/start-bread.ps1

# 3) Inspect the UI Automation tree (always do this before guessing control names)
pwsh -NoProfile -ExecutionPolicy Bypass -File .opencode/skills/breadbox-desktop-control/scripts/get-ui-tree.ps1 -SessionDir "<SESSION_DIR>" -MaxDepth 4 -MaxElements 150 -OutFile "<SESSION_DIR>\captures\tree-initial.json"

# 4) Capture a screenshot (PNG). View the PNG with the image read tool to verify content.
pwsh -NoProfile -ExecutionPolicy Bypass -File .opencode/skills/breadbox-desktop-control/scripts/capture-window.ps1 -SessionDir "<SESSION_DIR>" -Mode window -OutFile "<SESSION_DIR>\captures\01-home.png"

# 5) Act on a control (inspect the tree first; use -Index if a selector matches several)
pwsh -NoProfile -ExecutionPolicy Bypass -File .opencode/skills/breadbox-desktop-control/scripts/ui-act.ps1 -SessionDir "<SESSION_DIR>" -Action invoke -Name "Settings" -ControlType Button
pwsh -NoProfile -ExecutionPolicy Bypass -File .opencode/skills/breadbox-desktop-control/scripts/ui-act.ps1 -SessionDir "<SESSION_DIR>" -Action click -Name "Some Control" -ControlType Button -Index 0

# 6) Resize / move / restore the window (physical pixels; does not change display scale)
pwsh -NoProfile -ExecutionPolicy Bypass -File .opencode/skills/breadbox-desktop-control/scripts/set-window.ps1 -SessionDir "<SESSION_DIR>" -Width 1366 -Height 768 -X 40 -Y 40 -BringToFront

# 7) Send keys or literal text to the focused control in Bread
pwsh -NoProfile -ExecutionPolicy Bypass -File .opencode/skills/breadbox-desktop-control/scripts/send-keys.ps1 -SessionDir "<SESSION_DIR>" -Keys "CTRL+S"
pwsh -NoProfile -ExecutionPolicy Bypass -File .opencode/skills/breadbox-desktop-control/scripts/send-keys.ps1 -SessionDir "<SESSION_DIR>" -Text "hello"

# 8) Stop gracefully and restore the pre-session profile (archives post-session profile too)
#    (start-bread applied a temporary closeToTray=false override so WM_CLOSE exits cleanly;
#     -RestoreProfile puts the original closeToTray=true back and hash-verifies the profile)
pwsh -NoProfile -ExecutionPolicy Bypass -File .opencode/skills/breadbox-desktop-control/scripts/stop-bread.ps1 -SessionDir "<SESSION_DIR>" -RestoreProfile
```

`<SESSION_DIR>` defaults to `C:\Temp\opencode\bread-qa\<yyyyMMdd-HHmmss>` (override with
`-SessionDir` on `start-bread.ps1` or `BREAD_QA_ROOT`). The scripts also accept `-ProcessId` for
a live Bread process when no session is available. `BREAD_QA_SESSION` can be set to the session
directory instead of passing `-SessionDir` every time to the session-aware scripts
(`start-bread.ps1` always creates a new session directory and ignores it).

## Scripts

All scripts are in `scripts/` beside this file and are run with
`pwsh -NoProfile -ExecutionPolicy Bypass -File <script>` from the repository root.

| Script | Purpose | Key parameters |
|---|---|---|
| `check-desktop.ps1` | Read-only capability/status probe (interactive session, DPI awareness, UIA, screen capture, `Bread.exe`, running PIDs, profile path). Never launches Bread. | `-Configuration Release|Debug` |
| `start-bread.ps1` | Back up `%LocalAppData%\Bread`, record settings, apply the session-only `closeToTray=false` override (unless `-KeepCloseToTray`), launch `Bread.exe`, wait for the window, write `session.json`. | `-Configuration`, `-ExePath`, `-SessionDir`, `-WindowTimeoutSeconds`, `-KeepCloseToTray`, `-PrintJson` |
| `get-ui-tree.ps1` | Dump the UI Automation control tree (depth, type, name, AutomationId, rect, enabled/offscreen/focusable, supported patterns). Saves JSON. | `-SessionDir`/`-ProcessId`, `-MaxDepth`, `-MaxElements`, `-ControlType`, `-NameContains`, `-AutomationId`, `-OutFile`, `-SkipPatterns`, `-Json` |
| `capture-window.ps1` | Save a PNG screenshot. Modes: `window` (PrintWindow, occluded-safe), `client` (client area), `screen` (CopyFromScreen of window rect), `region` (X/Y/Width/Height), `fullscreen` (virtual desktop). | `-SessionDir`/`-ProcessId`, `-Mode`, `-OutFile`, `-X -Y -Width -Height`, `-BringToFront`, `-FallbackToScreen` |
| `ui-act.ps1` | Find a control by selector and `get`/`invoke`/`click`/`toggle`/`select`/`expand`/`collapse`/`setvalue`/`focus`/`scroll-into-view`. | selector (`-Name`, `-NameContains`, `-AutomationId`, `-ControlType`, `-ClassName`) + `-Action`, `-Index`, `-Value`, `-Button`, `-ClickCount`, `-WaitSeconds`, `-MatchCase`, `-ScrollIntoView`, `-HoldMilliseconds` |
| `set-window.ps1` | Restore/Normal/Maximized/Minimized, move or resize the main window (physical pixels). With `MinimizeToTray=true`, `-State Minimized` hides the window to the tray; `-State Normal` attempts to restore it via the app activation event. | `-SessionDir`/`-ProcessId`, `-State`, `-X -Y -Width -Height`, `-BringToFront` |
| `send-keys.ps1` | Activate the Bread window and send key chords (`CTRL+S`, `ENTER`, `TAB`, `ESC`, `F5`, `UP`, `A`,…) or literal Unicode text (`-Text`). | `-SessionDir`/`-ProcessId`, `-Keys`, `-Text`, `-TokenDelayMilliseconds`, `-NoActivate` |
| `stop-bread.ps1` | Close Bread with `CloseMainWindow` + WM_CLOSE fallback, wait for exit, optionally archive the post-session profile and restore the backup (hash-verified). On timeout, reports whether the window was hidden to the tray (CloseToTray). | `-SessionDir`/`-ProcessId`, `-RestoreProfile`, `-Force`, `-TimeoutSeconds`, `-PrintJson` |

`scripts/breadbox-common.ps1` holds shared Win32/UIA helpers and is dot-sourced by the other
scripts; edit it only if you are changing the skill itself.

## Selectors and interaction workflow

1. Call `get-ui-tree.ps1` with a filter first (`-ControlType Button,Edit`, `-NameContains
   "Start"`, etc.) because the full BreadBox tree is large. The JSON file is the complete
   evidence; stdout is a readable tree.
2. Use `ui-act.ps1 -Action get` with the exact selector to see supported patterns and current
   state before acting. Pattern names appear in the tree (`Invoke`, `SelectionItem`, `Toggle`,
   `ExpandCollapse`, `Value`, `RangeValue`, `ScrollItem`, `Window`, `Transform`, ...).
3. Prefer pattern actions (`invoke`, `toggle`, `select`, `expand`/`collapse`, `setvalue`) when
   available; use `click` for controls without patterns or where a real pointer click matters.
   If a selector matches multiple controls, the script exits with `AMBIGUOUS` and lists
   candidates; re-run with `-Index <n>` or add a more specific selector.
4. `click` activates/restores the window and uses the element's clickable point (or bounding
   rectangle center), then sends a real mouse click. `-ScrollIntoView` scrolls first. It
   refuses offscreen/zero-size elements.
5. After each action, verify the result with a fresh tree and screenshot. Record the
   `session.json`, tree JSON files and PNG paths as evidence.
6. Use `-WaitSeconds N` on `ui-act.ps1` when the target may appear after an action (dialog,
   approval prompt, page load). Do not sleep-loop or poll a running worker; poll only the UI
   condition you need.

## Evidence and reporting

- Screenshots belong under `<SESSION_DIR>\captures\`; UI trees under `<SESSION_DIR>\ui-tree-*.json`.
  `session.json` records exe hash, process id, window geometry/DPI, profile backup path,
  pre-launch settings snapshot, and stop/restore results.
- Inspect the actual PNG (image read tool) before claiming what the UI shows. Check
  `BLANK_WARNING=True` / evidence path; a blank screenshot is not a passed visual check.
- Record window size (`WINDOW_RECT` / `AFTER_CLIENT_SIZE`) and DPI/scale with each screenshot:
  `start-bread.ps1`/`get-ui-tree.ps1` print `WINDOW_DPI=96 (scale 100%)`; `set-window.ps1`/
  `capture-window.ps1` print `WINDOW_DPI` and `WINDOW_SCALE_PERCENT`. `set-window.ps1` can
  test multiple window sizes; it cannot change Windows display scale.
- Report exact pass/fail per check with the evidence path. Any script error, missing window,
  blank capture, unavailable DPI state, hardware/driver gap or unusable control stays
  `blocked`/`not tested` with the exact error. Never record `build/unit tests/code review`
  as a GUI pass.
- After stopping, confirm `stop-bread.ps1` output: `GRACEFUL=True` (or record `-Force`),
  `PROFILE_RESTORED=True`, `PROFILE_MATCHES_BEFORE=True` (if the backup was taken with this
  session). `stop-bread.ps1` exits 0 on success and 3 if `-RestoreProfile` ran but
  `PROFILE_MATCHES_BEFORE` was not `True`. `ALREADY_EXITED=True` with `GRACEFUL=False` is
  expected when Bread had already exited before the stop request (for example, re-running
  `stop-bread.ps1 -RestoreProfile` after an earlier stop); it is not a failed graceful close.
  If restore fails or another Bread process is running, stop and report; do not delete or
  rewrite `%LocalAppData%\Bread` manually. When `start-bread.ps1` printed `PROFILE_OVERRIDE=`,
  report that the session ran with `closeToTray=false` and that `-RestoreProfile` restored the
  original `closeToTray=true`. If `start-bread.ps1` failed after applying the override and
  Bread is not running, it restores the backup itself (`PROFILE_OVERRIDE_REVERTED=True`);
  if it printed `PROFILE_OVERRIDE_REMAINS=`, stop the process and run `stop-bread.ps1
  -SessionDir ... -RestoreProfile` before starting another session.

## Limits

- Requires an unlocked interactive Windows desktop session. Locked/headless/service sessions
  cannot capture the screen or reliably receive input; report the gap and exit.
- Hardware-level behavior (HIDMaestro driver install/UAC, physical controller/mouse input,
  virtual gamepad output, global hotkeys, tray interactions) is not validated by UIA or
  screenshots. Tray icon and system dialogs are not part of the main-window tree; avoid
  them unless a task specifically covers them.
- `PrintWindow` works for occluded windows in most WPF cases; if the image is blank or
  `PrintWindow` fails, retry with `capture-window.ps1 -Mode screen -BringToFront` (or
  `-FallbackToScreen`) and note the method.
- `send-keys.ps1 -Text` sends UTF-16 code units via Unicode `SendInput`; BMP characters are
  expected to work, but non-BMP characters (emoji/surrogate pairs) and complex IME input are
  unverified — record them `not tested` rather than assuming.
- `set-window.ps1 -State Minimized` may hide Bread to the tray when `MinimizeToTray=true`
  (the default). Use `set-window.ps1 -State Normal` to restore via the app activation event;
  if that fails, recover via the tray icon or `Local\Bread.SingleInstance.Activate`.
- Display-scale change testing (125/150/200%) needs an explicit user-approved system setting
  change or separate test sessions at those scales; never change scale silently. DPI
  awareness is best-effort: `check-desktop.ps1` reports the actual `DPI_AWARENESS=` (observed
  `SystemAware` under `pwsh` 7.7.1, which could not upgrade to Per-Monitor-V2 in-process), and
  only 100% scale has been observed.
- QA sessions started by `start-bread.ps1` run with a temporary `general.closeToTray=false`
  override unless `-KeepCloseToTray` is passed, so WM_CLOSE exits instead of possibly hiding
  to the tray. Use `-KeepCloseToTray` when testing the user's real Close-to-tray behavior;
  WM_CLOSE then gave mixed results (hidden to tray and still running in one session, a clean
  exit in another), so verify the stop output and use the Settings toggle or tray Exit if it
  stays running. Tray icon menus are not in the main-window tree and may be unreachable when
  the taskbar is hidden (mark tray-only checks `not tested`/`blocked` rather than assuming).
- See `references/safety-and-limitations.md` and `references/troubleshooting.md` for details.
