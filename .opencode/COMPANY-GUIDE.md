# BreadBox Engineering Company — Operating Guide

This guide covers the upgraded, continuous-development setup in `.opencode/`, including the Product Intelligence & Innovation function. It was verified against the installed LarpCode runtime (`opencode-cli` v1.1.1). Use only features listed as supported here; do not assume a prompt creates a scheduler.

## Starting the Company Director in LarpCode

1. Open the LarpCode desktop app.
2. Open the `KeyboardSplitterXbox-master` project folder (the repository root that contains `opencode.json` and `.opencode/`).
3. Start a new session. This project sets `default_agent` to `company-director`, so Company Director is the default primary agent for new sessions opened in this folder.
4. In the prompt composer, the agent picker tooltip/accessible label is **Choose agent**. If the session is not already on **Company Director** (agent id `company-director`), open that picker and select it. Agents are per-session, so an older session in another agent will not switch by itself.
5. Send the work request. Good first prompts: "Read `.opencode/task-board.md` and plan the next steps for <feature>"; "Run the next ready task and update the board with handoffs"; or "Queue look-ahead architecture, QA, design, review and docs tasks for <feature>."

CLI equivalent from the repository root:

```powershell
& 'C:\Users\Atawaji Nathaniel\AppData\Local\Programs\LarpCode\desktop-pkg\resources\opencode-cli.exe' run --agent company-director "<request>"
```

## Runtime features actually used

