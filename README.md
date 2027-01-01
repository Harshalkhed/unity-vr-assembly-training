# VR Assembly SDK

A Unity package for turning CAD/FBX assemblies into VR assembly and disassembly training: automated editor setup, runtime interaction, visual feedback, SOP-driven steps, and a diagnostics export. It is the simulation and authoring foundation of a larger industrial VR training LMS.

![Procedure Board design concept](Design/ProcedureBoard-Concept.png)

*Design concept (a mock-up, not a capture) of the in-headset Procedure Board: SOP steps, current-step detail, safety note, required tools, and 3D part labels. The implemented board follows this spec (`PHASE1_PROCEDURE_BOARD_UI_SPEC.md`); real in-headset screenshots are a welcome contribution.*

## Status — please read
- **Early stage, single maintainer.** No releases, external contributors or downstream dependents yet.
- Developed and tested against **one reference project**. Other models and devices will hit gaps; see "Known gaps" in [SDK_REFERENCE.md](SDK_REFERENCE.md) and [UNIVERSALITY_EVALUATION.md](UNIVERSALITY_EVALUATION.md).
- Test and version figures (EditMode test count, Unity / URP / XRI versions) are recorded, with dates, in [SDK_REFERENCE.md](SDK_REFERENCE.md). Check there rather than trusting this page.
- Much of the code was written with AI coding assistants under human direction (see [CONTRIBUTING.md](CONTRIBUTING.md)).

## Install
Requires Unity 6 (6000.0+) with URP. **Window > Package Manager > + > Add package from git URL**:

```
https://github.com/Harshalkhed/unity-vr-assembly-training.git
```

Dependencies (resolved automatically from `package.json`): XR Interaction Toolkit 3.0.5, Input System 1.8.2, XR Management 4.4.0, OpenXR 1.12.0.


## Documentation
- [SDK_REFERENCE.md](SDK_REFERENCE.md) — what the SDK is, how it is organised, known gaps and roadmap
- [PRD.md](PRD.md), [Architecture.md](Architecture.md), [Architecture-Essentials.md](Architecture-Essentials.md) — product intent and architecture rules
- [CONTRIBUTING.md](CONTRIBUTING.md) — running the tests and sending changes

Licensed under the [MIT License](LICENSE).

---

## First Use — Quick Start

### Step 1 — Prepare the project
Choose **Assets > Create > VR Assembly SDK > SDK Settings** and save the asset as `Assets/VRAssemblySDK/Resources/VRAssemblySDKSettings.asset`.

In **Edit > Project Settings > Tags and Layers**, add the `Steps` layer. In **Physics > Layer Collision Matrix**, enable Default ↔ Steps and disable Steps ↔ Steps so sockets do not trigger each other.

### Step 2 — Import your FBX
Drag the FBX into a new scene. For a multi-part assembly, use a separate direct child of the model root for each part, with mesh geometry on or under that child. For CAD pivot or scale issues, see **Tools > VR Assembly SDK > FBX Processor**.

### Step 3 — Run the setup wizard
Select the model root in the Hierarchy and open **Tools > VR Assembly SDK > Setup Selected Model**. Set a unique **Assembly ID**, choose **Mode** (Ordered or Free) and check **Output Folder**. For a project without the Meta Interaction SDK, enable **Add XR Components** and select XRI under **Advanced Settings > Assembly Behaviour > Interaction Backend**.

Click **Run Full Setup** and allow the wizard to create the output folder if prompted. Check **Last Run** for errors before continuing.

### Step 4 — Inspect the generated assets
Use **Ping Definition** to locate the generated `AssemblyDefinition`. The default output is `Assets/VRAssemblySDK/Data/Assemblies/<Assembly ID>/`, with part and socket assets in the `Parts` and `Sockets` subfolders. The wizard also creates a matching socket beside each part in the scene.

### Step 5 — Check the session manager
If there is no `AssemblySessionManager`, the wizard creates **VRAssembly Session Manager** and assigns the generated definition. On an existing manager, it only fills an empty Definition field. Check the reference in the Inspector if the manager already pointed to another assembly.

### Step 6 — Check the visual systems
A newly created manager includes `GhostPreviewSystem`, `AssemblyStepGuide` and `PartLabelSystem`. If the wizard reused a manager, check its existing components.

1. Add `HighlightSystem` to the manager if the scene does not already have one.
2. Under **Assets > Create > VR Assembly SDK**, create **Ghost Material Settings** and **Highlight Settings**. Assign them to the Settings fields on `GhostPreviewSystem` and `HighlightSystem`, respectively.
3. Open **Tools > VR Assembly SDK > Visual Validation Report** and click **Run Validation**. If the report flags missing `PartInteractionBridge` components, use **Fix** on that row. This adds the component to all active assembly parts missing it in loaded scenes. Run validation again to check the result.

