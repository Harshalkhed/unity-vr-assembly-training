using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using VRAssemblySDK.Readiness;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Asset readiness (<c>VR Assembly SDK &gt; Assets</c>): analyses the scene's parts, or the selected objects, against
    /// the readiness thresholds and writes <c>&lt;project&gt;/SDKDiagnostics/asset_readiness_latest.md</c> with a verdict,
    /// per-finding repair hints, and each asset's source file, GUID and content hash (so a version can be pinned).
    /// </summary>
    public static class AssetReadinessMenu
    {
        private const string ReportName = "asset_readiness_latest.md";

        [MenuItem("VR Assembly SDK/Assets/Check Asset Readiness (Scene Parts)")]
        public static void CheckScene() => Run(AssetReadinessAnalyzer.AnalyzeScene(Settings()), "scene parts");

        [MenuItem("VR Assembly SDK/Assets/Check Asset Readiness (Selection)")]
        public static void CheckSelection()
        {
            var selected = Selection.gameObjects;
            if (selected.Length == 0)
            {
                EditorUtility.DisplayDialog("Asset Readiness", "Select one or more objects in the scene first (an assembly root, or individual parts).", "OK");
                return;
            }

            var roots = selected.SelectMany(AssetReadinessAnalyzer.CollectAssetRoots).Distinct().ToList();
            Run(AssetReadinessAnalyzer.Analyze(roots, Settings(), AssetReadinessAnalyzer.InstallTargets()), "selection");
        }

        // A project-wide settings asset is optional; with none, the documented defaults apply.
        private static AssetReadinessSettings Settings()
        {
            string guid = AssetDatabase.FindAssets("t:AssetReadinessSettings").FirstOrDefault();
            return guid == null ? null : AssetDatabase.LoadAssetAtPath<AssetReadinessSettings>(AssetDatabase.GUIDToAssetPath(guid));
        }

        public static string Run(ReadinessReport report, string subject)
        {
            foreach (var a in report.Assets) a.SourceInfo = SourceInfo(a.Object);

            string dir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "SDKDiagnostics");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, ReportName);
            File.WriteAllText(file, report.ToMarkdown($"Asset Readiness Report — {subject}"), new UTF8Encoding(false));

            string summary = $"[VRAssemblySDK] Asset readiness ({subject}): {ReadinessReport.Label(report.Verdict)} — {report.Assets.Count} asset(s), " +
                             $"{VRAssemblySDK.Core.NumberFormat.N0(report.TotalTriangles)} triangles, {report.Errors} error(s), {report.Warnings} warning(s). Report: {file}";
            if (report.Errors > 0) UnityEngine.Debug.LogError(summary);
            else if (report.Warnings > 0) UnityEngine.Debug.LogWarning(summary);
            else UnityEngine.Debug.Log(summary);
            return file;
        }

        // Source asset path + GUID + content hash for every distinct mesh asset the object uses — what a content
        // package manifest will pin so a learner attempt can reference exact asset versions.
        private static string SourceInfo(GameObject go)
        {
            if (go == null) return null;

            var paths = new HashSet<string>();
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>(true)) AddPath(paths, mf.sharedMesh);
            foreach (var sk in go.GetComponentsInChildren<SkinnedMeshRenderer>(true)) AddPath(paths, sk.sharedMesh);

            var prefab = PrefabUtility.GetCorrespondingObjectFromOriginalSource(go);
            if (prefab != null) paths.Add(AssetDatabase.GetAssetPath(prefab));
            paths.Remove(string.Empty);

            if (paths.Count == 0) return "scene object (no source asset file — built-in or procedural mesh)";
            return string.Join("; ", paths.OrderBy(p => p).Select(p =>
                $"`{p}` (guid {AssetDatabase.AssetPathToGUID(p)}, hash {AssetDatabase.GetAssetDependencyHash(p)})"));
        }

        private static void AddPath(HashSet<string> paths, Mesh mesh)
        {
            if (mesh != null) paths.Add(AssetDatabase.GetAssetPath(mesh));
        }
    }
}
