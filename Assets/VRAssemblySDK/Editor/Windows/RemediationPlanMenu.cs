using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using VRAssemblySDK.Attempts;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Builds a remediation plan for a recorded attempt (<c>VR Assembly SDK &gt; Training &gt; Build Remediation
    /// Plan...</c>): picks a <c>.jsonl</c> attempt file, scores it, resolves the matching
    /// <see cref="AssemblyDefinition"/> asset by <c>assemblyID</c> to recover step guidance text, builds a
    /// <see cref="RemediationPlan"/> via <see cref="Remediator"/>, and writes
    /// <c>&lt;project&gt;/SDKDiagnostics/remediation_plan_latest.md</c> (PRD FR 3/6.5).
    /// </summary>
    public static class RemediationPlanMenu
    {
        private const string ReportName = "remediation_plan_latest.md";

        [MenuItem("VR Assembly SDK/Training/Build Remediation Plan...")]
        public static void BuildRemediationPlan()
        {
            string start = Path.Combine(Application.persistentDataPath, "VRAssemblySDK", "Attempts");
            string path = EditorUtility.OpenFilePanel("Build Remediation Plan", Directory.Exists(start) ? start : Application.persistentDataPath, "jsonl");
            if (string.IsNullOrEmpty(path)) return;

            var record = AttemptRecord.FromLines(File.ReadAllLines(path));
            if (record == null)
            {
                EditorUtility.DisplayDialog("Build Remediation Plan", $"'{path}' is not a readable attempt file (missing or unreadable header line).", "OK");
                return;
            }

            var definition = FindAssemblyDefinition(record.assemblyID);
            var score = AttemptScorer.Score(record, ProjectScoringPolicy());
            var plan = Remediator.Build(score, record, definition, ProjectRemediationPolicy());

            string dir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "SDKDiagnostics");
            Directory.CreateDirectory(dir);
            string reportPath = Path.Combine(dir, ReportName);
            File.WriteAllText(reportPath, ToMarkdown(path, record, score, plan, definition == null), new UTF8Encoding(false));

            string summary = $"[VRAssemblySDK] Remediation plan for {plan.attemptID} — {(plan.passed ? "PASSED" : "FAILED")}, " +
                             $"retry: {plan.retryDecision}, {plan.items.Count} item(s). Report: {reportPath}";
            if (!plan.passed) UnityEngine.Debug.LogWarning(summary);
            else UnityEngine.Debug.Log(summary);
        }

        private static AssemblyDefinition FindAssemblyDefinition(string assemblyID)
        {
            if (string.IsNullOrEmpty(assemblyID)) return null;
            foreach (var guid in AssetDatabase.FindAssets("t:AssemblyDefinition"))
            {
                var def = AssetDatabase.LoadAssetAtPath<AssemblyDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                if (def != null && def.assemblyID == assemblyID) return def;
            }
            return null;
        }

        private static AttemptScoringPolicy ProjectScoringPolicy()
        {
            string guid = AssetDatabase.FindAssets("t:AttemptScoringPolicy").FirstOrDefault();
            return guid == null ? null : AssetDatabase.LoadAssetAtPath<AttemptScoringPolicy>(AssetDatabase.GUIDToAssetPath(guid));
        }

        private static RemediationPolicy ProjectRemediationPolicy()
        {
            string guid = AssetDatabase.FindAssets("t:RemediationPolicy").FirstOrDefault();
            return guid == null ? null : AssetDatabase.LoadAssetAtPath<RemediationPolicy>(AssetDatabase.GUIDToAssetPath(guid));
        }

        private static string ToMarkdown(string sourcePath, AttemptRecord record, AttemptScore score, RemediationPlan plan, bool definitionMissing)
        {
            var sb = new StringBuilder(2 * 1024);
            sb.AppendLine($"# Remediation Plan — {plan.attemptID}").AppendLine();
            sb.AppendLine($"**{(plan.passed ? "PASSED" : "FAILED")}** — score {score.overallScore:P0}, retry: **{plan.retryDecision}**.").AppendLine();
            sb.AppendLine($"- Source file: `{sourcePath}`");
            sb.AppendLine($"- Assembly: {record.assemblyID} — SOP: {record.sopVersion}");
            sb.AppendLine($"- Learner: {(string.IsNullOrEmpty(record.learnerRef) ? "(anonymous)" : record.learnerRef)}").AppendLine();
            if (definitionMissing)
                sb.AppendLine("> No matching AssemblyDefinition asset found for this assemblyID — step guidance could not be resolved.").AppendLine();

            sb.AppendLine("## Notes").AppendLine();
            foreach (var note in plan.generalNotes) sb.AppendLine($"- {note}");
            sb.AppendLine();

            if (plan.items.Count == 0)
            {
                sb.AppendLine("## Remediation items").AppendLine().AppendLine("None.");
            }
            else
            {
                sb.AppendLine("## Remediation items").AppendLine();
                sb.AppendLine("| Step | SOP step | Guidance | Critical |");
                sb.AppendLine("|---|---|---|---|");
                foreach (var item in plan.items)
                    sb.AppendLine($"| {item.stepID} | {item.sopStepID} | {Escape(item.guidance)} | {(item.isCritical ? "**yes**" : "no")} |");
            }
            return sb.ToString();
        }

        private static string Escape(string s) => s?.Replace("|", "\\|") ?? "";
    }
}