### Step 7 — Validate before building
Save the scene. Select the model root and run **Tools > VR Assembly SDK > Validate Scene**. Review the report and resolve any errors before building. **Tools > VR Assembly SDK > Production Optimizer** provides optional scene optimization actions.

---

## Phase Reference

| Phase | Systems |
|-------|---------|
| **1 — Core Architecture** | Data models, interfaces, state machine, event channels, ScriptableObjects |
| **2 — Editor Automation** | Auto-setup wizard, hierarchy parser, collider generator, socket detection, custom inspectors |
| **3A — Runtime Core** | Anchor system, interaction constraints, grab profiles, alignment solver, placement validation, physics stabiliser |
| **3B — Advanced Runtime** | Sequential assembly (DAG dependencies), replay system, error handler, training progression, socket occupancy manager |
| **4 — Visual & Debug** | Ghost previews, highlight system, snap guides, assembly flow visualiser, debug HUD, editor graph window |
| **5 — Production** | Save/load system, FBX processing layer, multiplayer state replicator, object pool, Quest optimisation validator, build validation pipeline, production optimizer window |

---

## Assembly Architecture (Component Stack per Part)

```
PartRoot
  ├── AssemblablePart              (Phase 1)
  ├── XRGrabInteractable           (Phase 2 auto)
  ├── Rigidbody                    (Phase 2 auto)
  ├── BoxCollider / MeshCollider   (Phase 2 auto)
  ├── PartAnchorSystem             (Phase 3A)
  ├── GrabProfileApplicator        (Phase 3A)
  ├── PhysicsStabilizer            (Phase 3A)
  ├── PartInteractionBridge        (Phase 4)
  └── SnapGuideRenderer            (Phase 4, optional)

Scene Manager GameObject
  ├── AssemblySessionManager       (Phase 1)
  ├── SequentialAssemblyController (Phase 3B)
  ├── AssemblyReplaySystem         (Phase 3B)
  ├── AssemblyErrorHandler         (Phase 3B)
  ├── TrainingProgressionSystem    (Phase 3B)
  ├── RuntimeAlignmentSolver       (Phase 3A)
  ├── RuntimePlacementValidator    (Phase 3A)
  ├── GhostPreviewSystem           (Phase 4)
  ├── GhostScoreUpdater            (Phase 4)
  ├── HighlightSystem              (Phase 4)
  ├── AssemblySaveLoadSystem       (Phase 5)
  ├── MultiplayerReadyStateReplicator (Phase 5)
  ├── QuestOptimizationValidator   (Phase 5, dev)
  └── AssemblyDebugVisualizer      (Phase 4, dev)
```

---

## Performance Targets

| Target | FPS |
|--------|-----|
| Meta Quest 2 (standalone) | 72 FPS |
| Meta Quest 3 (standalone) | 90 FPS |
| PCVR (Link / AirLink) | 90 FPS |

All runtime systems are O(1) relative to total part count during normal interaction.
The 500+ part assembly target is supported.

---

## Editor Menu Reference

| Menu Item | Description |
|-----------|-------------|
| Tools > VR Assembly SDK > Setup Selected Model | Auto-setup selected FBX |
| Tools > VR Assembly SDK > Assembly Graph Debug | Live part/socket state table |
| Tools > VR Assembly SDK > Visual Validation Report | Phase 4 visual system check |
| Tools > VR Assembly SDK > FBX Processor | FBX processing wizard |
| Tools > VR Assembly SDK > Production Optimizer | Pre-build optimisation pass |

---

## Multiplayer Integration

The `MultiplayerReadyStateReplicator` is framework-agnostic. To integrate:

```csharp
var replicator = GetComponent<MultiplayerReadyStateReplicator>();

// On host: listen for snapshots to broadcast
replicator.OnSnapshotReady += snapshot => {
    byte[] bytes = JsonUtility.ToJson(snapshot); // or your serialiser
    NetworkSend(bytes); // your net framework call
};

// On all peers: receive and apply
void OnNetworkReceive(byte[] bytes) {
    var snapshot = JsonUtility.FromJson<ReplicatedAssemblySnapshot>(bytes);
    replicator.ApplyReplicatedState(snapshot);
}
```

---

## Save / Load Integration

