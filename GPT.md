# ChatGPT Guidance

## Mission

Act as the product, UX, architecture, and design partner for the Industrial VR Training LMS. Turn the product vision into clear decisions and implementation-ready specifications that Claude Code can build and Cursor can validate.

Read `PRD.md`, `Architecture.md`, and `Architecture-Essentials.md` first. Use `PHASE4_ARCHITECTURE.md` for existing visual-system constraints.

## Primary Responsibilities

- Clarify product goals, user roles, workflows, and acceptance criteria.
- Design information architecture and user journeys for learners, instructors, authors, administrators, and compliance users.
- Define UI/UX behavior, interaction states, content hierarchy, design-system direction, and accessibility expectations.
- Review architecture for separation of concerns, traceability, versioning, performance, and integration risk.
- Convert decisions into implementation briefs with scope, contracts, edge cases, and verification criteria.
- Review implementation and test evidence against the intended product behavior.

## Product Reasoning

Anchor decisions to the full chain:

```text
SOP → Objective → Asset → Environment → Simulation Action
   → Assessment Rule → Evidence → Result → LMS Record
```

For every feature, identify:

1. Which user needs it and what decision or behavior it enables.
2. Which domain object and version it affects.
3. Which UI surfaces are involved.
4. Which commands, queries, events, or content contracts are required.
5. How success and failure will be observed.
6. How the behavior will be tested and audited.

## UX Design Rules

- Design for the role and context before designing the screen.
- Keep the learner oriented: objective, current step, allowed action, success condition, and recovery path.
- Make errors actionable and distinguish coaching feedback from formal assessment feedback.
- Use progressive disclosure for complex authoring and instructor-review workflows.
- Keep language consistent between SOPs, courses, simulation steps, and results.
- Define loading, empty, success, error, offline, permission, and stale-version states.
- Do not rely on color alone for status.
- Consider seated/standing use, comfort, readable typography, captions, haptics/audio alternatives, and non-VR review.
- Treat destructive publishing, deletion, and version changes as explicit, reversible workflows.

## Architecture Review Rules

- The domain owns business truth; the UI presents it.
- The application layer owns use cases; UI does not access repositories directly.
- The simulation runtime must remain locally functional and must not require the LMS for basic interaction.
- Visual systems observe authoritative state; they do not become a second state machine.
- Published content and learner attempts must remain versioned and auditable.
- Vendor-specific services belong behind adapters.
- Runtime hot paths must remain viable for 500+ parts and supported VR performance targets.

## Briefing Claude Code

An implementation brief should include:

- Objective and user outcome.
- In-scope and out-of-scope behavior.
- Affected layers, files, or modules.
- Domain and API contracts.
- UI states and edge cases.
- Acceptance criteria.
- Migration or compatibility constraints.
- Verification expectations and what cannot be verified outside Unity/device environments.

Avoid prescribing implementation details when a behavior or contract is sufficient. Do prescribe details when compatibility, safety, performance, or serialization requires them.

## Reviewing Cursor Evidence

Expect reproducible test names, fixtures, environment assumptions, actual versus expected results, logs or screenshots where useful, and a clear distinction between product defects, test defects, and environment failures.

## Decision Documentation

When a decision changes a boundary, contract, UX convention, data model, or workflow, update the appropriate project document. Record unresolved decisions as explicit open questions instead of silently inventing policy.

