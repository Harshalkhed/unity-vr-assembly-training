# VR Assembly SDK — Reference

**Package:** `com.yourcompany.vrassemblysdk` · **Repo:** this repository · **Reference project:** VR-Harshal-EXP-Studios `VR_GEN` (scene `MainVR_Scene`, air-filter procedure `Assembly_001`)
**Status as of 2026-10-09:** 387/387 EditMode tests passing (Unity 6000.3.5f2, URP 17, XRI 3.3.1, OpenXR 1.16, Meta XR SDK 207).

This is the current, complete reference for the SDK — what it does, how it is built, and how to reuse it in a new project. `README.md` is the original quick-start and predates most of what is below; `PRD.md`, `Architecture.md` and `Architecture-Essentials.md` remain the product and architecture sources of truth.

---

## 1. What the SDK is

A Unity SDK that turns a CAD/FBX model into an interactive, assessable **assembly / disassembly training procedure**:

- **Authoring:** a setup wizard converts a model hierarchy into grabbable parts and matching sockets, writes the data assets, and wires the scene.
- **Runtime:** a session walks the procedure (ordered steps or free-form), gates what can be picked up and placed, enforces safety gates, and drives guidance visuals and a floating Procedure Board.
- **Evidence:** every attempt is recorded as a tamper-evident event trail that can be scored, replayed, turned into remediation guidance, and rolled up into learner certification status.
- **Governance:** SOP linkage, content manifests (version pinning), asset readiness and device/environment validation.

It is the simulation and 3D-authoring foundation of a larger Industrial VR Training LMS (see `PRD.md`); the LMS administration layer itself (orgs, courses, dashboards — PRD 6.6) is **not** part of this SDK.

### Same core, three frontends

The core (parts, sockets, sessions, steps, evidence) never references an input toolkit. Interaction arrives through a **backend seam**, so one assembly runs on:

| Frontend | How it drives parts | Status |
|---|---|---|
| **Meta hands (VR, no controllers)** — the current default | `ISDKPartBackend` / `ISDKSocketBackend` over Meta Interaction SDK hand grab + snap | Built and unit-tested; live hand grab not yet exercised (needs XR Simulator or a headset) |
| **XRI (VR, controllers/hands via XR Interaction Toolkit)** | `XRIPartBackend` / `XRISocketBackend` (auto-added) | The original path; the fallback in any build without Meta |
| **Desktop 3D (mouse)** | `DesktopAssemblyController` + `DesktopCameraRig` drive the part state API directly | Built; same snapping, steps and scoring as VR |

If your earlier desktop-only SDK is the ancestor, the desktop frontend here is its counterpart, now sitting on the same core as VR.

---

## 2. Architecture at a glance

```
 Data (ScriptableObjects)        AssemblyDefinition · AssemblyPartData · AssemblySocketData · SopDefinition · policies
        │
 Core / session                  AssemblySessionManager  ← single source of truth (steps, gates, snapped set)
        │                        AssemblablePart (state machine) · AssemblySocket (validators, snap, lock)
        │
 Interaction backend seam        IPartInteractor · ISocketBackend
        ├─ XRI          XRIPartBackend / XRISocketBackend
        ├─ Meta ISDK    ISDKPartBackend / ISDKSocketBackend       (own assembly, only when Meta is installed)
        └─ Desktop      DesktopAssemblyController (drives the part API directly)
        │
 Sequence / training             SequentialAssemblyController (prerequisites) · TrainingProgressionSystem (live score, retry gate)
        │
 Visuals / UI (consumers only)   Ghosts · highlights · snap guides · staging arrow · part labels · Procedure Board · instructor panel
        │
 Evidence                        AttemptRecorder → AttemptRecord (JSONL, hash-chained) → Scorer · Replay · Remediator · LearnerRecordBuilder
        │
 Editor pipeline                 Setup wizard · Tray menu · SOP / Content / Readiness / Environment menus · Diagnostics · Meta rig + teleport
```

Rules that hold everywhere (from `Architecture-Essentials.md`): authoritative state lives in the session; visuals only *observe* state; runtime never references editor code; vendor toolkits stay behind adapters; editor tools are idempotent.

### Assemblies

