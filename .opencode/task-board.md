# BreadBox Task Board

_Last updated: 2026-12-31 by Company Director_

## Rules
- Only the Company Director edits this board. Workers return handoffs; the Director records them.
- Allowed statuses, exactly: `proposed`, `ready`, `running`, `blocked`, `awaiting review`, `complete`, `cancelled`. Write the statuses in backticks inside each task's **Status** field.
- Every task records: ID, owner, status, dependencies, acceptance criteria, expected files/components, handoff record.
- Max 12 concurrent worker sessions across the whole company tree, excluding the Director (sized to 12 logical CPUs / 16 GB RAM). Leads and specialists both count. Keep heavy build/test/profiling jobs to at most 4 concurrent unless the Director approves more with monitoring.
- One active editor per file/component. Planners and reviewers inspect without editing.
- Look-ahead is allowed and encouraged, but never implement against an unconfirmed contract. Mark assumptions with `ASSUMPTION:`.
- Unavailable GUI, desktop-control, hardware or environment checks are `blocked`/`not tested`, never passes.
- Format reference: `.opencode/templates/task-board.md`; handoff format: `.opencode/templates/handoff.md`.

## Status summary
| Status | Count |
|---|---|
| proposed | 5 |
| ready | 4 |
| running | 0 |
| blocked | 2 |
| awaiting review | 1 |
| complete | 6 |
| cancelled | 0 |

## Tasks

### BB-101 — Investigate BreadBox desktop startup/composition component
- **Owner:** `software-architect` via `engineering-lead`
- **Status:** `complete`
- **Dependencies:** none
- **Acceptance criteria:** Read-only inspection identifies how `src/Bread.Desktop` starts and composes with `Bread.Application`, `Bread.Core`, `Bread.Infrastructure` and other projects; return concrete components, interfaces, dependency direction, file paths, assumptions, risks and at least one follow-up task idea. No source edits.
- **Expected files/components:** Read-only inspection of `src/Bread.Desktop/**`, `Bread.sln`, and referenced projects as needed; no edits.
- **Look-ahead / assumptions:** `ASSUMPTION:` this is a planning/look-ahead task only; findings are preliminary until confirmed by implementation owners. No contract may be changed based on this note alone.
- **Handoff record:**
  - **Changed files:** none. `software-architect` (child session `ses_d333ffc87ffeuoiiC1vc9ae1uL` via `engineering-lead`) performed read-only inspection only; no source, test, config or board files touched. Pre-existing user modifications seen via `git status` were left untouched.
  - **Decisions:** `Bread.Desktop` uses no DI container or generic host; composition is manual in `App.OnStartup` (`src/Bread.Desktop/App.xaml.cs`): `LogHub(400)` + `SettingsService` (`%LocalAppData%\Bread\settings.json` via `SettingsStore`) → `BreadHostOptions` → `BreadHost.CreateDefault` (`src/Bread.Application/BreadHost.cs`, hard-wires `HidMaestroBus`, `RawInputMonitor`, conditional `HidShimMaskingService`, `XInputGamepadSource`, `WindowsKeyboardOutput`) → `MainViewModel` → `MainWindow`; then `GlobalHotkeyManager`, `TrayIconService`, `Initialize()`, `ApplySetupOnStartup()`, update check, optional hide-to-tray. `SingleInstanceGuard` mutex gates secondary instances; driver-install helper path runs before composition. `MainViewModel` manually constructs child VMs/services; optional ctor params are the only seams. `OnExit` does ordered manual teardown. Dependency direction: Desktop → Application only (plus build-order-only `Bread.Launcher` ref); Application → Core, Infrastructure, Integrations.Protocol; Infrastructure → Core. Desktop compiles against Core/Infrastructure transitively; `SlotViewModel` directly uses `Bread.Infrastructure.HidMaestro.HidMaestroOutputTester` (layering leak). No `Microsoft.Extensions.Hosting`/`IServiceCollection` composition in `src`.
  - **Checks/tests run:** read-only static inspection only (read/grep of `Bread.sln`, csproj/`Directory.*.props`, `App.xaml(.cs)`, `BreadHost.cs`, `BreadHostOptions.cs`, `SettingsService.cs`, `LogHub.cs`, `SettingsStore.cs`, `MainViewModel.cs`, `MainWindow.xaml.cs`, `ShellNavigation.cs`, `SingleInstanceGuard.cs`, `StartupRegistration.cs`, `SlotViewModel.cs`, `HostTestDoubles.cs`, `Bread.Launcher/Program.cs`). No build, no test execution, no app launch, no GUI/hardware check, no git mutations. Lead ran one read-only `git status --porcelain` confirming no new changes.
  - **Unresolved risks:** `ASSUMPTION:` WPF-generated `Main` from `App.xaml`; `ASSUMPTION:` Infrastructure class bodies wired in `BreadHost.CreateDefault` not individually read; `ASSUMPTION:` `MainViewModel.Initialize`/`ApplySetupOnStartup`/`CheckForUpdatesOnStartupAsync` behavior inferred from call sites. No test instantiates `new App()`; real bootstrap untested. Only `BreadHost.CreateDefault` is in try/catch while `DispatcherUnhandledException` sets `Handled = true` — a throw in VM/window construction or init could leave a live process without a functional window (unverified). Desktop `Bread.Launcher` build-order/copy target uses `$(Platform)`-dependent paths (x64 vs AnyCPU fragility). Hard-coded `%LocalAppData%\Bread` with no Desktop CLI/env override complicates isolated startup tests. `Dispatcher` UI-thread affinity must be preserved by any composition change.
  - **Next ready tasks:** (1) Extract Desktop shell startup into a testable bootstrap seam (no behavior change) — Engineering, `software-architect` review; (2) Remove `SlotViewModel`'s direct `HidMaestroOutputTester` dependency — Engineering; (3) Verify Desktop cold-start failure paths on real Windows GUI (second instance, driver-install helper, start-minimized, partial failure) — QA/`regression-tester`. All three recorded as `proposed` follow-ups, not yet promoted.
  - **Blocked / not tested:** runtime `OnStartup`/`OnExit`, tray, hotkeys, single-instance mutex and driver-install helper — `not tested` (needs building/launching native WPF app on Windows desktop); no build/test verification attempted; all findings are static.

