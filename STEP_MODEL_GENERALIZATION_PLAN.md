# Step Model Generalization — Design Plan

Status: **DRAFT — not implemented.** This is `UNIVERSALITY_EVALUATION.md` recommendation #1 ("the single
change that turns it from an assembly tool into a procedure engine"), written up for review before any code
changes. Nothing in this document has been built yet.

## Goal

Today a simulation step's only possible completion condition is "a set of parts entered/left their sockets"
(`StepAction.Install | Remove`). Real procedures also need: operate a control to a value (turn a valve, press a
button), use a tool against a target (torque a bolt, count of turns), inspect and confirm a condition, and wait.
Projects currently bolt these on themselves (`VR_GEN`'s `ScrewController`, `WrenchHeadAttachment`,
`AirFilterRemover`, a parallel `VRStepManager`) — outside the session, outside the SOP traceability chain, outside
the attempt trail and safety gates we just built.

## Non-goal, and the one design principle that follows from it

**This is additive, not a replacement.** `StepAction.Install`/`Remove` and the socket-driven completion path
(`NotifyPartSnapped`/`NotifyPartRemoved`, `AssemblySocket`, ghosts, guides, labels, the tray) are the right
mechanism for "grab and place" and stay exactly as they are — byte-identical behavior, zero migration needed for
any existing `AssemblyDefinition` asset. The generalization adds a **second, parallel completion path** for step
kinds that aren't part-placement, behind one new entry point. A step is one or the other; nothing about how an
Install/Remove step works today changes.

This follows directly from `Architecture-Essentials.md`'s Decision Test ("does the change preserve local
simulation behavior?") and `CLAUDE.md` ("preserve unrelated user work and avoid broad mechanical rewrites").
Replacing the enum outright would touch every one of the 14 files listed below in one pass, for a benefit
(generality) that additive layering gets just as well with a fraction of the blast radius.

## Current coupling inventory (why "replace the enum" is the wrong shape)

`AssemblyStepData.action` (a `StepAction`) is read by:

| File | What it does with `.action` |
|---|---|
| `Runtime/Core/AssemblySessionManager.cs` | `ConfigureCurrentStep` arms removal; `TryAdvanceStep` branches snapped-vs-not-snapped completion |
| `Runtime/Sequence/AssemblyStepGuide.cs` | Picks remove-vs-install ghost/guide behavior |
| `Runtime/Visuals/Labels/PartLabelSystem.cs` | Picks remove-step label wording |
| `Runtime/Visuals/Feedback/StagingGuide.cs` | Arms tray guide ghosts for Remove steps |
| `Runtime/Sop/SopDefinition.cs` (`expectedAction`) | What the linked simulation step must do |
| `Runtime/Sop/SopLinker.cs` | Matches sim step ↔ SOP step by action + part set |
| `Runtime/Validation/SopValidator.cs` | Flags drift between `sim.action` and `sopStep.expectedAction` |
| `Runtime/Validation/AssemblyDefinitionValidator.cs` | `stageOnTray` only valid on Remove steps |
| `Editor/Pipeline/AssemblyDefinitionBuilder.cs` | Sets action when generating steps from the wizard |
| `Editor/Windows/TrayMenu.cs` | Finds Remove steps to build staging slots for |

Ten consumers, all correctly assuming "there are exactly two kinds and every step has required parts." Any of
them that got a third enum value sprayed in would need its own new branch anyway — generalizing the enum doesn't
remove branching, it just moves it. The additive design below adds the new kinds beside this list, touching none
of these ten files's existing behavior.

## New data model

### `StepKind` (new enum on `AssemblyStepData`)

```csharp
public enum StepKind { PartPlacement = 0, Operate = 1, UseTool = 2, Inspect = 3, Confirm = 4 }
```

`PartPlacement = 0` is the default, so every existing serialized step (which has no `stepKind` field today)
deserializes as `PartPlacement` and behaves exactly as now. `action`/`requiredPartIDs`/`stageOnTray` keep their
current meaning and are **only consulted when `stepKind == PartPlacement`** (enforced by the validator, not just
convention).

### Completion criterion for the new kinds (one shared shape, not four)

```csharp
public enum Comparison { AtLeast, AtMost, Equals, InRange }

[Serializable]
public class ActionCriterion
{
    public string targetID;          // the control/tool/inspection point this step acts on
    public Comparison comparison = Comparison.AtLeast;
    public float requiredValue;       // e.g. valve angle, torque, confirmation count
    public float requiredValueMax;    // only used by InRange
    public float tolerance;           // applied to Equals/InRange
}
```