| Assembly | Folder | Compiles when |
|---|---|---|
| `VRAssemblySDK.Runtime` | `Assets/VRAssemblySDK/Runtime` | always (references XRI, Input System, XR Management, OpenXR, uGUI) |
| `VRAssemblySDK.Runtime.SaveLoad` | `Runtime/SaveLoad` | always |
| `VRAssemblySDK.Runtime.MetaISDK` | `Runtime/Interaction/Backend/MetaISDK` | `com.meta.xr.sdk.interaction` is installed |
| `VRAssemblySDK.Editor` | `Assets/VRAssemblySDK/Editor` | Editor only |
| `VRAssemblySDK.Editor.MetaISDK` | `Editor/MetaISDK` | Editor, and both `com.meta.xr.sdk.interaction` **and** `.interaction.ovr` installed |
| `VRAssemblySDK.Tests.Editor` | `Tests/Editor` | test builds |
| `VRAssemblySDK.Tests.MetaISDK` | `Tests/Editor/MetaISDK` | test builds with Meta installed |

The Meta assemblies use `versionDefines` + `defineConstraints`, so **a project without the Meta SDK compiles cleanly** — the Meta code simply isn't there, and the core falls back to XRI.

---

## 3. Core concepts

### Parts, sockets, sessions

- **`AssemblablePart`** (on each part root, requires a Rigidbody) — owns the part's state machine and resolves its interaction backend in `Awake`. Exposes `GrabEnabled` — *the* grab gate: sequencing writes it, every frontend reads it.
- **`AssemblySocket`** — one per place a part can go. Runs `CanAccept` (enabled, unoccupied, `acceptsPartID`) plus any `SnapValidator` components, then `FinalizeSnap` at end of frame: release the grab, lock the Rigidbody, set the exact `SnapTransform` pose, parent, notify the session.
- **`AssemblySessionManager`** — the single source of truth: current step, snapped/staged sets, confirmed safety gates, socket gating, reset. Everything else consumes its events.

**Part states** (`AssemblyPartState`): `Idle → Hovered → Grabbed → HoveringSocket → Snapping → Snapped → Locked → Completed` (any state can hard-reset to `Idle`). The transition table is backend-neutral; a test pins the exact hand-to-socket order.

**Socket roles** (`SocketRole`): `Install` (where the part belongs) and `Staging` (a tray/table slot that parks a *removed* part — never locks it, never counts as installed).

### Procedure model

- **`AssemblyMode`**: `Ordered` (steps in sequence; sockets for other steps stay closed) or `Free` (any order).
- **`AssemblyStepData`**: `StepAction` `Install` / `Remove`; `StepKind` `PartPlacement` (default) / `Operate` / `UseTool` / `Inspect` / `Confirm` / `Wait`. Non-placement kinds complete via `AssemblySessionManager.ReportAction(ActionReport)` against an `ActionCriterion` (AtLeast / AtMost / Equals / InRange, optional accumulate); `Wait` completes on the clock.
- **Maintenance procedures:** `startAssembled = true` + Remove steps then Install steps (disassemble → service → reassemble). `stageOnTray` makes a Remove step complete only once the part is parked on its tray slot.
- **Safety:** steps can require safety gates (`requiredGateIDs`, confirmed by the host via `ConfirmGate`), forbid parts (`forbiddenPartIDs`), and mark violations `isCritical` (fails an assessment outright).
- **Release behaviour** (`AssemblyPartData.releasePolicy`): `Stay` (default) / `Fall` / `ReturnToStart` / `ToTray`.
- **Prerequisites:** `AssemblyPartData.prerequisitePartIDs` — `SequentialAssemblyController` gates grab until they're placed.

### Reset

`AssemblySessionManager.ResetSession()` returns everything to its authored start: sockets release, every part restores parent/pose/scale/visibility, every registered `ISessionResettable` resets, then the session restarts. A post-reset audit reports anything that didn't come back.

### Key session API

`BeginSession()` · `ResetSession()` · `NotifyPartSnapped/Removed/Staged/Unstaged(partID, socketID)` · `ConfirmGate(gateID)` · `ReportAction(ActionReport)` · `RegisterResettable(ISessionResettable)` · `AdditionalSocketGate` (extra gating hook) · `RequestSocketGateRefresh()` · `TryGetSocketForPart` / `TryGetStagingSocketForPart`.
**Events:** `OnSessionBegan`, `OnStepAdvanced(completed, next, isComplete)`, `OnSessionCompleted`, `OnSessionReset`, `OnSessionResetCompleted`, `OnPartSnappedToSocket`, `OnPartRemovedFromSocket`, `OnPartStaged/Unstaged`, `OnSafetyGateConfirmed`, `OnForbiddenActionAttempted`, `OnActionReported`. ScriptableObject event channels (`AssemblyEventRegistry`) mirror the main ones for decoupled listeners.