### BB-102 — Prepare regression test plan for a BreadBox desktop workflow
- **Owner:** `regression-tester` via `qa-lead`
- **Status:** `complete`
- **Dependencies:** none
- **Acceptance criteria:** Read-only inspection of the existing test projects and relevant desktop code produces a concrete test-preparation handoff: 3-5 proposed test cases or repro steps mapped to existing test projects/files where possible, with preconditions, steps, expected results, evidence to capture, and clear separation of automated vs manual GUI checks. No source edits.
- **Expected files/components:** Read-only inspection of `tests/**` and `src/Bread.Desktop/**`; optional test-plan note returned in handoff only. No edits.
- **Look-ahead / assumptions:** `ASSUMPTION:` tests are planned ahead of any implementation; any step requiring the running native WPF app is marked pending/not tested until real desktop control is available.
- **Handoff record:**
  - **Changed files:** none. `regression-tester` (child session `ses_d333ff5e9ffeFOjqGZmZpiSnrb` via `qa-lead`) performed read-only inspection only; no source, test, config, `.opencode` or on-disk plan files created/edited. Lead verified tree unchanged before/after: 55 pre-existing dirty entries (45 `M` + 10 `??`), preserved untouched.
  - **Decisions:** Selected 5 desktop workflows grounded in existing xUnit tests: (1) startup/shell composition + light/dark theme consistency; (2) preset key capture/cancel incl. pointer-over-Bread mouse; (3) wheel routing over closed ComboBox + nested scroll chaining; (4) integrations handshake/approval/grant/revoke + target-process gate; (5) preset save/reload/corrupt-file recovery + shell sync. Existing projects confirmed: `Bread.Application.Tests`, `Bread.Core.Tests`, `Bread.Desktop.Tests`, `Bread.Infrastructure.Tests`, `Bread.Integrations.Tests`. Key existing mappings: `MainViewModelTests`, `Phase8DesktopTests`, `ThemeContractTests`, `IntegrationsPageContractTests`, `PresetsViewModelTests`, `IntegrationsViewModelTests`, `IntegrationBridgeServiceTests`, `IntegrationsHostTests`, `ClientTests`; untracked `ScrollWheelRoutingTests.cs`, `MainWindowThemeContractTests.cs`, `IntegrationClientIdentityTests.cs` treated as in-progress/`ASSUMPTION:` unconfirmed. Each case split automated (proposed, not run) vs manual GUI (**NOT TESTED**).
  - **Checks/tests run:** read-only inspection only: `git status --short` (start/end), `git diff --stat`, targeted diffs on `Theme.xaml`, `MainWindow.xaml`, `ThemeContractTests.cs`, `PresetsViewModelTests.cs`; read `.opencode/task-board.md`, desktop XAML/VM/services, and listed test files. **No build, no `dotnet test`, no app launch, no screenshots** — all automated items are proposed runs, not results.
  - **Unresolved risks:** `ASSUMPTION:` the 45 modified + 10 untracked files are WIP with unknown build/test green status. Untracked tests/sources are unconfirmed contracts. `MainWindow.xaml` references `{DynamicResource ApplicationBackgroundBrush}` not defined in repo `Themes/Theme.xaml` (assumed from Wpf.Ui merged dictionaries; contract test only checks attribute string, not resolution). `PageContentMaxWidth` changed 1040→1680; `VisualMapperPhase4Tests.SourceModels_WideLayoutShowsAllThree_AndNarrowSwitchTogglesKeyboardAndMouse` should be re-run. Wheel tests use synthetic visual tree, integrations tests use in-memory transports, key-capture uses injected pointer predicate — real runtime paths unverified.
  - **Next ready tasks:** (1) Execute existing automated regression suites after WIP handoff (run-only pass per project; mark WIP failures) — `regression-tester` via `qa-lead`; (2) Confirm in-progress test/contract files + add open-dropdown wheel test (`IsDropDownOpen`) + confirm `ApplicationBackgroundBrush` resolution — Desktop engineering + `regression-tester`; (3) Manual GUI smoke + DPI screenshot pass for Cases 1–3 — Visual QA via `qa-lead` with desktop-control tooling; (4) Live named-pipe integration smoke with emulation running — integrations engineering + `regression-tester`; (5) Isolated-profile preset restart verification harness (avoid user `%AppData%`) — `qa-lead`. Recorded as `proposed` follow-ups, not yet promoted.
  - **Blocked / not tested:** all live-app GUI checks are `blocked` / `not tested` — Cases 1–5 manual steps require launching `Bread.Desktop.exe` and interacting with the live WPF window (theme/Mica/DPI 100–200%/min-size 1000×680, real-pointer capture, real wheel/ComboBox/nested scroll, live named pipe + emulation/driver approval, real restart in isolated profile). No app launch, desktop-control tooling, screenshots or DPI-scale sessions were executed in this read-only pass.

