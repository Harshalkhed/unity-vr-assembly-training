# Industrial VR Training LMS — Product Requirements Document

## 1. Product Vision

The ultimate product is an industrial learning management system that converts operational knowledge into measurable, immersive training.

```text
SOP & Process Understanding
            ↓
3D Asset Development
            ↓
VR Environment
            ↓
Interactive Simulation
            ↓
Training & Assessment
```

The current VR Assembly SDK is the simulation runtime foundation of this product. It provides the interaction, assembly, visualization, validation, and runtime state capabilities required by the Interactive Simulation stage. The LMS will eventually surround that runtime with content authoring, learner management, delivery, assessment, reporting, and administration.

## 2. Product Problem

Industrial organizations commonly have valuable SOPs, manuals, videos, CAD models, and instructor knowledge, but these assets are disconnected. Converting them into repeatable training is expensive, authoring is inconsistent, and completion data often proves attendance rather than competence.

The product must create a traceable chain from an approved procedure to a simulated learner action and an assessment result.

## 3. Product Goals

- Convert approved SOPs and process knowledge into structured, versioned learning content.
- Reuse industrial 3D assets across environments, simulations, and training modules.
- Enable realistic, guided, and repeatable VR practice without requiring an instructor for every session.
- Assess procedural correctness, safety behavior, time, errors, and competence—not only task completion.
- Give instructors and administrators actionable visibility into learner and cohort performance.
- Reduce the time and specialist effort required to publish a new industrial training module.
- Preserve traceability between source procedure versions, simulation versions, assessment rules, and learner results.

## 4. Product Principles

1. **Procedure-first:** the approved process is the source of truth for learning objectives and required actions.
2. **Evidence over completion:** a passing result must be supported by observable learner behavior.
3. **Reuse by design:** a 3D asset, interaction, instruction, and assessment rule should be reusable across courses.
4. **Progressive realism:** learners can begin with explanation and guided practice before being evaluated in realistic conditions.
5. **Author once, deliver many ways:** content should support VR, desktop, instructor-led, and review experiences where practical.
6. **Version everything:** changes to procedures, assets, simulations, and assessments must be identifiable and auditable.
7. **Safe failure:** the system should teach and diagnose incorrect actions without creating physical or operational risk.

## 5. Target Users

### Learner

An operator, technician, engineer, or contractor who studies a procedure, practices it in simulation, and demonstrates competence.

### Instructor / Subject Matter Expert

Defines correct procedure, safety constraints, coaching guidance, common errors, and assessment expectations.

### 3D / Simulation Author

Prepares CAD-derived assets, creates environments, configures interactions, and validates simulation behavior.

### Training Administrator

Creates curricula, assigns training, manages enrollment, monitors compliance, and exports records.

### Operations / Compliance Manager

Reviews readiness, assessment outcomes, recurring failure patterns, and evidence for audits.

### Platform Administrator

Manages organizations, roles, authentication, integrations, devices, permissions, retention, and system configuration.

## 6. Product Scope

### 6.1 SOP and Process Understanding

- Import or author SOPs, work instructions, checklists, warnings, prerequisites, and reference media.
- Break a procedure into ordered steps, decisions, dependencies, safety gates, and expected outcomes.
- Define learning objectives and observable behaviors for each step.
- Associate hazards, PPE requirements, prohibited actions, and escalation instructions with relevant steps.
- Maintain approval status, owner, effective date, revision, and superseded versions.
- Map source sections to simulation steps and assessment criteria.

### 6.2 3D Asset Development

- Import CAD/FBX assets and organize them into reusable parts, assemblies, materials, and variants.
- Normalize scale, pivots, coordinate systems, naming, colliders, anchors, sockets, and interaction metadata.
- Provide automated setup and validation to reduce manual Unity configuration.
- Support asset variants for equipment models, languages, difficulty, and site-specific configuration.
- Track asset version and its relationship to environments and simulations.

### 6.3 VR Environment

- Assemble validated assets into training environments, workstations, equipment rooms, and safe practice spaces.
- Configure lighting, navigation, accessibility, locomotion, boundaries, UI, audio, and instructor tools.
- Support device profiles for Quest standalone, PCVR, and non-VR fallback where supported.
- Provide environment validation for missing references, performance risks, scale, and interaction reachability.

### 6.4 Interactive Simulation