| Capability | Status | How this setup uses it |
|---|---|---|
| `default_agent` in `opencode.json` | Supported | Set to `company-director` (replaces the invalid `lead`). |
| Global `permission.subagent: "deny"` | Supported | Denies delegation by default for every agent, including built-ins. |
| Per-agent frontmatter `permission.subagent` map (`"*": deny` plus named allows) | Supported | Director may call only the 8 leads; each lead may call only its own assigned specialists; all 42 specialists (including `product-intelligence-researcher`) are denied. |
| `experimental.subagent_depth: 2` | Supported | Allows Director (depth 0) → Lead (depth 1) → Specialist (depth 2). Specialists cannot nest further. |
| Background `subagent` tool | Supported | Always asynchronous: returns a session ID immediately and later delivers a completion notification. Follow-ups reuse the returned `sessionID`. |
| Persistent task board | Implemented as files | `.opencode/task-board.md`, with formats in `.opencode/templates/`. The Director is the only board editor. |
| Session lookup / API `wait` / `interrupt` | Server-side only | No agent-facing wait or cancel tool exists. Agents rely on runtime completion notifications; the Director must never poll, sleep or duplicate running work. |
| In-app `browser` tools | Available in runtime, denied by default in generated agent permissions | They drive Chromium tabs in the LarpCode Review pane only. They are **not** native Windows/WPF desktop control. |
| Native desktop control for BreadBox WPF | Available via project skills (verified on this machine, 2026-12-31) | `.opencode/skills/breadbox-desktop-control` provides PowerShell + Win32 + UI Automation scripts (launch with `%LocalAppData%\Bread` backup/manifest and session-only `closeToTray=false` override, real `PrintWindow`/`CopyFromScreen` screenshots, UIA tree, UIA actions/pointer clicks, resize/maximize/minimize/tray restore, key/text sending, graceful close + hash-verified profile restore). Verified at 1920×1080 @100% on `pwsh` 7.7.1 (`DPI_AWARENESS=SystemAware`) with real `Bread.exe`; limits are documented in the skill (hardware/driver/UAC, physical input, virtual gamepad output, tray-icon automation, non-100% display scales, locked desktop, and some `ui-act`/capture/stop paths remain `not tested`). Actual launch/exercise still requires user authorization; build, unit tests, code review and XAML reading are not GUI passes. |
| Skills (`SKILL.md`) loading via runtime `skill` tool | Supported | User/global skill files (for example the `breadbox-parallel-coordination` skill in LarpCode's config `skills/<name>/SKILL.md`) are discovered by the runtime and exposed through the `skill` tool. Read-only agents retain skill access; the default `browser` skill deny remains. Project-local skills in `.opencode/skills/<id>/SKILL.md` are also discovered; `.opencode/skills/breadbox-build` and `.opencode/skills/breadbox-desktop-control` load through the `skill` tool (verified 2026-12-31). No project-local custom skill is required for the Product Intelligence workflow; it is defined in the agent and templates. |
| Scheduled / continuous research | Not available (not verified as supported) | `opencode-cli` v1.1.1 exposes no scheduler, cron or continuous-monitoring command/config in `--help`, `settings` or plugin/session commands. Product Intelligence research runs on demand via the Company Director; never claim continuous background monitoring or create a fictional scheduler. |

## Task board protocol

- File: `.opencode/task-board.md` (rules, status summary, task entries). Only the Company Director edits it; workers return handoffs in their final messages and the Director records them. This keeps one writer on the board while parallel workers edit independent files.
- Required per-task fields: ID (`BB-###`), title, **owner**, **status**, **dependencies**, **acceptance criteria**, **expected files/components**, **handoff record**.
- Allowed statuses, exactly: `proposed`, `ready`, `running`, `blocked`, `awaiting review`, `complete`, `cancelled`.
- Lifecycle: `proposed` → `ready` when criteria, dependencies and expected files are concrete → `running` when a worker starts → `blocked` on a decision/dependency/permission/tool gap or `awaiting review` on handoff → `complete` only after evidence and any required integration checks pass. Abandoned work is `cancelled` with a reason.
- Handoff record contents (template in `.opencode/templates/handoff.md`): changed files, decisions/confirmed contracts, assumptions/open questions, checks/tests run with results, blocked/not tested items, unresolved risks, next ready tasks.

## Concurrency, ownership and look-ahead

- **Worker budget:** at most **12** concurrent worker sessions across the whole company tree, excluding the Director. Leads count as workers. The Director assigns each lead an explicit slot budget (for example `slot budget: 4 = you + three specialists`), and leaders must not exceed it. This cap is sized to the current machine: **12 logical CPUs** (8 physical cores), **16 GB RAM**, and about 14 GB free disk. To protect headroom, keep heavy build/test/profiling jobs to at most **4 concurrent** unless resource use is monitored; use the remaining slots for read-only inspection, look-ahead planning, review, and docs. If memory, disk, or CPU pressure appears, reduce heavy jobs and keep extra work `ready`.
- **One active editor per file/component:** the Director records the edit owner in each task's expected files; overlapping work is either queued behind dependencies or split by file. Planners/reviewers (`software-architect`, `ux-designer`, all `*-reviewer`s, `release-auditor`, `research-analyst`, `product-intelligence-researcher`) are read-only (`edit: deny`, `bash: deny`) and inspect without editing.
- **Look-ahead:** while work is `proposed`/`ready`/`running`, the Director queues non-overlapping planning work: architects define interfaces, dependencies and acceptance criteria; QA prepares test plans/repro steps; design prepares layout and interaction specs; reviewers inspect existing/proposed risk; docs prepare changes only against confirmed behavior. Assumptions are labeled `ASSUMPTION:` on the board and in handoffs. No one implements against an unconfirmed contract.
- **Git worktrees:** optional only for independent changes when the Director confirms it is safe with existing uncommitted work. Uncommitted changes are not copied to new worktrees automatically. Never move/remove user changes or create worktrees without explicit permission.
- **Background execution:** dispatch independent tasks in parallel, then rely on runtime notifications. Do not poll, sleep or duplicate a running agent's work. Use the returned `sessionID` for follow-ups.

## Product Intelligence & Innovation

- **Dedicated researcher:** `product-intelligence-researcher` is a read-only specialist assigned to the existing Documentation/Research department under `docs-lead` (which already owns `research-analyst`). No new department, lead or delegation level was added; the roster is now 51 custom agents (1 Director, 8 leads, 42 specialists).
- **Responsibilities:** research open-source repositories, competing applications, documentation, changelogs, releases and technical discussions; discover relevant features, technologies, libraries, architecture, UX, performance and compatibility opportunities; inspect BreadBox's actual implementation before proposing; compare alternatives with evidence; investigate feasibility, dependencies, licensing, maintenance, security and compatibility; produce prioritised structured proposals.
- **Files:** persistent backlog index `.opencode/product-intelligence/backlog.md`, per-proposal records `.opencode/product-intelligence/proposals/PI-###.md`, and proposal format `.opencode/templates/product-proposal.md`. The researcher is read-only (`edit`, `bash`/shell and `subagent` denied); only the Company Director writes the backlog/proposals and task board.
- **Approval gate (mandatory):**
  1. The researcher submits structured proposals (with every required field, source URLs, verified facts vs `ASSUMPTION:` items, existing BreadBox implementation inspection, feasibility/licensing/maintenance/security/compatibility analysis) to `docs-lead` and the Company Director. It never implements, edits production code, creates implementation tasks, or instructs engineering agents to begin implementation.
  2. The Company Director records proposals in the backlog/proposal files, validates the evidence, checks feasibility, removes duplicates against backlog/proposals/board/source, and prepares a concise user-facing proposal.
  3. The user explicitly approves or rejects each proposal. Unapproved proposals remain in the product intelligence backlog only.
  4. Only user-approved proposals enter `.opencode/task-board.md` as `ready` work; the Director records decision/task IDs in the backlog and delegates to relevant departments.
  5. The Director ensures independent QA/review verifies the resulting implementation through the existing gates; the researcher is not QA.
- **Research quality:** prefer original repositories and official docs; record repository URLs and evidence; distinguish `VERIFIED:` facts from `ASSUMPTION:`; consider activity/maintenance/licensing/compatibility; never blindly copy competitors or propose features merely because another app has them; prioritise meaningful competitive advantage; check the backlog/board/source to avoid duplicate proposals.
- **On-demand invocation:** from the LarpCode app, select **Company Director** and request a product intelligence cycle (for example "Run a product intelligence research cycle on <topic>, inspect BreadBox's actual implementation, deduplicate against the backlog, and return proposals to me for approval"). CLI equivalent:
  ```powershell
  & 'C:\Users\Atawaji Nathaniel\AppData\Local\Programs\LarpCode\desktop-pkg\resources\opencode-cli.exe' run --agent company-director "Run a product intelligence research cycle on <topic>; inspect BreadBox's actual implementation, deduplicate against .opencode/product-intelligence/backlog.md and the task board, and return prioritized proposals for user approval without implementing."
  ```
- **Scheduling honesty:** no native scheduler was found in LarpCode v1.1.1, so research is on-demand only; do not describe it as continuous background monitoring or add a fictional scheduler. If the runtime later provides genuine scheduling, the same research protocol can be triggered by that scheduler after verifying the capability.

## Quality gates

- The author of a change is never its sole reviewer or QA. Use independent reviewers (through `review-lead`) and testers.
- **Application Test Operator:** when real desktop-control tooling exists and launch is authorized, launch and actually exercise BreadBox (workflows, profile creation, resizing, edge cases) and record environment, steps, expected vs actual and evidence paths. On this machine the tooling is the `.opencode/skills/breadbox-desktop-control` skill (load it via the `skill` tool); launching/exercising the app still requires user authorization. Otherwise mark GUI checks `blocked`/`not tested` with the capability gap. Code review, unit tests and builds are never a GUI pass.
- **Visual QA:** when real rendered screenshots are obtainable, capture the app at multiple window sizes and Windows display scales (100%, 125%, 150%, 200% or available equivalents) and inspect clipping, overlap/alignment, spacing, navigation, focus visibility, contrast, consistency and responsive behavior. Record screenshot paths, window size, scale and repro. Only 100% scale has been verified with the desktop-control skill; changing Windows display scale requires explicit user permission. XAML reading and unit tests are not rendered-UI passes; unavailable access is `blocked`/`not tested`.
- **Docs:** only against confirmed behavior; assumptions stay labeled preliminary.

## Integration and safety

- The Director, or an `integration-engineer` designated through `engineering-lead`, reconciles returned parallel changes: verify one owner per file, inspect the combined diff, resolve overlaps, run build/tests/integration checks, and record results before marking integration `complete`.
- Preserve existing uncommitted user work. Never commit, push, install dependencies, change system settings or run destructive commands without explicit user permission. Do not claim a check ran unless it did.

## Verification performed

- `opencode-cli debug config` (from repo root): `default_agent=company-director`, `experimental.subagent_depth=2`, global permission `{action: subagent, resource: "*", effect: deny}`.
- `opencode-cli debug agents`: 51 custom agents present (plus 7 runtime built-ins): 1 Company Director, 8 leads and 42 specialists. `docs-lead` allows exactly its six specialists `technical-writer`, `user-guide-writer`, `api-documentation-writer`, `changelog-editor`, `research-analyst` and `product-intelligence-researcher`; the Director still has exactly the 8 lead allows; every specialist has zero subagent allows and an explicit deny. The new `product-intelligence-researcher` resolves to read-only permissions (`edit * = deny`, `shell * = deny`, `subagent * = deny`; default browser denial retained), and all existing agents/permissions are otherwise unchanged.
- Skill-loading verification (2026-12-31): an `opencode-cli run --agent product-intelligence-researcher` session invoked the runtime `skill` tool for `breadbox-parallel-coordination`; the skill loaded successfully and reported the updated 51-agent roster. The researcher can load skills while remaining unable to edit files, run shell commands or delegate.
- Scheduling verification: `opencode-cli` v1.1.1 `--help`, `run --help`, `debug --help`, `plugin --help`, `session --help` and `settings` expose no scheduler/cron/continuous-monitoring command or config; no scheduler was created and research is documented as on-demand only.
- Runtime permission test (earlier existing-roster check): `engineering-lead` attempted to delegate to unassigned `security-reviewer`; runtime returned `permission.rejected` / `Permission denied: subagent`, and no child session was created.
- Specialist nesting test (earlier): `software-architect` has no `subagent` tool exposed; it cannot spawn agents.
- Concurrency probe: 12 simultaneous `opencode-cli run --agent build` sessions (model `opencode/deepseek-v4.1-flash-free`) against the running server each returned `OK` with exit code 0; total wall time 4.9 s, slowest session 4.5 s. This verifies lightweight session/server concurrency at 12; heavy builds and sustained provider throughput at 12-way load still need monitoring.
- Look-ahead demonstration (BB-101/102/103): see the board and the demonstration record in `.opencode/DEMO-RECORD.md`. The demonstration ran when the budget was 4; the budget is now 12.
- Build skill verification (BB-119, 2026-12-31): `.opencode/skills/breadbox-build/scripts/build-bread.ps1 -RunTests` built Release with 0 warnings/0 errors and ran 1783 passing tests (666 Core + 84 Infrastructure + 466 Desktop + 356 Application + 211 Integrations), 0 failed; it reports the newest `Bread.exe` path/SHA-256 and writes a `LOG=` line. See `.opencode/task-board.md` BB-119 for log paths.
- Desktop-control skill verification (BB-119, 2026-12-31): all 10 scripts parsed; `check-desktop.ps1` returned `RESULT=OK` with `DPI_AWARENESS=SystemAware`; real sessions verified `start-bread.ps1` backup + override, `PrintWindow`/`CopyFromScreen` PNGs inspected, UI Automation tree, clicks/invokes/toggle/get/setvalue/focus, resize/maximize/minimize + tray-hidden restore, `send-keys` `ESC`/`TAB`/`-Text` (script-level), `stop-bread.ps1 -RestoreProfile` graceful close + SHA-256-verified profile restore, the `closeToTray=false` already-set path, and failed-launch override rollback. Independent read-only review by `review-lead` passed after one round of blocking fixes; the full validated vs `not tested` list lives in `.opencode/skills/breadbox-desktop-control/SKILL.md` and the BB-119 board entry. Current live profile matches the pre-test safety copy; no Bread process is left running; no commits/pushes were made.
