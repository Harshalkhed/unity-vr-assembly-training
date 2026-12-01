using UnityEngine;
using UnityEditor;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Stage 2 of the setup pipeline.
    ///
    /// Generates two collider layers per part:
    ///
    ///   PHYSICAL COLLIDER — on the part root, non-trigger.
    ///     Used by the physics engine for collision response during grabbing.
    ///
    ///   TRIGGER COLLIDER — on the Socket child (a duplicate of the part mesh
    ///     with no materials, parented under the PARENT root, same world transform).
    ///     This is the snap socket. It is sized to the part's own bounds.
    ///
    /// All additions are wrapped in Undo calls so the setup is fully undoable.
    /// </summary>
    public static class ColliderGenerator
    {

        public static void Generate(SetupContext context)
        {
            foreach (var part in context.Parts)
                GenerateForPart(part, context.Settings);

            context.AddLog($"ColliderGenerator: generated colliders for {context.Parts.Count} part(s).");
        }

        private static void GenerateForPart(ParsedPartInfo part, SetupSettings settings)
        {
            RemoveExistingPhysicalColliders(part.Root.gameObject);

            // Physical collider on the part root
            Collider physical = settings.ColliderMode switch
            {
                ColliderGenerationMode.ForceBox        => AddBox(part.Root.gameObject, part.LocalBounds),
                ColliderGenerationMode.ForceCapsule    => AddCapsule(part.Root.gameObject, part.LocalBounds),
                ColliderGenerationMode.ForceSphere     => AddSphere(part.Root.gameObject, part.LocalBounds),
                ColliderGenerationMode.ForceConvexMesh => AddConvexMesh(part),
                _                                       => AutoSelect(part)
            };

            if (physical != null)
            {
                physical.isTrigger = false;

                // Assign to the SDK's part layer
                if (VRAssemblySDKSettings.Instance != null)
                    part.Root.gameObject.layer = VRAssemblySDKSettings.Instance.partLayer;
            }

            // Socket trigger: a duplicate of this part at the SAME world position,
            // under the assembly ROOT (parent of all steps), with no materials.
            if (settings.GenerateTriggerColliders)
                EnsureSelfSocket(part, settings);
        }

        // ── Collider auto-selection ───────────────────────────────────────────

        private static Collider AutoSelect(ParsedPartInfo part)
        {
            Vector3 size   = part.LocalBounds.size;
            float   maxDim = Mathf.Max(size.x, size.y, size.z);
            float   minDim = Mathf.Min(size.x, size.y, size.z);

            if (minDim < 0.0001f)
                return AddBox(part.Root.gameObject, part.LocalBounds);

            float ratio = maxDim / minDim;

            if (ratio < 1.3f)
                return AddSphere(part.Root.gameObject, part.LocalBounds);

            if (ratio >= 3f)
            {
                float midDim   = size.x + size.y + size.z - maxDim - minDim;
                float midRatio = midDim / minDim;
                if (midRatio < 2f)
                    return AddCapsule(part.Root.gameObject, part.LocalBounds);
            }

            return AddBox(part.Root.gameObject, part.LocalBounds);
        }

        // ── Individual collider adders ────────────────────────────────────────

        private static BoxCollider AddBox(GameObject go, Bounds local)
        {
            var col    = Undo.AddComponent<BoxCollider>(go);
            col.center = local.center;
            col.size   = local.size;
            return col;
        }

        private static CapsuleCollider AddCapsule(GameObject go, Bounds local)
        {
            Vector3 size   = local.size;
            float   maxDim = Mathf.Max(size.x, size.y, size.z);

            var col    = Undo.AddComponent<CapsuleCollider>(go);
            col.center = local.center;

            if (Mathf.Approximately(maxDim, size.y))
            {
                col.direction = 1;
                col.height    = size.y;
                col.radius    = Mathf.Max(size.x, size.z) * 0.5f;
            }
            else if (Mathf.Approximately(maxDim, size.x))
            {
                col.direction = 0;
                col.height    = size.x;
                col.radius    = Mathf.Max(size.y, size.z) * 0.5f;
            }
            else
            {
                col.direction = 2;
                col.height    = size.z;
                col.radius    = Mathf.Max(size.x, size.y) * 0.5f;
            }

            return col;
        }

        private static SphereCollider AddSphere(GameObject go, Bounds local)
        {
            var col    = Undo.AddComponent<SphereCollider>(go);
            col.center = local.center;
            col.radius = Mathf.Max(local.extents.x, local.extents.y, local.extents.z);
            return col;
        }

        private static Collider AddConvexMesh(ParsedPartInfo part)
        {
            if (part.Meshes.Count == 0)
                return AddBox(part.Root.gameObject, part.LocalBounds);

            var col        = Undo.AddComponent<MeshCollider>(part.Root.gameObject);
            col.sharedMesh = part.Meshes[0].sharedMesh;
            col.convex     = true;
            return col;
        }

        // ── Self-socket: invisible trigger at the part's resting position ────
        //
        // Approach from VRAssemblyFactory (ConvertMeshToPart / AttachablePartCreator):
        //   • The socket trigger is a BoxCollider tightly fitted to the part's
        //     actual mesh bounds — not a fixed 0.5×0.5×0.5 cube.
        //   • After all colliders are added, UnityEngine.Physics.SyncTransforms() is called
        //     once so ComputePenetration returns accurate results in editor mode.
        //   • The socket GO is sized from the part's LOCAL bounds so it scales
        //     correctly with the part.

        private static void EnsureSelfSocket(ParsedPartInfo part, SetupSettings settings)
        {
            Transform assemblyRoot = part.Root.parent;
            if (assemblyRoot == null) assemblyRoot = part.Root;

            string    socketName    = part.Root.name + "_socket";
            Transform existingChild = assemblyRoot.Find(socketName);
            GameObject socketGO;

            if (existingChild != null)
            {
                socketGO = existingChild.gameObject;
                foreach (var old in socketGO.GetComponents<Collider>())
                    Undo.DestroyObjectImmediate(old);
                foreach (var old in socketGO.GetComponents<MeshFilter>())
                    Undo.DestroyObjectImmediate(old);
                foreach (var old in socketGO.GetComponents<MeshRenderer>())
                    Undo.DestroyObjectImmediate(old);
            }
            else
            {
                socketGO = new GameObject(socketName);
                Undo.RegisterCreatedObjectUndo(socketGO, $"Create Socket [{part.PartID}]");
                // Parent under the assembly root with worldPositionStays=false so it
                // starts at the root's local origin; we'll set world position below.
                socketGO.transform.SetParent(assemblyRoot, worldPositionStays: false);
            }

            // Match the part root's world position and rotation exactly.
            //
            // SCALE: the socket must have WORLD scale (1,1,1) for its trigger
            // center/size to be true metres. localScale = Vector3.one is NOT
            // enough — the socket is parented under the assembly root, which
            // carries the FBX import scale, and localScale composes with it
            // (lossyScale = parentScale). That made every trigger parentScale×
            // too big. Cancel the parent's lossy scale explicitly.
            socketGO.transform.SetPositionAndRotation(part.Root.position, part.Root.rotation);

            Vector3 ps = socketGO.transform.parent != null
                ? socketGO.transform.parent.lossyScale
                : Vector3.one;
            socketGO.transform.localScale = new Vector3(
                Mathf.Approximately(ps.x, 0f) ? 1f : 1f / ps.x,
                Mathf.Approximately(ps.y, 0f) ? 1f : 1f / ps.y,
                Mathf.Approximately(ps.z, 0f) ? 1f : 1f / ps.z);

            // Sync physics transforms so ComputePenetration is accurate in editor mode.
            UnityEngine.Physics.SyncTransforms();

            // Trigger volume: reuse the part's TIGHT LocalBounds (computed per-mesh
            // by HierarchyParser in the root's frame — no world-AABB inflation).
            //
            // The socket GO shares part.Root's position AND rotation, and its
            // WORLD scale is forced to (1,1,1) above (parent scale cancelled).
            // Converting root-local → socket-local is therefore a pure
            // component-wise multiply by the root's lossyScale
            // (identical rotation ⇒ axes align; Abs guards negative scale).
            //
            // This makes the socket trigger EXACTLY the physical collider's
            // world footprint plus padding — no size mismatch with the model.
            Vector3 ls = part.Root.lossyScale;
            ls = new Vector3(Mathf.Abs(ls.x), Mathf.Abs(ls.y), Mathf.Abs(ls.z));

            Vector3 localCenter = Vector3.Scale(part.LocalBounds.center, ls);
            Vector3 localSize   = Vector3.Scale(part.LocalBounds.size,   ls);

            // Small pad (2 cm) so the part can enter the trigger just before perfect
            // alignment, giving the magnetic pull room to guide it into place.
            const float triggerPadding = 0.02f;

            var trigger       = Undo.AddComponent<BoxCollider>(socketGO);
            trigger.isTrigger = true;
            trigger.center    = localCenter;                                   // socket-local frame
            trigger.size      = localSize + Vector3.one * triggerPadding;      // socket-local frame

            if (VRAssemblySDKSettings.Instance != null)
                socketGO.layer = VRAssemblySDKSettings.Instance.socketLayer;

            part.SocketGameObject = socketGO;
        }

        // ── Cleanup helpers ───────────────────────────────────────────────────

        private static void RemoveExistingPhysicalColliders(GameObject go)
        {
            foreach (var col in go.GetComponents<Collider>())
            {
                if (!col.isTrigger)
                    Undo.DestroyObjectImmediate(col);
            }
        }
    }
}
