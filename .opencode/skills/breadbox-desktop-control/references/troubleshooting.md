# Troubleshooting

## `check-desktop.ps1` returns `RESULT=BLOCKED`

- `USER_INTERACTIVE=False` or no desktop session: the agent shell is not attached to an
  interactive desktop. Stop and report the gap; do not claim a GUI pass.
- `UIAUTOMATION_AVAILABLE=False`: `UIAutomationClient`/`UIAutomationTypes` could not load. Run
  the script with `pwsh` (PowerShell 7) on Windows; report the exact error.
- `SCREEN_CAPTURE_AVAILABLE=False`: `System.Drawing`/`System.Windows.Forms` could not load.
- `EXE_FOUND=False`: build the Desktop project first (`breadbox-build`).

## `start-bread.ps1` errors

- **Bread already running**: use the existing `stop-bread.ps1 -SessionDir ...` (from the
  earlier session if known) or close the user's instance only with permission. The script
  refuses to start a second instance.
- **exited during startup with exit code N**: inspect `%LocalAppData%\Bread\bread-crash.log`
  (the app appends unhandled UI/task exceptions there), and check whether `settings.json` is
  corrupt. The current session's `profile-backup` preserves the pre-launch profile. The
  start script leaves `session.json` with `status=failed` and the error text. If this session
  applied the `closeToTray=false` override and Bread is not running, the script rolls the
  profile back from the backup (`PROFILE_OVERRIDE_REVERTED=True`; previous profile archived
  under `<session dir>\profile-after-failed-launch-*`). If it prints
  `PROFILE_OVERRIDE_REMAINS=`, stop Bread and run
  `stop-bread.ps1 -SessionDir <session dir> -RestoreProfile` before starting another session.
- **"Session directory already exists and is not empty (no session.json)"**: `-SessionDir`
  points at a stale or unrelated directory; choose a fresh path instead of reusing it, so a
  new backup cannot merge stale files.
- **No visible window found within timeout**: the process is alive but `WINDOW_FOUND=False`.
  Likely causes: `General.StartMinimized` hid it to the tray, startup showed a modal dialog
  with a zero-size or hidden window, or the first-run wizard is on a different window. Use
  `get-ui-tree.ps1 -ProcessId <pid> -MaxDepth 2` and
  `capture-window.ps1 -ProcessId <pid> -Mode fullscreen` to inspect; check `session.json`
  `preLaunchSettings`.
- **Startup wizard / dialog**: `get-ui-tree.ps1` walks the main window chosen by
  `Get-BreadWindowInfo` (largest non-minimized top-level window). If a separate dialog is on
  top, capture fullscreen or target it with `capture-window.ps1 -Mode screen` and inspect the
  tree; report dialog-specific gaps rather than assuming the main page state.

## `capture-window.ps1`

- **Window is hidden / minimized**: `set-window.ps1 -State Normal` now attempts to restore a
  tray-hidden window by signalling the app activation event (`Show-BreadHiddenWindow`); if
  that fails, restore from the tray icon or use `-Mode fullscreen` to see what is on screen.
  A still-hidden window has no visible window rectangle for `window`/`client`/`screen` modes.
- **`BLANK_WARNING=True` or uniform pixels**: retry `-Mode screen -BringToFront`
  (or add `-FallbackToScreen` to `-Mode window`). If the desktop itself is black, the session
  may be locked; stop and report.
- **Wrong/partial window**: `screen` mode captures whatever is on top; use
  `-BringToFront` or `-Mode window` (PrintWindow), and verify the `WINDOW_TITLE`/`WINDOW_RECT`
  lines.
- **Coordinates off on scaled displays**: `check-desktop.ps1` prints the actual
  `DPI_AWARENESS=`. Under `pwsh` 7.7.1 it is commonly `SystemAware` because the host cannot
  be upgraded in-process; only 100% scaling has been verified, so treat non-100% coordinates
  as unverified until tested and mark failures `blocked`/`not tested`. If running snippets
  manually, call `Initialize-BreadDpiAwareness` first.
- **`APP` shows an extra frame**: `window` includes title bar/border; `client` excludes it.
  `screen` copies the window rectangle, which includes DWM invisible borders/shadows around
  the visible frame.

## `get-ui-tree.ps1` / `ui-act.ps1`

- **No control matched**: run `get-ui-tree.ps1` without selectors first (maybe with
  `-MaxDepth 3`) to see actual names/types. WPF-UI navigation items are `DataItem` in this app
  (they support `SynchronizedInput`, so use `-Action click`, not `invoke`). Use `-NameContains`
  or `-AutomationId`.
- **`AMBIGUOUS`**: the script lists candidates and exits with code 2. Add `-Index` (0-based) or
  a more specific selector (`-ControlType`, `-AutomationId`, `-Name` exact).
- **`does not support InvokePattern`**: use the patterns listed in the tree output:
  `Toggle` -> `-Action toggle`, `SelectionItem` -> `select`, `ExpandCollapse` -> `expand`/
  `collapse`, `Value`/`RangeValue` -> `setvalue`; for custom controls use `-Action click`.
- **Element offscreen / no bounding rectangle**: navigate to the page/collapse panels first,
  or try `-Action scroll-into-view` (or `-ScrollIntoView` with `-Action click`). If the page
  is virtualized in a ScrollViewer, `ScrollItemPattern` may not reach it; use `capture-window`
  and the UI tree after scrolling (mouse wheel / keys / page navigation) instead.
