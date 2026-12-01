using System.Collections.Generic;
using System.Linq;
using Oculus.Interaction.Editor.QuickActions;
using Oculus.Interaction.Input;
using Oculus.Interaction.Locomotion;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VRAssemblySDK.Editor.MetaISDK
{
    /// <summary>
    /// <c>VR Assembly SDK &gt; Setup &gt; Meta Hand Teleport on XRI Floors</c> — gives the Meta rig's hand teleport
    /// somewhere to land by mirroring every XRI <c>TeleportationArea</c> in the open scene (Meta ignores XRI targets).
    ///
    /// Each target is Meta's teleport Quick Action as a Hotspot with NO snapping: a ColliderSurface on the floor's
    /// own collider, landing at the exact aimed point — what a TeleportationArea does. (Meta's "Plane" type is an
    /// infinite plane — through walls, past the floor's edge — and "PhysicsLayer" targets every collider on a layer
    /// scene-wide, so neither mirrors one floor.) XRI areas are kept for builds without Meta. Idempotent.
    /// </summary>
    public static class MetaHandTeleport
    {
        [MenuItem("VR Assembly SDK/Setup/Meta Hand Teleport on XRI Floors")]
        private static void Menu()
        {
            var scene = SceneManager.GetActiveScene();
            var report = MirrorXriTeleportAreas();
            UnityEngine.Debug.Log("[VRAssemblySDK] Meta Hand Teleport on '" + scene.name + "':\n" +
                                  string.Join("\n", report.Select(l => "• " + l)));
        }

        /// <summary>Does the work; returns one human-readable line per thing it did or skipped.</summary>
        public static List<string> MirrorXriTeleportAreas()
        {
            var report = new List<string>();

            // Without the rig, the teleport wizard creates a stray "Locomotor" of its own instead of using the rig's.
            if (Object.FindAnyObjectByType<OVRCameraRigRef>(FindObjectsInactive.Include) == null)
            {
                report.Add("No Meta interaction rig in the scene — run 'VR Assembly SDK > Setup > Meta Hands Rig' first. Nothing changed.");
                return report;
            }

            // Matched by type name, so this assembly needs no XRI reference.
            var areas = Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                              .Where(mb => mb != null && mb.GetType().Name == "TeleportationArea")
                              .ToList();
            if (areas.Count == 0)
            {
                report.Add("No XRI TeleportationArea in the open scene — nothing to mirror. (Hotspots are the next option.)");
                return report;
            }

            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Meta Hand Teleport");

            int added = 0, existing = 0;
            foreach (var area in areas)
            {
                // XRI's area covers every collider under it; Meta's wizard takes only the FIRST collider under its
                // target — so one Meta target per object that carries a (solid) collider.
                var colliderObjects = area.GetComponentsInChildren<Collider>(includeInactive: true)
                                          .Where(c => !c.isTrigger)
                                          .Select(c => c.gameObject)
                                          .Distinct()
                                          .ToList();
                if (colliderObjects.Count == 0)
                {
                    report.Add($"'{PathOf(area.transform)}': no solid collider under it — skipped.");
                    continue;
                }

                foreach (var go in colliderObjects)
                {
                    if (HasMetaTarget(go)) { existing++; continue; }
                    QuickActionsAPI.AddTeleportInteraction(go, TeleportSurfaceType.Hotspot, TeleportHotspotSnap.None);
                    added++;
                    report.Add($"'{PathOf(go.transform)}': Meta hand-teleport target added.");
                }
            }

            report.Insert(0, $"{areas.Count} XRI TeleportationArea(s): {added} Meta target(s) added, {existing} already present.");
            report.Add("Teleport uses the rig's built-in hand teleport gesture (an L-shape with thumb and index brings up " +
                       "the arc — see Meta's hand locomotion docs); hand snap-turn is already in the rig.");

            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            return report;
        }

        // The Quick Action puts its TeleportInteractable on a direct child of the target.
        private static bool HasMetaTarget(GameObject go)
        {
            foreach (Transform child in go.transform)
                if (child.GetComponent<TeleportInteractable>() != null) return true;
            return false;
        }

        private static string PathOf(Transform t)
        {
            var parts = new List<string>();
            for (; t != null; t = t.parent) parts.Insert(0, t.name);
            return string.Join("/", parts);
        }
    }
}
