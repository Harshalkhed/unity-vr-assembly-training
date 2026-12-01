using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using VRAssemblySDK.Attempts;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Scores a recorded attempt (<c>VR Assembly SDK &gt; Training &gt; Score Attempt File…</c>): picks a <c>.jsonl</c>
    /// attempt file (written by <see cref="AttemptRecorder"/>, typically under
    /// <c>Application.persistentDataPath/VRAssemblySDK/Attempts</c>), verifies its hash chain, scores it against
    /// the project's <see cref="AttemptScoringPolicy"/> (or the default), and writes
    /// <c>&lt;project&gt;/SDKDiagnostics/attempt_score_latest.md</c>.
    /// </summary>
    public static class AttemptScoringMenu
    {
        private const string ReportName = "attempt_score_latest.md";

        [MenuItem("VR Assembly SDK/Training/Score Attempt File...")]
        public static void ScoreAttemptFile()
        {
            string start = Path.Combine(Application.persistentDataPath, "VRAssemblySDK", "Attempts");
            string path = EditorUtility.OpenFilePanel("Score Attempt", Directory.Exists(start) ? start : Application.persistentDataPath, "jsonl");
            if (string.IsNullOrEmpty(path)) return;

            var record = AttemptRecord.FromLines(File.ReadAllLines(path));
            if (record == null)
            {
                EditorUtility.DisplayDialog("Score Attempt", $"'{path}' is not a readable attempt file (missing or unreadable header line).", "OK");
                return;
            }

            var integrity = record.Verify();
            var policy = ProjectPolicy();
            var score = AttemptScorer.Score(record, policy);

            string dir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "SDKDiagnostics");
            Directory.CreateDirectory(dir);
            string reportPath = Path.Combine(dir, ReportName);
            File.WriteAllText(reportPath, ToMarkdown(path, record, score, integrity), new UTF8Encoding(false));

            string summary = $"[VRAssemblySDK] Attempt {score.attemptID} — {(score.passed ? "PASSED" : "FAILED")} " +
                             $"({score.overallScore:P0}), outcome {score.outcome}, {integrity.Count} integrity issue(s). Report: {reportPath}";
            if (integrity.Count > 0 || !score.passed) UnityEngine.Debug.LogWarning(summary);
            else UnityEngine.Debug.Log(summary);
        }

        // Project asset wins over the built-in default, same convention as AssetReadinessSettings/DeviceProfile.
        private static AttemptScoringPolicy ProjectPolicy()
        {
            string guid = AssetDatabase.FindAssets("t:AttemptScoringPolicy").FirstOrDefault();
            return guid == null ? null : AssetDatabase.LoadAssetAtPath<AttemptScoringPolicy>(AssetDatabase.GUIDToAssetPath(guid));
        }

        private static string ToMarkdown(string sourcePath, AttemptRecord record, AttemptScore score, System.Collections.Generic.List<string> integrity)
        {
            var sb = new StringBuilder(2 * 1024);
            sb.AppendLine($"# Attempt Score — {score.attemptID}").AppendLine();
            sb.AppendLine($"**{(score.passed ? "PASSED" : "FAILED")}** — score {score.overallScore:P0}, outcome {score.outcome}, mode {score.mode}.").AppendLine();
            sb.AppendLine($"- Source file: `{sourcePath}`");
            sb.AppendLine($"- Assembly: {record.assemblyID} — SOP: {record.sopVersion} — content: {(string.IsNullOrEmpty(record.contentRef) ? "(unpinned)" : record.contentRef)}");
            sb.AppendLine($"- Learner: {(string.IsNullOrEmpty(record.learnerRef) ? "(anonymous)" : record.learnerRef)} — device: {record.device}");
            sb.AppendLine($"- Duration: {score.durationSeconds:F1}s — steps completed: {score.stepsCompleted}");
            sb.AppendLine($"- Critical violations: {score.criticalViolations} — warnings: {score.warnings}").AppendLine();

            sb.AppendLine("## Reasons").AppendLine();
            foreach (var note in score.notes) sb.AppendLine($"- {note}");
            sb.AppendLine();

            sb.AppendLine(integrity.Count == 0 ? "## Integrity: OK (hash chain intact)" : "## Integrity problems").AppendLine();
            foreach (var p in integrity) sb.AppendLine($"- {p}");
            return sb.ToString();
        }
    }
}
