using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using VRAssemblySDK.Core;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Wires every component's <c>AssemblySessionManager</c> reference in the open scene
    /// (<c>VR Assembly SDK &gt; Setup &gt; Auto-Wire Session References</c>) — UNIVERSALITY_EVALUATION.md #4:
    /// "inject the session reference (with an editor auto-wire)". Every consumer (sockets, guides, labels, the
    /// error handler, the Procedure Board…) already has a serialized or private <c>AssemblySessionManager</c>
    /// field with a <c>FindAnyObjectByType</c> runtime fallback; this fills those fields at AUTHORING time so
    /// the fallback becomes a safety net instead of the primary path.
    ///
    /// Refuses to guess when the scene has more than one <see cref="AssemblySessionManager"/> — a scene-wide
    /// runtime `FindAnyObjectByType` would silently pick whichever one Unity happens to return first, which is
    /// exactly the cross-talk risk this tool exists to surface instead of hide.
    /// </summary>
    public static class SessionReferenceAutoWireMenu
    {
        [MenuItem("VR Assembly SDK/Setup/Auto-Wire Session References")]
        public static void AutoWire()
        {
            var sessions = Object.FindObjectsByType<AssemblySessionManager>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (sessions.Length == 0)
            {
                EditorUtility.DisplayDialog("Auto-Wire Session References", "No AssemblySessionManager found in the open scene.", "OK");
                return;
            }
            if (sessions.Length > 1)
            {
                EditorUtility.DisplayDialog("Auto-Wire Session References",
                    $"{sessions.Length} AssemblySessionManager instances are in this scene:\n" +
                    string.Join("\n", sessions.Select(s => $"  • {s.name}")) +
                    "\n\nWhich one each component belongs to can't be guessed safely — wire each reference by hand in the Inspector.",
                    "OK");
                return;
            }

            var session = sessions[0];
            int wired = 0, alreadySet = 0;
            var skippedTypes = new List<string>();

            foreach (var behaviour in Object.FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (behaviour is AssemblySessionManager) continue;   // not a reference TO a session

                foreach (var field in FieldsOfType(behaviour.GetType(), typeof(AssemblySessionManager)))
                {
                    var current = field.GetValue(behaviour) as AssemblySessionManager;
                    if (current != null) { alreadySet++; continue; }

                    var so = new SerializedObject(behaviour);
                    var prop = so.FindProperty(field.Name);
                    if (prop == null) { skippedTypes.Add($"{behaviour.GetType().Name}.{field.Name} (not Inspector-visible — add [SerializeField])"); continue; }

                    prop.objectReferenceValue = session;
                    so.ApplyModifiedProperties();
                    wired++;
                }
            }

            string summary = $"[VRAssemblySDK] Auto-Wire Session References: {wired} field(s) wired to '{session.name}', " +
                             $"{alreadySet} already set.";
            if (skippedTypes.Count > 0)
                summary += $"\n{skippedTypes.Count} field(s) could not be wired (not serialized):\n  " + string.Join("\n  ", skippedTypes.Distinct());
            UnityEngine.Debug.Log(summary);

            if (wired > 0) EditorSceneManager_MarkDirty();
        }

        // Every AssemblySessionManager-typed field, public or private — a private field only gets wired if it
        // also carries [SerializeField] (otherwise Unity never persisted it and there is nothing to set via
        // SerializedObject; those are reported in skippedTypes instead of silently doing nothing).
        private static IEnumerable<FieldInfo> FieldsOfType(System.Type behaviourType, System.Type fieldType)
        {
            for (var t = behaviourType; t != null && t != typeof(MonoBehaviour); t = t.BaseType)
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (f.FieldType == fieldType) yield return f;
        }

        private static void EditorSceneManager_MarkDirty()
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene();
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
        }
    }
}
