using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using VRAssemblySDK.Core;
using VRAssemblySDK.Visuals.Feedback;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Creates tray/table staging slots: select YOUR tray or table object in the scene, run
    /// <c>VR Assembly SDK &gt; Tray &gt; Create Staging Slots On Selected Tray</c>, and each part that is
    /// removed in the procedure gets a slot on the tray's top surface where it is put down (and picked
    /// up again later). A slot is an <see cref="AssemblySocket"/> with Role = Staging, so it reuses the
    /// normal snap, ghost and release behaviour.
    ///
    /// Slots are laid out in a grid as a starting point — move/rotate each "TraySlot_*" object to the
    /// exact resting pose you want. Re-running never moves a slot you have already placed.
    /// </summary>
    public static class TrayMenu
    {
        private const float Margin = 0.05f;

        [MenuItem("VR Assembly SDK/Tray/Create Staging Slots On Selected Tray")]
        public static void CreateSlots()
        {
            var tray = Selection.activeGameObject;
            if (tray == null || !tray.scene.IsValid())
            {
                EditorUtility.DisplayDialog("Create Staging Slots",
                    "Select your tray or table object in the scene first (the surface parts will be put down on).", "OK");
                return;
            }

            var session = Object.FindAnyObjectByType<AssemblySessionManager>();
            var def = session != null ? session.Definition : null;
            if (def == null)
            {
                EditorUtility.DisplayDialog("Create Staging Slots",
                    "No AssemblySessionManager with an AssemblyDefinition was found in the open scene.", "OK");
                return;
            }

            var partIDs = PartsToStage(def);
            if (partIDs.Count == 0)
            {
                EditorUtility.DisplayDialog("Create Staging Slots", "The assembly definition has no parts.", "OK");
                return;
            }

            int choice = EditorUtility.DisplayDialogComplex("Create Staging Slots",
                $"Create tray slots for {partIDs.Count} part(s) on '{tray.name}'?\n\n" +
                "'Create + Require' also ticks Stage On Tray on the Remove steps, so a removal only completes " +
                "once the part is on the tray.",
                "Create + Require", "Cancel", "Create Only");
            if (choice == 1) return;

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("Create Tray Staging Slots");
            int undoGroup = Undo.GetCurrentGroup();

            var parts = new Dictionary<string, AssemblablePart>();
            foreach (var p in Object.FindObjectsByType<AssemblablePart>(FindObjectsSortMode.None))
                if (!string.IsNullOrEmpty(p.PartID)) parts[p.PartID] = p;

            Bounds local = TrayLocalBounds(tray.transform);
            var group = EnsureAnchor(tray.transform);

            string dataFolder = SlotDataFolder(def);
            float x = local.min.x + Margin, z = local.min.z + Margin, rowDepth = 0f;
            int created = 0, missing = 0;
            bool overflow = false;

            foreach (var id in partIDs)
            {
                if (!parts.TryGetValue(id, out var part)) { missing++; continue; }

                var slotName = "TraySlot_" + id;
                var existing = group.Find(slotName);
                if (existing != null)
                {
                    EnsureRegistered(def, EnsureData(dataFolder, id, part.PartName), true);
                    continue;   // keep the pose the author already set
                }

                Bounds pb = WorldBounds(part.transform);
                float w = Mathf.Max(pb.size.x, 0.05f), d = Mathf.Max(pb.size.z, 0.05f);

                if (x + w > local.max.x - Margin && x > local.min.x + Margin + 1e-4f)
                {   // wrap to the next row
                    x = local.min.x + Margin; z += rowDepth + Margin; rowDepth = 0f;
                }
                if (z + d > local.max.z - Margin) overflow = true;

                var topLocal = new Vector3(x + w * 0.5f, local.max.y, z + d * 0.5f);
                Vector3 topWorld = tray.transform.TransformPoint(topLocal);
                // Lift so the part's LOWEST point rests on the surface (pivot is rarely at the bottom).
                float lift = part.transform.position.y - pb.min.y;
                var pos = new Vector3(topWorld.x, topWorld.y + lift, topWorld.z);

                var data = EnsureData(dataFolder, id, part.PartName);
                EnsureRegistered(def, data, false);
                BuildSlot(group, slotName, part, pb, pos, part.transform.rotation, data);

                x += w + Margin; rowDepth = Mathf.Max(rowDepth, d); created++;
            }

            if (choice == 0) RequireStagingOnRemoveSteps(def);

            // The arrow that points a removed part at its slot.
            if (Object.FindAnyObjectByType<StagingGuide>() == null)
                Undo.AddComponent<StagingGuide>(session.gameObject);

            EditorUtility.SetDirty(def);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(tray.scene);
            Undo.CollapseUndoOperations(undoGroup);
            Selection.activeGameObject = group.gameObject;

            string summary = $"Tray slots: {created} created" + (missing > 0 ? $", {missing} part(s) not found in the scene" : "") + ".";
            if (overflow) summary += " The tray surface is smaller than the grid — some slots overhang; move them by hand or use a larger tray.";
            UnityEngine.Debug.Log("[VRAssemblySDK] " + summary + " Move each 'TraySlot_*' to the exact resting pose you want.", group);
        }

        // ── Which parts get a slot ────────────────────────────────────────

        // Parts removed in the procedure; if there are no Remove steps, every part (a tray is still handy).
        private static List<string> PartsToStage(AssemblyDefinition def)
        {
            var ids = new List<string>();
            var seen = new HashSet<string>();

            if (def.steps != null)
                foreach (var s in def.steps)
                    if (s != null && s.action == StepAction.Remove && s.requiredPartIDs != null)
                        foreach (var id in s.requiredPartIDs)
                            if (!string.IsNullOrEmpty(id) && seen.Add(id)) ids.Add(id);

            if (ids.Count == 0 && def.parts != null)
                foreach (var p in def.parts)
                    if (p != null && !string.IsNullOrEmpty(p.partID) && seen.Add(p.partID)) ids.Add(p.partID);

            return ids;
        }

        private static void RequireStagingOnRemoveSteps(AssemblyDefinition def)
        {
            if (def.steps == null) return;
            foreach (var s in def.steps)
                if (s != null && s.action == StepAction.Remove) s.stageOnTray = true;
        }

        // ── Data assets ───────────────────────────────────────────────────

        private static string SlotDataFolder(AssemblyDefinition def)
        {
            string defPath = AssetDatabase.GetAssetPath(def);
            string baseDir = string.IsNullOrEmpty(defPath) ? "Assets/VRAssemblySDK/Data" : Path.GetDirectoryName(defPath).Replace('\\', '/');
            string folder = baseDir + "/TraySockets";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(baseDir, "TraySockets");
            return folder;
        }

        private static AssemblySocketData EnsureData(string folder, string partID, string partName)
        {
            string path = $"{folder}/SocketData_Tray_{Sanitize(partID)}.asset";
            var data = AssetDatabase.LoadAssetAtPath<AssemblySocketData>(path);
            if (data != null) return data;

            data = ScriptableObject.CreateInstance<AssemblySocketData>();
            data.socketID      = "tray." + partID;
            data.displayName   = $"Tray slot — {partName}";
            data.acceptsPartID = partID;
            data.role          = SocketRole.Staging;
            data.gatedByPrerequisites = false;
            AssetDatabase.CreateAsset(data, path);
            return data;
        }

        private static void EnsureRegistered(AssemblyDefinition def, AssemblySocketData data, bool quiet)
        {
            if (def.sockets == null) def.sockets = new List<AssemblySocketData>();
            if (!def.sockets.Contains(data)) { def.sockets.Add(data); EditorUtility.SetDirty(def); }
        }

        private static string Sanitize(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }

        // ── Slot construction ─────────────────────────────────────────────

        private static void BuildSlot(Transform group, string name, AssemblablePart part, Bounds partBounds,
                                      Vector3 pos, Quaternion rot, AssemblySocketData data)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create Tray Slot");
            go.transform.SetParent(group, false);

            // AssemblySocket forces its WORLD scale to 1 at startup (children are authored in metres).
            // Do the same now, or a scaled tray would shift the slot's children when the scene starts.
            Vector3 ps = group.lossyScale;
            go.transform.localScale = new Vector3(
                Mathf.Approximately(ps.x, 0f) ? 1f : 1f / ps.x,
                Mathf.Approximately(ps.y, 0f) ? 1f : 1f / ps.y,
                Mathf.Approximately(ps.z, 0f) ? 1f : 1f / ps.z);
            go.transform.SetPositionAndRotation(pos, rot);

            var snap = new GameObject("SnapTransform").transform;
            snap.SetParent(go.transform, false);

            // XRI aligns the part's attach point (its bounds centre) with this; the final pose comes from
            // SnapTransform (the part pivot). Offsetting by the pivot->centre vector keeps both in agreement.
            var attach = new GameObject("XRIAttach").transform;
            attach.SetParent(go.transform, false);
            Vector3 centreOffsetLocal = part.transform.InverseTransformPoint(partBounds.center);
            var trs = Matrix4x4.TRS(pos, rot, part.transform.lossyScale);
            attach.position = trs.MultiplyPoint3x4(centreOffsetLocal);
            attach.rotation = rot;

            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = go.transform.InverseTransformPoint(attach.position);
            box.size   = Vector3.Max(partBounds.size * 1.15f, Vector3.one * 0.06f);

            var socketInteractor = go.AddComponent<XRSocketInteractor>();
            socketInteractor.attachTransform = attach;
            socketInteractor.socketActive = true;
            socketInteractor.recycleDelayTime = 1f;
            socketInteractor.showInteractableHoverMeshes = false;   // the SDK ghost is the preview

            var scale = new SerializedObject(socketInteractor);
            var scaleMode = scale.FindProperty("m_SocketScaleMode");
            if (scaleMode != null) { scaleMode.enumValueIndex = 0; scale.ApplyModifiedPropertiesWithoutUndo(); }   // never rescale the part

            var socket = go.AddComponent<AssemblySocket>();
            var so = new SerializedObject(socket);
            so.FindProperty("_socketData").objectReferenceValue = data;
            so.FindProperty("_snapTransform").objectReferenceValue = snap;
            so.ApplyModifiedPropertiesWithoutUndo();

            // Tray slots follow the project default (Meta hands whenever the Meta SDK is installed), so a part
            // wired for hands can be parked. The XRSocketInteractor above stays for non-Meta builds.
            if (InteractionSetup.DefaultBackend == InteractionBackendKind.MetaHands)
                InteractionSetup.MetaHands.WireSocket(go);
        }

        // ── Geometry helpers ──────────────────────────────────────────────

        // ── Scale-neutral anchor ──────────────────────────────────────────

        private const string AnchorName = "Tray Slots";

        /// <summary>
        /// Slots must sit under world scale (1,1,1) or every part snapped into them changes size. A tray/table
        /// is usually a stretched cube or an FBX with an import scale, so slots are NOT parented to it: they go
        /// under an unscaled anchor that follows the tray's position and rotation (<see cref="PoseFollower"/>).
        /// Slots created by an earlier version directly under the tray are migrated here.
        /// </summary>
        private static Transform EnsureAnchor(Transform tray)
        {
            foreach (var f in Object.FindObjectsByType<PoseFollower>(FindObjectsSortMode.None))
                if (f.Target == tray && f.name == AnchorName) return f.transform;

            var anchorGO = new GameObject(AnchorName);
            Undo.RegisterCreatedObjectUndo(anchorGO, "Create Tray Slots anchor");
            anchorGO.transform.SetPositionAndRotation(tray.position, tray.rotation);   // scene root, scale (1,1,1)

            var follower = Undo.AddComponent<PoseFollower>(anchorGO);
            follower.Target = tray;
            EditorUtility.SetDirty(follower);

            var legacy = tray.Find(AnchorName);   // earlier layout: slots were children of the tray itself
            if (legacy != null)
            {
                var slots = new List<Transform>();
                foreach (Transform child in legacy) slots.Add(child);
                foreach (var slot in slots) MoveSlotToUnscaledAnchor(slot, anchorGO.transform);
                Undo.DestroyObjectImmediate(legacy.gameObject);
                UnityEngine.Debug.Log($"[VRAssemblySDK] Moved {slots.Count} tray slot(s) out from under '{tray.name}' into an unscaled anchor " +
                                      "so parts snapped into them keep their size.", anchorGO);
            }
            return anchorGO.transform;
        }

        // Re-parents a slot without changing where its snap pose, attach point and trigger are in the WORLD,
        // and resets its scale to exactly 1 (children are authored in metres).
        private static void MoveSlotToUnscaledAnchor(Transform slot, Transform anchor)
        {
            Undo.RecordObject(slot, "Move tray slot");

            var attach = slot.Find("XRIAttach");
            var box = slot.GetComponent<BoxCollider>();
            Vector3 slotPos = slot.position; Quaternion slotRot = slot.rotation;
            Vector3 attachPos = attach != null ? attach.position : slotPos;
            Quaternion attachRot = attach != null ? attach.rotation : slotRot;
            Vector3 boxCentreWorld = box != null ? slot.TransformPoint(box.center) : slotPos;
            Vector3 boxSizeWorld = box != null ? Vector3.Scale(box.size, slot.lossyScale) : Vector3.one * 0.1f;

            slot.SetParent(anchor, worldPositionStays: true);
            slot.localScale = Vector3.one;
            slot.SetPositionAndRotation(slotPos, slotRot);

            var snap = slot.Find("SnapTransform");
            if (snap != null) { snap.localPosition = Vector3.zero; snap.localRotation = Quaternion.identity; snap.localScale = Vector3.one; }
            if (attach != null) { attach.localScale = Vector3.one; attach.SetPositionAndRotation(attachPos, attachRot); }
            if (box != null)
            {
                box.center = slot.InverseTransformPoint(boxCentreWorld);
                box.size = new Vector3(Mathf.Abs(boxSizeWorld.x), Mathf.Abs(boxSizeWorld.y), Mathf.Abs(boxSizeWorld.z));
            }
            EditorUtility.SetDirty(slot);
        }

        private static Transform FindOrCreateChild(Transform parent, string name)
        {
            var t = parent.Find(name);
            if (t != null) return t;
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private static Bounds WorldBounds(Transform t)
        {
            var renderers = t.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return new Bounds(t.position, Vector3.one * 0.1f);
            var b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
            return b;
        }

        // Extents of the tray's renderers in the tray's own axes, so a rotated tray still gets a sensible grid.
        private static Bounds TrayLocalBounds(Transform tray)
        {
            var renderers = tray.GetComponentsInChildren<Renderer>();
            var lb = new Bounds(Vector3.zero, new Vector3(0.8f, 0.02f, 0.5f));   // fallback surface if there is no mesh
            bool first = true;
            foreach (var r in renderers)
            {
                if (r.transform.IsChildOf(tray) && r.transform.name.StartsWith("TraySlot_")) continue;
                Bounds wb = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    var corner = wb.center + Vector3.Scale(wb.extents, new Vector3(
                        (i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 lp = tray.InverseTransformPoint(corner);
                    if (first) { lb = new Bounds(lp, Vector3.zero); first = false; }
                    else lb.Encapsulate(lp);
                }
            }
            return lb;
        }
    }
}