Added to `AssemblyStepData` as `public ActionCriterion criterion;` — null/unused for `PartPlacement` steps, so no
existing asset grows meaningfully in size or needs re-authoring. `Operate`/`UseTool`/`Inspect`/`Confirm` all reuse
this one shape rather than four bespoke ones — `UseTool` additionally needs a tool id, so it also reads
`requiredTools[0]` (already an existing field) instead of inventing a second "tool" field.

- **Operate** (turn a valve, press a button, open a door to an angle): `targetID` = the operable's id, criterion
  against the value it reports.
- **UseTool** (torque a bolt, turn a wrench N times): `targetID` = the fastener/point, `requiredTools[0]` = tool
  id, criterion against torque or turn count.
- **Inspect**: criterion against whatever the inspection reports (often just `AtLeast 1` — "was it inspected").
- **Confirm**: criterion against a boolean-as-float (0/1) — the learner or instructor attests a condition.

### Why one `ActionCriterion` instead of an `IStepCompletion` strategy interface

Ladder check: a polymorphic strategy object per kind is the "proper OOP" answer but buys nothing here — four
kinds, one numeric comparison shape covers all of them, and `Unity.JsonUtility`/`ScriptableObject` serialization
of an interface-typed field doesn't work without a wrapper anyway. Plain data wins; add a strategy type only if a
future kind genuinely can't be expressed as "compare a reported value to a threshold."

## The new entry point

```csharp
// AssemblySessionManager
public readonly struct ActionReport
{
    public string ActionID;      // stable id for the reporting source, e.g. "Valve_Intake", "Wrench_01"
    public string TargetID;      // what it acted on — matched against the current step's criterion.targetID
    public float  Value;         // the measured value (angle, torque, confirmation 0/1, inspection 0/1)
}

/// <summary>
/// Single entry point for every non-part-placement action (PRD 6.4 Operate/UseTool/Inspect/Confirm). A host
/// script (VR_GEN's ScrewController, a door hinge, a UI "I confirm" button) calls this instead of running its own
/// step machine — exactly as AssemblySocket already calls NotifyPartSnapped for part placement.
/// </summary>
public void ReportAction(ActionReport report)
```

Behavior, mirroring the existing `NotifyPartSnapped` shape:

1. No-op if there's no session, the session is complete, or the current step is `PartPlacement` (wrong kind for
   this report — logged once, not an exception: a stray caller must not break assembly steps).