---

## 4. Interaction backends

```csharp
public interface IPartInteractor {      // on the part
    event Action Grabbed, Released, HoverEntered, HoverExited;
    bool IsGrabbed { get; }
    bool GrabEnabled { get; set; }      // sequencing gates through this
    void ForceRelease();                // session reset / snap finalize
    Component AsComponent { get; }
}
public interface ISocketBackend {       // on the socket
    event Action<Component> PartEntered, PartExited, PartHoverEntered, PartHoverExited;
    Transform AttachTransform { get; set; }
    bool SocketEnabled { get; set; }
    void SetAcceptancePredicate(Func<Component, bool> canAccept);   // AssemblySocket's rules + validators
    void ForceRelease();
    Component AsComponent { get; }
}
```

**Resolution:** `AssemblablePart` / `AssemblySocket` use any `IPartInteractor` / `ISocketBackend` already on the object; if none and an XRI component is present, they auto-add the XRI backend. Meta backends are added explicitly (by the wizard) because Core may not reference Meta types.

**Coexistence:** when a non-XRI backend drives a part or socket, `Awake` **disables** any `XRGrabInteractable` / `XRSocketInteractor` on it at runtime (XRI can't see a Meta hand holding a part and would otherwise yank it into an XRI socket). The assets keep them, so a build without Meta falls back to XRI automatically.

**Meta specifics:** ISDK snaps the other way round from XRI — the *part* carries a `SnapInteractor`, the *socket* a `SnapInteractable`. `ISDKSocketBackend` installs itself as the SnapInteractable's interactor filter (acceptance) and snap-pose delegate (eases toward `AttachTransform`). Meta sockets need a kinematic Rigidbody (ISDK detects parts via that Rigidbody's trigger). Socket acceptance by part ID comes from `acceptsPartID` on every backend; the XRI-only `SocketTagFilter` is ignored by Meta.

**Adding a backend** (e.g. a different toolkit or a networked proxy): implement the two interfaces, add the components to parts/sockets. Nothing in Core changes. Diagnostics shows which backend each part/socket uses (Backend column).

---

## 5. Authoring pipeline

**Setup wizard** — `Tools > VR Assembly SDK > Setup Selected Model` (`Ctrl+Shift+S`). Select the model root, then *Run Full Setup*:

1. `HierarchyParser` — finds step parts under the root (skips socket siblings).
2. `ColliderGenerator` — physical colliders on parts + a `<Part>_socket` sibling at the same pose with a trigger collider (self-socket workflow).
3. `AssemblyDefinitionBuilder` — writes `AssemblyDefinition`, `AssemblyPartData`, `AssemblySocketData` assets (under `Assets/VRAssemblySDK/Data/Assemblies/<id>/`), wires parts and sockets for the chosen **Interaction Backend** (*Advanced Settings → Assembly Behaviour*), creates/assigns the scene `AssemblySessionManager` (+ ghost, step guide, labels on first run), generates Install steps (or Remove-then-Install for maintenance).
   - **Meta Hands** (default when Meta is installed): Meta's grab Quick Action (Grabbable + hand grab), `ISDK_SnapInteractor` on the part's `AttachPoint`, `ISDKPartBackend`; socket gets a kinematic Rigidbody + `ISDKSocketBackend`. No-throw on release, matching XRI.
   - **XRI**: `XRGrabInteractable` (static attach at `AttachPoint`, kinematic, no throw), `XRSocketInteractor` + `SocketTagFilter`.
   - Prints `[VRAssemblySDK] Setup wizard: '<id>' — N part(s) + socket(s) wired for <backend>.` to the Console.
4. `SetupValidator` — errors/warnings in the wizard's *Last Run* panel and *Validation Report*.

Re-running is safe (idempotent). `AttachPoint` (mesh-bounds centre) and the socket's `XRIAttach` child keep the grab → ghost → ease-in → final pose chain exact.

**Other authoring tools:** Tray menu builds staging slots on a selected tray; *Auto-Wire Session References* fills null session fields (refuses to guess with 2+ session managers); Procedure Board menu adds/rebuilds the board.

**Meta rig (VR scenes):** *VR Assembly SDK > Setup > Meta Hands Rig (Hands Only)…* adds Meta's interaction rig, deactivates any XRI rig / Main Camera (never deletes), sets locomotor gravity 0 and tracking origin Floor Level, and — with *Scene + Project* — sets the **project** to Hands Only and regenerates the Android manifest (saved immediately; not undone by Ctrl+Z). *Meta Hand Teleport on XRI Floors* gives the rig's hand teleport a target on every XRI `TeleportationArea` (Meta ignores XRI targets). Both refuse/skip safely and never save the scene.

