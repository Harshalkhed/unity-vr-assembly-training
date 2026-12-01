# Industrial VR Training LMS — Architecture

## 1. Architectural Intent

The product is an LMS with an immersive simulation capability, not only a Unity package. The architecture must preserve a clear chain from authored procedure to learner action, assessment evidence, and operational reporting.

The current VR Assembly SDK is the simulation runtime and 3D authoring foundation. The LMS, web experience, content services, identity, records, and reporting layers surround it through explicit contracts.

## 2. End-to-End System Shape

```text
                 ┌──────────────────────────────────────────────┐
                 │ Experience Layer                              │
                 │ LMS Web UI · Authoring UI · Instructor UI     │
                 │ Learner UI · VR UI · Admin · Reporting        │
                 └──────────────────────────────────────────────┘
                                      │
                 ┌──────────────────────────────────────────────┐
                 │ Application Layer                             │
                 │ Courses · Assignments · Publishing ·          │
                 │ Sessions · Assessment · Progress · Records    │
                 └──────────────────────────────────────────────┘
                                      │
                 ┌──────────────────────────────────────────────┐
                 │ Domain Layer                                  │
                 │ SOP · Objectives · Assets · Environments ·    │
                 │ Simulations · Rules · Evidence · Results      │
                 └──────────────────────────────────────────────┘
                                      │
                 ┌──────────────────────────────────────────────┐
                 │ Platform and Integration Layer                │
                 │ Identity · Storage · Events · Analytics ·     │
                 │ Notifications · HR/LMS/Network Adapters      │
                 └──────────────────────────────────────────────┘
                                      │
                 ┌──────────────────────────────────────────────┐
                 │ Content and Simulation Pipeline               │
                 │ SOP ingestion · Unity authoring · VR runtime  │
                 │ Validation · Packaging · Device delivery     │
                 └──────────────────────────────────────────────┘
```

The arrows represent contracts and commands, not direct database or UI access. Each layer should be replaceable without forcing the entire product to change.

## 3. Product Surfaces

### 3.1 LMS Web Application

The web application is the operational control plane. It manages organizations, users, roles, courses, curricula, assignments, content status, learner progress, assessment records, and reports.

### 3.2 Content and Authoring Application

Authors work with SOP structure, learning objectives, hazards, assessment rules, 3D assets, environments, and simulation configurations. Unity Editor tooling is the current 3D authoring surface; browser-based authoring can be added around the same content contracts.

### 3.3 VR Learner Application

The VR application delivers orientation, demonstration, guided practice, independent practice, assessment, feedback, and remediation. It consumes a versioned simulation package and publishes session events and results through an adapter.

### 3.4 Instructor and Review Application

Instructors inspect attempts, replay evidence, step-level outcomes, critical errors, learner notes, and remediation requirements. This surface must explain assessment outcomes rather than expose raw telemetry only.

## 4. UI/UX Architecture

### 4.1 UX principles

- **Clarity before immersion:** the learner must always understand the current objective, allowed action, and success condition.
- **Progressive disclosure:** show only the information needed for the current role and task; expose detail on demand.
- **Consistent mental model:** SOP steps, course modules, simulation stages, and assessment criteria should use the same terminology.
- **Actionable feedback:** every error should explain what happened and what the learner can do next.
- **Evidence-aware design:** instructor and compliance views should connect scores to observable actions and content versions.
- **Accessible by default:** support readable typography, color-independent state cues, captions, comfort settings, seated/standing modes, and non-VR review where feasible.
- **Safe and reversible:** destructive authoring and publishing actions require confirmation and preserve draft/version history.

### 4.2 Experience-specific UI

#### Learner web UI

Dashboard, assigned learning, prerequisites, progress, results, remediation, certificates, and device/session readiness.

#### Authoring UI

SOP step editor, objective mapper, hazard editor, asset browser, environment/simulation configuration, assessment rule editor, validation report, preview, approval, and publish workflow.

#### Instructor UI

Cohort dashboard, learner detail, attempt timeline, step-level scorecard, replay/evidence review, feedback, remediation assignment, and sign-off.

#### Administrator UI

Organization settings, users, roles, teams, catalog, curriculum, assignment rules, integrations, device management, retention, and audit views.

#### VR UI

World-space instruction panel, step indicator, objective and safety notice, hand/controller prompts, ghost preview, highlight, snap guide, error explanation, hint controls, pause/restart, comfort settings, and assessment status.

### 4.3 UI state model

UI state must be derived from application state and domain events rather than independently recreating business truth.

```text
Loading → Ready → In Progress → Paused → Reviewing → Completed
                         ↘ Blocked / Needs Remediation
```

Every meaningful UI state should define loading, empty, success, error, offline, permission-denied, and stale-version behavior.

### 4.4 Design system

The product should maintain a shared design system covering typography, color tokens, spacing, controls, status indicators, tables, forms, notifications, charts, and VR interaction cues. Semantic status must not rely on color alone; use labels, icons, shape, position, or audio as appropriate.

The design system is a product contract across web, desktop authoring, and VR. Platform-specific controls may differ, but terminology, hierarchy, status meaning, and interaction intent must remain consistent.

## 5. Core Layers

### 5.1 Domain and content layer

The domain defines SOPs, process versions, learning objectives, hazards, assets, environments, simulations, assessment definitions, evidence, attempts, results, courses, assignments, and learner records. These models must be versionable and independent of UI frameworks and vendor integrations.

The key traceability chain is:

```text
SOP step → learning objective → simulation action → assessment rule → evidence → result
```

### 5.2 Application layer

