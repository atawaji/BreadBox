# Product Proposal Template

Use this format for every product intelligence proposal produced by `product-intelligence-researcher` and recorded by the Company Director in `.opencode/product-intelligence/proposals/PI-###.md`.

Keep all 15 required fields in order. Label material claims `VERIFIED:` (with evidence) or `ASSUMPTION:` (with what must be confirmed). Proposal status is tracked in `.opencode/product-intelligence/backlog.md`; proposals are not implementation authorization until the user explicitly approves them.

---

## Proposal ID

`PI-###` - unique, sequential, never reused. Record research date, researcher (`product-intelligence-researcher`), and current status (`awaiting-director-validation`, `awaiting-user-decision`, `approved`, `rejected`, `deferred` or `duplicate`) here when recorded.

## Feature name

Short, specific name for the capability or improvement.

## Problem being solved

Concrete user/business problem and evidence that it is real for BreadBox users. Include the affected workflow and why the current state is inadequate. `VERIFIED:` / `ASSUMPTION:` as applicable.

## Description

What the proposed capability does and its intended scope. State explicitly what is out of scope.

## User benefits

Specific benefits to BreadBox users (workflow, performance, compatibility, accessibility, reliability, etc.) tied to the problem. Explain why this is worth doing relative to other work.

## Existing BreadBox implementation

What actually exists today, verified by inspecting the repository: file paths and symbols, relevant docs/tests/board tasks, whether the capability exists fully, partially or not at all, and what could not be verified. Never claim something is missing without this check.

## Relevant competing implementations

Named alternatives and how they solve the problem, with evidence. Compare rather than copy; note where BreadBox differs and what advantage BreadBox could gain. `VERIFIED:` / `ASSUMPTION:`.

## Repository/documentation references

URLs and exact references for every source used: original repository, licence file, official docs, changelog/releases, tags/commits, issue/discussion links, access date. Include BreadBox repository paths inspected. Do not fabricate references.

## Technical implementation approach

Feasible approach for BreadBox's architecture (projects/components, interfaces, data flow, persistence/migration, tests). Note alternatives considered and why this approach is preferred. Mark unconfirmed design details `ASSUMPTION:`.

## Estimated complexity

Rough size (`S`, `M`, `L`, `XL`) with reasoning (components touched, risk, testing/QA effort, docs/installer impact). State this is an estimate, not a committed schedule.

## Dependencies

Required libraries/tools/services, internal prerequisites, licensing obligations, platform/runtime versions, and any cross-team or user decisions needed. Note maintenance/ownership burden and compatibility constraints.

## Risks and limitations

Licensing implications, maintenance burden, security/privacy concerns, compatibility/migration/backward-compatibility risks, performance uncertainty, testing limits, and what remains `blocked`/`not tested` without real hardware or desktop access.

## Acceptance criteria

Concrete, verifiable outcomes that would demonstrate the feature is complete (behavior, edge cases, tests/docs/QA evidence expected). Separate automated checks from checks requiring real Windows/WPF/hardware sessions.

## Priority

`P1` (highest) to `P4` (lowest), with brief rationale (impact, competitive advantage, urgency, dependencies).

## Recommendation

What the Director should do next (`present to user for approval`, `defer`, `decline`, `merge with existing proposal/task PI-###/BB-###`) and why. Recommendations are not approval and do not authorize implementation.
