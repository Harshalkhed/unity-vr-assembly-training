using System.Collections.Generic;
using System.Linq;
using Oculus.Interaction.Input;
using Oculus.Interaction.Locomotion;
using Oculus.Interaction.OVR.Editor.QuickActions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VRAssemblySDK.Editor.MetaISDK
{
    /// <summary>
    /// <c>VR Assembly SDK &gt; Setup &gt; Meta Hands Rig (Hands Only)…</c> — puts Meta's interaction rig into the open
    /// scene for hand tracking with no controllers. Idempotent; never deletes anything; never saves the scene.
    ///
    /// Controller pieces of the rig are NOT pruned: the rig already toggles its controller interactors on input
    /// availability, and with the project set to Hands Only controllers never connect. Pruning by hand is what
    /// Meta's guidance warns breaks the rig's internal references (AssertionExceptions on Play).
    /// </summary>
    public static class MetaHandsRig
    {
        [MenuItem("VR Assembly SDK/Setup/Meta Hands Rig (Hands Only)...")]
        private static void Menu()
        {
            var scene = SceneManager.GetActiveScene();
            int choice = EditorUtility.DisplayDialogComplex("Meta Hands Rig (Hands Only)",
                $"Adds Meta's interaction rig to the open scene '{scene.name}' for hand tracking with no controllers:\n\n" +
                "• OVRCameraRig + interaction rig (Meta Quick Action), unless already present\n" +
                "• deactivates any other XR rig / Main Camera in the scene (not deleted)\n" +
                "• locomotor gravity off, so the view can't fall through a missing floor\n" +
                "• OVRManager tracking origin = Floor Level\n\n" +
                "Run this on a COPY of your scene. Nothing is saved — review it, then save yourself.\n\n" +
                "'Scene + Project' ALSO sets the PROJECT's hand tracking support to Hands Only and regenerates " +
                "the Android manifest. That affects every scene and every build, is saved immediately, and is NOT " +
                "reverted by Ctrl+Z (Undo only covers the scene changes).",
                "Scene + Project", "Cancel", "Scene only");
            if (choice == 1) return;   // 0 = ok, 1 = cancel, 2 = alt

            var report = Apply(includeProject: choice == 0);
            UnityEngine.Debug.Log("[VRAssemblySDK] Meta Hands Rig on '" + scene.name + "':\n" + string.Join("\n", report.Select(l => "• " + l)));
        }

        /// <summary>Does the work; returns one human-readable line per thing it did or left alone.</summary>
        public static List<string> Apply(bool includeProject)
        {
            var report = new List<string>();
            int undoGroup = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Meta Hands Rig");

            AddRig(report);
            DeactivateOtherRigs(report);
            DisableLocomotorGravity(report);
            SetFloorLevelOrigin(report);
            if (includeProject) SetProjectHandsOnly(report);
            else report.Add($"Project hand tracking support left at '{OVRProjectConfig.CachedProjectConfig?.handTrackingSupport}' " +
                            "— hands may not track on the headset until it is Hands Only (re-run with 'Scene + Project').");

            report.Add("Next: wire parts with the Assembly Setup Wizard (Interaction Backend = Meta Hands), then Play " +
                       "with the Meta XR Simulator or Link and grab a part.");

            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            return report;
        }

        private static void AddRig(List<string> report)
        {
            if (Object.FindAnyObjectByType<OVRCameraRigRef>(FindObjectsInactive.Include) != null)
            {
                report.Add("Meta interaction rig already in the scene — left as is.");
                return;
            }
            var created = OVRQuickActionsAPI.AddOVRInteractionRig();   // also creates OVRCameraRig when missing
            report.Add("Added " + string.Join(" + ", created.Where(g => g != null).Select(g => g.name)) + " (Meta Quick Action).");
        }

        // Two rigs means two cameras and two tracking origins fighting over the headset view.
        private static void DeactivateOtherRigs(List<string> report)
        {
            var ovrRigs = Object.FindObjectsByType<OVRCameraRig>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            bool UnderOvr(Transform t) => ovrRigs.Any(r => t.IsChildOf(r.transform));

            // The XRI rig, matched by type name so this assembly needs no XR Core Utils reference.
            foreach (var mb in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (mb != null && mb.GetType().Name == "XROrigin" && !UnderOvr(mb.transform) && mb.gameObject.activeInHierarchy)
                    Deactivate(mb.gameObject, "XRI rig (XROrigin)", report);

            foreach (var cam in Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (UnderOvr(cam.transform) || !cam.gameObject.activeInHierarchy) continue;
                if (cam.CompareTag("MainCamera")) Deactivate(cam.gameObject, "Main Camera", report);
                else report.Add($"Left alone: camera '{PathOf(cam.transform)}' (not the Main Camera) — make sure it doesn't render over the headset view.");
            }
        }

        private static void Deactivate(GameObject go, string what, List<string> report)
        {
            Undo.RecordObject(go, "Deactivate " + what);
            go.SetActive(false);
            report.Add($"Deactivated {what} '{PathOf(go.transform)}' — not deleted; re-enable it to undo.");
        }

        // FirstPersonLocomotor applies gravity every frame whatever the input, so with no floor collider the view
        // falls forever (Meta's own rig docs warn about this). An assembly station is stood at, not walked around.
        private static void DisableLocomotorGravity(List<string> report)
        {
            var locos = Object.FindObjectsByType<FirstPersonLocomotor>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (locos.Length == 0) { report.Add("No FirstPersonLocomotor found — nothing to change for gravity."); return; }

            foreach (var loco in locos)
            {
                var so = new SerializedObject(loco);
                var p = so.FindProperty("_gravityFactor");
                if (p == null) { report.Add($"'{PathOf(loco.transform)}': no _gravityFactor field in this SDK version — check gravity by hand."); continue; }
                if (Mathf.Approximately(p.floatValue, 0f)) continue;
                p.floatValue = 0f;
                so.ApplyModifiedProperties();
                report.Add($"Locomotor '{PathOf(loco.transform)}': gravity factor → 0 (set it back to 1 if you add a floor and want falling).");
            }
        }

        private static void SetFloorLevelOrigin(List<string> report)
        {
            var manager = Object.FindAnyObjectByType<OVRManager>(FindObjectsInactive.Include);
            if (manager == null) { report.Add("No OVRManager found — tracking origin not set."); return; }

            // SerializedObject, not the property: OVRManager sits on a prefab instance, and a direct write isn't
            // recorded as an override, so it would silently revert on save.
            var so = new SerializedObject(manager);
            var p = so.FindProperty("_trackingOriginType");
            if (p == null) { report.Add("OVRManager has no _trackingOriginType field in this SDK version — set Tracking Origin by hand."); return; }
            p.intValue = (int)OVRManager.TrackingOrigin.FloorLevel;
            so.ApplyModifiedProperties();
            report.Add("OVRManager tracking origin = Floor Level (parts are authored at real standing heights).");
        }

        private static void SetProjectHandsOnly(List<string> report)
        {
            var config = OVRProjectConfig.CachedProjectConfig;
            if (config == null) { report.Add("Meta project config not ready yet (editor still initialising) — run again."); return; }

            // Deliberately NOT recorded with Undo: this is saved to disk and drives the Android manifest right away.
            // Under the scene's Undo group, Ctrl+Z on the scene copy reverted it in memory only — leaving the saved
            // asset and the manifest saying Hands Only while the editor said otherwise.
            var before = config.handTrackingSupport;
            config.handTrackingSupport = OVRProjectConfig.HandTrackingSupport.HandsOnly;
            OVRProjectConfig.CommitProjectConfig(config);
            AssetDatabase.SaveAssets();

            // Hand tracking permissions/features are manifest entries Meta manages — regenerate, never hand-edit.
            OVRManifestPreprocessor.GenerateOrUpdateAndroidManifest(silentMode: true);
            report.Add($"PROJECT hand tracking support: {before} → {config.handTrackingSupport}; Android manifest regenerated. " +
                       "Saved immediately and NOT undone by Ctrl+Z (that only undoes the scene changes) — change Hand " +
                       "Tracking Support on OVRManager to revert it.");
        }

        private static string PathOf(Transform t)
        {
            var parts = new List<string>();
            for (; t != null; t = t.parent) parts.Insert(0, t.name);
            return string.Join("/", parts);
        }
    }
}