### BB-103 — Plan an independent UX follow-up for desktop window resizing and DPI states
- **Owner:** `ux-designer` via `design-lead`
- **Status:** `awaiting review`
- **Dependencies:** none
- **Acceptance criteria:** Read-only look-ahead produces an interaction/layout spec outline for window resizing and Windows display-scale states (100%, 125%, 150%, 200%) covering key screens, focus order, clipping/alignment risks, and what Visual QA must inspect with real screenshots. Explicitly mark assumptions and do not implement or edit files.
- **Expected files/components:** Read-only inspection of `src/Bread.Desktop/**` XAML and design docs; no edits.
- **Look-ahead / assumptions:** `ASSUMPTION:` this spec is preliminary and independent of BB-101/BB-102; it must not be treated as an approved layout contract until reviewed.
- **Handoff record:**
  - **Changed files:** none. `ux-designer` (child session `ses_d333d2d4affeBokqP5mnEHh7jQ` via `design-lead`) performed read-only inspection only (`read`/`glob`/`grep`); no source, XAML, theme, docs or board files touched. Lead's `git status --porcelain` shows same pre-existing WIP, no new files from BB-103.
  - **Decisions:** Shell facts confirmed: `MainWindow.xaml` `Width=1180 Height=820 MinWidth=1000 MinHeight=680`, `CenterScreen`, `ExtendsContentIntoTitleBar`, `NavigationView OpenPaneLength=212` left pane, fixed log `ListBox Height=130`, no `SizeChanged`/size persistence. No UI/design doc exists in `docs/`; tokens live only in `Themes/Theme.xaml` (`PageContentPadding 32,28,32,32`, `ControlMinHeight 36`, `PageContentMaxWidth 1680`). No DPI manifest/`dpiAware` in `src/Bread.Desktop`. Proposed sizing model: keep default composition point, propose min 960×600 @100% clamped to monitor `WorkArea`, persist/clamp `RestoreBounds`, align VisualMapper root to `PageContentMaxWidth=1680`; reflow bands across typical screens × 100/125/150/200% (current 1000×680 min cannot fit 1920×1080@200%, 1366×768@125%, 1280×720@150%; default 820 height overflows 1366×768@100% and 1920×1080@150% — DIP arithmetic only). Auto-compact nav rail below 1280 DIP content (WPF-UI behavior unverified). Scroll ownership catalogued per page (whole-page vs split-pane); Visual Mapper only row 3 scrolls and its lower workspace is ≈156 DIP at MinWidth (needs ≈1,076 DIP min). Clipping risk ranking: Visual Mapper, Masking rule grid, Devices (470 border), Presets/GameProfiles (280 column), Trajectory (304), Macro Studio (320), Analog Lab (non-wrapping StackPanels + 224 column), Controller Testing, Controllers (350), Diagnostics Lab, Timeline, Settings, Integrations, Install & Update, Home, Diagnostics, About, SetupWizardView (card MaxWidth 760). Focus/keyboard gaps: `SelectableListItem` `FocusVisualStyle={x:Null}` (no visible focus), log items non-focusable, `ModelViewport` `Focusable=false`/reset mouse-only, no `TabIndex`/access keys/`KeyDown` outside wizard, wizard lacks Escape/Enter and explicit focus restore, sub-36 DIP padded buttons (~24–28 DIP). Contrast: log timestamp `#64748B` on `#0B1220` ≈3.9:1 below WCAG AA 4.5:1 (arithmetic). Proposed focus order: pane toggle → nav items → header pills/actions → page content → log toggle → footer radios, moving focus to destination page on navigation.
  - **Checks/tests run:** read-only static inspection only by `ux-designer` and lead spot-checks: `MainWindow.xaml(.cs)`, `Themes/Theme.xaml`, `App.xaml`, `Bread.Desktop.csproj`, `ShellNavigation.cs`, `ModelViewport.cs`, all 18 `Views/Pages/*.xaml`, 4 component views, `SetupWizardView.xaml(.cs)`, repo grep for DPI/manifest/focus/keyboard terms, glob for manifests (none), read-only `git status --porcelain`. **No build, no `dotnet test`, no app launch, no XAML designer, no desktop-control tooling, no screenshots, no DPI-scale session.** All visual/runtime items are `not tested`.
  - **Unresolved risks:** `ASSUMPTION:` .NET 10 WPF defaults to PerMonitorV2 (unverified; if false 125–200% blurry and DIP hit-testing at risk). `ASSUMPTION:` no window-size/position persistence exists; default 1180×820 may exceed work area at several screen/scale combos. `ASSUMPTION:` current 1000×680 min + no clamping cannot fit 1920×1080@200% or 1366×768@125% (unobserved arithmetic). `ASSUMPTION:` WPF-UI `NavigationView` auto-compact, `NavigationViewItem` focus/activation and merged-brush contrast are library-dependent/unverified (`App.xaml` requests `Theme="Light"`). `ASSUMPTION:` log timestamp ≈3.9:1, Visual Mapper editor column ≈156 DIP at min, padded buttons ~24–28 DIP — arithmetic, not rendered. **Reconciliation flag:** specialist assumed no wheel-chaining mechanism and flagged nested-scroll chaining as possible defect, but current working tree has untracked `src/Bread.Desktop/Services/ScrollViewerWheelChaining.cs` + `ComboBoxWheelRouter.cs` registered in `App.xaml.cs:36-37` implementing inner→outer wheel hand-off; nested-scroll expectations must be verified against that uncommitted WIP and its interaction with `ModelViewport.OnMouseWheel` (`Handled`) is untested. Pre-existing WIP not modified. Spec is preliminary pending review; line citations reflect current WIP tree.
  - **Next ready tasks:** (1) Review/approve or request changes on this preliminary outline (Design lead/Director) before treating as layout contract; (2) Window fit & DPI baseline — Desktop engineering: confirm PerMonitorV2/add manifest if needed, clamp size/position to `WorkArea`, persist `RestoreBounds`, align VisualMapper root `MaxWidth`; (3) Critical layout reflow fixes after approval — Visual Mapper contexts/lower workspace + whole-page scroll, Masking rule-row wrap, Devices 470→MaxWidth, Controllers 350→MaxWidth, Analog Lab StackPanel; (4) Accessibility pass — focus visuals for `SelectableListItem`, keyboard path for 3D viewport, wizard Escape/Enter + focus restore, access keys/docs, sub-36 DIP targets; (5) Contrast & token cleanup — log timestamp, Visual Mapper badges, move hard-coded sizes/fonts into `Theme.xaml`; (6) Execute Visual QA screenshot matrix VQ-1..VQ-26 — `qa-lead`/Visual QA, `blocked` without real desktop rendering. Recorded as `proposed` follow-ups, not yet promoted.
  - **Blocked / not tested:** all rendered-UI/DPI checks are `not tested` — requires launching `Bread.Desktop.exe` under desktop-control tooling at 100/125/150/200% across window sizes (VQ-1..7 environment/DPI crispness, VQ-8..17 per-screen clipping/reflow, VQ-18..26 Tab focus, contrast, click targets, wheel-over-3D, Game Profiles InfoBar overlap). No build, launch, screenshots or DPI session performed; must never be recorded as passed without real screenshots.

