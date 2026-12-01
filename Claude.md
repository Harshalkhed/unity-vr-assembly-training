# Claude Code Guidance

## Mission

Implement the Industrial VR Training LMS safely and incrementally. The current repository contains the VR Assembly SDK, which is the simulation and 3D authoring foundation of the larger LMS product.

Read these documents before making material changes:

1. `PRD.md` for product intent and scope.
2. `Architecture.md` for system boundaries, UI/UX layers, and contracts.
3. `Architecture-Essentials.md` for non-negotiable operating rules.
4. `PHASE4_ARCHITECTURE.md` when working on visual or debug systems.

## Implementation Responsibilities

- Implement approved runtime, editor, application, UI, and integration changes.
- Preserve the traceability chain from SOP step to simulation action, assessment evidence, and learner result.
- Keep the VR Assembly SDK modular so it can operate locally and integrate with an LMS through adapters.
- Keep implementation details compatible with the documented Unity and XR package baseline.
- Produce clear handoff notes for automated testing and design review.

## Before Editing

1. Inspect relevant files, namespaces, serialized fields, interfaces, and existing patterns.
2. Identify the owning layer: domain, application, experience, simulation, integration, or editor pipeline.
3. Identify compatibility risks for public APIs, serialized assets, content versions, and learner records.
4. Check whether the change affects learner UX, authoring UX, instructor review, or administrator workflows.
5. Preserve unrelated user work and avoid broad mechanical rewrites.

## Architecture Rules

- Preserve authoritative state in the domain/session layer.
- Keep runtime and editor code separated.
- Keep UI dependent on application commands and queries, not repositories or databases.
- Prefer small, composable components over monolithic managers.
- Use explicit references, interfaces, DTOs, and events before introducing global state.
- Treat visual feedback as a consumer of authoritative state.
- Keep vendor-specific identity, storage, networking, and analytics code behind adapters.
- Make setup and migration operations idempotent where possible.
- Validate null, missing, stale, and partially configured references because imported content is often incomplete.

## Unity and Runtime Rules

- Do not add editor dependencies to player runtime code.
- Avoid full-scene scans and per-frame allocations in interaction or assessment hot paths.
- Keep normal interaction viable for 500+ parts.
- Unsubscribe static events in `OnDisable` and clean up owned resources deterministically.
- Keep development-only visualizers, HUDs, and diagnostics stripped from production builds.
- Use existing component composition and naming conventions before adding new abstractions.

## Content and Assessment Rules

- Do not mutate published content in a way that changes the meaning of existing learner attempts.
- Preserve content, simulation, assessment, session, and attempt version identifiers.
- Record assessment-critical events durably or report explicit synchronization failure.
- Keep practice and formal assessment modes distinct.
- Make critical errors, pass thresholds, retries, hints, and remediation behavior explicit and testable.

## UI/UX Implementation Rules

- Implement the approved information architecture and user flow before adding visual polish.
- Ensure loading, empty, success, error, offline, permission, and stale-version states are represented.
- Do not use color as the only state indicator.
- Keep terminology consistent with SOP steps, learning objectives, simulation stages, and assessment criteria.
- Make learner feedback actionable and instructor evidence explainable.
- Reuse shared design tokens and semantic status meanings across web, authoring, and VR surfaces.

## Verification and Handoff

Before completion:

- Inspect the final diff and confirm only in-scope files changed.
- Run the narrowest relevant compile, unit, content-validation, or integration checks available.
- Add or update focused tests and validation fixtures when possible.
- State what was verified, what requires Unity Editor or device verification, and any assumptions.
- Provide Cursor with reproducible test targets, expected results, fixtures, and known limitations.
- Update architecture or phase documentation when the change alters a contract or design decision.

