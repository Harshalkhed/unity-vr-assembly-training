# VR Assembly SDK — Phase 4 Architecture
## Visual & Debug Systems

---

## Overview

Phase 4 adds all visual feedback and developer-facing debug tooling on top of the
runtime interaction layer from Phase 3. No Phase 3 files are modified — Phase 4
components integrate via event subscriptions and the static
`AssemblablePart.OnAnyStateChanged` delegate added in this phase.

The phase is split into four responsibility groups:

| Group | Systems |
|-------|---------|
| Ghost Previews | `GhostPreviewSystem`, `GhostMaterialSettings`, `GhostScoreUpdater` |
| Highlight System | `HighlightSystem`, `HighlightSettings` |
| Feedback / Flow | `SnapGuideRenderer`, `SnapGuideSettings`, `AssemblyFlowVisualizer` |
| Debug & Editor | `AssemblyDebugVisualizer`, `SnapScoreHUD`, `AssemblyGraphDebugWindow`, `VisualValidationReportWindow`, `AssemblablePartPhase4Inspector`, `AssemblySocketGizmos` |

---

## File Index

### Runtime — Visuals/Ghost

| File | Responsibility |
|------|---------------|
| `GhostPreviewSystem.cs` | Scene-scoped manager; creates/destroys/pools ghost mesh instances; state-event driven |
| `GhostMaterialSettings.cs` | ScriptableObject — valid/invalid materials, opacity, pulse settings |
| `GhostScoreUpdater.cs` | Per-frame bridge; reads `RuntimeAlignmentSolver` score → pushes to `GhostPreviewSystem` |

### Runtime — Visuals/Highlight

| File | Responsibility |
|------|---------------|
| `HighlightSystem.cs` | Singleton; manages inverted-hull shell meshes per highlighted part; colour coding by state |
| `HighlightSettings.cs` | ScriptableObject — per-state colours, shell material, outline width, colour blend speed |

### Runtime — Visuals/Feedback

| File | Responsibility |
|------|---------------|
| `SnapGuideRenderer.cs` | Per-part; renders axis cross + approach arrow via LineRenderer while in HoveringSocket |
| `SnapGuideSettings.cs` | ScriptableObject — axis length, line width, near/far colours, guide material |
| `AssemblyFlowVisualizer.cs` | World-space Canvas panel; shows step number, instruction, progress bar, hint text |

### Runtime — Visuals (Shared)

| File | Responsibility |
|------|---------------|
| `PartInteractionBridge.cs` | Lightweight bridge component; exposes `PendingSocket` to Phase 4 systems without coupling |

### Runtime — Debug

| File | Responsibility |
|------|---------------|
| `AssemblyDebugVisualizer.cs` | OnDrawGizmos + GL overlay; coloured spheres/boxes for every part and socket state |
| `SnapScoreHUD.cs` | OnGUI debug panel (dev builds only); live position/rotation/combined scores per hovering part |

### Editor

| File | Responsibility |
|------|---------------|
| `AssemblyGraphDebugWindow.cs` | Editor window — live table of all parts: state, socket, lock status; ping; Markdown export |
| `VisualValidationReportWindow.cs` | Editor window — Phase 4 visual system checklist with Error/Warning/Info rows and auto-fixes |
| `AssemblablePartPhase4Inspector.cs` | Custom Inspector — live state badge, per-state highlight preview, component checklist |
| `AssemblySocketGizmos.cs` | `[DrawGizmo]` class — enhanced socket gizmos: disc, arrow, wire ring, ID label |

---

## Key Design Decisions

### Ghost System — Event-Driven Pooling

Ghost mesh instances exist **only while a part is in HoveringSocket or Snapping state**.
`GhostPreviewSystem` subscribes to `AssemblablePart.OnAnyStateChanged` and
activates/deactivates pooled ghost roots. No per-frame iteration over all parts.

Ghost geometry is built by recursively cloning the original mesh hierarchy under a
pooled root — sharing `sharedMesh` references (no mesh duplication), applying a
single ghost `Material` to all slots. When the ghost is returned to the pool, its
child hierarchy is destroyed so the pool root can be reused for any part.

**URP note:** Ghost materials must be URP Lit/Unlit with Surface Type = Transparent.
No custom render passes or CommandBuffers are used.

### Highlight System — Inverted Hull vs. Property Block

The SDK provides two highlight modes configurable via `HighlightSettings.useInvertedHullOutline`:

**Inverted Hull (default):**
- Secondary mesh with Render Face = Back and a slight vertex extrusion shader.
- Works in URP single-pass stereo on Quest without any custom `ScriptableRendererFeature`.
- The shell is a child of the original GameObject so it follows transforms for free.
- Shell meshes are pooled per part (created on first highlight, destroyed on clear).

**Property Block tint (fallback):**
- Sets `_BaseColor` via `MaterialPropertyBlock` on all `MeshRenderer` components.
- Zero additional draw calls.
- Recommended for projects that implement their own outline renderer feature.