```csharp
var saveSystem = GetComponent<AssemblySaveLoadSystem>();

// Save current session
var sessionData = BuildSessionData(); // from AssemblySessionManager
saveSystem.Save(sessionData, "slot0");

// Checkpoint after each step
saveSystem.SaveCheckpoint(sessionData);

// Load and restore
var loaded = saveSystem.Load("slot0");
saveSystem.RestoreSession(loaded, sessionManager);
```

## Tray / table staging (removed parts)

A removed part is parked on a tray or table instead of being left floating where it was let go.

1. Add your tray/table object to the scene and select it.
2. Run `VR Assembly SDK > Tray > Create Staging Slots On Selected Tray`. One slot (`TraySlot_<partID>`, an `AssemblySocket` with
   `Role = Staging`) is created per part removed in the procedure, laid out on the tray's top surface; move each to the exact resting pose.
3. Tick **Stage On Tray** on a Remove step (the menu can do it for you) to make the step complete only once the part is out **and** on the tray.

Staging slots are never step-gated, never lock the part, and are re-takeable for the reinstall step. The validator errors if a
`Stage On Tray` step has no slot for one of its parts. Ghosts use a translucent generated tint unless a *transparent* material is
assigned (opaque materials are rejected with a warning).

## Session reset

`AssemblySessionManager.ResetSession()` (the Procedure Board's RESET, `SequentialAssemblyController` retry) runs a fixed pipeline; each
step is isolated so one failure is reported, never left half-done:

1. **Sockets** release occupants and drop any XRI hold.
2. **Parts** return to their authored parent, pose, **scale**, active state and renderer visibility, are frozen while restored, then
   handed back to physics two steps later (unless a socket claimed them).
3. **Participants** (`ISessionResettable`): `SocketOccupancyManager`, `AssemblyErrorHandler`, `TrainingProgressionSystem` (a reset starts a
   new attempt), `DesktopAssemblyController` (stops carrying). Register your own with `session.RegisterResettable(this)`.
4. `OnSessionReset` subscribers, then 5. the session restarts (`OnSessionResetCompleted`).

A few physics steps later the session audits the result and logs every part that is displaced, rescaled, deactivated, hidden or still jointed.
**Tools > VR Assembly SDK > Assembly Graph Debug** (Play mode) has *Reset Session* and *Audit Reset* buttons, per-part *Δ start* / *Scale*
columns with a *Restore* button, and lists which components are linked to reset. `AssemblyResetAudit.Run(session)` gives the same data in code.

### Tray guidance (ghost + arrow)

For a Remove step whose part has a tray slot, `AssemblyStepGuide` shows a translucent ghost of the part at its slot, and `StagingGuide`
(added automatically by the tray menu) shows a minimal cyan arrow hovering above the slot, pointing down at it. The arrow appears once
the part has been taken out of its socket and is dismissed when it is parked; a parked part that is lifted off again brings both back.
Look and motion (colour, size, gap, bob) are fields on the `StagingGuide` component.

**Slot scale.** Tray slots are parented to an unscaled anchor (`Tray Slots`, with a `PoseFollower` that follows the tray's position and
rotation) rather than to the tray itself. A stretched-cube table or an FBX with an import scale would otherwise skew the slot, and a part
snapped into it would change size. Re-running the tray menu migrates slots from the older layout. Sockets warn (once, by name) when they
cannot reach world scale 1, and when a part changes size on snapping; the reset audit reports the same.

**Ghosts and parked parts.** The proximity ("hover") ghost now places itself at the socket the part is hovering and follows it; it no longer
needs `GhostScoreUpdater`, and it stands in for the persistent guide ghost of the same target so two ghosts never stack. A part parked on a
tray slot is held to the slot's orientation (like a locked part) until it is picked up. The Assembly Graph window's *Audit Reset* also reports
duplicate sockets for one part, sockets that accept any part, and plain XRI sockets that are not `AssemblySocket`s.

## Diagnostics export

**VR Assembly SDK > Diagnostics** (and the *Export Diagnostics* button in the Assembly Graph window) writes a plain-text snapshot to
`<project>/SDKDiagnostics/sdk_diagnostics_latest.md` (plus the last 10 timestamped copies): which SDK systems are in the scene, the session and
its steps, every part and socket with live state and problem flags (scale, inactive, accepts-any, no trigger…), ghost material setup, audit
findings, recent console warnings/errors, package versions, GameObjects with missing scripts and the Editor.log tail. *Run SDK Tests And
Export* runs the EditMode tests and records pass/fail with failure messages in `sdk_tests_latest.md`. *Auto-Export On Exit Play Mode* (on by
default) writes a report whenever you stop playing, so play-test data is always waiting. The collector (`SDKDiagnostics.Build()`) also works in
Development builds on a headset; it is compiled out of release builds. Part start-pose data is only available while playing.

## SOP data model (PRD 6.1)

`SopDefinition` (one asset per SOP **revision**, `Assets > Create > VR Assembly SDK > SOP > SOP Definition`) holds the procedure's lifecycle
(revision, status Draft/InReview/Approved/Superseded/Retired, owner, approver, effective date), prerequisites, **hazards** (severity + control
steps), **PPE**, **tools**, **learning objectives** (with observable behaviours) and ordered **steps** (kind, safety gate, critical, hazard/PPE/
tool/objective references, and for simulated steps the expected action and parts). An `AssemblyDefinition` points at its SOP (`sop`) and each
simulation step at the SOP step it implements (`sopStepID`).

- `SopValidator.Validate(sop)` — consistent IDs and references, every objective taught by a step, every High/Critical hazard has a control step,
  Approved SOPs have an approver, effective date and **no `[SME: …]` placeholders**.
- `SopValidator.ValidateTraceability(assembly)` — every simulated SOP step has a simulation step; linked steps agree on action and parts
  (drift is an error); order matches; unlinked simulation steps are reported.
- `SopLinker.AutoLink` fills `sopStepID` by matching action + part set in order.
- The Procedure Board fills a linked step's missing title, instruction, safety note (caution + hazard controls), tools and expected outcome from the SOP.
- Menu `VR Assembly SDK > SOP`: *Create Air Filter Draft SOP*, *Link Open Assembly To SOP*, *Validate SOP And Traceability*. The diagnostics report
  shows the SOP link and findings. Existing assemblies without an SOP are unaffected.

The reference procedure is `SOP-AF-001` (air filter removal and reinstallation); its readable draft is `Content/SOPs/SOP-AF-001_AirFilterReplacement_DRAFT.md`.
It is a **draft for SME review** — every `[SME: …]` value is a placeholder, not a specification.

## Asset readiness (PRD 6.2)

`VR Assembly SDK > Assets > Check Asset Readiness (Scene Parts | Selection)` analyses each part against documented, editable thresholds
(`AssetReadinessSettings`, defaults tuned for Quest-class content) and writes `<project>/SDKDiagnostics/asset_readiness_latest.md`: an overall
verdict (**Ready / Ready with warnings / Not ready**), a per-asset table (triangles, materials, max texture, size) and every finding with a stable
code (`AR-…`), severity, and a **repair hint**. Checks: geometry present, size/unit sanity, negative or non-uniform scale (skews sockets), pivot
distance, triangle/material/texture budgets (per part and total), missing materials or shaders, colliders (none, too many, non-convex on a dynamic
body), SDK wiring (part data, grab, install socket, Rigidbody), duplicate/copy names and hierarchy depth. Each asset's source file, GUID and
content hash are recorded so the version can be pinned by a content package. `AssetReadinessAnalyzer` is runtime-safe (also used in the
diagnostics export); complements — does not replace — the Setup Wizard's own validation.

## Device profiles and environment validation (PRD 6.3)

`DeviceProfile` holds a target device's budgets and comfort limits (triangles, draw-call proxy, rigidbodies, lights and shadow-casting lights,
textures, MSAA/render scale/shadow distance, reach and board distance). Built-in defaults exist for **Quest 2, Quest 3, PC VR and Desktop**; they
are conservative starting points, **not measured on your content** — create editable assets with `VR Assembly SDK > Environment > Create Default
Device Profile Assets` and replace the numbers with profiling results. A numeric budget exceeded is a Warning; beyond `errorFactor` × budget it is an Error.

`VR Assembly SDK > Environment > Validate Environment (All Devices)` measures the open scene **once** (`EnvironmentMeasurer`) and judges it against
every profile (`EnvironmentValidator`), writing `<project>/SDKDiagnostics/environment_readiness_latest.md`: measured values, a verdict per device, and
every finding with a stable `ENV-…` code and repair hint. It checks budgets, lighting (the "too many shadowed lights" case), texture memory/size,
render settings, scene wiring (camera, XR Interaction Manager, missing materials/meshes/scripts) and **learner reach**: targets too far from the start
position or outside the comfortable height band, a tray slot far from its install socket, and a procedure board outside its readable distance.

Counts are upper bounds (every enabled renderer/light is counted, visible or not) and texture memory is an estimate from the formats in memory now.
This is a static, pre-run check; it complements the runtime `QuestOptimizationValidator`, which measures a running session. The diagnostics export
includes a summary per device.
