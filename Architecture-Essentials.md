# Architecture Essentials

This is the quick-reference contract for the Industrial VR Training LMS. Read `Architecture.md` for the full rationale and system boundaries.

## Product Chain

```text
SOP → Learning Objective → 3D Asset → VR Environment → Simulation Action
   → Assessment Rule → Evidence → Learner Result → LMS Record
```

Every assessable learner action should be traceable through this chain.

## Layer Rules

1. **Domain:** owns SOPs, objectives, assets, simulations, assessment rules, evidence, results, courses, and learner records.
2. **Application:** owns commands, queries, publishing, session orchestration, assessment submission, and progress workflows.
3. **Experience:** owns web LMS, authoring, instructor, administrator, and VR interfaces; it does not own business truth.
4. **Simulation:** owns real-time interaction and authoritative assembly state; it must work locally without a web service.
5. **Integration:** owns identity, storage, analytics, notifications, networking, HR/LMS, and device adapters.
6. **Editor pipeline:** prepares and validates content; editor code must not leak into player runtime.

## Simulation Truth

1. `AssemblablePart` owns part identity and lifecycle state.
2. `AssemblySocket` owns placement targets and occupancy.
3. `AssemblySessionManager` coordinates the active assembly session.
4. State transitions belong to the domain/session layer.
5. Ghosts, highlights, guides, HUDs, and other visual systems observe state; they do not own it.
6. Replay, save/load, networking, and assessment consume explicit serializable DTOs and events.

## UI/UX Rules

1. Use the same terminology for SOP steps, course modules, simulation stages, and assessment criteria.
2. The learner must always understand the current objective, allowed action, and success condition.
3. Errors must explain what happened and what to do next.
4. Status must not rely on color alone; use labels, icons, shape, position, audio, or haptics as appropriate.
5. Web, authoring, instructor, admin, and VR surfaces share design tokens and semantic status meanings.
6. Every screen/state needs defined loading, empty, success, error, offline, permission, and stale-version behavior.
7. UI issues commands and reads application queries; it does not access repositories or databases directly.

## Data and Versioning

1. Published content is immutable for existing learner attempts.
2. SOPs, assets, environments, simulations, assessments, courses, and results retain version identifiers.
3. Events include stable IDs, content/session/attempt versions, timestamps, actor/device context, and relevant metadata.
4. Assessment results must identify the content and assessment versions used.
5. Offline-capable clients must durably buffer critical events and expose synchronization status.

## Performance and Safety

1. No whole-scene part scan per frame in normal interaction.
2. Keep active interaction work O(1) where practical and avoid hot-path allocations.
3. Support assemblies of 500+ parts and target Quest 2 at 72 FPS, Quest 3 at 90 FPS, and PCVR at 90 FPS.
4. Pool short-lived objects when profiling proves allocation pressure.
5. Strip development-only diagnostics from production builds.
6. Validate references, interaction coverage, assessment coverage, and device constraints before publishing.
7. Never silently discard assessment-critical events.

## Delivery Responsibilities

- **ChatGPT:** product requirements, architecture, UI/UX, design system, user journeys, acceptance criteria, and design review.
- **Claude Code:** implementation of approved runtime, editor, application, UI, and integration changes.
- **Cursor:** automated tests, regression workflows, fixtures, validation scripts, and reproducible failure reports.

```text
ChatGPT specification → Claude Code implementation → Cursor validation → evidence → refinement
```

These tools are workflow roles, not runtime dependencies. Repository documentation, versioned schemas, acceptance criteria, and verified artifacts remain authoritative.

## Decision Test

When uncertain, ask:

1. Which layer owns this truth?
2. Is the data versioned and traceable to the SOP?
3. Does the change preserve local simulation behavior?
4. Does the UI communicate the state clearly for its user role?
5. Can the behavior be validated automatically or with a documented repeatable check?

When in doubt, preserve separation between authored content, authoritative state, presentation, assessment evidence, and external integrations.

