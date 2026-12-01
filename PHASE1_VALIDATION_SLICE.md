# Phase 1 — Core Architecture Validation Slice

## Purpose

This document is the implementation and test contract for stabilizing Phase 1 of the Industrial VR Training LMS simulation foundation.

Phase 1 is complete when the SDK can reliably represent, configure, execute, observe, reset, and validate a minimal assembly training scenario.

This slice is intentionally small. It proves the core before expanding editor automation, advanced training, visual polish, persistence, multiplayer, or the wider LMS.

## ChatGPT-Owned Decisions

### Product outcome

A learner must be able to complete a simple assembly action and the system must be able to explain:

- Which part was manipulated.
- Which socket accepted it.
- Which state transitions occurred.
- Whether the action was valid.
- Whether the step and assembly were completed.
- Whether the session can be reset to a known state.

### Reference procedure

The reference scenario is a two-part installation procedure:

1. Install `Part_A` into `Socket_A`.
2. Install `Part_B` into `Socket_B`.
3. Complete the assembly when both parts are correctly placed.

The scenario must support both ordered mode and free-form mode.

### Reference objects

| Object | Required identity | Responsibility |
|---|---|---|
| Assembly definition | `phase1.reference.assembly` | Owns the parts, sockets, mode, and steps |
| Part A | `part.a` | First reference assemblable part |
| Part B | `part.b` | Second reference assemblable part |
| Socket A | `socket.a` | Accepts only `part.a` |
| Socket B | `socket.b` | Accepts only `part.b` |
| Session | `phase1.reference.session` | Owns active runtime progress and reset |

IDs must be stable, unique, non-empty, and independent of GameObject names.

## Phase 1 Contract

### Core entities

- `AssemblablePart` owns part identity, current state, grab/release behavior, snap notification, lock state, and reset behavior.
- `AssemblySocket` owns socket identity, accepted-part rules, occupancy, snap target, enablement, accept/release behavior, and reset behavior.
- `AssemblySessionManager` owns the active assembly definition, registered parts/sockets, session lifecycle, progress, and completion.

### Authored data

- `AssemblyDefinition` is the top-level authored asset.
- `AssemblyPartData` contains stable part identity and authored interaction/lock configuration.
- `AssemblySocketData` contains stable socket identity and accepted-part configuration.
- `AssemblyStepData` describes ordered workflow steps and required part IDs.
- `VRAssemblySDKSettings` contains project-level settings only; it must not become a second source of assembly truth.

### State machine

The authoritative part states are:

```text
Idle → Hovered → Grabbed → HoveringSocket → Snapping → Snapped → Locked → Completed
```

Valid alternate paths include:

```text
Hovered → Idle
Grabbed → Idle
HoveringSocket → Grabbed
Snapping → Grabbed
Locked → Snapped       (unlock for removal)
Any state → Idle       (explicit session reset)
```

Rules:

1. The state machine rejects illegal transitions.
2. Repeating the current state is a no-op and does not emit a transition event.
3. A successful transition emits exactly one state-change event.
4. Reset emits a deterministic transition back to `Idle` or a documented reset event when already idle.
5. `Completed` is only reached after the session confirms all required work.

### Event contract

Phase 1 events must be observable without direct references between presentation systems and core entities:

- Part state changed.
- Part snapped.
- Part removed, if removal is supported by the current implementation.
- Step completed.
- Assembly completed.
- Session started, reset, and ended if session-level channels are introduced during implementation.

Every payload must identify the relevant part, socket, step, assembly, or session using stable IDs. Events must not depend on UI objects or Unity scene names.

## Reference Scenarios

### Scenario A — Ordered success

1. Start a session in ordered mode.
2. `Part_A` is available; `Part_B` is unavailable or blocked by step rules.
3. Grab `Part_A`.
4. Hover over `Socket_A`.
5. Snap and lock `Part_A`.
6. Step 0 completes and step 1 becomes available.
7. Repeat for `Part_B` and `Socket_B`.
8. Assembly completion is emitted exactly once.

### Scenario B — Free-form success

1. Start a session in free-form mode.
2. Install `Part_B` before `Part_A`.
3. Both sockets accept only their configured part.
4. The assembly completes after both valid placements.

### Scenario C — Invalid placement

1. Attempt to place `Part_A` into `Socket_B`.
2. The socket rejects the part.
3. Occupancy remains unchanged.
4. The part does not enter `Snapped`, `Locked`, or `Completed`.
5. A validation or rejection signal is available for future learner feedback.

### Scenario D — Release and retry

1. Grab a part.
2. Release it outside a valid socket.
3. The part returns to the documented released state, normally `Idle`.
4. The part can be grabbed again.
5. No completion or snap event is emitted.

### Scenario E — Reset

