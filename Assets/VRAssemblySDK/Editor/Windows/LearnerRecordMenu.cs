using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using VRAssemblySDK.Attempts;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Builds curriculum-level certification status (<c>VR Assembly SDK &gt; Training &gt; Build Learner
    /// Records...</c>): reads every <c>.jsonl</c> attempt file in a chosen folder, groups them by
    /// (learnerRef, assemblyID), scores each learner's Assessment attempts, and writes
    /// <c>&lt;project&gt;/SDKDiagnostics/learner_records_latest.md</c> — one row per learner/assembly pair
    /// (PRD 6.5/6.6: completion records, skill status, recertification, instructor sign-off).
    ///
    /// Any sign-off saved via <see cref="LearnerRecordStore"/> alongside the attempt files (a
    /// <c>signoffs/</c> subfolder) is picked up automatically. This menu only READS sign-offs — recording one is
    /// a host/LMS-identity action, left to <see cref="LearnerRecordStore.SaveSignOff"/> via script or adapter.
    /// </summary>
    public static class LearnerRecordMenu
    {
        private const string ReportName = "learner_records_latest.md";

        [MenuItem("VR Assembly SDK/Training/Build Learner Records...")]
        public static void BuildLearnerRecords()
        {
            string start = Path.Combine(Application.persistentDataPath, "VRAssemblySDK", "Attempts");
            string folder = EditorUtility.OpenFolderPanel("Build Learner Records (folder of .jsonl attempt files)",
                Directory.Exists(start) ? start : Application.persistentDataPath, "");
            if (string.IsNullOrEmpty(folder)) return;

            var files = Directory.GetFiles(folder, "*.jsonl");
            var records = files.Select(f => AttemptRecord.FromLines(File.ReadAllLines(f))).Where(r => r != null).ToList();
            if (records.Count == 0)
            {
                EditorUtility.DisplayDialog("Build Learner Records", $"No readable .jsonl attempt files found in '{folder}'.", "OK");
                return;
            }

            string signOffDir = Path.Combine(folder, "signoffs");
            var scoringPolicy = ProjectAsset<AttemptScoringPolicy>();
            var recertPolicy = ProjectAsset<RecertificationPolicy>();

            var pairs = records.Select(r => (r.learnerRef, r.assemblyID)).Distinct().OrderBy(p => p.learnerRef).ThenBy(p => p.assemblyID);
            var learnerRecords = pairs.Select(p =>
            {
                var signOff = LearnerRecordStore.LoadSignOff(signOffDir, p.learnerRef, p.assemblyID);
                return LearnerRecordBuilder.Build(records, p.learnerRef, p.assemblyID, scoringPolicy, recertPolicy, signOff: signOff);
            }).ToList();

            string dir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "SDKDiagnostics");
            Directory.CreateDirectory(dir);
            string reportPath = Path.Combine(dir, ReportName);
            File.WriteAllText(reportPath, ToMarkdown(folder, learnerRecords), new UTF8Encoding(false));

            int expired = learnerRecords.Count(r => r.status == CertificationStatus.Expired);
            int dueSoon = learnerRecords.Count(r => r.status == CertificationStatus.DueSoon);
            string summary = $"[VRAssemblySDK] {learnerRecords.Count} learner record(s) built from {records.Count} attempt file(s) — " +
                             $"{expired} expired, {dueSoon} due soon. Report: {reportPath}";
            if (expired > 0) UnityEngine.Debug.LogWarning(summary);
            else UnityEngine.Debug.Log(summary);
        }

        private static T ProjectAsset<T>() where T : UnityEngine.Object
        {
            string guid = AssetDatabase.FindAssets($"t:{typeof(T).Name}").FirstOrDefault();
            return guid == null ? null : AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid));
        }

        private static string ToMarkdown(string sourceFolder, System.Collections.Generic.List<LearnerRecord> records)
        {
            var sb = new StringBuilder(2 * 1024);
            sb.AppendLine("# Learner Records").AppendLine();
            sb.AppendLine($"- Source folder: `{sourceFolder}`");
            sb.AppendLine($"- {records.Count} learner/assembly pair(s)").AppendLine();

            sb.AppendLine("| Learner | Assembly | Status | Attempts | Last attempt | Certified | Expires | Sign-off |");
            sb.AppendLine("|---|---|---|---|---|---|---|---|");
            foreach (var r in records)
            {
                string status = r.status == CertificationStatus.Expired || r.status == CertificationStatus.NeverCertified
                    ? $"**{r.status}**" : r.status.ToString();
                string signOff = r.signOff != null && r.signOff.IsSigned ? $"{r.signOff.signedBy} ({r.signOff.signedUtc})" : "(none)";
                sb.AppendLine($"| {r.learnerRef} | {r.assemblyID} | {status} | {r.assessmentAttempts} | " +
                              $"{(string.IsNullOrEmpty(r.lastAttemptUtc) ? "-" : (r.lastAttemptPassed ? "pass" : "fail"))} | " +
                              $"{(string.IsNullOrEmpty(r.certifiedUtc) ? "-" : r.certifiedUtc)} | " +
                              $"{(string.IsNullOrEmpty(r.expiresUtc) ? "never" : r.expiresUtc)} | {signOff} |");
            }
            return sb.ToString();
        }
    }
}
