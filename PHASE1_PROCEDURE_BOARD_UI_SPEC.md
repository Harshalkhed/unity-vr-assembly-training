# Phase 1 Procedure Board UI/UX Specification

## Purpose

Define the first production-quality floating world-space UI for the VR assembly training experience.

Reference visual: [ProcedureBoard-Concept.png](Design/ProcedureBoard-Concept.png)

This is an implementation specification. The PNG is a visual direction reference, not a texture to place behind the runtime UI.

## Experience Goal

The learner needs a persistent but unobtrusive procedure board that answers five questions:

1. What procedure am I performing?
2. Which step is active?
3. Which steps are complete or blocked?
4. What exactly must I do now?
5. Where can I find safety, tool, and detailed process information?

The board must support adding procedure tiles without redesigning the scene or hard-coding a fixed number of steps.

## World-Space Board

### Default behavior

- World-space Canvas, not screen-space overlay.
- Floating board positioned near the learner's assembly station.
- Board follows the station or session anchor, not the learner's head every frame.
- Optional recenter/reposition command.
- Board can be opened, collapsed, pinned, and temporarily hidden.
- Board faces the learner with a controlled rotation; avoid aggressive billboard motion.
- Use a CanvasGroup or equivalent for smooth show/hide transitions.

### Recommended starting dimensions

Use these as initial authoring values and tune in Unity:

```text
Canvas: World Space
Reference resolution: 1600 x 900
Board width: 1.20–1.45 m
Board height: 0.70–0.90 m
Default distance from learner: 1.20–1.80 m
Minimum readable tile height: 0.075 m
Minimum body text size: 0.018–0.024 m
```

The board must remain readable in headset view without forcing the learner to lean forward.

## Board Layout

```text
┌──────────────────────────────────────────────────────────────┐
│ PROCEDURE BOARD                         STEP 02 / 05         │
│ Overall progress bar                                            │
├──────────────────────────────┬───────────────────────────────┤
│ Procedure tile list           │ Active step detail            │
│                              │                               │
│ ✓ 01  Verify orientation     │ INSTALL COVER PLATE           │
│ ◉ 02  Install cover plate    │ Instruction                   │
│ ○ 03  Secure fasteners       │ Safety note                   │
│ 🔒 04 Complete final check   │ Tools required                │
│ 🔒 05 System test            │ View more details              │
├──────────────────────────────┴───────────────────────────────┤
│ DETAILS                 HINT                         RESET      │
└──────────────────────────────────────────────────────────────┘
```

The list and detail panel should be separate reusable components. The detail panel can become a drawer or modal in later phases.

## Procedure Tile Contract

Each tile must be data-driven and support:

- Stable step ID.
- Display order.
- Step number.
- Short title.
- Optional subtitle/instruction preview.
- Completion state.
- Availability state.
- Current/active state.
- Locked state.
- Warning or critical-error state.
- Optional icon.
- Optional detail content.
- Optional safety note.
- Optional tool list.
- Optional media/reference asset.

Suggested states:

```text
Unavailable → Available → Active → Completed
                     ↘ Blocked / Error
```

Tile state must be driven by the assembly/session domain state, not independently calculated by the UI.

## Add Tile / Procedure Authoring

The first implementation should support adding tiles through authored data, not runtime text entry in VR.

Required authoring behavior:

- Add a new step to the procedure definition.
- Reorder steps.
- Edit title and short instruction.
- Add detailed description.
- Add safety note.
- Add required tools.
- Mark a step as ordered or free-form compatible.
- Link required part IDs and socket IDs.
- Mark a step as optional or mandatory.
- Configure hint text.
- Configure completion criteria.
- Validate missing IDs and broken references.

Runtime VR editing can be added later. For Phase 1, the authoring surface may be a ScriptableObject inspector or editor window.

## Active Step Detail

The active panel should include:

- Strong step title.
- One short action instruction.
- Optional visual/media preview.
- Safety note with amber warning icon and amber accent.
- Tools required with compact icons or labels.
- Current target/part identity.
- Expandable “More details” action.

Do not display long SOP paragraphs directly on the board. Use progressive disclosure.

## Improved 3D Part Labels

Replace the current white line + black text treatment with a compact spatial tag.

### Label structure

```text
        leader line / anchor
                 │
        ┌─────────────────────┐
        │ ●  Cover Plate      │
        │    CP-102-A   READY │
        └─────────────────────┘
```

### Visual rules

- Dark translucent graphite/navy background.
- Rounded corners with subtle border.
- White primary part name.
- Muted blue-gray secondary ID.
- Small status dot and text badge.
- Cyan leader line, not white.
- Soft depth shadow or restrained emissive edge.
- Label always faces the learner within a limited rotation range.
- Leader line must avoid crossing the part name.
- Label should clamp to a readable distance and scale within safe limits.

### Label status states