- Support grabbing, constrained movement, alignment, snapping, placement validation, locking, disassembly, and physics stabilization.
- Support ordered and free-form workflows, dependency graphs, checkpoints, replay, hints, and error recovery.
- Provide state-driven visual feedback including ghost previews, highlights, snap guides, flow guidance, and completion feedback.
- Represent safety rules and process constraints as runtime-validatable conditions.
- Capture an event trail sufficient to explain what the learner did, when, and whether it was correct.
- Support instructor observation and framework-agnostic integration with external services.

### 6.5 Training and Assessment

- Deliver orientation, demonstration, guided practice, independent practice, assessment, and remediation modes.
- Score procedural accuracy, sequence, safety compliance, quality, time, assistance, and critical errors.
- Support configurable pass thresholds, mandatory steps, critical-failure rules, retries, and review.
- Provide immediate learner feedback where pedagogically appropriate and deferred instructor feedback where required.
- Generate completion records, attempt histories, skill status, and evidence summaries.
- Support curriculum enrollment, prerequisites, due dates, recertification, and instructor sign-off.

### 6.6 LMS Administration and Reporting

- Manage organizations, sites, teams, roles, users, courses, curricula, and assignments.
- Track enrollment, progress, attempts, scores, completion, expiry, and recertification.
- Provide dashboards and exports for learners, instructors, operations, and compliance teams.
- Support audit-friendly records with immutable result references and content versions.
- Provide integration boundaries for identity providers, HR systems, enterprise LMS platforms, analytics, and notifications.

## 7. Core Domain Objects

```text
Organization
 ├── User / Role / Team
 ├── Course
 │    ├── Module
 │    │    ├── SOP / Process Version
 │    │    ├── Learning Objectives
 │    │    ├── Simulation Scenario
 │    │    └── Assessment Definition
 │    └── Assignment / Recertification Policy
 ├── 3D Asset / Asset Version
 ├── Environment / Environment Version
 └── Learner Record / Attempt / Result / Evidence
```

The key traceability chain is:

```text
SOP step → learning objective → simulation action → assessment rule → evidence → result
```

## 8. Primary User Journeys

### 8.1 Content-to-Simulation Journey

1. An SME creates or imports an SOP.
2. The author decomposes it into steps, hazards, prerequisites, expected actions, and outcomes.
3. The author defines learning objectives and assessment criteria.
4. A 3D author imports and prepares the relevant assets.
5. A simulation author builds the environment and configures interactions.
6. The validation pipeline checks content, references, interaction coverage, and performance.
7. An instructor previews and approves the module.
8. The published version becomes available for assignment.

### 8.2 Learner Journey

1. The learner receives an assignment and reviews prerequisites.
2. The learner studies process context, hazards, and success criteria.
3. The learner observes a demonstration or walkthrough.
4. The learner completes guided practice with hints and feedback.
5. The learner attempts independent practice.
6. The learner completes an assessment attempt under configured conditions.
7. The system records actions, errors, score, time, assistance, and completion evidence.
8. The learner receives a result and remediation path, or a completion / certification status.

### 8.3 Instructor Journey

1. Review assigned learners and current readiness.
2. Inspect attempts, critical errors, step-level performance, and replay evidence.
3. Provide feedback or assign remediation.
4. Approve completion when human sign-off is required.
5. Monitor recurring failure patterns and update training content.

## 9. Functional Requirements

### Content and authoring

1. The system shall support versioned SOPs, assets, environments, simulations, assessments, and courses.
2. Authors shall be able to map every assessable simulation action to a process step and learning objective.
3. Authors shall be able to configure prerequisites, hazards, mandatory actions, forbidden actions, hints, and remediation.
4. Publishing shall validate required references, version compatibility, assessment coverage, and platform constraints.
5. Published content shall be immutable for existing learner attempts; revisions shall create identifiable versions.

### Simulation runtime

6. A learner shall be able to interact with parts and equipment through stable, predictable VR interactions.
7. The runtime shall support ordered and free-form assembly workflows.
8. The runtime shall expose authoritative state changes and a serializable event trail.
9. Optional visual, debug, save/load, networking, and integration systems shall not be required for the core interaction loop.
10. The runtime shall support recovery from invalid actions without corrupting the session.

### Assessment and records

