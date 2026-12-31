# Look-ahead demonstration record (2026-12-31)

Small non-destructive demonstration requested by the user: one agent investigates a component, another prepares tests, a third plans an independent follow-up, with visible overlap and Director collection through background notifications.

Runtime: LarpCode `opencode-cli` v1.1.1, model `opencode/deepseek-v4.1-flash-free`. Director session: `ses_d334070deffe4t92QtgYcQ1yBM` (title "Company look-ahead demonstration (BB-101/102/103)").

> Roster note: this demonstration ran with the original 50-agent roster (1 Director, 8 leads, 41 specialists). The current roster is 51 agents (1 Director, 8 leads, 42 specialists) after adding the read-only `product-intelligence-researcher` under `docs-lead`; the historical details below are preserved unchanged.

> Historical note: this demonstration ran under the initial worker budget of 4. The budget was later raised to 12 after a 12-session concurrency probe; the evidence below is preserved as the original 4-worker demonstration.

## Result

All three look-ahead tasks completed through the reporting chain and were recorded on `.opencode/task-board.md`:

| Task | Chain (Director → lead → specialist) | Board status | Specialist session |
|---|---|---|---|
| BB-101 — investigate desktop startup/composition component | Company Director → `engineering-lead` → `software-architect` | `complete` | `ses_d333ffc87ffeuoiiC1vc9ae1uL` |
| BB-102 — prepare regression test plan | Company Director → `qa-lead` → `regression-tester` | `complete` | `ses_d333ff5e9ffeFOjqGZmZpiSnrb` |
| BB-103 — plan independent resize/DPI UX follow-up | Company Director → `design-lead` → `ux-designer` | `awaiting review` (spec is preliminary) | `ses_d333d2d4affeBokqP5mnEHh7jQ` |

Board status summary at end: `proposed 0`, `ready 0`, `running 0`, `blocked 0`, `awaiting review 1`, `complete 2`, `cancelled 0`.

## Overlap and hierarchy evidence

Times are seconds relative to the Director session start (from `/api/session/<id>` metadata).

| Session | Agent | Active window | Outcome |
|---|---|---|---|
| `ses_d334070deffe4t92QtgYcQ1yBM` | `company-director` | 0.0 – 586.9 | succeeded |
| `ses_d3340259effehKlnsYar07FtXW` | `engineering-lead` | 19.3 – 175.1 | succeeded |
| `ses_d333ffc87ffeuoiiC1vc9ae1uL` | `software-architect` | 29.8 – 155.8 | succeeded |
| `ses_d3340259effdw0W6iJUCCGPJHh` | `qa-lead` | 19.3 – 179.5 | succeeded |
| `ses_d333ff5e9ffeFOjqGZmZpiSnrb` | `regression-tester` | 31.2 – 152.5 | succeeded |
| `ses_d333d6773ffeVwTLTwoxy83R1v` | `design-lead` | 199.0 – 547.2 | succeeded |
| `ses_d333d2d4affeBokqP5mnEHh7jQ` | `ux-designer` | 213.6 – 509.8 | succeeded |

- **Wave 1 (4 workers, at the then-active cap of 4 excluding the Director):** at ~17.4s the Director called `subagent` twice in one message: `qa-lead` (BB-102, slot budget 2) and `engineering-lead` (BB-101, slot budget 2). Both leads existed concurrently and each delegated to its own specialist via its own `subagent` call: `engineering-lead` → `software-architect` (child created at 29.8s, active to 155.8s), `qa-lead` → `regression-tester` (child created at 31.2s, active to 152.5s). All four worker sessions overlapped between ~31s and ~152s.
- **Transition:** BB-101's handoff was recorded around 196.9s. The Director then dispatched BB-103 at ~197.2s to `design-lead` with slot budget 2, after a worker slot was free.
- **Wave 2 (2 workers):** `design-lead` delegated BB-103 to `ux-designer`; both completed and returned the preliminary spec. `qa-lead`/`regression-tester` had already finished by 179.5s.
- **Max observed concurrent workers excluding the Director:** 4 (wave 1).

