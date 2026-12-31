# BreadBox Product Intelligence Backlog

_Last updated: 2026-12-31 by Company Director_

Persistent index of product intelligence proposals from the dedicated Product Intelligence Researcher (`product-intelligence-researcher` via `docs-lead`). This backlog is the deduplication source of truth before any research cycle; the task board remains the source of truth only for approved work.

## Rules and approval gate

- Only the Company Director writes this backlog and `.opencode/product-intelligence/proposals/PI-###.md`. The researcher is read-only and returns proposals through `docs-lead`; the Director records validated results here.
- Proposal IDs are `PI-###`, sequential and never reused. Rejected, deferred and duplicate proposals stay recorded so the same feature is not repeatedly proposed.
- Workflow statuses: `awaiting-director-validation` -> `awaiting-user-decision` -> `approved` | `rejected` | `deferred`; duplicates use `duplicate` and link the canonical ID.
- The researcher never implements features, edits production files, creates/edits task-board tasks, or instructs engineering agents to begin implementation.
- The Director validates the research, checks feasibility, removes duplicates and presents a concise proposal to the user. The user explicitly approves or rejects each proposal.
- **Only user-approved proposals enter `.opencode/task-board.md` as `ready` work.** The Director records the resulting task ID(s) below and delegates to the relevant departments; QA independently verifies the implementation.
- Rejected or deferred proposals never authorize implementation or automatically become tasks. Revisiting a deferred proposal requires new evidence and a recorded decision.

## Status summary

| Status | Count |
|---|---|
| awaiting-director-validation | 0 |
| awaiting-user-decision | 0 |
| approved | 0 |
| rejected | 0 |
| deferred | 0 |
| duplicate | 0 |

## Proposals index

| Proposal ID | Feature name | Priority | Status | Dedupe tags | Last researched | Decision date | Task IDs | Notes |
|---|---|---|---|---|---|---|---|---|
| _None recorded yet_ | | | | | | | | |

## Proposal records

Full proposals are stored by the Director in `.opencode/product-intelligence/proposals/PI-###.md` using `.opencode/templates/product-proposal.md`. Keep this index updated whenever a proposal is added, re-ranked, decided or linked to a task.