- **Actions seem to do nothing**: check the returned `SELECTED_INDEX`/`NAME` match what you
  expected, re-read the tree, and capture a screenshot. Some async actions need a short wait;
  use `-WaitSeconds` when looking for newly appeared controls. Keyboard focus matters for
  `send-keys.ps1`: focus the target with `ui-act.ps1 -Action focus` (or click it) first.
- **Element replaced after navigation**: `ELEMENT_AFTER=unavailable` is expected if the page
  re-renders; re-run `get-ui-tree.ps1` rather than reusing stale selectors.

## `send-keys.ps1`

- **Keys go to the wrong window**: the script calls `ForceForeground` on the Bread window and
  prints `FOREGROUND_WINDOW_TITLE`; if it still warns, stop and capture the screen before
  continuing. Use `-NoActivate` only when you deliberately want to type into the current
  foreground window.
- **Unsupported key token**: supported tokens are `CTRL`, `SHIFT`, `ALT`, `WIN` modifiers;
  `ENTER/RETURN`, `TAB`, `ESC/ESCAPE`, `BACKSPACE/BKSP`, `SPACE`, `DELETE/DEL`,
  `INSERT/INS`, `HOME`, `END`, `PAGEUP/PGUP`, `PAGEDOWN/PGDN`, arrows (`UP/DOWN/LEFT/RIGHT`),
  `F1`–`F24`, `NUMPAD0`–`NUMPAD9`, single letters/digits, and named punctuation
  (`PLUS`, `MINUS`, `COMMA`, `PERIOD`, `SLASH`, `SEMICOLON`, `QUOTE`, `LBRACKET`,
  `RBRACKET`, `BACKSLASH`, `BACKTICK`). Use `-Text` for arbitrary literal text.
- **Typing numbers/text**: `-Text` uses Unicode `SendInput`, independent of keyboard layout
  for letters/symbols; `-Keys` uses virtual keys. BMP characters are expected; non-BMP
  characters (emoji/surrogate pairs) and IME composition are unverified.
- **Focus/activation**: `ForceForeground` attaches thread input and restores the window when
  needed; if the window is minimized, `send-keys.ps1` errors—run
  `set-window.ps1 -State Normal` first.

## `stop-bread.ps1`

- **"window was hidden to the system tray instead of closing (CloseToTray=true)"**: Bread
  honoured the user's Close-to-tray setting, so WM_CLOSE only hid the window. (The same
  condition once exited cleanly in a later `-KeepCloseToTray` test, so verify the result
  rather than assuming.) Sessions started with current `start-bread.ps1` avoid this with the
  temporary `closeToTray=false` override; if you launched with `-KeepCloseToTray` or are
  stopping an app started outside this skill, the error text lists the graceful exit routes:
  (a) signal the named event `Local\Bread.SingleInstance.Activate` (or double-click the tray
  icon / launch `Bread.exe` again) to bring the window back, open Settings, uncheck "Close to
  system tray (capture and hotkeys keep running)", click "Save settings", then re-run
  `stop-bread.ps1`; or (b) click "Exit" in the tray icon's context menu. Only if neither is
  possible and the user explicitly permits it, use `-Force` and then `-RestoreProfile`.
- **Did not exit within timeout (window still visible)**: the app may be waiting on a modal
  dialog or unsaved-state confirmation. Capture a screenshot/tree first, resolve the dialog,
  then retry. Only use `-Force` with explicit permission; then always run `-RestoreProfile`.
- **Restored the profile but `GRACEFUL=False` after `-Force`**: evidence of an abnormal stop;
  record it and inspect `bread-crash.log`/`profile-after-session-*` for what the app wrote.
  `ALREADY_EXITED=True` with `GRACEFUL=False` simply means Bread had already exited before
  this stop request (for example, re-running stop to restore); it is not a failure.
- **Exit code 3**: `-RestoreProfile` ran but `PROFILE_MATCHES_BEFORE` was not `True` (or the
  manifest was unavailable). Treat the restore as failed and report.
- **Cannot restore while another Bread process is running**: close the other instance
  yourself first (only with permission). The script will not touch it.
- **`PROFILE_MATCHES_BEFORE=False`**: inspect `<session dir>\profile-after-session-*` and
  compare with `profile-manifest-before.json`; do not delete either copy. Report the mismatch.
- **Stopped without `-RestoreProfile`**: the script prints a warning; the override/session
  changes stay live. Once no Bread process is running, run
  `stop-bread.ps1 -SessionDir <session dir> -RestoreProfile` to archive the current profile
  and restore the backup.
- **Tip — show a tray-hidden window**: `[System.Threading.EventWaitHandle]::OpenExisting('Local\Bread.SingleInstance.Activate').Set()`
  triggers the app's own `ShowFromTray()`; the second-instance activation path exists for
  exactly this. Do not poke windows with `ShowWindow` from outside — WPF keeps its own
  visibility state and the window stays blank (`BLANK_WARNING=True`, UIA `off=True`).

## Cleanup

Session directories live under `C:\Temp\opencode\bread-qa\`. Keep them as evidence for the
task; clean up only with user permission. The profile backup/archive under a session directory
is evidence of profile state before/after the run.
