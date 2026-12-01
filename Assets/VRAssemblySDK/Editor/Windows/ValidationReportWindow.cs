using System.Collections.Generic;
using UnityEngine;
using UnityEditor;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Displays the full post-setup validation report in a standalone EditorWindow.
    ///
    /// Features:
    ///   • Summary banner (all-clear / warning count / error count)
    ///   • Per-issue rows with MessageType icon, message text, and "Select" button
    ///     that pings and selects the offending object in the Hierarchy / Project
    ///   • Collapsible pipeline log section
    ///   • "Copy Log" button for pasting into bug reports
    ///
    /// Opened automatically by AssemblySetupWizard when errors exist.
    /// Also accessible via:
    ///   Tools > VR Assembly SDK > Validation Report
    /// </summary>
    public class ValidationReportWindow : EditorWindow
    {
        // ── Static entry points ───────────────────────────────────────────────

        [MenuItem("Tools/VR Assembly SDK/Validation Report", priority = 120)]
        private static void OpenEmpty() => Open(null, null);

        public static void Open(List<ValidationIssue> issues, List<string> log)
        {
            var win      = GetWindow<ValidationReportWindow>(false, "SDK Validation");
            win.minSize  = new Vector2(480, 420);
            win._issues  = issues ?? new List<ValidationIssue>();
            win._log     = log    ?? new List<string>();
            win.Repaint();
        }

        // ── Window state ──────────────────────────────────────────────────────

        private List<ValidationIssue> _issues = new();
        private List<string>          _log    = new();

        private Vector2 _issueScroll;
        private Vector2 _logScroll;
        private bool    _showLog;

        // ── GUI ───────────────────────────────────────────────────────────────

        private void OnGUI()
        {
            DrawBanner();
            DrawSummaryBox();

            // Issue list
            _issueScroll = EditorGUILayout.BeginScrollView(
                _issueScroll, GUILayout.ExpandHeight(true), GUILayout.MaxHeight(340));
            DrawIssueList();
            EditorGUILayout.EndScrollView();

            DrawDivider();

            // Collapsible log
            DrawLogSection();

            EditorGUILayout.Space(4);
            DrawFooterButtons();
        }

        // ── Sections ──────────────────────────────────────────────────────────

        private void DrawBanner()
        {
            EditorGUILayout.Space(6);
            var style = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize  = 13,
                alignment = TextAnchor.MiddleCenter
            };
            EditorGUILayout.LabelField("VR Assembly SDK — Validation Report", style);
            EditorGUILayout.LabelField(
                $"Generated  {System.DateTime.Now:HH:mm:ss   dd MMM yyyy}",
                EditorStyles.centeredGreyMiniLabel);
            DrawDivider();
        }

        private void DrawSummaryBox()
        {
            int errors   = CountBySeverity(ValidationIssue.Severity.Error);
            int warnings = CountBySeverity(ValidationIssue.Severity.Warning);

            if (_issues.Count == 0)
            {
                EditorGUILayout.HelpBox("No validation data available.  Run the Setup Wizard first.",
                    MessageType.None);
            }
            else if (errors > 0)
            {
                EditorGUILayout.HelpBox(
                    $"{errors} error(s) found.  Fix these before entering Play mode.\n" +
                    $"{warnings} warning(s) also present.",
                    MessageType.Error);
            }
            else if (warnings > 0)
            {
                EditorGUILayout.HelpBox(
                    $"Setup complete with {warnings} warning(s).  Review recommended.",
                    MessageType.Warning);
            }
            else
            {
                EditorGUILayout.HelpBox("All checks passed.  Scene is ready.",
                    MessageType.Info);
            }
        }

        private void DrawIssueList()
        {
            if (_issues.Count == 0)
            {
                EditorGUILayout.Space(6);
                EditorGUILayout.LabelField("No issues found.", EditorStyles.centeredGreyMiniLabel);
                return;
            }

            foreach (var issue in _issues)
            {
                DrawIssuRow(issue);
                EditorGUILayout.Space(2);
            }
        }

        private void DrawIssuRow(ValidationIssue issue)
        {
            MessageType msgType = issue.Level switch
            {
                ValidationIssue.Severity.Error   => MessageType.Error,
                ValidationIssue.Severity.Warning => MessageType.Warning,
                _                                => MessageType.Info
            };

            EditorGUILayout.BeginHorizontal();

            // Message takes all remaining width, or leaves room for the button
            float btnWidth   = issue.Context != null ? 56f : 0f;
            float msgWidth   = EditorGUIUtility.currentViewWidth - btnWidth - 28f;

            EditorGUILayout.HelpBox(issue.Message, msgType);

            if (issue.Context != null)
            {
                EditorGUILayout.BeginVertical(GUILayout.Width(btnWidth));
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Select", GUILayout.Width(btnWidth - 4), GUILayout.Height(22)))
                {
                    Selection.activeObject = issue.Context;
                    EditorGUIUtility.PingObject(issue.Context);
                }
                GUILayout.FlexibleSpace();
                EditorGUILayout.EndVertical();
            }

            EditorGUILayout.EndHorizontal();
        }

        private void DrawLogSection()
        {
            _showLog = EditorGUILayout.Foldout(
                _showLog,
                $"Pipeline Log  ({_log.Count} entries)",
                toggleOnLabelClick: true);

            if (!_showLog) return;

            var mono = new GUIStyle(EditorStyles.miniLabel)
            {
                wordWrap  = true,
                richText  = false
            };
            var errorStyle = new GUIStyle(mono)
            {
                normal = { textColor = new Color(0.9f, 0.3f, 0.3f) }
            };

            _logScroll = EditorGUILayout.BeginScrollView(_logScroll, GUILayout.MaxHeight(160));

            foreach (var line in _log)
                EditorGUILayout.LabelField(line, line.Contains("ERROR") ? errorStyle : mono);

            EditorGUILayout.EndScrollView();
        }

        private void DrawFooterButtons()
        {
            EditorGUILayout.BeginHorizontal();

            if (GUILayout.Button("Copy Log to Clipboard"))
                GUIUtility.systemCopyBuffer = string.Join("\n", _log);

            if (GUILayout.Button("Open Setup Wizard"))
                AssemblySetupWizard.OpenSetupWizard();

            if (GUILayout.Button("Close"))
                Close();

            EditorGUILayout.EndHorizontal();
        }

        // ── Utilities ─────────────────────────────────────────────────────────

        private int CountBySeverity(ValidationIssue.Severity severity)
        {
            int count = 0;
            foreach (var i in _issues)
                if (i.Level == severity) count++;
            return count;
        }

        private static void DrawDivider()
        {
            EditorGUILayout.Space(3);
            Rect r = EditorGUILayout.GetControlRect(false, 1);
            EditorGUI.DrawRect(r, new Color(0.35f, 0.35f, 0.35f, 0.6f));
            EditorGUILayout.Space(3);
        }
    }
}