### BB-104 — Verify Release build and full test suite for pending Phase 10C changes
- **Owner:** `release-lead` (via `build-engineer` / `release-tester`)
- **Status:** `complete`
- **Dependencies:** none
- **Acceptance criteria:** `dotnet build Bread.sln -c Release` completes and the full `dotnet test Bread.sln -c Release --no-build` suite runs; report exact build warnings/errors and per-project passed/failed/skipped totals plus any failure details. No source edits, no commits, no dependency installs. Confirm no additional working-tree changes beyond ignored build output.
- **Expected files/components:** read-only inspection of the whole solution; `dotnet build`/`dotnet test` only (bin/obj output ignored). No source/test/config/board edits.
- **Look-ahead / assumptions:** `ASSUMPTION:` pending uncommitted changes are expected to build and pass; any failure is reported as-is and blocks the commit decision pending Director review. Machine has 12 logical CPUs / 16 GB RAM; one heavy build+test job only.
- **Handoff record:**
  - **Changed files:** none. `release-lead` executed directly (1 of 3 slots; no specialists); no tracked/untracked source, test, config, docs or `.opencode` files edited. `git status --porcelain` before and after = 55 entries (45 `M` + 10 `??`), unchanged; HEAD `7c60ed8` on `main`. Only git-ignored `bin/`/`obj/` output produced.
  - **Checks/tests run:**
    - `dotnet --version` -> SDK `10.0.405`.
    - `dotnet build Bread.sln -c Release` -> exit 0, 9.348 s: **0 warnings, 0 errors**; all 13 solution projects built.
    - Required `dotnet test Bread.sln -c Release --no-build` -> **exit 1**, 15.988 s: passed 1782, failed 1, skipped 0, total 1783. Per project: Core 666/0/0, Infrastructure 84/0/0, Application 356/0/0, Desktop 466/0/0, Integrations 210 passed/1 failed/211 total.
    - Failure: `Bread.Integrations.Tests.ClientTests.AutoReconnect_AfterServerClose_ReconnectsAndRaisesEvents` — `Condition was not met within 2000 ms` at `tests/Bread.Integrations.Tests/ClientTests.cs:1265` (`WaitUntilAsync` waiting for `client.State == Reconnecting` after `first.CloseFromServer()`; test configured `ReconnectInitialDelay = 20 ms`; stack echoes line 1290).
    - Diagnostic rerun of only that test (`--filter FullyQualifiedName=...AutoReconnect_AfterServerClose_ReconnectsAndRaisesEvents`) -> exit 0, 1 passed (167 ms).
    - Diagnostic repeat of full suite -> exit 0, 13.771 s: all 5 projects passed, 1783 total (Integrations 211/211).
    - `dotnet sln Bread.sln list` -> 13 projects, 5 test projects all exercised. Total verification wall 83.1 s.
  - **Decisions (Director review):** build PASS. Required test run FAILED, so commit gate is held pending disposition. Failure is consistent with a **test-side timing race**: the client's `Reconnecting` state is only held for the 20 ms initial backoff delay and `WaitUntilAsync` polls every 10 ms (`ClientTests.cs:2229-2240`), so a delayed poll under parallel test load can miss the transient state and then never see it again; the diagnostic rerun and full-suite repeat both passed. No evidence of a product reconnect defect from this run alone, but it is not dismissed as a flake without a test fix and evidence. Opened BB-107 to make the wait event/history-based and stress-run it.
  - **Unresolved risks:** product reconnect path still needs stress verification (repeated runs); other transient-state polls at `ClientTests.cs:1265`, `1568`, `1612` use 20 ms/5 s delays — only line 1265 has a 20 ms window (others 5 s); if the fix shows the state truly never reached Reconnecting, treat as product bug. GUI/hardware/live named-pipe not tested (out of scope).
  - **Next ready tasks:** BB-107 (stabilize AutoReconnect test wait); after BB-107 and BB-105, rerun `dotnet build Bread.sln -c Release` + full `dotnet test Bread.sln -c Release --no-build` for a clean gate.
  - **Blocked / not tested:** Desktop GUI launch, live named-pipe/emulation, hardware, installer, manual UI checks — `not tested` (out of scope; GUI not launched).
  - **Follow-up clean gate after BB-107 (independent `release-lead` rerun, 2026-12-31):** `dotnet build Bread.sln -c Release` exit 0, 2.994 s, 0 warnings/0 errors, 13 projects. `dotnet test Bread.sln -c Release --no-build` exit 0, 10.696 s, **passed 1783 / failed 0 / skipped 0 / total 1783** (Core 666, Infrastructure 84, Application 356, Desktop 466, Integrations 211). Targeted AutoReconnect test 5/5 sequential runs passed. `git status --porcelain` unchanged 55 entries (45 `M` + 10 `??`); `ClientTests.cs` hash unchanged before/after; diff confirms history-based wait at lines 1265–1273 with assertions intact. **Clean gate: PASS.** Residual risk: timing-sensitive area remains; 5 runs + BB-107's 20 runs cannot prove zero flake risk; GUI/live pipe/hardware still `not tested`.

### BB-105 — Independent pre-commit review of pending uncommitted changes
- **Owner:** `review-lead` (via `security-reviewer` and/or `correctness-reviewer`)
- **Status:** `complete`
- **Dependencies:** none
- **Acceptance criteria:** read-only review of the pending `git diff` and untracked source/test files; identify any blocking correctness, security, concurrency or data-loss issue with file/line references, and list non-blocking observations separately. Focus areas: integration client identity/grants/named-pipe protocol and deny cooldown/last-seen persistence; global ComboBox/ScrollViewer wheel hooks and lifetime; Presets key capture/save changes; theme/brush resource changes; docs claims vs confirmed tests. No edits, no build required.
- **Expected files/components:** read-only inspection of all pending modified/untracked files (excluding `.opencode/**` and `opencode.json`).
- **Look-ahead / assumptions:** `ASSUMPTION:` review is pre-commit risk triage, not a substitute for the build/test run in BB-104; GUI/hardware behavior remains `not tested` without desktop control.
- **Handoff record:**
  - **Changed files:** none. `review-lead` + `security-reviewer` (`ses_d32aa8c3cffeqc6tmaOXctN5Hg`, 2 slots) read-only; all 45 modified + 8 untracked product files covered (`.opencode/**`, `opencode.json` excluded); 55 dirty entries unchanged. No builds/tests/app launch/GUI/pipe run by BB-105.
  - **Verdict:** **needs-fix** for two blocking findings present at `HEAD` before this diff, **not regressions introduced by the pending diff**. Director decision: **waive B1/B2 as pre-existing out-of-scope debt for commit `5a96a8b`** and schedule them as the top follow-ups (BB-108, BB-109); the pending diff has no newly introduced blocking regression and is accepted for commit with follow-ups.
  - **Blocking findings (pre-existing; fixed separately):**
    - **B1 — Named-pipe capacity overflow faults/disables the whole bridge** (`NamedPipeExternalInputTransport.cs:171-175`, `:189-256`, `:291-332`; bridge fault handler `IntegrationBridgeService.cs:3308-3404`). Listener uses `_maxConnections + 1`; at 8 clients + 1 listener the accepting listener consumes the last instance, immediate `TryCreateListener` fails, `Fault` disables the bridge and drops all sessions instead of rejecting the 9th client with `too-many-connections`. No real-pipe capacity test (fake-transport only). **Follow-up BB-108.**
    - **B2 — Target-process gate full-path restriction bypassed by a same-named executable** (`IntegrationBridgeService.cs:2576-2601` `MatchesTarget`): after checking exact path, it unconditionally falls through to name/file-name matching, so configured `C:\Games\Target.exe` opens the gate for `C:\Other\Target.exe`, contradicting README path behavior. Missing same-name/different-path test. **Follow-up BB-109.**
  - **Non-blocking observations (key ones):**
    - **Presets capture Space/Enter** (new in pending diff): focused capture button activates on Space/Enter while `PresetsViewModel` captures those keys, immediately re-arming capture or cancelling instead of capturing; `PresetsPage.xaml:460-466`, `PresetsViewModel.cs:630-721`; tests don't cover button keyboard activation. **Follow-up BB-110.**
    - Presets capture silently non-functional when Raw Input capture is stopped; plain bool `_isCapturingKey`/`_disposed` read on callback thread; `IsUiMouseInput` pointer check can race pointer movement. Wheel routing ignores delta magnitude/precise touchpad and lacks open-dropdown `IsDropDownOpen` test; `ViewportHeight` NaN pre-layout unguarded. Theme/XAML: WPF-UI resource names exist in package strings but rendering/layout unverified. `ApplicationBackgroundBrush` remains unverified at runtime.
    - Docs drift: `docs/settings-schema.md:201-218` omits grant identity fields and says `lastSeenUtc` only written on next grant save (contradicts throttled persistence); `README.md:362,367` says max-width 1040 vs token 1680; `protocol-v1.md:63,66,68` `latchedSlot` omission vs client fallback; `protocol-v1.md:239` `approval-timeout` listed as error code though emitted as `approval.result` reason `timeout`; protocol says approval prompt shows size but UI shows path + SHA-256. **Follow-up BB-111.**
    - `.gitignore` diff only removes trailing newline (included in commit). Integration target-gate fails open preserving prior state on enumeration failure; revoke disk grant may reappear after restart if save fails (documented); approval rollback best-effort; cooldown-denied hello briefly populates ClientId/Name; some pre-handshake send results ignored; client `_writeLock` not disposed (likely harmless); identity hashing TOCTOU documented/accepted.
    - **Confirmed contracts:** new identity/grant/deny cooldown/last-seen/keepalive/reconnect/state.release logic is consistent with docs; `BreadHost` integration mode switch serialized; desktop wheel/capture/theme/Settings preview/Integrations UI have no additional blocking findings beyond above.
    - **Test/doc status update:** BB-104's 1 failure is resolved by BB-107 + clean-gate rerun (1783/1783 passed), so README's 1783-test claim is accurate for the committed tree.
  - **Checks/tests run:** read-only `git status`, `git diff`, `git show HEAD:<file>` comparisons, targeted source traces/greps; no build/test/app launch. Test evidence referenced from BB-104/BB-107/clean-gate rerun.
  - **Unresolved risks:** B1/B2 unfixed in commit `5a96a8b` (waived pre-existing debt, scheduled P0); live named-pipe capacity/rejection, live client/host processes, real target-process matching, WPF Space/Enter capture activation, wheel/dropdown behavior, theme/DPI rendering, GUI/hardware — all `not tested`.
  - **Next ready tasks:** BB-108 (B1), BB-109 (B2), BB-110 (Presets capture activation), BB-111 (docs sync); clean gate passed and commit made.
  - **Blocked / not tested:** all runtime/GUI/desktop-control/hardware checks `not tested` (read-only review).

