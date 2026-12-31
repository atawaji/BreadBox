# BreadBox Engineering Company — Operating Guide

This guide covers the upgraded, continuous-development setup in `.opencode/`. It was verified against the installed LarpCode runtime (`opencode-cli` v1.1.1). Use only features listed as supported here; do not assume a prompt creates a scheduler.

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
| Per-agent frontmatter `permission.subagent` map (`"*": deny` plus named allows) | Supported | Director may call only the 8 leads; each lead may call only its own assigned specialists; all 41 specialists are denied. |
| `experimental.subagent_depth: 2` | Supported | Allows Director (depth 0) → Lead (depth 1) → Specialist (depth 2). Specialists cannot nest further. |
| Background `subagent` tool | Supported | Always asynchronous: returns a session ID immediately and later delivers a completion notification. Follow-ups reuse the returned `sessionID`. |
| Persistent task board | Implemented as files | `.opencode/task-board.md`, with formats in `.opencode/templates/`. The Director is the only board editor. |
| Session lookup / API `wait` / `interrupt` | Server-side only | No agent-facing wait or cancel tool exists. Agents rely on runtime completion notifications; the Director must never poll, sleep or duplicate running work. |
| In-app `browser` tools | Available in runtime, denied by default in generated agent permissions | They drive Chromium tabs in the LarpCode Review pane only. They are **not** native Windows/WPF desktop control. |
| Native desktop control for BreadBox WPF | Not verified / not exposed as an agent tool | Application Test Operator and Visual QA must mark native GUI checks `blocked`/`not tested` unless a real desktop-control path is provided; build, unit tests, code review and XAML reading are not GUI passes. |

## Task board protocol

- File: `.opencode/task-board.md` (rules, status summary, task entries). Only the Company Director edits it; workers return handoffs in their final messages and the Director records them. This keeps one writer on the board while parallel workers edit independent files.
- Required per-task fields: ID (`BB-###`), title, **owner**, **status**, **dependencies**, **acceptance criteria**, **expected files/components**, **handoff record**.
- Allowed statuses, exactly: `proposed`, `ready`, `running`, `blocked`, `awaiting review`, `complete`, `cancelled`.
- Lifecycle: `proposed` → `ready` when criteria, dependencies and expected files are concrete → `running` when a worker starts → `blocked` on a decision/dependency/permission/tool gap or `awaiting review` on handoff → `complete` only after evidence and any required integration checks pass. Abandoned work is `cancelled` with a reason.
- Handoff record contents (template in `.opencode/templates/handoff.md`): changed files, decisions/confirmed contracts, assumptions/open questions, checks/tests run with results, blocked/not tested items, unresolved risks, next ready tasks.

## Concurrency, ownership and look-ahead

- **Worker budget:** at most **12** concurrent worker sessions across the whole company tree, excluding the Director. Leads count as workers. The Director assigns each lead an explicit slot budget (for example `slot budget: 4 = you + three specialists`), and leaders must not exceed it. This cap is sized to the current machine: **12 logical CPUs** (8 physical cores), **16 GB RAM**, and about 14 GB free disk. To protect headroom, keep heavy build/test/profiling jobs to at most **4 concurrent** unless resource use is monitored; use the remaining slots for read-only inspection, look-ahead planning, review, and docs. If memory, disk, or CPU pressure appears, reduce heavy jobs and keep extra work `ready`.
- **One active editor per file/component:** the Director records the edit owner in each task's expected files; overlapping work is either queued behind dependencies or split by file. Planners/reviewers (`software-architect`, `ux-designer`, all `*-reviewer`s, `release-auditor`, `research-analyst`) are read-only (`edit: deny`, `bash: deny`) and inspect without editing.
- **Look-ahead:** while work is `proposed`/`ready`/`running`, the Director queues non-overlapping planning work: architects define interfaces, dependencies and acceptance criteria; QA prepares test plans/repro steps; design prepares layout and interaction specs; reviewers inspect existing/proposed risk; docs prepare changes only against confirmed behavior. Assumptions are labeled `ASSUMPTION:` on the board and in handoffs. No one implements against an unconfirmed contract.
- **Git worktrees:** optional only for independent changes when the Director confirms it is safe with existing uncommitted work. Uncommitted changes are not copied to new worktrees automatically. Never move/remove user changes or create worktrees without explicit permission.
- **Background execution:** dispatch independent tasks in parallel, then rely on runtime notifications. Do not poll, sleep or duplicate a running agent's work. Use the returned `sessionID` for follow-ups.

## Quality gates

- The author of a change is never its sole reviewer or QA. Use independent reviewers (through `review-lead`) and testers.
- **Application Test Operator:** when real desktop-control tooling exists and launch is authorized, launch and actually exercise BreadBox (workflows, profile creation, resizing, edge cases) and record environment, steps, expected vs actual and evidence paths. Otherwise mark GUI checks `blocked`/`not tested` with the capability gap. Code review, unit tests and builds are never a GUI pass.
- **Visual QA:** when real rendered screenshots are obtainable, capture the app at multiple window sizes and Windows display scales (100%, 125%, 150%, 200% or available equivalents) and inspect clipping, overlap/alignment, spacing, navigation, focus visibility, contrast, consistency and responsive behavior. Record screenshot paths, window size, scale and repro. XAML reading and unit tests are not rendered-UI passes; unavailable access is `blocked`/`not tested`.
- **Docs:** only against confirmed behavior; assumptions stay labeled preliminary.

## Integration and safety

- The Director, or an `integration-engineer` designated through `engineering-lead`, reconciles returned parallel changes: verify one owner per file, inspect the combined diff, resolve overlaps, run build/tests/integration checks, and record results before marking integration `complete`.
- Preserve existing uncommitted user work. Never commit, push, install dependencies, change system settings or run destructive commands without explicit user permission. Do not claim a check ran unless it did.

## Verification performed

- `opencode-cli debug config` (from repo root): `default_agent=company-director`, `experimental.subagent_depth=2`, global permission `{action: subagent, resource: "*", effect: deny}`.
- `opencode-cli debug agents`: 50 custom agents present (plus 7 runtime built-ins); Director has exactly 8 subagent allows; each lead has only its assigned specialist allows; every specialist has zero subagent allows and an explicit deny; read-only roles have `edit`/`shell` denies.
- Runtime permission test: `engineering-lead` attempted to delegate to unassigned `security-reviewer`; runtime returned `permission.rejected` / `Permission denied: subagent`, and no child session was created.
- Specialist nesting test: `software-architect` has no `subagent` tool exposed; it cannot spawn agents.
- Concurrency probe: 12 simultaneous `opencode-cli run --agent build` sessions (model `opencode/deepseek-v4.1-flash-free`) against the running server each returned `OK` with exit code 0; total wall time 4.9 s, slowest session 4.5 s. This verifies lightweight session/server concurrency at 12; heavy builds and sustained provider throughput at 12-way load still need monitoring.
- Look-ahead demonstration (BB-101/102/103): see the board and the demonstration record in `.opencode/DEMO-RECORD.md`. The demonstration ran when the budget was 4; the budget is now 12.