Application services orchestrate use cases such as importing content, validating a package, publishing a course, starting a session, recording an event, submitting an attempt, calculating a result, assigning remediation, and issuing completion status.

Commands change state. Queries return read models optimized for each UI. UI components should not call repositories or databases directly.

### 5.3 Runtime simulation layer

`AssemblablePart` owns part identity and lifecycle state. `AssemblySocket` owns placement targets and occupancy. `AssemblySessionManager` coordinates the active assembly session. Alignment, placement validation, anchors, grab profiles, physics stabilization, replay, and training progression are separate services.

The runtime publishes authoritative state changes and learner-action events. Visual systems consume those events; they do not own assembly truth.

### 5.4 Editor and content pipeline

Editor tools inspect imported hierarchies, normalize assets, generate or repair required components, create manager objects, build assembly definitions, validate scenes, and package versioned simulation content. Editor-only code must remain isolated from player runtime assemblies.

### 5.5 Platform and integration layer

Identity, tenant boundaries, object storage, relational data, event transport, analytics, notifications, enterprise LMS/HR, multiplayer, and device services are accessed through adapters. Vendor-specific details must not leak into the domain model.

## 6. Runtime State Flow

```text
Idle → HoveringPart → Held → HoveringSocket → Snapping → Placed → Locked
                                      ↘ Invalid / Released
```

Session-level flow:

```text
Assigned → Started → Orientation → Guided Practice → Independent Practice
                                      ↓                    ↓
                                  Remediation ← Assessment → Completed / Failed
```

State transitions are authoritative in the domain or application layer. UI and visual feedback subscribe to state changes and issue documented commands when user actions are allowed.

## 7. Data and Event Contracts

### Commands

Examples include `PublishContentVersion`, `StartTrainingSession`, `GrabPart`, `PlacePart`, `RequestHint`, `SubmitAssessment`, and `AssignRemediation`.

### Queries / read models

Examples include learner dashboard, course catalog, author validation report, instructor attempt review, and compliance status.

### Events

Examples include `ContentPublished`, `SessionStarted`, `PartGrabbed`, `PartPlaced`, `SafetyViolationDetected`, `HintUsed`, `AssessmentSubmitted`, and `ResultFinalized`.

Events should include stable identifiers, content and simulation version, session/attempt identifiers, timestamps, actor/device context, and enough metadata to support replay and audit without embedding UI assumptions.

## 8. Deployment Boundaries

```text
Web / Desktop Clients
        │ HTTPS / WebSocket / Authenticated APIs
        ▼
Application Services and Read Models
        │ Domain commands, queries, and events
        ├── Content / Asset Storage
        ├── Operational Database
        ├── Event / Analytics Pipeline
        └── External Enterprise Integrations

VR Client ── versioned simulation package + session adapter ──► Application Services
```

The VR client should tolerate temporary connectivity loss where required. It must not silently discard assessment-critical events; local durable buffering and explicit synchronization status are required for offline-tolerant deployments.

## 9. Dependency Rules

- Core domain must not depend on UI, Unity Editor namespaces, or external vendors.
- Application services may depend on domain contracts, but UI must use application commands and queries.
- Runtime simulation must not require web services for local interaction.
- Domain state must not depend on visual systems.
- Optional systems must receive dependencies explicitly and tolerate missing optional references.
- Static events must be unsubscribed in `OnDisable`.
- Serialized references are preferred over global lookups in runtime code.
- Integration adapters must expose framework-agnostic DTOs.
- Published content and learner attempts must retain immutable version references.

## 10. Performance and Quality Rules

- No full-part scan per frame for normal interaction.
- Use event-driven updates and O(1) work for the active interaction pair.
- Avoid allocations in interaction and assessment capture hot paths.
- Pool short-lived visual and physics objects where profiling demonstrates pressure.
- Keep debug and editor visualization out of shipping builds.
- Validate content before publish and validate device/runtime constraints before deployment.
- Log enough context to diagnose failures without logging unnecessary personal data.

## 11. Human and AI Collaboration Model

The tools below are part of the delivery workflow, not runtime dependencies of the product.

### ChatGPT — product, UX, and design lead

- Refine PRD, domain concepts, user journeys, and acceptance criteria.
- Design information architecture, interaction models, UI/UX flows, design-system direction, and visual language.
- Review architecture decisions and identify cross-layer risks.
- Prepare implementation-ready specifications for UI and product behavior.

### Claude Code — implementation lead

- Implement approved runtime, editor, application, UI, and integration changes.
- Follow the architecture and acceptance criteria defined in the project documentation.
- Maintain code quality, compatibility, migration notes, and focused verification.
- Report assumptions and implementation limitations back into the task handoff.

### Cursor — automation testing lead

- Build and maintain automated test workflows, fixtures, regression suites, and validation scripts.
- Cover API, content validation, simulation state transitions, UI flows, and end-to-end scenarios where practical.
- Run repeatable checks against published content and representative learner journeys.
- Report failures with reproducible steps, logs, artifacts, and suspected layer of origin.

The handoff loop is:

```text
ChatGPT specification / design
        ↓
Claude Code implementation
        ↓
Cursor automated validation
        ↓
Evidence and feedback
        ↺ refinement by ChatGPT
```

No tool should be treated as the source of truth by itself. The repository documentation, versioned schemas, acceptance criteria, and verified artifacts remain authoritative.

## 12. Current SDK Reference

The existing phase-specific visual design is documented in [PHASE4_ARCHITECTURE.md](PHASE4_ARCHITECTURE.md). The package currently declares Unity 6 and XR dependencies in `package.json`. The SDK should evolve as the simulation subsystem of the broader LMS rather than becoming a parallel product boundary.