### Snap Guide — LineRenderer over Custom Shader

Snap guides use Unity's built-in `LineRenderer` (URP compatible, no custom pass).
A 6-vertex axis-cross renderer + a 2-vertex approach-arrow renderer give sufficient
visual information with a combined draw call count of 2 per active guide.

The guide root is parented to the **parent of the hovered part** (not the socket),
so that it stays in place in world space while the part moves toward the socket.

### SnapScoreHUD — `#if DEVELOPMENT_BUILD || UNITY_EDITOR` Guard

The HUD uses `OnGUI` for zero external dependencies and is fully stripped in
production builds via the preprocessor guard. All `_hoveringPairs` state is
populated from the same `AssemblablePart.OnAnyStateChanged` event, keeping
per-frame cost at O(active hover pairs) regardless of scene part count.

### AssemblyGraphDebugWindow — Polling vs. Event

The editor window polls `FindObjectsByType` at a configurable 0.25s interval
(auto-refresh toggle). This avoids the complexity of cross-domain event wiring
between the Editor domain and Play mode. At 0.25s the latency is imperceptible
for debugging purposes, and the `FindObjectsByType` call is only executed when
the window is open and focused.

### AssemblySocketGizmos — `[DrawGizmo]` Attribute

Using the `[DrawGizmo]` attribute on a static Editor class (instead of
`OnDrawGizmos` directly on `AssemblySocket`) keeps all gizmo drawing logic out
of the runtime assembly. The socket's own `OnDrawGizmos` in Phase 3 is replaced
by this class which provides significantly richer scene-view information.

---

## `AssemblablePart.OnAnyStateChanged` Static Event

Phase 4 introduces a **static event** on `AssemblablePart`:

```csharp
public static event Action<AssemblablePart, AssemblyPartState, AssemblyPartState> OnAnyStateChanged;
```

This is fired by `HandleStateChanged` in `AssemblablePart` in addition to the
existing per-instance `_stateChangedChannel` event channel. It allows Phase 4
scene-singleton systems (Ghost, Highlight, SnapScoreHUD) to subscribe once at
`OnEnable` and receive notifications from all parts without needing references.

**Important:** Static events must be unsubscribed in `OnDisable` or they will
hold references through scene reloads.

---

## Component Setup per Part (Phase 4 additions)

```
GameObject (PartRoot)
  ├── AssemblablePart                  [Phase 1/2]
  ├── XRGrabInteractable               [Phase 2]
  ├── Rigidbody                        [Phase 2]
  ├── PartAnchorSystem                 [Phase 3A]
  ├── GrabProfileApplicator            [Phase 3A]
  ├── PhysicsStabilizer                [Phase 3A]
  ├── PartInteractionBridge            [Phase 4 — NEW, required]
  └── SnapGuideRenderer                [Phase 4 — NEW, optional per-part]
```

Scene-level singletons (one per scene):
```
GameObject ([VRAssemblySDK] Manager)
  ├── GhostPreviewSystem
  ├── GhostScoreUpdater
  ├── HighlightSystem
  └── AssemblyDebugVisualizer (dev builds)
```

---

## Phase 2 Editor Tool Updates Required

The `AssemblyDefinitionBuilder` should be updated to:
1. Add `PartInteractionBridge` to every part root during setup.
2. Add `SnapGuideRenderer` if snap guide visuals are enabled in setup options.
3. Create/find a `[VRAssemblySDK] Manager` GameObject and add `GhostPreviewSystem`,
   `GhostScoreUpdater`, and `HighlightSystem` if not already present.

---

## URP Material Setup Reference

| Asset | Required Shader / Settings |
|-------|---------------------------|
| Ghost Valid Material | URP/Lit, Surface = Transparent, Blend = Alpha, Alpha ≈ 0.35 |
| Ghost Invalid Material | URP/Lit, Surface = Transparent, Blend = Alpha, Alpha ≈ 0.45, Base Colour = red |
| Shell Material (Highlight) | URP/Lit, Render Face = Back, custom vertex extrusion via `_OutlineWidth` |
| Guide Material (SnapGuide) | URP/Unlit, Blend = Additive or Alpha, Vertex Colour = on |

---

## Performance Budget (Quest 2 Reference — Phase 4 additions)

| System | Per-frame cost | Notes |
|--------|---------------|-------|
| GhostPreviewSystem | ~0 (event-driven) | Only active during HoveringSocket |
| GhostScoreUpdater.Update | O(1) — 1 active pair | ScoreAlignment is O(1) |
| HighlightSystem | ~0 (event-driven) | Shell draw call ~1 extra DC per highlighted part |
| SnapGuideRenderer.LateUpdate | O(1) per active guide | 2 LineRenderer updates |
| AssemblyDebugVisualizer.OnDrawGizmos | O(P+S) — only Editor | Not in shipping |
| SnapScoreHUD (stripped in release) | O(H) — hover pairs only | Dev builds only |

All hot-path additions are O(1) relative to the hovering part, maintaining the
500-part budget established in Phase 3.