### BB-106 — Draft prioritized post-commit improvement backlog
- **Owner:** `engineering-lead` (via `software-architect`)
- **Status:** `complete`
- **Dependencies:** read-only look-ahead; does not block BB-104/BB-105 or the commit
- **Acceptance criteria:** read-only inspection yields a prioritized list of 5–8 concrete improvement items grounded in the current tree, README pending-validation list, BB-101/BB-102/BB-103 handoff notes, and the uncommitted changes; each item gives goal, why now, file/component scope, rough size (S/M/L), acceptance criteria, and dependencies/risks. Distinguish what can be done offline (code/tests/docs) from what needs a real desktop session or hardware. No edits or builds.
- **Expected files/components:** read-only inspection of `README.md`, `docs/**`, `.opencode/task-board.md`, `src/**` and `tests/**` as needed; no edits.
- **Look-ahead / assumptions:** `ASSUMPTION:` improvement ideas are proposals only until the Director promotes them to `ready` on the board; nothing in this task changes product contracts or confirms runtime behavior.
- **Handoff record:**
  - **Changed files:** none. `engineering-lead` + one read-only `software-architect` slice (`ses_d32a96ee5ffevruH28pn4eFKdv`, 2 slots) performed static read-only inspection; no source, tests, docs, `.opencode` or git state touched. No build/test/app launch/desktop/hardware checks.
  - **Decisions — recommended backlog (ordered; details in worker handoff):**
    1. **P1 Integration host/grants/identity hardening (M, offline):** transport-fault path vs dirty `LastSeenUtc` flush (`IntegrationBridgeService.HandleTransportFaultAsync` vs `DisableCoreAsync`), deny cooldown injectable clock (`DenyAsync`), grant store atomic `.bak` copy/stale `.tmp-<guid>` cleanup and `TryRevoke` save-failure test, injectable `ClientProcessIdentity` resolver seam, docs defining which operations update `lastSeenUtc`. Scope: `IntegrationBridgeService.cs`, `IntegrationGrantStore.cs`, `ClientProcessIdentity.cs`, related tests/docs.
    2. **P2 Desktop bootstrap seam + decouple `SlotViewModel` from Infrastructure (M, offline):** extract testable composition/bootstrap from `App.OnStartup` (injectable data path, host/UI factories), cover settings/host/partial-startup failure paths; remove direct `HidMaestroOutputTester` reference (already abstracted by `BreadHost.ApplyOutputTestPattern`), keep 4 output-test patterns and behavior order.
    3. **P3 Wheel routing + key capture hardening/tests (S/M, mostly offline):** `ComboBoxWheelRouter.OnPreviewMouseWheel` should respect pre-handled events; add open-dropdown (`IsDropDownOpen`) test, horizontal-only/nested boundary tests; key-capture dispose/close cancellation + shared key-filter parity edge tests; real pointer/tray/DPI stays manual.
    4. **P4 Client lifecycle hardening (S/M, offline):** revalidate/clone mutable `BreadIntegrationClientOptions` on reconnect attempts, ensure `Reconnected` cannot fire after disposal/generation change, document/test manual `ConnectAsync` during in-flight attempt and dispose wait bound.
    5. **P5 BB-103 implementation pass (M/L, partly offline, depends on Design/Director approval):** PerMonitorV2 manifest/high-DPI declaration, clamp default/min window bounds to `WorkArea` + persist `RestoreBounds` with pure clamp tests, visible focus for `SelectableListItem`, log timestamp ≥4.5:1 contrast, wizard Escape/Enter/focus restore, long SHA/path wrap and tray pending-count truncation, approved layout reflows; confirm/define `ApplicationBackgroundBrush` resolution.
    6. **P6 Sample + docs sync (S, offline):** sample lacks keepalive/auto-reconnect options; `docs/settings-schema.md` grants section omits identity fields and says `lastSeenUtc` only written on next grant save (contradicts throttled persistence); README still says `PageContentMaxWidth` 1040 vs token 1680; protocol doc says approval prompt shows path + SHA-256 **and size** while UI shows path + SHA-256; README counts/pending wording to update after BB-104/commit.
    7. **P7 Real Windows/desktop validation: live bridge + input/theme smoke (L, blocked):** live named-pipe identity/approval/deny/revoke/keepalive/reconnect/state.release, real pointer key capture, wheel over closed/open ComboBox + nested scroll, theme preview/Mica/tray notification; requires real desktop-control tooling + isolated profile.
    8. **P8 Real DPI/visual QA matrix + hardware sanity (L, blocked):** BB-103 VQ-1..VQ-26 at 100/125/150/200% across screen sizes, screenshots per item, new Integrations cards/tray, `ModelViewport` wheel behavior, hardware smoke; requires real desktop/DPI/hardware.
  - **Checks/tests run:** static read-only only — board/README/docs reads, read-only `git status`/`git log`/`git diff` targets, source inspection of `App.xaml.cs`, `MainWindow.xaml(.cs)`, `AppUiPointer.cs`, wheel routers, `ThemeService.cs`, `SlotViewModel.cs`, `Bread.Desktop.csproj`, `ModelViewport.cs`, `VisualMapperViewModel.cs`, `samples/Bread.Integrations.Sample/Program.cs`, `BreadIntegrationClientOptions.cs`, tests listed in handoff. **No build, no `dotnet test`, no app launch, no screenshots, no DPI/hardware session, no git mutations.**
  - **Unresolved risks:** all findings static; line numbers approximate to current WIP tree. `ASSUMPTION:` `ApplicationBackgroundBrush` comes from WPF-UI merged dictionaries (unverified runtime); PerMonitorV2 default unverified; BB-103 spec is preliminary and not an approved layout contract; integration identity TOCTOU/DoS windows and replay/keepalive timing need real Windows validation; README counts may change after BB-104/test fix.
  - **Next ready tasks:** Director to accept/hand off P1/P2/P3/P6 as follow-up tasks; P5 gated on BB-103 review; P7/P8 `blocked` on real desktop/hardware tooling.
  - **Blocked / not tested:** all runtime WPF/named-pipe/DPI/hardware behavior `not tested`; BB-104/BB-105 results were unknown during planning.

