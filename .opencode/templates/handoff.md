# Handoff template

Every lead and specialist returns this structure to the agent that assigned the work. The Company Director records it in the task's Handoff record on `.opencode/task-board.md`.

- **Task ID(s):** `BB-###`
- **Owner / department:** `agent-name` via `lead-name`
- **Status:** `awaiting review` | `blocked` | `complete` (only if explicitly authorized)
- **Changed files:** exact repo-relative paths, or "none"
- **Decisions / confirmed contracts:** what was decided, what is confirmed, and by what evidence
- **Assumptions / open questions:** `ASSUMPTION:` items that still need confirmation
- **Checks/tests run:** exact command or action, environment, result (`passed` / `failed`), evidence path or summary
- **Blocked / not tested:** each check not performed, with the exact capability or permission gap
- **Unresolved risks:** severity, file/line or component, suggested follow-up
- **Next ready tasks:** concrete follow-up tasks for the Director to add to the board