---

## 6. Training, assessment and evidence

| Piece | What it does |
|---|---|
| `AttemptRecorder` (scene component) | Records one attempt per run: `Started`, part installed/removed/staged, steps, safety gates, violations (critical/warning), reported actions, `Completed`/`Abandoned`. `AttemptMode` = `Practice` or `Assessment` (kept distinct). |
| `AttemptRecord` / `AttemptLog` | JSON Lines (`persistentDataPath/VRAssemblySDK/Attempts/<id>.jsonl`): header line + one event per line, **SHA-256 hash-chained** so edits/removals are detectable (`Verify()`). Durable-write-or-report: failed writes queue, retry and surface `SyncFailed`. |
| `AttemptScorer` + `AttemptScoringPolicy` | Scores a *record* (never live state): pass/fail with explicit `failReasons` (critical violation, below threshold, abandoned, unpinned assessment content), accuracy/time/overall, human-readable notes. Same record + policy → same result. |
| `AttemptReplay` | Folds a record into logical state at any event (snapped/staged parts, steps, gates, violations) — evidence review, not 3D animation. |
| `Remediator` + `RemediationPolicy` | From a failed score: per-step guidance (step `remediation` → `hint` → `safetyNote` → `instruction`), retry decision (`Allowed` / `RequiresRemediationFirst` / `Exhausted` by `maxAttempts`). |
| `TrainingProgressionSystem` | Live timing/score preview; when an `AttemptRecorder` is present its final verdict is **reconciled** with `AttemptScorer`. Owns the retry gate: `TryRetry()` (gated), `AcknowledgeRemediation()`, `OnRetryBlocked`. |
| `LearnerRecordBuilder` + `RecertificationPolicy` | Certification status per learner/assembly from Assessment attempts: `NeverCertified` / `Certified` / `DueSoon` / `Expired`, expiry from `validityDays`. Instructor sign-off is explicit data (`LearnerRecordStore`, JSON), never derived. |

Content pinning: an Assessment attempt with no content manifest reference is not valid evidence (`ContentManifest`, below).

---

## 7. UI and visual feedback

- **Procedure Board** (`ProcedureBoardController`, world-space uGUI, built from code — zero prefab wiring): step tiles from `AssemblyDefinition.steps`, detail panel (safety note, tools, hint, more details, remediation guidance), action bar (Details / Hint / Reset). RESET is two-press, and doubles as the **retry-gate affordance** (disabled "ATTEMPTS EXHAUSTED", or "REVIEW & RETRY" to acknowledge). Colour is never the only cue — every state has a text badge.
- **Style & text:** `ProcedureBoardStyleSettings` (semantic colour tokens, high contrast, text scale) and `BoardStringTable` (all chrome strings, one asset per language). Both use the shared-default `Resolve()` pattern.
- **Instructor panel** (`LearnerCertificationPanel`): screen-space overlay showing the active learner's certification status — separate from the learner-facing board.
- **Feedback systems** (consumers of part state): `GhostPreviewSystem` (+ `GhostScoreUpdater`), `HighlightSystem`, `SnapGuideRenderer`, `AssemblyStepGuide`, `StagingGuide` (tray ghost + arrow), `PartLabelSystem`, `AssemblyFlowVisualizer`.

---

## 8. Content, SOP and validation

| Area | Pieces | Codes / output |
|---|---|---|
| **SOP** | `SopDefinition` (steps, objectives, hazards, tools, approvals), `SopLinker` (auto-links simulation steps to SOP steps by kind + parts/target), `SopValidator` (coverage, drift, approval rules) | Draft example: `Content/SOPs/SOP-AF-001_AirFilterReplacement_DRAFT.md` — its `[SME: …]` values are placeholders, not approved |
| **Content manifest** | `ContentManifest` — SHA-256 pins of the assembly's content, `Reference` = `<assemblyID>#<12 hex>`; sessions stamp it, restores refuse other content | `CM-*`; `Assets/VRAssemblySDK/Data/Manifests/<id>.manifest.json` |
| **Asset readiness** | `AssetReadinessAnalyzer` + `AssetReadinessSettings` — scale, pivots, colliders, materials, textures, triangle budgets, SDK wiring (any backend counts) | `AR-*` |
| **Environment / device** | `DeviceProfile` (Quest 2/3, PC VR …), `EnvironmentValidator` — triangles, draw calls, lights/shadows, textures, reach, comfort heights | `ENV-*` |
| **Definition** | `AssemblyDefinitionValidator` — IDs, references, step kinds/criteria, gates, release policies | errors block the session |

