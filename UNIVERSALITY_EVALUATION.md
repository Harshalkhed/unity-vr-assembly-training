# SDK Universality Evaluation

Question: is the VR Assembly SDK (plus the Procedure Board) a **general** foundation for the scenarios in `PRD.md`, or is it an *assembly-of-grabbable-parts* tool that happens to look general?

Method: read the runtime against `PRD.md` / `Architecture-Essentials.md`, count coupling and global state in code, and compare against what the VR-Harshal-EXP-Studios reference project (`VR_GEN`) had to build **outside** the SDK. Findings below are from the code as of this review; nothing here was profiled or run in a headset.

## Verdict

**Solid for one scenario family, not yet universal.** The SDK is a good, data-driven engine for *ordered or free install/remove of socketed, grabbable rigid parts, one session per scene, under XR Interaction Toolkit*. Real industrial procedures also involve tools, fasteners, operating controls, inspection, and safety gates — none of which the session model can express today. The evidence is in `VR_GEN`: it re-implemented them itself.

## Scenarios in scope (PRD + project evidence) and how well they are covered

| # | Scenario | Coverage | Evidence |
|---|---|---|---|
| A | Assemble a machine (ordered / free) | **Good** | `AssemblySessionManager`, `AssemblyMode`, sockets, ghosts, guide |
| B | Maintenance: remove → service → reinstall | **Good, just improved** | `StepAction.Remove`, `startAssembled`; tray/table staging added (`SocketRole.Staging`, `stageOnTray`) |
| C | Tighten/loosen fasteners with a tool (screw, wrench, torque) | **Not covered** | `VR_GEN` has its own `ScrewController`, `VRScrewTighten`, `WrenchHeadAttachment`, `AirFilterRemover` (≈800 lines) and a parallel `VRStepManager` step machine the session never sees |
| D | Operate / inspect (open a door, turn a valve, read a gauge, press a button) | **Not covered** | `VRDoorHinge` is bespoke; no Operate/Inspect step action |
| E | Safety gates (PPE, lock-out, "power down first") | **Text only** | `safetyNote` is display text; nothing blocks a step or records a violation |
| F | Practice vs formal assessment, scoring, retries | **Partial** | `TrainingProgressionSystem` (pass threshold), `AssemblyErrorHandler` exist; no mode distinction, no attempt/content version ids in session data |
| G | Many equipment models (pump, generator, excavator, charger) | **Partial** | Definitions are data-driven, but setup depends on the wizard + FBX hierarchy/naming, and each scene assumes one session |
| H | Desktop / non-VR fallback | **Partial** | `DesktopAssemblyController` exists; sockets are still XRI-only |
| I | Instructor observation / multiplayer | **Not covered** | one static event bus; single-session assumptions |
| J | LMS record / evidence trail | **Partial** | events + payloads exist; no unified serialisable trail, no durability guarantee |

## Structural findings (why it is not universal yet)

1. **The step model is a closed enum.** `StepAction` is `Install | Remove`. A step completes only when a part enters/leaves a socket. Anything else (turn, tighten, inspect, confirm, wait, decide) cannot be a step, so projects bolt on a second step manager — which breaks the SOP-step → simulation-action → evidence chain the PRD is built on.
2. **One session per scene is baked in.** Seven components locate the session with `FindAnyObjectByType<AssemblySessionManager>()` (sockets, guide, labels, desktop controller, validator, controller, board). `AssemblablePart.OnAnyStateChanged` is a **static** event. Two assemblies, an instructor view, or multiplayer would cross-talk.
3. **The interaction seam is half done.** Parts sit behind `IPartInteractor`; sockets do not — `ISocketBackend` is declared but has **zero** implementations, and `AssemblySocket` is `[RequireComponent(typeof(XRSocketInteractor))]`. Ghost and sequencing code also reference XRI directly.
4. **Runtime mutates authored content.** `BeginSession` calls `_definition.steps.Sort(...)` on the shared ScriptableObject. In the Editor that reorders the asset; it conflicts with "do not mutate published content" (`CLAUDE.md`). It should sort a copy.
5. **No versioning or attempt identity in the session.** No content/assessment/attempt version ids, no practice-vs-formal mode, no SOP-step or learning-objective reference on a step. `stepID` (added with the board) is the first stable id; the traceability chain still has no link back to an SOP.
6. **Behaviour after removal is unspecified.** Parts are typically authored gravity-off and `OnPartUnlocked` restores that, so a removed part released anywhere stays floating there. The tray fixes the main case; a general *placement policy* (stay / fall / return / tray) is still missing.
7. **Localisation.** Board strings ("PROCEDURE BOARD", "SAFETY NOTE", badges) are hard-coded English; the PRD lists language variants.
8. **Reset was fragile.** It restored the Awake pose but did not release XRI holds or freeze physics while restoring (fixed this pass; see below).

## What this pass changed toward generality

- **Staging role** on sockets (`SocketRole.Staging`) — a general "park removed part" mechanism, not tray-specific. Reuses the normal snap/ghost/release path.
- **`stageOnTray`** step flag with validator support — an example of a *completion condition beyond "part left the socket"*.
- **Ghost materials** validated instead of trusted — a misassigned material can no longer silently break visuals.
- **Reset** made deterministic and self-checking (`_verifyReset` names any part that does not return).

These are additive and default to previous behaviour.

## Recommended next steps (priority order)

1. **Generalise the step model.** Replace the enum with an action + completion-criterion pair: `Install`, `Remove`, `Operate` (target + value/threshold), `UseTool` (tool id, target, count/torque), `Inspect`, `Confirm`, `Wait`. Give the session one entry point — `ReportAction(actionId, targetId, payload)` — so `ScrewController`/`WrenchHeadAttachment`-style scripts report *into* the session instead of running their own step machine. This is the single change that turns it from an assembly tool into a procedure engine.
2. **One serialisable event trail** (step/action/target ids, content + session + attempt versions, timestamps, actor/device) with a durable-write-or-report-failure contract. Everything else (assessment, replay, LMS, instructor view) reads it.
3. **Safety gates and critical errors as data:** step preconditions (PPE/lock-out confirmed, tool present), forbidden actions, and severities that feed scoring.
4. **Remove global lookups:** inject the session reference (with an editor auto-wire), make part-state events instance-scoped, key registries per session.
5. **Finish the backend seam:** implement `ISocketBackend` for XRI, add a desktop implementation; keep XRI types out of `Core/`, `Sequence/`, `Visuals/`.
6. **Stop mutating the definition** (sort a copy) and add content/attempt version ids plus practice-vs-assessment mode to the session.
7. **Placement policy on release** (`Stay | Fall | ReturnToStart | ToTray`) as a per-part or per-step setting.
8. **String tables** for board and label text.

## What to keep as-is

The data-driven definition, the validator-before-run rule, the state machine, the ghost/guide/label "consumers of state" pattern, and the Procedure Board's rule that the UI issues commands but never owns step state. Those are the right shape for a general engine; the gaps above are about what the *session* can represent, not about the architecture.

## Limits of this evaluation

Based on reading code and one project's scripts. I did not run the KSB, Excavator, or generator scenes, so scenario C/D details (how many step types those scenes really need) should be confirmed against the actual SOPs.
