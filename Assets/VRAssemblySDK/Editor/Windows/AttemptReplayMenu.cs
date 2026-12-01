using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using VRAssemblySDK.Attempts;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Replays a recorded attempt (<c>VR Assembly SDK &gt; Training &gt; Replay Attempt File…</c>): picks a
    /// <c>.jsonl</c> attempt file, verifies its hash chain, folds every event into a step-by-step timeline via
    /// <see cref="AttemptReplay"/>, and writes <c>&lt;project&gt;/SDKDiagnostics/attempt_replay_latest.md</c> —
    /// a readable walkthrough of what the learner did and the assembly's logical state after each action
    /// (PRD 6.4 "replay"; FR 15: evidence an authorized user can inspect to understand a result).
    ///
    /// This is a textual, logical-state replay (snapped/staged parts, steps, gates, violations) — not a 3D
    /// animation of the attempt in the scene. See AttemptReplay's class doc for why.
    /// </summary>
    public static class AttemptReplayMenu
    {
        private const string ReportName = "attempt_replay_latest.md";

        [MenuItem("VR Assembly SDK/Training/Replay Attempt File...")]
        public static void ReplayAttemptFile()
        {
            string start = Path.Combine(Application.persistentDataPath, "VRAssemblySDK", "Attempts");
            string path = EditorUtility.OpenFilePanel("Replay Attempt", Directory.Exists(start) ? start : Application.persistentDataPath, "jsonl");
            if (string.IsNullOrEmpty(path)) return;

            var record = AttemptRecord.FromLines(File.ReadAllLines(path));
            if (record == null)
            {
                EditorUtility.DisplayDialog("Replay Attempt", $"'{path}' is not a readable attempt file (missing or unreadable header line).", "OK");
                return;
            }

            var integrity = record.Verify();
            var timeline = AttemptReplay.Timeline(record);

            string dir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "SDKDiagnostics");
            Directory.CreateDirectory(dir);
            string reportPath = Path.Combine(dir, ReportName);
            File.WriteAllText(reportPath, ToMarkdown(path, record, timeline, integrity), new UTF8Encoding(false));

            string summary = $"[VRAssemblySDK] Attempt {record.attemptID} replayed — {timeline.Count} event(s), " +
                             $"{integrity.Count} integrity issue(s). Report: {reportPath}";
            if (integrity.Count > 0) UnityEngine.Debug.LogWarning(summary);
            else UnityEngine.Debug.Log(summary);
        }

        private static string ToMarkdown(string sourcePath, AttemptRecord record, System.Collections.Generic.List<ReplaySnapshot> timeline,
                                         System.Collections.Generic.List<string> integrity)
        {
            var sb = new StringBuilder(4 * 1024);
            sb.AppendLine($"# Attempt Replay — {record.attemptID}").AppendLine();
            sb.AppendLine($"- Source file: `{sourcePath}`");
            sb.AppendLine($"- Assembly: {record.assemblyID} — SOP: {record.sopVersion} — mode: {record.mode}");
            sb.AppendLine($"- Content: {(string.IsNullOrEmpty(record.contentRef) ? "(unpinned)" : record.contentRef)}");
            sb.AppendLine($"- Outcome: {record.Outcome} — {timeline.Count} event(s)").AppendLine();

            sb.AppendLine(integrity.Count == 0 ? "**Integrity: OK (hash chain intact)**" : "**Integrity problems:**").AppendLine();
            foreach (var p in integrity) sb.AppendLine($"- {p}");
            if (integrity.Count > 0) sb.AppendLine();

            sb.AppendLine("## Timeline").AppendLine();
            sb.AppendLine("| # | t (s) | Event | Snapped | Staged | Steps | Violations |");
            sb.AppendLine("|---|---|---|---|---|---|---|");
            foreach (var s in timeline)
                sb.AppendLine($"| {s.EventIndex} | {s.ElapsedSeconds:F1} | {Escape(s.LastEventSummary)} | " +
                              $"{s.SnappedParts.Count} | {s.StagedParts.Count} | {s.StepsCompleted} | " +
                              $"{(s.CriticalViolations > 0 ? $"**{s.CriticalViolations} critical**" : "0")}" +
                              $"{(s.Warnings > 0 ? $", {s.Warnings} warning(s)" : "")} |");
            return sb.ToString();
        }

        private static string Escape(string s) => s?.Replace("|", "\\|") ?? "";
    }
}