### BB-107 — Stabilize transient-state wait in AutoReconnect client test
- **Owner:** `engineering-lead` (via `bugfix-engineer` or `feature-engineer`)
- **Status:** `complete`
- **Dependencies:** BB-104 failure finding; coordinate with BB-105 if review flags the same file. Only this test file may be edited.
- **Acceptance criteria:** In `tests/Bread.Integrations.Tests/ClientTests.cs`, fix `AutoReconnect_AfterServerClose_ReconnectsAndRaisesEvents` (line ~1265) so it no longer depends on polling the transient `Reconnecting` state during the 20 ms initial backoff window — wait on recorded state history/event (the test already records `states` under lock and counts `Reconnecting` events) or another deterministic signal, while keeping the existing behavioral assertions (Reconnecting not Approved/no grants, reconnecting event, second hello/HelloOk, Approved, reconnected event, calls==2, state history order, sequence reset). Do NOT change product source unless evidence proves the reconnect state is genuinely skipped; if evidence points to a product defect, stop and report with details instead. Verify with repeated runs of the targeted test (at least 20 iterations) plus a full `dotnet test Bread.sln -c Release --no-build` and report exact counts. No commits.
- **Expected files/components:** `tests/Bread.Integrations.Tests/ClientTests.cs` only (single active editor: you/your specialist). No other files, no `.opencode`, no docs.
- **Look-ahead / assumptions:** `ASSUMPTION:` failure is test-side timing sensitivity (see BB-104: Reconnecting window = `ReconnectInitialDelay` 20 ms, `WaitUntilAsync` polls every 10 ms); diagnostic rerun and repeated full suite passed. If that assumption is wrong, report rather than weakening assertions.
- **Handoff record:**
  - **Changed files:** `tests/Bread.Integrations.Tests/ClientTests.cs` only (still one of the 45 pre-existing `M` entries; 55 dirty entries before/after unchanged). In `AutoReconnect_AfterServerClose_ReconnectsAndRaisesEvents` the wait for `client.State == Reconnecting` now waits on the lock-protected recorded `states` history containing `IntegrationClientState.Reconnecting` (with explanatory comment). All behavioral assertions preserved verbatim: not Approved/empty grants, reconnecting event, second hello, HelloOk, Approved, reconnected event, calls==2, state order (Connecting directly follows Reconnecting), sequence resets to 1. No product source edited.
  - **Decisions:** Confirmed test-side timing race by reading `BreadIntegrationClient.CompleteConnection` (`_state = Reconnecting` -> synchronous `StateChanged` -> `StartReconnectLoop`) and `ReconnectLoopAsync` (raises `Reconnecting`, waits 20 ms initial delay, then `ConnectCoreAsync` sets `Connecting`). Waiting on recorded history is deterministic and still fails if the client ever skips `Reconnecting`. Left other transient waits (`ClientTests.cs:1568`, `:1612`, 5 s delays) untouched.
  - **Checks/tests run:** `dotnet build tests/Bread.Integrations.Tests/Bread.Integrations.Tests.csproj -c Release` -> 0 warnings/0 errors (3.93 s). Targeted test loop 20 iterations -> 20/20 passed. `dotnet build Bread.sln -c Release` -> 0 warnings/0 errors (8.39 s), 13 projects. `dotnet test Bread.sln -c Release --no-build` -> **passed 1783, failed 0, skipped 0, total 1783** (Core 666, Infrastructure 84, Desktop 466, Application 356, Integrations 211).
  - **Unresolved risks:** 20 iterations + 1 full-suite run only; extreme CPU contention not simulated; other two transient waits unchanged. GUI/live pipe/hardware not tested (out of scope).
  - **Next ready tasks:** independent clean-gate rerun by `release-lead`; then commit after BB-105 review.
  - **Blocked / not tested:** Desktop GUI launch, live named-pipe transport, hardware, installer - `not tested` (out of scope).

## Post-commit follow-ups (Phase 10C committed as `5a96a8b`)

### BB-108 — Fix named-pipe capacity overflow faulting the whole bridge (B1)
- **Owner:** `integration-engineer` via `engineering-lead`
- **Status:** `ready`
- **Dependencies:** none (BB-105 finding B1, pre-existing at `7c60ed8`; waived for commit `5a96a8b`)
- **Acceptance criteria:** With the real `NamedPipeExternalInputTransport` at capacity, an over-capacity client is rejected with `too-many-connections` while existing approved clients stay connected and the bridge remains enabled (no `Fault`, no session teardown). Add a real-named-pipe test (for example `maxConnections: 1`: first client stays connected, second is rejected, bridge/listener healthy) rather than fake-transport only. Existing integration suite stays green. Independent review required.
- **Expected files/components:** `src/Bread.Application/Integrations/NamedPipeExternalInputTransport.cs`, `tests/Bread.Application.Tests/NamedPipeExternalInputTransportTests.cs` (or equivalent new/existing test file), optionally `IntegrationBridgeService.cs` only if required by the fix. No docs/README (BB-111 owns docs).
- **Look-ahead / assumptions:** `ASSUMPTION:` fix is listener headroom and/or retrying listener creation when at capacity instead of `Fault`; verify exact named-pipe instance accounting on Windows with a real-pipe test. Desktop/live bridge GUI verification remains `not tested`.
- **Handoff record:**
  - _Not started; ready to dispatch._

### BB-109 — Fix target-process gate full-path restriction bypass (B2)
- **Owner:** `bugfix-engineer` via `engineering-lead`
- **Status:** `ready`
- **Dependencies:** none (BB-105 finding B2, pre-existing at `7c60ed8`; waived for commit `5a96a8b`)
- **Acceptance criteria:** `MatchesTarget` requires the normalized full executable path to match when the target is a rooted/full path and the running process exposes an executable path; bare-name matching only applies when the target is a bare name or the process path is unavailable. Add test with configured `C:\Games\Target.exe` and process `C:\Other\Target.exe` (name `Target`) expecting gate closed; keep/add path-match, bare-name-match and missing-process-path cases. Docs wording left to BB-111. Existing integration/host suites green; independent review required.
- **Expected files/components:** `src/Bread.Application/Integrations/IntegrationBridgeService.cs` (`MatchesTarget` and related normalization), `tests/Bread.Application.Tests/IntegrationBridgeServiceTests.cs`. No docs/README.
- **Look-ahead / assumptions:** `ASSUMPTION:` target path normalization should compare full paths case-insensitively and avoid basename fallback for path-like targets. Real live target-process matching remains `not tested` without a desktop session.
- **Handoff record:**
  - _Not started; ready to dispatch._