---

## 9. Diagnostics and testing

- **`Export SDK Diagnostics`** → `<project>/SDKDiagnostics/sdk_diagnostics_latest.md` (format **v2**): systems present, session, every part and socket (state, backend, flags), ghosts, audit findings, console tail. Also exported automatically on exiting Play mode (*Auto-Export On Exit Play Mode*, on by default).
- **`Run SDK Tests And Export`** → `sdk_tests_latest.md` (runs both test assemblies, EditMode).
- Tool reports land in the same folder: `attempt_score_latest.md`, `attempt_replay_latest.md`, `remediation_plan_latest.md`, `learner_records_latest.md`, readiness/environment reports.
- **Test suite:** 387 EditMode tests across 35 files (core, sequencing, safety, attempts/scoring/replay/remediation/certification, UI, diagnostics, Meta backends + wizard + rig/teleport tools). Live XR behaviour (real hand grab, headset) is outside EditMode and is verified in Play mode / on device.

---

## 10. Menu reference

**VR Assembly SDK/…**
| Menu | Purpose |
|---|---|
| Setup / Meta Hands Rig (Hands Only)… | Meta interaction rig, hands-only project setting |
| Setup / Meta Hand Teleport on XRI Floors | Meta teleport targets on XRI floors |
| Setup / Auto-Wire Session References | Fill null session-manager fields |
| Tray / Create Staging Slots On Selected Tray | Tray/table slots for removed parts |
| UI / Add · Rebuild Procedure Board · Preview Board With Sample Steps · Clear Board Preview | Procedure Board |
| SOP / Create Air Filter Draft SOP · Link Open Assembly To SOP · Validate SOP And Traceability | SOP |
| Content / Build Content Manifest · Verify Content Against Manifest | Manifest pinning |
| Assets / Check Asset Readiness (Scene Parts · Selection) | Readiness |
| Environment / Create Default Device Profile Assets · Validate Environment (All Devices) | Device budgets |
| Training / Score Attempt File… · Replay Attempt File… · Build Remediation Plan… · Build Learner Records… | Evidence tools |
| Diagnostics / Export SDK Diagnostics · Run SDK Tests And Export · Auto-Export On Exit Play Mode · Open Diagnostics Folder | Diagnostics |

**Tools/VR Assembly SDK/…** — Setup Selected Model (`Ctrl+Shift+S`) · Validate Scene · Validation Report · Visual Validation Report · Assembly Graph Debug · FBX Processor · Production Optimizer

**Create › VR Assembly SDK › …** (ScriptableObjects) — Assembly Definition, Part Data, Socket Data, Socket Group, Interaction Constraint, Grab Profile, SDK Settings, Event Registry + event channels, Ghost Material / Highlight / Snap Guide Settings, FBX Processing Options, SOP Definition, Readiness Settings, Device Profile, Attempt Scoring / Remediation / Recertification Policy, Board String Table, Procedure Board Style.

---

## 11. Conventions and extension points

- **Settings with a shared default:** policy/style assets expose `static T Resolve(T asset)` returning the asset or a hidden shared default — leave a field empty and the documented defaults apply.
- **References:** `[SerializeField]` + auto-find in `Awake/Start` only when null (so scenes can wire explicitly; *Auto-Wire Session References* fills them in bulk).
- **Hooks:** `ISessionResettable` (reset participation), `SnapValidator` (extra snap rules), `AdditionalSocketGate` (extra socket gating), `ReportAction` (non-placement steps), event channels (decoupled listeners), the backend interfaces (new input toolkits).
- **Runtime rules:** no editor references in runtime; no per-frame allocations or scene scans in interaction/assessment paths (500+ parts target); unsubscribe in `OnDisable`; diagnostics/debug visualisers are development-only.
- **Editor tools:** idempotent, Undo-recorded, never silently save scenes, report what they did to the Console.
- **Pitfalls already hit:** SDK namespaces `VRAssemblySDK.Debug` / `.Physics` / `.Editor` shadow Unity types — fully qualify `UnityEngine.Debug`; keep number formatting culture-invariant (`NumberFormat`); tests that record Undo must `Undo.ClearUndo` in TearDown or the Test Framework asserts `targetScene != nullptr` after the run.

---

## 12. Reusing the SDK in a new project