## How the Director collected results

`opencode-cli run --format json` recorded four `background_wait` events in the Director session, listing the running child jobs rather than polling:

1. At ~21.4s: jobs `ses_d3340259effdw0W6iJUCCGPJHh` (BB-102) and `ses_d3340259effehKlnsYar07FtXW` (BB-101).
2. At ~150.8s: job `ses_d333ffc87ffeuoiiC1vc9ae1uL` (BB-101 specialist) while the leads completed their handoffs.
3. At ~219.1s: running BB-103 jobs plus the just-finished specialist job.
4. At ~229.9s: job `ses_d333d2d4affeBokqP5mnEHh7jQ` (BB-103 specialist), still running.

The Director's final report (at ~584.8s) confirmed all three tasks finished through background `<subagent>` notifications, results were recorded on the board, and only `.opencode/task-board.md` was edited.

## Non-destructive audit

Tool-call audit from the session message records (`/api/session/<id>/message`):

- **Director:** 3 `subagent` calls (`engineering-lead`, `qa-lead`, `design-lead`); 12 successful `edit` calls plus 1 failed edit retry, all targeting `.opencode/task-board.md`; 3 `read` and 2 read-only `shell` (`git status`) calls. No other files touched.
- **engineering-lead:** 2 `read`, 1 read-only `shell` (`git status --porcelain`), 1 `subagent` → `software-architect`. No edits.
- **qa-lead:** 1 `read`, 2 read-only `shell` (`git status`), 1 `subagent` → `regression-tester`. No edits.
- **design-lead:** 3 `read`, 6 `grep`, 3 `glob`, 1 read-only `shell` (`git status --porcelain`), 1 `subagent` → `ux-designer`. No edits.
- **software-architect:** 27 `read`, 12 `grep`, 7 `glob`, 1 `execute`; no edits. Read-only role (`edit`/`shell` denied).
- **regression-tester:** 18 `read`, 15 `grep`, 2 `glob`, 6 read-only `shell` commands (`git diff`, `git status`, `Select-String`, `Get-ChildItem`); no edits.
- **ux-designer:** 34 `read`, 9 `grep`, 8 `glob`; no edits. Read-only role (`edit`/`shell` denied).
- **Git check:** `git diff --stat` was identical before and after the demo; pre-existing modified/untracked user files were unchanged. (The only new untracked path in the after-check was `.opencode/COMPANY-GUIDE.md`, authored by the human-side upgrade session while the demo ran, not by the Director.)

## Permission and nesting checks run separately

- `opencode-cli debug config` from the repo: `default_agent=company-director`, `experimental.subagent_depth=2`, global permission `subagent * deny`.
- `opencode-cli debug agents`: 50 custom agents (plus 7 runtime built-ins); Director has exactly 8 lead allows; each lead has only its department's specialist allows; all 41 specialists have zero allows and an explicit subagent deny; read-only roles have `edit` and `shell` denies.
- Negative delegation test: `engineering-lead` session `ses_d3341b351ffeJDBALRwYfta2YZ` attempted `subagent(agent="security-reviewer")`; runtime returned `{"error":{"type":"permission.rejected","message":"Permission denied: subagent"}}`; no child session was created.
- Specialist nesting test: `software-architect` session `ses_d334169b9ffeEcl205OqW9l03X` found no `subagent` tool exposed and could not attempt delegation (`"Tool requested: subagent ... not invoked — no subagent tool exists in my available tool catalog"`).

## Untested in this demonstration

All three tasks were read-only look-ahead work. No build, `dotnet test`, app launch, GUI interaction, screenshots, DPI sessions or hardware checks were run; the handoffs mark those items `blocked`/`not tested`. Native Windows desktop control for the WPF BreadBox app remains unverified as an agent capability.
