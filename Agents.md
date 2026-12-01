# Agent Coordination Guide

## Shared Contract

All agents work toward the Industrial VR Training LMS described in `PRD.md`. `Architecture.md` defines the full system and UI/UX boundaries. `Architecture-Essentials.md` defines the quick-reference rules. `Claude.md` and `GPT.md` define implementation and product/design responsibilities.

The repository documentation, versioned schemas, acceptance criteria, and verified artifacts are authoritative. Individual tools are collaborators, not sources of truth.

## Responsibility Split

### ChatGPT — product, UX, and architecture

- Defines product intent, user journeys, information architecture, UI/UX behavior, and design direction.
- Clarifies domain concepts, acceptance criteria, edge cases, and release priorities.
- Reviews whether implementation preserves the intended learner, author, instructor, and administrator experience.

### Claude Code — implementation

- Implements approved runtime, editor, application, UI, and integration work.
- Preserves architecture, serialization, public APIs, performance, and compatibility constraints.
- Produces focused verification and an implementation handoff.

### Cursor — automation testing

- Builds and runs repeatable unit, integration, content-validation, UI, regression, and end-to-end checks.
- Maintains fixtures and representative learner/content journeys.
- Reports reproducible failures with evidence and probable ownership layer.

## Work Lifecycle

```text
1. Frame the outcome and user
2. Define the contract and acceptance criteria
3. Design the UX and affected architecture
4. Implement the smallest coherent change
5. Run automated and focused verification
6. Review evidence and refine
7. Document the decision and hand off
```

## Work Boundaries

- Inspect before editing and preserve unrelated changes.
- Make changes within the smallest relevant subsystem.
- Do not silently change package dependencies, serialized formats, content versions, or public APIs.
- Do not add editor dependencies to runtime code.
- Do not introduce a second source of truth for assembly, assessment, or learner progress state.
- Do not treat unverified Unity/device behavior as confirmed.
- Keep external integrations behind explicit adapters.

## Handoff Contract

Every handoff must state:

- **Outcome:** what user or system problem was addressed.
- **Scope:** what changed and which files or layers were touched.
- **Contracts:** APIs, events, schemas, serialized data, or UX states affected.
- **Verification:** checks run and their results.
- **Unverified items:** Unity Editor, device, network, or external-service checks still required.
- **Risks:** compatibility, performance, migration, security, accessibility, or data-quality concerns.
- **Next action:** the exact follow-up for the receiving agent.

## Shared Quality Gates

Before a feature is considered ready:

1. The behavior maps to a PRD requirement or an explicitly recorded decision.
2. The owning architecture layer is clear.
3. SOP, content, simulation, assessment, and result versions remain traceable.
4. UI states cover loading, empty, success, error, offline, permission, and stale-version cases where relevant.
5. Runtime hot paths preserve performance constraints.
6. Critical events and assessment evidence are not silently lost.
7. Automated validation exists or a repeatable manual verification plan is recorded.
8. Documentation is updated when a boundary or contract changes.

## Review Priorities

Review in this order:

1. Correctness of state transitions and assessment outcomes.
2. Safety behavior and handling of invalid actions.
3. Versioning, serialization, and learner-record compatibility.
4. UI clarity, accessibility, and role-appropriate information.
5. Reference lifetime, cleanup, and editor/runtime separation.
6. Performance on large assemblies and supported devices.
7. Production stripping, security, privacy, and integration boundaries.

