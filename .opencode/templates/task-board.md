# BreadBox Task Board (template)

_Last updated: YYYY-MM-DD HH:MM UTC by Company Director_

## Rules
- Only the Company Director edits this board. Workers return handoffs; the Director records them.
- Allowed statuses, exactly: `proposed`, `ready`, `running`, `blocked`, `awaiting review`, `complete`, `cancelled`.
- Every task records: ID, owner, status, dependencies, acceptance criteria, expected files/components, handoff record.
- Max 12 concurrent worker sessions across the whole company tree, excluding the Director (sized to 12 logical CPUs / 16 GB RAM). Leads and specialists both count. Keep heavy build/test/profiling jobs to at most 4 concurrent unless the Director approves more with monitoring.
- One active editor per file/component. Planners and reviewers inspect without editing.
- Look-ahead is allowed and encouraged, but never implement against an unconfirmed contract. Mark assumptions with `ASSUMPTION:`.
- Unavailable GUI, desktop-control, hardware or environment checks are `blocked`/`not tested`, never passes.
- Product intelligence proposals live in `.opencode/product-intelligence/backlog.md`, not on this board. Only proposals explicitly approved by the user enter this board, and then only as `ready` work created by the Company Director after approval; the researcher never creates tasks or authorizes implementation.

## Status summary
| Status | Count |
|---|---|
| proposed | 0 |
| ready | 0 |
| running | 0 |
| blocked | 0 |
| awaiting review | 0 |
| complete | 0 |
| cancelled | 0 |

## Tasks

### BB-001 — Short task title
- **Owner:** `agent-name` (department lead accountable: `department-lead`)
- **Status:** `ready`
- **Dependencies:** none
- **Acceptance criteria:** Concrete, verifiable outcomes.
- **Expected files/components:** `path/to/file` (edit owner: `agent-name`) or "read-only inspection of ...; no edits".
- **Look-ahead / assumptions:** What can proceed early; list `ASSUMPTION:` items and the contract that needs confirmation.
- **Handoff record:**
  - **Changed files:** none yet
  - **Decisions:** none yet
  - **Checks/tests run:** none yet
  - **Unresolved risks:** none recorded yet
  - **Next ready tasks:** none yet
