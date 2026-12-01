using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using VRAssemblySDK.Devices;
using VRAssemblySDK.Readiness;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Environment validation (<c>VR Assembly SDK &gt; Environment</c>): measures the open scene once and judges it against the
    /// Quest 2, Quest 3, PC VR and Desktop profiles, writing <c>&lt;project&gt;/SDKDiagnostics/environment_readiness_latest.md</c>.
    /// Adds what only the Editor can see — missing scripts and missing prefab links. Uses your profile assets when they exist
    /// (create editable ones with <i>Create Default Device Profile Assets</i>); otherwise the documented defaults.
    /// </summary>
    public static class EnvironmentMenu
    {
        private const string Folder = "Assets/VRAssemblySDK/Data/DeviceProfiles";
        private const string ReportName = "environment_readiness_latest.md";

        [MenuItem("VR Assembly SDK/Environment/Validate Environment (All Devices)")]
        public static void Validate()
        {
            var metrics = EnvironmentMeasurer.Measure();
            AddMissingReferences(metrics);

            var set = new EnvironmentSet { Metrics = metrics };
            foreach (var profile in Profiles()) set.Reports.Add(EnvironmentValidator.Evaluate(metrics, profile));

            string dir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "SDKDiagnostics");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, ReportName);
            string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            File.WriteAllText(file, set.ToMarkdown($"Environment Validation Report — {(string.IsNullOrEmpty(scene) ? "(no scene)" : scene)}"), new UTF8Encoding(false));

            string verdicts = string.Join(", ", set.Reports.Select(r => $"{r.Profile.displayName}: {ReadinessReport.Label(r.Verdict)}"));
            string summary = $"[VRAssemblySDK] Environment validation — {verdicts}. Report: {file}";
            if (set.Reports.Any(r => r.Errors > 0)) UnityEngine.Debug.LogWarning(summary);
            else UnityEngine.Debug.Log(summary);
        }

        [MenuItem("VR Assembly SDK/Environment/Create Default Device Profile Assets")]
        public static void CreateProfileAssets()
        {
            EnsureFolder(Folder);
            int created = 0;
            foreach (var def in DeviceProfile.CreateAllDefaults())
            {
                string path = $"{Folder}/Profile_{def.deviceClass}.asset";
                if (AssetDatabase.LoadAssetAtPath<DeviceProfile>(path) != null) { Object.DestroyImmediate(def); continue; }

                def.hideFlags = HideFlags.None;
                def.name = $"Profile_{def.deviceClass}";
                AssetDatabase.CreateAsset(def, path);
                created++;
            }
            AssetDatabase.SaveAssets();
            UnityEngine.Debug.Log($"[VRAssemblySDK] {created} device profile asset(s) created in {Folder} (existing ones were kept). Edit them to match your profiling results.");
        }

        // Project assets win over the built-in defaults, per device class.
        private static IEnumerable<DeviceProfile> Profiles()
        {
            var assets = AssetDatabase.FindAssets("t:DeviceProfile").Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<DeviceProfile>).Where(p => p != null).ToList();

            foreach (var def in DeviceProfile.CreateAllDefaults())
                yield return assets.FirstOrDefault(a => a.deviceClass == def.deviceClass) ?? def;
        }

        private static void AddMissingReferences(EnvironmentMetrics metrics)
        {
            foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                int missing = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                if (missing > 0) metrics.MissingReferences.Add($"{missing} missing script(s) on '{PathOf(t)}'.");
                if (PrefabUtility.GetPrefabInstanceStatus(t.gameObject) == PrefabInstanceStatus.MissingAsset && PrefabUtility.IsOutermostPrefabInstanceRoot(t.gameObject))
                    metrics.MissingReferences.Add($"Prefab asset missing for '{PathOf(t)}'.");
            }
        }

        private static string PathOf(Transform t)
        {
            var parts = new List<string>(6);
            for (var c = t; c != null && parts.Count < 8; c = c.parent) parts.Add(c.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