2. No-op if `report.TargetID != currentStep.criterion.targetID` (not this step's business).
3. Record the latest value for the current step (overwrite — "the valve is now at 40°", not an accumulator,
   except `UseTool`'s turn-count case, which *adds*: `requiredTools` + `Comparison.AtLeast` naturally wants a
   running count rather than a last-value).
4. Evaluate the criterion; if satisfied, this step completes through **the same `TryAdvanceStep` tail** Install/
   Remove steps already use (step-completed event, `ConfigureCurrentStep`/`RefreshSocketGates` for the next step,
   `CompleteAssembly` if this was the last step). No second completion pipeline — one `TryAdvanceStep`, two ways
   to decide `stepComplete` (snapped-parts for `PartPlacement`, criterion for everything else).

`TryAdvanceStep` gets one new branch:

```csharp
bool stepComplete = step.stepKind == StepKind.PartPlacement
    ? /* existing snapped-parts logic, unchanged */
    : CriterionSatisfied(step.criterion, _actionValues.GetValueOrDefault(step.criterion?.targetID));
```

`_actionValues: Dictionary<string, float>` is new session state, cleared on `BeginSession`/reset exactly like
`_snappedParts` is today.

## What does NOT change in this pass

- `AssemblySocket`, ghosts, guides, labels, the tray, `ISocketBackend` — untouched. This plan is step-completion
  semantics only, not interaction backends (that's evaluation item #5, separate work).
- Safety gates (`requiredGateIDs`, `forbiddenPartIDs`) stay keyed by `partID` and so only apply to `PartPlacement`
  steps for now. An `Operate`/`UseTool` step can still require a safety gate to unlock (the gate-blocking check in
  `EvaluateSocketGate`/`RefreshSocketGates` is about *sockets*; the equivalent for non-part steps is simply "don't
  call `ReportAction` processing until `GatesSatisfied` is true," one `if` in step 1 above) — but a *forbidden
  action* during an Operate/UseTool step (e.g., "don't touch the valve while the filter is open") has no
  reporting mechanism yet. Flagged as a known gap, not silently unhandled: it needs its own
  `forbiddenTargetIDs`-equivalent, deferred to a follow-up once real Operate/UseTool steps exist to test it against.
- `SopDefinition.expectedAction`/`SopLinker`/`SopValidator` keep matching `StepAction` only, i.e. they continue to
  understand `PartPlacement` steps exactly as now and simply don't try to link/validate the new kinds yet. Phase 2
  below extends them; shipping phase 1 without that extension is safe — it just means SOP traceability for
  Operate/UseTool/Inspect/Confirm steps isn't checked yet, matching their current state (not checked at all).

## Attempt trail

New `AttemptEventType.ActionReported`, carrying `targetID` in `partID` (reusing the existing field rather than
adding a fifth near-duplicate string field — `AttemptEvent` already repurposes `partID`-shaped fields loosely) and
the reported value in `detail`. `AssemblySessionManager` gets `OnActionReported` (mirrors `OnPartSnappedToSocket`);
`AttemptRecorder` subscribes the same way it does for the existing six session events.

## Validator additions

`AssemblyDefinitionValidator.ValidateSteps`:
- `stepKind != PartPlacement` steps must have a non-null `criterion` with a non-empty `targetID` (error if not).
- `stepKind == PartPlacement` steps must NOT have a `criterion` set (warning — authoring mistake, harmless but
  confusing).
- `Comparison.InRange` requires `requiredValueMax > requiredValue` (error if not).
- Existing `stageOnTray`/`requiredPartIDs` checks gain a `stepKind == PartPlacement` guard so they don't fire on
  the new kinds (they can't anyway, since those kinds don't populate `requiredPartIDs`, but explicit beats
  implicit).

## Rollout stages (each independently shippable and testable)

1. **Data model + validator** — `StepKind`, `ActionCriterion` on `AssemblyStepData`; validator rules above.
   Zero runtime behavior change; existing assets validate identically.
2. **`ReportAction` + `TryAdvanceStep` branch + `_actionValues`** — the engine seam itself. Testable with a bare
   `AssemblySessionManager` and synthetic `ReportAction` calls, no scene/XRI needed (same style as
   `SafetyGateTests`/`AttemptTests`).
3. **Attempt trail wiring** — `OnActionReported`, `AttemptEventType.ActionReported`, recorder subscription.
4. **(Separate, later) SOP linker/validator awareness of the new kinds** — extends `SopStepData.expectedAction`
   matching to the new `StepKind`s. Independent of 1–3; can land whenever SOP authoring for non-part steps is
   actually needed.
5. **(Separate, later, not this SDK's job) a real consumer** — migrating `VR_GEN`'s `ScrewController` /
   `WrenchHeadAttachment` / door-hinge scripts to call `ReportAction` instead of running their own step machine.
   That is the evidence the seam actually works, but it's the content project's migration, not an SDK change.

Stages 1–3 are what "implement item #1" means for this repo; 4–5 are listed so scope doesn't creep into them
unasked.

## Open questions for you to decide before implementation starts

1. **Names.** `StepKind`/`ActionCriterion`/`ReportAction` are placeholders — rename now if you have house terms
   (the PRD uses "Operate", "UseTool", "Inspect", "Confirm" directly, which is why I kept those).
2. **`UseTool` turn-counting.** Is "accumulate a running count across multiple `ReportAction` calls" (my proposal
   for torque/turns) the right model, or should the tool script itself track count and report a final value once?
   Affects whether `_actionValues` needs per-target accumulate-vs-overwrite semantics (a `bool accumulate` on
   `ActionCriterion`, defaulting to overwrite, false for everything except `UseTool`) or just overwrite always.
3. **`Wait`** (the PRD/evaluation text also lists "wait" as a step type, e.g. "let the sealant cure 30s") — in or
   out of this pass? It doesn't need `ReportAction` at all (a step whose criterion is "N seconds have elapsed
   since this step became current" is pure session-clock logic), so it's cheap to add alongside this but is a
   distinct completion rule from "compare a reported value," not a sixth `StepKind` really — flag if you want it
   folded in now or left for later.
4. **Scope confirmation**: proceed with stages 1–3 as the next implementation pass (data model → `ReportAction`
   engine seam → attempt trail), stage 4 and 5 explicitly out of scope for now?
