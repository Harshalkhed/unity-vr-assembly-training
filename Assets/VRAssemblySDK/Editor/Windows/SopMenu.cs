using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using VRAssemblySDK.Core;
using SdkIssue = VRAssemblySDK.Interfaces.ValidationIssue;
using SdkSeverity = VRAssemblySDK.Interfaces.ValidationSeverity;
using VRAssemblySDK.Sop;
using VRAssemblySDK.Validation;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// SOP authoring helpers (<c>VR Assembly SDK &gt; SOP</c>): create the sample air-filter SOP, link the open
    /// assembly's steps to it, and validate the chain (SOP consistency + simulation-vs-SOP traceability).
    /// </summary>
    public static class SopMenu
    {
        private const string Folder = "Assets/VRAssemblySDK/Data/Sop";

        [MenuItem("VR Assembly SDK/SOP/Create Air Filter Draft SOP")]
        public static void CreateAirFilterSop()
        {
            EnsureFolder(Folder);
            var temp = SopSamples.AirFilter();
            string path = $"{Folder}/{temp.sopID}_r{temp.revision}.asset";

            // A revision is immutable once created: never overwrite an existing one.
            var existing = AssetDatabase.LoadAssetAtPath<SopDefinition>(path);
            if (existing != null)
            {
                Object.DestroyImmediate(temp);
                Selection.activeObject = existing;
                EditorGUIUtility.PingObject(existing);
                UnityEngine.Debug.Log($"[VRAssemblySDK] {existing.VersionLabel} already exists at {path} — selected it (revisions are not overwritten). " +
                                      "Create a new revision asset instead of editing an approved one.", existing);
                return;
            }

            AssetDatabase.CreateAsset(temp, path);
            AssetDatabase.SaveAssets();
            Selection.activeObject = temp;
            EditorGUIUtility.PingObject(temp);
            Report(temp.VersionLabel, SopValidator.Validate(temp));
        }

        [MenuItem("VR Assembly SDK/SOP/Link Open Assembly To SOP")]
        public static void LinkAssembly()
        {
            var session = Object.FindAnyObjectByType<AssemblySessionManager>();
            var def = Selection.activeObject as AssemblyDefinition ?? session?.Definition;
            if (def == null)
            {
                EditorUtility.DisplayDialog("Link To SOP", "No AssemblyDefinition found: select one, or open a scene with an AssemblySessionManager.", "OK");
                return;
            }

            var sop = PickSop(def);
            if (sop == null) return;

            bool overwrite = def.steps.Any(s => s != null && !string.IsNullOrWhiteSpace(s.sopStepID)) &&
                             EditorUtility.DisplayDialog("Link To SOP", "Some steps already have an SOP link. Overwrite them?", "Overwrite", "Keep existing");

            Undo.RecordObject(def, "Link Assembly To SOP");
            var report = SopLinker.AutoLink(def, sop, overwrite);
            EditorUtility.SetDirty(def);
            AssetDatabase.SaveAssets();

            UnityEngine.Debug.Log($"[VRAssemblySDK] Linked '{def.name}' to {sop.VersionLabel}: {report.Linked.Count} step(s) linked" +
                                  (report.UnlinkedSopSteps.Count > 0 ? $"; SOP steps with no match: {string.Join(", ", report.UnlinkedSopSteps)}" : "") +
                                  (report.UnlinkedSimSteps.Count > 0 ? $"; simulation steps with no SOP step: {string.Join(", ", report.UnlinkedSimSteps)}" : "") +
                                  ".\n" + string.Join("\n", report.Linked), def);

            Report($"{def.name} ↔ {sop.VersionLabel}", SopValidator.ValidateAll(def));
        }

        [MenuItem("VR Assembly SDK/SOP/Validate SOP And Traceability")]
        public static void ValidateChain()
        {
            var session = Object.FindAnyObjectByType<AssemblySessionManager>();
            var def = Selection.activeObject as AssemblyDefinition ?? session?.Definition;
            var sop = Selection.activeObject as SopDefinition ?? def?.sop;

            if (sop == null && def == null)
            {
                EditorUtility.DisplayDialog("Validate SOP", "Select an SOP or AssemblyDefinition, or open a scene with an AssemblySessionManager.", "OK");
                return;
            }

            var issues = def != null ? SopValidator.ValidateAll(def) : SopValidator.Validate(sop);
            Report(def != null ? $"{def.name}{(def.sop != null ? " ↔ " + def.sop.VersionLabel : "")}" : sop.VersionLabel, issues);
        }

        // ── Helpers ───────────────────────────────────────────────────────

        private static SopDefinition PickSop(AssemblyDefinition def)
        {
            if (Selection.activeObject is SopDefinition selected) return selected;
            if (def.sop != null) return def.sop;

            var found = AssetDatabase.FindAssets("t:SopDefinition").Select(AssetDatabase.GUIDToAssetPath)
                .Select(AssetDatabase.LoadAssetAtPath<SopDefinition>).Where(s => s != null).ToList();
            if (found.Count == 1) return found[0];

            EditorUtility.DisplayDialog("Link To SOP",
                found.Count == 0
                    ? "No SOP asset exists yet. Run 'Create Air Filter Draft SOP' (or create one from the Assets menu) first."
                    : "Several SOP assets exist — select the one to link to in the Project window, then run this again.", "OK");
            return null;
        }

        private static void Report(string subject, List<SdkIssue> issues)
        {
            int errors = issues.Count(i => i.Severity == SdkSeverity.Error);
            int warnings = issues.Count(i => i.Severity == SdkSeverity.Warning);
            var lines = issues.OrderByDescending(i => i.Severity).Select(i => $"  {i.Severity}: {i.Message}");

            string text = $"[VRAssemblySDK] {subject}: {errors} error(s), {warnings} warning(s), {issues.Count - errors - warnings} info.\n" + string.Join("\n", lines);
            if (errors > 0) UnityEngine.Debug.LogError(text);
            else if (warnings > 0) UnityEngine.Debug.LogWarning(text);
            else UnityEngine.Debug.Log(text);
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