### BB-110 — Fix Presets key capture Space/Enter button activation and capture-state edges
- **Owner:** `feature-engineer` via `engineering-lead`
- **Status:** `ready`
- **Dependencies:** none (BB-105 non-blocking finding, new in pending diff, committed in `5a96a8b`)
- **Acceptance criteria:** Pressing Space or Enter while the capture button has keyboard focus no longer re-arms/cancels capture unexpectedly; the intended key is captured once (or cancel via the button's explicit cancel path remains deliberate and tested). Add regression coverage (view-model/page-contract or STA test) and keep click-outside/own-UI mouse filtering, target/page-change cancellation. Optionally surface/disable capture with a clear state when Raw Input capture is stopped, and use safe state publication for flags read on the input callback thread. Manual WPF focus/keyboard check remains `not tested` until real desktop control exists. Independent review required.
- **Expected files/components:** `src/Bread.Desktop/Views/Pages/PresetsPage.xaml`, `PresetsPage.xaml.cs`, `src/Bread.Desktop/ViewModels/PresetsViewModel.cs`, `tests/Bread.Desktop.Tests/PresetsViewModelTests.cs`, `Tests/Bread.Desktop.Tests/PresetsPageContractTests.cs` equivalents. No unrelated pages.
- **Look-ahead / assumptions:** `ASSUMPTION:` suppress button keyboard activation while capture is armed (e.g., handled PreviewKeyDown / focus handling) rather than changing global capture semantics; verify with tests and mark GUI focus behavior `not tested`.
- **Handoff record:**
  - _Not started; ready to dispatch._

### BB-111 — Docs sync: grants identity fields, max-width, protocol details, counts
- **Owner:** `technical-writer` / `user-guide-writer` via `docs-lead`
- **Status:** `ready`
- **Dependencies:** none; docs-only. `BB-109` must not edit docs so there is one active editor per docs file.
- **Acceptance criteria:** `docs/settings-schema.md` grants section documents additive `executablePath`/`executableSha256`/`executableSizeBytes`, legacy grant re-approval, save rollback, and throttled `lastSeenUtc` persistence (at most once per 30 s, flushed on bridge disable) matching code/README; README `PageContentMaxWidth` text updated from 1040 to 1680 (line ~362/367) while keeping the `VisualMapperPage` exemption accurate; `docs/integrations/protocol-v1.md` aligns `latchedSlot` omission/fallback semantics, `approval-timeout` representation, and the executable-identity fields shown in the UI (path + SHA-256, not size unless UI adds it); README test count 1783 matches the verified clean-gate run and pending-validation sections remain `not tested` where applicable. No behavior claims beyond code/tests.
- **Expected files/components:** `docs/settings-schema.md`, `docs/integrations/protocol-v1.md`, `docs/integrations/client-guide.md`, `README.md`. No source/test/sample edits.
- **Look-ahead / assumptions:** `ASSUMPTION:` docs claims follow current code; if any code/docs mismatch is found that needs behavior change, report it instead of documenting unconfirmed behavior. Sample client option docs deferred to BB-115.
- **Handoff record:**
  - _Not started; ready to dispatch._

### BB-112 — Integration host, grants and identity correctness hardening (BB-106 P1)
- **Owner:** `engineering-lead` (via `software-architect` / `integration-engineer`)
- **Status:** `proposed`
- **Dependencies:** BB-108, BB-109 (shared files with `IntegrationBridgeService.cs`)
- **Acceptance criteria:** (a) transport-fault path flushes dirty `LastSeenUtc` or documents intentional drop with fake-clock test; (b) deny cooldown uses injectable time source; tests cover expiry, rollback, prune, clear on approve/revoke/auto-approve; (c) grant store uses atomic/temp-replace backup, cleans stale `.tmp-<guid>` on load, and tests `TryRevoke` save-failure behavior; (d) `ClientProcessIdentity` resolver injectable/testable for null/unreadable/oversize/failure branches; (e) docs define which operations update `LastSeenUtc`.
- **Expected files/components:** `src/Bread.Application/Integrations/IntegrationBridgeService.cs`, `IntegrationGrantStore.cs`, `ClientProcessIdentity.cs`, `tests/Bread.Application.Tests/{IntegrationBridgeServiceTests,IntegrationGrantStoreTests,IntegrationClientIdentityTests,IntegrationsHostTests}.cs`; docs coordination via BB-111/docs-lead. Real Windows P/Invoke/ACL/TOCTOU still need desktop session.
- **Look-ahead / assumptions:** `ASSUMPTION:` keep grant identity comparison semantics unchanged; add only small internal seams/clocks. Real pipe ACL/TOCTOU behavior remains `not tested`.
- **Handoff record:**
  - _Not started; proposed from BB-106 handoff._

### BB-113 — Desktop testable bootstrap seam + decouple `SlotViewModel` from Infrastructure (BB-106 P2)
- **Owner:** `engineering-lead` (via `software-architect` / `refactoring-engineer`)
- **Status:** `proposed`
- **Dependencies:** none
- **Acceptance criteria:** (a) startup/composition extracted from `App.OnStartup` into a non-WPF bootstrap type with injectable data directory, host factory and UI callbacks; (b) tests cover settings-load failure, host-create failure, partial startup failure and second-instance/driver-helper branches without launching `App`; (c) no Desktop source references `Bread.Infrastructure` types directly; output-test pattern count/descriptions unchanged (4 patterns) and `SlotViewModel` tests pass; (d) `OnStartup`/`OnExit` behavior order unchanged; dispatcher/UI-thread affinity preserved.
- **Expected files/components:** `src/Bread.Desktop/App.xaml.cs`, new bootstrap/composition class, `MainViewModel.cs`, `SlotViewModel.cs`, `src/Bread.Application/BreadHost.cs` (if additive metadata needed), `tests/Bread.Desktop.Tests/*` (new bootstrap tests, `SlotViewModelTests.cs`).
- **Look-ahead / assumptions:** `ASSUMPTION:` this is a behavior-preserving refactor; real startup/tray/hotkey behavior remains `not tested` without desktop session.
- **Handoff record:**
  - _Not started; proposed from BB-101/BB-106._

### BB-114 — Wheel routing and shared key-filter hardening (BB-106 P3)
- **Owner:** `engineering-lead` (via `feature-engineer` / `bugfix-engineer`)
- **Status:** `proposed`
- **Dependencies:** BB-110 for `PresetsViewModel` key-capture overlap
- **Acceptance criteria:** pre-handled preview wheel events are not double-scrolled/handled; tests cover open dropdown (`IsDropDownOpen`) native behavior (`Route` false), horizontal-only viewers, nested boundary, and `ViewportHeight` NaN safety; decide/document wheel delta magnitude handling; key-capture dispose/window-close cancellation and shared key-filter parity with Visual Mapper covered or documented; no change to documented own-UI mouse capture behavior.
- **Expected files/components:** `src/Bread.Desktop/Services/ComboBoxWheelRouter.cs`, `ScrollViewerWheelChaining.cs`, `AppUiPointer.cs`, `tests/Bread.Desktop.Tests/ScrollWheelRoutingTests.cs`, relevant Presets tests; optional shared key-filter helper.
- **Look-ahead / assumptions:** `ASSUMPTION:` unit/STA tests remain synthetic visual trees; real pointer/tray/DPI behavior needs desktop session (`not tested`).
- **Handoff record:**
  - _Not started; proposed from BB-106 P3 and BB-105 observations._

### BB-115 — Client lifecycle hardening and sample keepalive/reconnect options (BB-106 P4/P6 sample)
- **Owner:** `engineering-lead` (via `feature-engineer`)
- **Status:** `proposed`
- **Dependencies:** BB-111 (docs ownership for client-guide wording)
- **Acceptance criteria:** options revalidated/cloned on reconnect attempts with mutation-bypass test; `Reconnected` never raised after disposal/generation change, with deterministic test; manual `ConnectAsync` during in-flight attempt documented/tested; dispose wait bound met or accurately documented; `samples/Bread.Integrations.Sample/Program.cs` supports `--keepalive <seconds>`, `--auto-reconnect`, `--reconnect-initial-delay`, `--reconnect-max-delay`, `--reconnect-max-attempts`, reports Reconnecting/Reconnected/Denied/Revoked and survives reconnect in `aim` mode; docs option tables updated (coordinate docs through docs-lead/BB-111).
- **Expected files/components:** `src/Bread.Integrations.Client/BreadIntegrationClient.cs`, `BreadIntegrationClientOptions.cs`, `tests/Bread.Integrations.Tests/ClientTests.cs`, `samples/Bread.Integrations.Sample/Program.cs`; docs via docs-lead.
- **Look-ahead / assumptions:** `ASSUMPTION:` no new public API unless necessary; timing-hook tests deterministic; live two-process sample smoke remains `blocked` without real session.
- **Handoff record:**
  - _Not started; proposed from BB-106 P4/P6 and BB-105 observations._

### BB-116 — BB-103 UX/DPI implementation pass: window fit, accessibility, layout hardening
- **Owner:** `engineering-lead` with `design-lead` review
- **Status:** `proposed`
- **Dependencies:** BB-103 review/approval (currently `awaiting review`; spec is preliminary and not yet an approved layout contract)
- **Acceptance criteria:** after BB-103 acceptance: high-DPI awareness declared/documented (PerMonitorV2 or justified default); window default/min bounds clamped to monitor `WorkArea`, restore bounds persisted, pure clamp logic unit-tested; `SelectableListItem` visible focus visual; log timestamp contrast ≥4.5:1 with token test; wizard Escape/Enter/focus restore; long SHA/path wrapping and tray pending-approval status not truncated out; approved per-page layout reflows applied; `ApplicationBackgroundBrush` resolution confirmed or fallback defined; `ThemeContractTests` updated deliberately. Rendered verification remains `not tested` until BB-118.
- **Expected files/components:** `src/Bread.Desktop/Bread.Desktop.csproj` (manifest if needed), `Views/MainWindow.xaml(.cs)`, `Themes/Theme.xaml`, `Views/Pages/IntegrationsPage.xaml`, `TrayIconService.cs`, `MainViewModel.cs`, approved page XAML; `tests/Bread.Desktop.Tests/ThemeContractTests.cs` + new logic tests.
- **Look-ahead / assumptions:** `ASSUMPTION:` stage baseline (DPI/bounds/focus/contrast) before per-page reflows; no layout claims without rendered screenshots (BB-118).
- **Handoff record:**
  - _Not started; proposed from BB-103/BB-106 P5. Awaiting BB-103 review first._

### BB-117 — Real Windows/desktop validation: live integration bridge and input/theme smoke (BB-106 P7)
- **Owner:** `qa-lead` (via `application-test-operator` / `exploratory-tester`)
- **Status:** `blocked`
- **Dependencies:** real desktop-control tooling, isolated profile path, running `Bread.exe`; not available to agents per company guide
- **Acceptance criteria:** execute and capture evidence per scenario: enable bridge while emulating; connect sample/custom executable over real named pipe; approve/deny/revoke; identity mismatch re-prompt; legacy grant re-approval; `identity-unavailable`; 30 s deny cooldown; keepalive timeout/auto-reconnect; `state.release` on dispose; real click-outside key capture vs own-UI; wheel over closed/open ComboBox and nested ScrollViewer; theme preview/Mica; tray approval notification. Record pass/fail and repro; any failure becomes a bug task. Unavailable checks stay `not tested`, never pass.
- **Expected files/components:** live `Bread.exe` + `samples/Bread.Integrations.Sample` (or custom client), isolated `%LocalAppData%` profile; evidence logs/screenshots in temp; no product edits except bug follow-ups.
- **Look-ahead / assumptions:** `ASSUMPTION:` no native desktop-control tool is exposed to agents; this task stays `blocked` until a real session/tooling exists. Real hardware/emulation needed for some scenarios.
- **Handoff record:**
  - _Blocked: no desktop-control tooling / interactive Windows session available to agent workers._

### BB-118 — Real desktop DPI/visual QA matrix (BB-103 VQ-1..VQ-26) + hardware sanity (BB-106 P8)
- **Owner:** `qa-lead` (via `visual-qa-engineer` / `hardware-compatibility-engineer`)
- **Status:** `blocked`
- **Dependencies:** BB-116 implementation and approved BB-103 spec; real desktop/DPI session and hardware; tooling unavailable to agents
- **Acceptance criteria:** screenshots/evidence at 100/125/150/200% across 1366×768/1920×1080/ultrawide for VQ-1..VQ-26 (per-screen clipping/reflow, focus order, contrast, click targets, wheel-over-3D, Game Profiles InfoBar, new Integrations cards, tray); hardware smoke with HIDMaestro driver/physical controller/mouse as available; pass/fail per item with repro; defects filed as bug tasks. No pass without screenshots.
- **Expected files/components:** live `Bread.exe` under multiple display scales/window sizes; screenshot/evidence files in temp; no source edits.
- **Look-ahead / assumptions:** `ASSUMPTION:` cannot run until desktop-control/screenshot tooling and hardware access exist; stays `blocked`.
- **Handoff record:**
  - _Blocked: no rendered desktop/screenshot or hardware session available to agent workers._
