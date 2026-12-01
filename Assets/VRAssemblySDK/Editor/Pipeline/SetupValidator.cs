using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using VRAssemblySDK.Core;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Stage 4 (final) of the setup pipeline.
    ///
    /// SELF-SOCKET WORKFLOW CHANGES
    ///   - "No socket pairs" warning replaced with "No self-sockets" check.
    ///     Each part should have a sibling GameObject named "{PartName}_socket"
    ///     with an AssemblySocket component.
    ///   - Trigger collider check now looks at the sibling socket GO, not at
    ///     children of the part.
    ///   - SocketPairs / confidence checks removed (no longer used).
    ///
    /// Rules implemented
    /// ─────────────────
    ///   ERROR   — Duplicate part IDs
    ///   ERROR   — Empty or null part IDs
    ///   ERROR   — Part missing physical collider
    ///   ERROR   — Part missing AssemblablePart component
    ///   ERROR   — Part missing Rigidbody
    ///   ERROR   — Self-socket sibling missing AssemblySocket component
    ///   ERROR   — AssemblyDefinition asset not created
    ///   ERROR   — Null part / socket entries inside AssemblyDefinition
    ///   WARNING — Self-socket sibling not found for a part
    ///   WARNING — Self-socket sibling missing trigger collider
    ///   WARNING — grab backend missing (if AddXRComponents was true): XRGrabInteractable
    ///             for XRI, ISDKPartBackend for Meta Hands
    ///   WARNING — Part scale extremely small or very large
    ///   WARNING — Rigidbody is non-kinematic on a locked-on-snap part
    /// </summary>
    public static class SetupValidator
    {
        private const float SmallDimThreshold = 0.001f;
        private const float LargeDimThreshold = 100f;

        public static void Validate(SetupContext context)
        {
            context.Issues.Clear();

            CheckPartIDs(context);
            CheckColliders(context);
            CheckComponents(context);
            CheckSelfSockets(context);
            CheckAssemblyDefinition(context);
            CheckScale(context);

            int errors   = context.Issues.FindAll(i => i.Level == ValidationIssue.Severity.Error  ).Count;
            int warnings = context.Issues.FindAll(i => i.Level == ValidationIssue.Severity.Warning).Count;
            int infos    = context.Issues.FindAll(i => i.Level == ValidationIssue.Severity.Info   ).Count;

            context.AddLog(
                $"SetupValidator: {errors} error(s), {warnings} warning(s), {infos} info(s).");
        }

        // ── Validation rules ──────────────────────────────────────────────────

        private static void CheckPartIDs(SetupContext context)
        {
            var seen = new HashSet<string>();

            foreach (var part in context.Parts)
            {
                if (string.IsNullOrWhiteSpace(part.PartID))
                {
                    AddError(context, $"Part '{part.Root?.name}' has an empty PartID.",
                             part.Root?.gameObject);
                    continue;
                }

                if (!seen.Add(part.PartID))
                {
                    AddError(context,
                             $"Duplicate PartID '{part.PartID}' — " +
                             "all part IDs must be unique within an assembly.",
                             part.Root?.gameObject);
                }
            }
        }

        private static void CheckColliders(SetupContext context)
        {
            foreach (var part in context.Parts)
            {
                // Physical collider must exist on the part root itself
                bool hasPhysical = false;
                foreach (var col in part.Root.GetComponents<Collider>())
                {
                    if (!col.isTrigger) { hasPhysical = true; break; }
                }

                if (!hasPhysical)
                    AddError(context,
                             $"Part '{part.PartID}' has no physical (non-trigger) collider. " +
                             "Rigidbody physics and VR grabbing will not function correctly.",
                             part.Root.gameObject);
            }
        }

        private static void CheckComponents(SetupContext context)
        {
            bool expectXR = context.Settings.AddXRComponents;

            foreach (var part in context.Parts)
            {
                GameObject go = part.Root.gameObject;

                if (go.GetComponent<AssemblablePart>() == null)
                    AddError(context,
                             $"Part '{part.PartID}' is missing AssemblablePart component.",
                             go);

                var rb = go.GetComponent<Rigidbody>();
                if (rb == null)
                    AddError(context,
                             $"Part '{part.PartID}' is missing a Rigidbody component.",
                             go);

                bool meta = context.Settings.InteractionBackend == InteractionBackendKind.MetaHands;
                if (expectXR && !meta && go.GetComponent<UnityEngine.XR.Interaction.Toolkit.Interactables.XRGrabInteractable>() == null)
                    AddWarning(context,
                               $"Part '{part.PartID}' is missing XRGrabInteractable. " +
                               "Parts will not be grabbable in VR.",
                               go);
                if (expectXR && meta && go.GetComponent<VRAssemblySDK.Interaction.Backend.IPartInteractor>() == null)
                    AddWarning(context,
                               $"Part '{part.PartID}' is missing ISDKPartBackend. " +
                               "Parts will not be grabbable by hand.",
                               go);

                if (rb != null && !rb.isKinematic && context.Settings.LockOnSnap)
                    AddWarning(context,
                               $"Part '{part.PartID}': LockOnSnap is enabled but Rigidbody " +
                               "is non-kinematic. It will be set kinematic automatically on snap.",
                               go);
            }
        }

        /// <summary>
        /// In the self-socket workflow each part must have a sibling GO named
        /// "{PartName}_socket" with a trigger collider and AssemblySocket component.
        /// </summary>
        private static void CheckSelfSockets(SetupContext context)
        {
            foreach (var part in context.Parts)
            {
                // ── Check via the cached reference first ──────────────────────
                GameObject socketGO = part.SocketGameObject;

                if (socketGO == null)
                {
                    // Try to locate it in the scene in case it was built on a previous run
                    Transform parent = part.Root.parent;
                    if (parent != null)
                    {
                        Transform found = parent.Find(part.Root.name + "_socket");
                        if (found != null) socketGO = found.gameObject;
                    }
                }

                if (socketGO == null)
                {
                    AddWarning(context,
                               $"Part '{part.PartID}': self-socket sibling '{part.Root.name}_socket' " +
                               "was not found. Run the Setup Wizard to generate it.",
                               part.Root.gameObject);
                    continue;
                }

                // ── Must have a trigger collider ──────────────────────────────
                bool hasTrigger = false;
                foreach (var col in socketGO.GetComponents<Collider>())
                {
                    if (col.isTrigger) { hasTrigger = true; break; }
                }

                if (!hasTrigger)
                    AddWarning(context,
                               $"Part '{part.PartID}': socket '{socketGO.name}' has no trigger collider. " +
                               "Socket proximity detection will not work at runtime.",
                               socketGO);

                // ── Must have AssemblySocket component ────────────────────────
                if (socketGO.GetComponent<AssemblySocket>() == null)
                    AddError(context,
                             $"Part '{part.PartID}': socket '{socketGO.name}' is missing " +
                             "the AssemblySocket component. Re-run Setup Wizard.",
                             socketGO);
            }
        }

        private static void CheckAssemblyDefinition(SetupContext context)
        {
            var def = context.CreatedDefinition;
            if (def == null)
            {
                AddError(context,
                         "AssemblyDefinition asset was not created. " +
                         "AssemblyDefinitionBuilder may have failed — check the pipeline log.");
                return;
            }

            for (int i = 0; i < def.parts.Count; i++)
            {
                if (def.parts[i] == null)
                    AddError(context, $"AssemblyDefinition.parts[{i}] is null.", def);
            }

            for (int i = 0; i < def.sockets.Count; i++)
            {
                if (def.sockets[i] == null)
                    AddError(context, $"AssemblyDefinition.sockets[{i}] is null.", def);
            }

            if (def.mode == AssemblyMode.Ordered && def.steps.Count == 0)
                AddWarning(context,
                           "Assembly mode is Ordered but no steps were generated. " +
                           "Add steps manually in the AssemblyDefinition inspector.",
                           def);
        }

        private static void CheckScale(SetupContext context)
        {
            foreach (var part in context.Parts)
            {
                Vector3 size   = part.WorldBounds.size;
                float   maxDim = Mathf.Max(size.x, size.y, size.z);

                if (maxDim < SmallDimThreshold)
                    AddWarning(context,
                               $"Part '{part.PartID}' is extremely small " +
                               $"(max dimension: {maxDim * 1000f:F2} mm). " +
                               "CAD models imported in millimetres need a 0.001 scale factor.",
                               part.Root.gameObject);

                if (maxDim > LargeDimThreshold)
                    AddWarning(context,
                               $"Part '{part.PartID}' is very large " +
                               $"(max dimension: {maxDim:F1} m). " +
                               "Verify model scale is correct for your VR scene.",
                               part.Root.gameObject);
            }
        }

        // ── Issue factory helpers ─────────────────────────────────────────────

        private static void AddError(SetupContext ctx, string msg, Object context = null) =>
            ctx.Issues.Add(new ValidationIssue
            {
                Level   = ValidationIssue.Severity.Error,
                Message = msg,
                Context = context
            });

        private static void AddWarning(SetupContext ctx, string msg, Object context = null) =>
            ctx.Issues.Add(new ValidationIssue
            {
                Level   = ValidationIssue.Severity.Warning,
                Message = msg,
                Context = context
            });

        private static void AddInfo(SetupContext ctx, string msg, Object context = null) =>
            ctx.Issues.Add(new ValidationIssue
            {
                Level   = ValidationIssue.Severity.Info,
                Message = msg,
                Context = context
            });
    }
}