| State | Accent | Meaning |
|---|---|---|
| Available | Cyan | Learner can interact with the part |
| Current | Amber/cyan | Part is required for the active step |
| Ready | Green | Part is correctly positioned or available |
| Completed | Green | Part has been successfully placed |
| Blocked | Muted blue-gray | Part is not yet available |
| Error | Red/amber | Incorrect or unsafe action detected |

Status must use both color and text/icon so it remains understandable for color-impaired users.

## Visual Language

```text
Panel:        #101820 / #172633 with 88–94% opacity
Primary text: #F4F7FA
Secondary:    #9AA8B5
Focus cyan:   #4FD1E5
Warning amber: #F5B84B
Success:      #58D68D
Error:        #F27C7C
```

Use restrained glow, soft bevels, and depth separation. Avoid a neon sci-fi HUD, flat white cards, excessive transparency, and dense decoration.

## Interaction Rules

- Tile selection is possible with ray and direct interaction where configured.
- The active tile is visually distinct before selection.
- Selecting a tile opens or focuses its details.
- `HINT` reveals guidance without changing completion state.
- `DETAILS` opens the expanded step information.
- `RESET` requires confirmation before restarting an attempt.
- The board must never block the learner's view of the active assembly area.
- The board must never imply completion before the authoritative session event is received.

## Accessibility and Comfort

- Do not rely on color alone.
- Support scalable text and board distance.
- Keep animations short and low motion.
- Avoid constant head-locked UI.
- Provide captions/transcripts for audio guidance.
- Keep warning and error messages concise.
- Preserve a high-contrast mode using the same semantic colors but stronger luminance separation.

## Claude Code Implementation Handoff

Implement the UI using native Unity UI components and data-driven prefabs. Do not use the PNG as a background texture for the final board.

Recommended component boundaries:

```text
ProcedureBoardController
├── ProcedureBoardView
├── ProcedureTileList
├── ProcedureTileView
├── ProcedureStepDetailView
├── ProcedureBoardActionBar
├── PartLabelView
└── ProcedureBoardStyleSettings
```

Suggested data boundaries:

- `ProcedureDefinition` or extension of the existing assembly definition.
- `ProcedureStepData` for title, instruction, detail, safety, tools, hints, and criteria.
- `ProcedureStepViewModel` for runtime state.
- `PartLabelViewModel` for stable ID, display name, state, and status text.

The UI must subscribe to session/state events and must not directly change authoritative assembly state. Use commands such as `RequestHint`, `OpenDetails`, `RequestReset`, and `SelectProcedureStep`.

## Cursor Test Handoff

Cursor should validate:

- Board instantiates in world space.
- Tiles are generated from authored procedure data.
- Adding a step creates a tile without code changes.
- Reordering steps updates display order.
- Tile states match session state.
- Detail panel displays optional fields correctly.
- Missing optional details do not create broken layout.
- Labels remain readable at expected distances.
- Labels update state and status text from runtime events.
- Board hide/show and reset actions do not duplicate event subscriptions.
- High-contrast and color-independent status cues remain present.


## Implementation Notes (Phase 1 first cut)

Code: `Assets/VRAssemblySDK/Runtime/UI/ProcedureBoard/` (namespace `VRAssemblySDK.UI.ProcedureBoard`),
label integration in `Runtime/Visuals/Labels/PartLabelSystem.cs`, tests in `Tests/Editor/ProcedureBoardTests.cs`.

- **Setup:** menu `VR Assembly SDK > UI > Add Procedure Board`, or add `ProcedureBoardController` to any GameObject.
  The native uGUI hierarchy is built from code at startup (`ProcedureBoardBuilder`); nothing is serialised, because the
  rounded-corner sprite is generated. The scene needs an `EventSystem` + XRI `XRUIInputModule` for ray/poke input.
- **Authoring:** `AssemblyStepData` gained optional `stepID`, `title`, `detail`, `safetyNote`, `requiredTools`, `icon`, `media`.
  Existing assets load unchanged. `AssemblyDefinition.steps` list order is the tile order (Inspector drag-reorder; `OnValidate`
  keeps `stepIndex` in sync). The validator reports duplicate `stepID`s (error) and empty/blank steps (warning).
- **Authority:** tile state is a pure function of `AssemblySessionManager.CurrentStepIndex` / `IsComplete`
  (`ProcedureBoardViewModelFactory.ResolveState`). The only command reaching the domain is `ConfirmReset` → `ResetSession()`.
  Select / Details / Hint are view focus only.
- **Events consumed:** `AssemblySessionManager.OnStepAdvanced / OnSessionCompleted / OnSessionReset`,
  `AssemblyErrorHandler.OnErrorOccurred` (optional), `AssemblablePart.OnAnyStateChanged` (labels).
- **Events raised (for hosts/LMS):** `StepSelected`, `HintRequested`, `ResetConfirmed`.
- **Known Phase 1 gaps:** pin/anchor-follow beyond one-shot placement, per-step ordered/free flag, socket-ID links and
  completion-criteria authoring, media playback, audio captions, live text-scale changes (applied at build time), and durable
  recording of hint use.