1. Complete or partially complete a session.
2. Invoke session reset.
3. All parts return to their authored starting pose and state.
4. All sockets become unoccupied and restore their initial enabled state.
5. Progress returns to the initial step.
6. A new attempt can be started without stale event subscriptions or stale references.

### Scenario F — Missing configuration

Validate each of the following independently:

- Missing part data.
- Empty part ID.
- Duplicate part ID.
- Missing socket data.
- Empty socket ID.
- Duplicate socket ID.
- Socket accepting an unknown part ID.
- Step referencing an unknown part ID.
- Missing assembly definition.
- Missing session manager references.

Each issue must produce an actionable validation result rather than a null-reference failure during normal authoring or startup.

## Minimal UI/UX Contract

Phase 1 does not require a complete LMS interface, but the reference slice must expose enough state to validate the future experience.

### Learner-facing states

- Ready: identify the current objective.
- Part available: indicate which part can be acted on.
- Valid target: indicate that placement is allowed.
- Invalid target: explain that the selected part is not accepted.
- Step complete: confirm progress and identify the next objective.
- Assembly complete: show completion status.
- Reset: confirm that the attempt has restarted.

### Authoring/debug states

- Missing required reference.
- Duplicate identity.
- Invalid step dependency.
- Socket/part mismatch.
- Runtime registration mismatch.
- Session not ready.

These states may be represented through existing debug windows, logs, inspectors, or a temporary validation panel. The semantic states must exist before visual refinement.

## Acceptance Criteria

### A. Compilation and assembly boundaries

- Runtime assembly compiles against the selected Unity/XR baseline.
- Editor assembly compiles independently of player builds.
- Runtime code has no dependency on editor namespaces.
- The reference scenario can be opened and configured without hidden manual code changes.

### B. Identity and authored data

- IDs are required, unique within an assembly, stable across scene renames, and validated before play.
- Assembly definitions can represent both ordered and free-form modes.
- Step references resolve to known part IDs.
- Socket acceptance rules resolve to known part IDs.

### C. State behavior

- Valid transitions succeed.
- Invalid transitions are rejected deterministically.
- State-change events contain previous and next states.
- State events are emitted once per successful transition.
- Reset clears runtime state and allows a fresh attempt.

### D. Socket behavior

- A valid part can be accepted once.
- An occupied socket cannot accept a second part unless explicitly released.
- An invalid part is rejected without changing occupancy.
- Snap and release preserve consistent part and socket state.

### E. Session behavior

- Ordered mode enforces step availability.
- Free-form mode permits valid placements in any order.
- Step completion occurs only when all required parts for that step are satisfied.
- Assembly completion occurs only when all required work is satisfied.
- Completion is emitted once per attempt.

### F. Reset and lifecycle

- Reset returns parts, sockets, progress, and event subscriptions to a known state.
- Starting a second attempt does not duplicate callbacks.
- Destroying or disabling scene objects does not leave static-event references.

### G. Validation

- Missing and duplicate configuration is reported before or at setup time.
- Validation output identifies severity, object, stable ID, and repair guidance.
- Critical validation failures can block publishing or build validation.

## Test Matrix for Cursor

| Area | Minimum automated coverage |
|---|---|
| State machine | Every valid edge, representative invalid edges, no-op transition, reset, completion event |
| Part data | Empty ID, stable ID, missing data, lock configuration |
| Socket data | Empty ID, duplicate ID, accepted-part mismatch, occupancy |
| Assembly definition | Ordered/free-form mode, duplicate references, unknown references |
| Event channels | Payload correctness, event count, event ordering, registry wiring |
| Session | Start, progress, step completion, assembly completion, reset, second attempt |
| Invalid actions | Wrong socket, occupied socket, release outside socket, locked part |
| Lifecycle | Enable/disable/destroy, repeated session start, static-event cleanup |
| Validation | Error/warning/info severity and actionable messages |

Cursor should add Play Mode or integration coverage for the reference scene after unit-level coverage is stable.

## Claude Code Handoff

Claude Code should implement the smallest missing pieces required to make this contract executable. It should not expand Phase 1 into advanced LMS services, multiplayer, visual polish, or enterprise integrations.

Expected implementation order:

1. Resolve Unity/package baseline and compile blockers.
2. Create or expose the minimal reference fixture.
3. Harden stable identity and authored-data validation.
4. Add state-machine and core data tests.
5. Verify socket/session/reset behavior.
6. Add only the minimal debug/readout needed to inspect the reference slice.
7. Report all Unity Editor and device checks that remain for Cursor.

## Definition of Done

Phase 1 validation is complete when the acceptance criteria pass for the two-part reference scenario, automated coverage exists for the core contracts, and the remaining Unity/device checks are explicitly recorded with reproducible steps.