11. Assessment rules shall support step-level scoring, weighted criteria, critical failures, time limits, retries, and pass thresholds.
12. Results shall identify the content versions used for the attempt.
13. The system shall distinguish practice results from formal assessment results.
14. Learner records shall support completion, expiry, recertification, and instructor sign-off.
15. Authorized users shall be able to inspect sufficient evidence to understand why a result was awarded.

### Administration and integration

16. Administrators shall be able to assign courses to users or groups with due dates and prerequisites.
17. Role-based access shall protect learner, instructor, authoring, administrative, and compliance data.
18. The product shall expose integration boundaries for identity, HR, enterprise LMS, analytics, storage, and notifications.
19. Reporting shall support learner, cohort, course, site, and compliance views.

## 10. Non-Functional Requirements

- Unity 6.0.0f1 is the current simulation baseline.
- Current XR dependencies are XR Interaction Toolkit 3.0.5, Input System 1.8.2, OpenXR 1.12.0, and XR Management 4.4.0.
- Target 72 FPS on Quest 2, 90 FPS on Quest 3, and 90 FPS on PCVR for the reference simulation.
- Support assemblies of at least 500 parts without whole-scene per-frame scans in interaction hot paths.
- Avoid per-frame allocations in normal interaction and assessment capture paths.
- Preserve auditability, tenant isolation, access control, backup, retention, and export requirements appropriate for enterprise training records.
- Support offline-tolerant VR sessions where operational constraints require it, with controlled synchronization when connectivity returns.
- Development-only diagnostics must be excluded from production builds.
- Content and runtime APIs must be versionable and backward-compatible where practical.

## 11. Success Metrics

### Authoring efficiency

- Time from approved SOP to validated simulation module.
- Percentage of imported assets passing automated setup with limited manual repair.
- Percentage of simulation steps linked to learning objectives and assessment criteria.

### Learner effectiveness

- First-attempt pass rate by module and cohort.
- Reduction in critical procedural and safety errors across attempts.
- Time to independent completion.
- Remediation success rate.
- Learner confidence and instructor-rated transfer readiness.

### Platform operations

- Assignment completion and overdue rates.
- Assessment record completeness and traceability.
- Runtime crash, session recovery, and content validation failure rates.
- Performance compliance across supported devices.

Metrics must be interpreted with context; a higher pass rate is not automatically positive if assessment difficulty or critical-error detection has weakened.

## 12. MVP Definition

The first end-to-end MVP should prove the complete chain for one representative industrial procedure:

- One approved SOP decomposed into structured steps.
- One prepared 3D equipment assembly and one validated VR environment.
- Guided practice and independent assessment modes.
- Ordered assembly interactions using the current VR Assembly SDK foundation.
- Step-level scoring, critical-error detection, retry, and completion record.
- Basic learner, instructor, and administrator views.
- Versioned content package and exportable assessment result.

Networking, advanced authoring collaboration, broad device coverage, enterprise integrations, and sophisticated analytics can follow after this vertical slice is reliable.

## 13. Delivery Phases

1. **Foundation:** domain model, content/version model, identity and roles, SDK runtime baseline.
2. **SOP Authoring:** process decomposition, objectives, hazards, approvals, and traceability.
3. **3D and Environment Pipeline:** asset preparation, environment authoring, validation, and packaging.
4. **Interactive Simulation:** assembly, interaction, guidance, state capture, replay, and recovery.
5. **Training and Assessment:** practice modes, assessment rules, scoring, evidence, remediation, and records.
6. **LMS Operations:** assignments, curricula, dashboards, reporting, integrations, compliance, and scale.

## 14. Risks and Open Decisions

- The product boundary between the Unity authoring tool, simulation runtime, and web LMS must be defined before implementation expands.
- Offline operation and synchronization rules need to be specified for disconnected training environments.
- Evidence retention, privacy, compliance, and tenant isolation requirements depend on deployment and customer context.
- Assessment validity requires SME review; telemetry alone does not prove real-world competence.
- CAD quality and source-process quality may vary widely, so automated validation must report confidence and actionable repair guidance.
- The first reference procedure, target customer workflow, and pass/fail policy should be selected before detailed UI and schema work.

## 15. Release Principles

API changes should be additive where possible. Runtime behavior, editor automation, content schemas, and learner records must remain versionable. Every release should identify supported Unity/XR versions, content compatibility, device targets, migration requirements, and validation coverage.