### Bring it in

**Recommended — local package reference** (how VR_GEN does it; one copy of the code, fixes flow to every project):

```json
// <NewProject>/Packages/manifest.json
"dependencies": {
  "com.yourcompany.vrassemblysdk": "file:<path-to-this-repository>",
  ...
},
"testables": [ "com.yourcompany.vrassemblysdk" ]
```

The package's `package.json` pulls in XRI, Input System, XR Management and OpenXR (the runtime assembly references them even for desktop use). Meta assemblies switch themselves on only if the Meta SDK is installed. Alternative: copy `Assets/VRAssemblySDK/` (you then maintain two copies).

### Recipes

| Target | Steps |
|---|---|
| **Desktop 3D (mouse)** | Install the package (no Meta needed) → select model root → *Setup Selected Model* (backend XRI is fine — its components are simply inert on desktop) → add `DesktopCameraRig` to the camera and `DesktopAssemblyController` to the scene → Play. Sequencing, snapping, staging, scoring and the board work unchanged. |
| **VR, Meta hands (no controllers)** | Install `com.meta.xr.sdk.interaction.ovr` → *Meta Hands Rig* (*Scene + Project*) → *Setup Selected Model* with **Meta Hands** → *Meta Hand Teleport on XRI Floors* (if the scene has XRI floors) → Play with XR Simulator / Link / headset. |
| **VR, XRI** | Install the package → XRI rig in scene → *Setup Selected Model* with **XRI** → Play. |

### First-hour checklist

1. Run *Setup Selected Model*, then confirm the Console line names the backend you expect.
2. *Export SDK Diagnostics* → check the Backend column and that nothing is flagged `NO-GRAB` / `NO-BACKEND`.
3. *Check Asset Readiness* and *Validate Environment* for the target device.
4. Add an `AttemptRecorder` (choose Practice or Assessment) if the project needs evidence; *Build Content Manifest* before any Assessment use.
5. *Run SDK Tests And Export* — all tests should pass in the new project too.

---

## 13. Known gaps and open work (as of 2026-10-09)

**Not yet verified live**
- A real Meta **hand grab → snap → teleport** has not been exercised (needs the Meta XR Simulator or a headset over Link). Unit tests and ISDK's start-up checks pass.

**Planned next (roadmap)**
- Teleport **hotspots** at work stations (controlled SOP standing positions).
- **Physics hands** and real-life **pick-and-drop** (non-kinematic grabbed parts; touches snap finalize, reset and placement policy).
- **Animated buttons** (Meta `PokeInteractable` → `ReportAction`) and **industrial items** (levers/valves/hatches: drive Meta transformers from the existing `InteractionConstraintData`).

**Known limitations**
- `GrabProfile` / `GrabProfileApplicator`, `PartConstraintController`, `TwoHandedGrabHandler`, `PhysicsStabilizer` are **XRI-only** and inert on Meta (unused in current scenes); they are to be redesigned in the physics-hands step.
- One assembly per scene is assumed (`AssemblablePart.OnAnyStateChanged` is static).
- A hand released over a socket that never takes the part leaves it in `HoveringSocket` (both backends).
- The live score preview doesn't drop to 0 the instant a critical violation happens (the final, reconciled verdict is correct).
- Switching content to Meta keeps its XRI components (disabled at runtime) — intentional fallback, not a cleanup.
- Save/load (`AssemblySaveLoadSystem`) is present but dormant.
- The reference scene is far beyond Quest budgets (~8.5M triangles, 60 realtime lights) — environment optimisation deliberately deferred.
- LMS administration (PRD Phase 6: orgs, courses, curricula, dashboards) is a separate system, not built here.

---

## 14. Document index

| Doc | Read it for |
|---|---|
| `PRD.md` | Product intent, phases, functional requirements |
| `Architecture.md`, `Architecture-Essentials.md` | System boundaries, non-negotiable rules |
| `PHASE4_ARCHITECTURE.md` | Visual/debug systems |
| `PHASE1_PROCEDURE_BOARD_UI_SPEC.md`, `PHASE1_VALIDATION_SLICE.md` | Procedure Board spec, Phase 1 slice |
| `STEP_MODEL_GENERALIZATION_PLAN.md` | Step kinds / `ReportAction` design |
| `UNIVERSALITY_EVALUATION.md` | Generality checklist (all items done except the multi-session rewrite) |
| `README.md` | Original quick-start and per-feature notes (older) |
| `Claude.md` / `Agents.md` | Rules for AI-assisted work on this repo |
