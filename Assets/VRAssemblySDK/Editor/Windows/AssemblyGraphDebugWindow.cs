using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Sequence;
using VRAssemblySDK.StateMachine;
using VRAssemblySDK.Validation;
using AuthoringIssue = VRAssemblySDK.Interfaces.ValidationIssue;
using AuthoringSeverity = VRAssemblySDK.Interfaces.ValidationSeverity;

namespace VRAssemblySDK.Editor.Windows
{
    /// <summary>
    /// Editor window: Assembly Graph Debug View
    ///
    /// Opens via: Tools > VR Assembly SDK > Assembly Graph Debug
    ///
    /// Displays a scrollable panel with:
    ///   - All AssemblableParts in the scene (live, during Play mode)
    ///   - Current state per part with colour coding
    ///   - Socket occupancy (which socket each part is snapped to)
    ///   - Dependency prerequisites (from SequentialAssemblyController)
    ///   - Unlock status (green = unlocked / interactable, grey = gated)
    ///   - One-click "Ping" to highlight the GameObject in the Hierarchy
    ///   - Snapshot export (copies a Markdown table to the clipboard)
    ///
    /// This is a pure Editor window — no runtime overhead, no Play-mode-only
    /// restriction (hierarchy display works in Edit mode too).
    /// </summary>
    public class AssemblyGraphDebugWindow : EditorWindow
    {
        // ── Menu item ──────────────────────────────────────────────────────

        [MenuItem("Tools/VR Assembly SDK/Assembly Graph Debug", priority = 110)]
        public static void Open()
        {
            var window = GetWindow<AssemblyGraphDebugWindow>("Assembly Graph");
            window.minSize = new Vector2(520, 360);
        }

        // ── State ──────────────────────────────────────────────────────────

        private Vector2              _scroll;
        private bool                 _autoRefresh = true;
        private double               _lastRefresh;
        private const double         RefreshInterval = 0.25; // seconds

        // Cached data (rebuilt on refresh)
        private List<PartRow>        _partRows    = new(128);
        private List<SocketRow>      _socketRows  = new(256);
        private string               _filterText  = string.Empty;
        private List<AuthoringIssue> _validationIssues = new(16);
        private string                _validatedAssemblyID = string.Empty;
        private bool                  _showValidation = true;
        private bool                  _showReset = true;
        private List<AuthoringIssue>  _auditIssues = new(16);
        private bool                  _auditRan;

        // Column widths
        private const float ColID     = 160f;
        private const float ColState  = 120f;
        private const float ColSocket = 160f;
        private const float ColLocked = 60f;
        private const float ColDelta  = 70f;
        private const float ColScale  = 56f;
        private const float ColButton = 46f;

        // ── GUI ────────────────────────────────────────────────────────────

        private void OnGUI()
        {
            DrawToolbar();

            if (_autoRefresh && EditorApplication.timeSinceStartup - _lastRefresh > RefreshInterval)
                Refresh();

            DrawValidation();
            DrawResetPanel();
            DrawHeader();
            DrawRows();
        }

        private void DrawToolbar()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);

            if (GUILayout.Button("Refresh", EditorStyles.toolbarButton, GUILayout.Width(70)))
                Refresh();

            _autoRefresh = GUILayout.Toggle(_autoRefresh, "Auto", EditorStyles.toolbarButton, GUILayout.Width(50));

            GUILayout.Space(10);
            GUILayout.Label("Filter:", EditorStyles.label, GUILayout.Width(40));
            _filterText = EditorGUILayout.TextField(_filterText, EditorStyles.toolbarSearchField);
            if (GUILayout.Button("✕", EditorStyles.toolbarButton, GUILayout.Width(20)))
                _filterText = string.Empty;

            GUILayout.FlexibleSpace();

            using (new EditorGUI.DisabledScope(!Application.isPlaying))
            {
                if (GUILayout.Button("Audit Reset", EditorStyles.toolbarButton, GUILayout.Width(80)))
                    RunAudit();

                if (GUILayout.Button("Reset Session", EditorStyles.toolbarButton, GUILayout.Width(95)))
                    ResetSession();
            }

            if (GUILayout.Button(new GUIContent("Export Diagnostics", "Write a full SDK state report to <project>/SDKDiagnostics/sdk_diagnostics_latest.md"),
                                 EditorStyles.toolbarButton, GUILayout.Width(120)))
                DiagnosticsMenu.Export("Assembly Graph window");

            if (GUILayout.Button("Copy Snapshot", EditorStyles.toolbarButton, GUILayout.Width(100)))
                CopySnapshot();

            EditorGUILayout.EndHorizontal();
        }

        private void DrawHeader()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            HeaderLabel("Part ID",    ColID);
            HeaderLabel("State",      ColState);
            HeaderLabel("Socket",     ColSocket);
            HeaderLabel("Locked",     ColLocked);
            HeaderLabel("Δ start",    ColDelta);
            HeaderLabel("Scale",      ColScale);
            GUILayout.Space(ColButton);
            EditorGUILayout.EndHorizontal();
        }

        private static void HeaderLabel(string text, float width)
        {
            GUILayout.Label(text, EditorStyles.boldLabel, GUILayout.Width(width));
        }

        /// <summary>
        /// Authoring/debug states from PHASE1_VALIDATION_SLICE.md's Minimal
        /// UI/UX Contract: missing reference, duplicate identity, invalid step
        /// dependency, socket/part mismatch — surfaced from
        /// AssemblyDefinitionValidator against the first AssemblySessionManager
        /// found in the scene.
        /// </summary>
        private void DrawValidation()
        {
            if (_validationIssues.Count == 0) return;

            _showValidation = EditorGUILayout.Foldout(_showValidation,
                $"Validation — {_validatedAssemblyID} ({_validationIssues.Count} issue(s))", true);
            if (!_showValidation) return;

            foreach (var issue in _validationIssues)
            {
                MessageType type = issue.Severity switch
                {
                    AuthoringSeverity.Error   => MessageType.Error,
                    AuthoringSeverity.Warning => MessageType.Warning,
                    _                         => MessageType.Info
                };
                EditorGUILayout.HelpBox(issue.Message, type);
            }
        }

        private void DrawRows()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            bool even = false;
            foreach (var row in _partRows)
            {
                if (!string.IsNullOrEmpty(_filterText)
                    && !row.PartID.ToLowerInvariant().Contains(_filterText.ToLowerInvariant()))
                    continue;

                var bg = even
                    ? new Color(0.22f, 0.22f, 0.22f)
                    : new Color(0.19f, 0.19f, 0.19f);
                even = !even;

                var rect = EditorGUILayout.BeginHorizontal();
                EditorGUI.DrawRect(rect, bg);

                GUILayout.Label(row.PartID,    GUILayout.Width(ColID));

                var prevColor = GUI.color;
                GUI.color = StateColor(row.State);
                GUILayout.Label(row.State.ToString(), GUILayout.Width(ColState));
                GUI.color = prevColor;

                GUILayout.Label(string.IsNullOrEmpty(row.SnappedSocketID) ? "—" : row.SnappedSocketID,
                                GUILayout.Width(ColSocket));

                GUI.color = row.IsLocked ? Color.green : Color.grey;
                GUILayout.Label(row.IsLocked ? "✓" : "—", GUILayout.Width(ColLocked));
                GUI.color = prevColor;

                // Distance from the authored start pose + scale check (Play mode). Red = the reset
                // did not put this part back.
                GUI.color = row.OffStart ? new Color(1f, 0.45f, 0.4f) : Color.grey;
                GUILayout.Label(Application.isPlaying ? $"{row.DistanceCm:F1} cm" : "—", GUILayout.Width(ColDelta));
                GUI.color = row.ScaleOff ? new Color(1f, 0.45f, 0.4f) : Color.grey;
                GUILayout.Label(!Application.isPlaying ? "—" : row.ScaleOff ? "≠ start" : "✓", GUILayout.Width(ColScale));
                GUI.color = prevColor;

                using (new EditorGUI.DisabledScope(!Application.isPlaying || row.State != AssemblyPartState.Idle))
                {
                    if (row.Part != null && GUILayout.Button(new GUIContent("Restore", "Return this idle part to its authored start pose, scale and visibility."),
                                                              EditorStyles.miniButton, GUILayout.Width(56)))
                        RestorePart(row.Part);
                }

                if (row.GameObject != null
                    && GUILayout.Button("Ping", EditorStyles.miniButton, GUILayout.Width(ColButton)))
                {
                    EditorGUIUtility.PingObject(row.GameObject);
                    Selection.activeGameObject = row.GameObject;
                }

                EditorGUILayout.EndHorizontal();
            }

            EditorGUILayout.EndScrollView();

            EditorGUILayout.LabelField(
                $"{_partRows.Count} parts · {_socketRows.Count} sockets",
                EditorStyles.miniLabel);
        }

        // ── Reset ──────────────────────────────────────────────────────────

        private static AssemblySessionManager Session => FindAnyObjectByType<AssemblySessionManager>();

        private void ResetSession()
        {
            var session = Session;
            if (session == null) { SDKLog.Warn("[VRAssemblySDK] No AssemblySessionManager in the scene to reset."); return; }

            session.ResetSession();
            _auditRan = false;          // the post-reset audit refreshes itself a few physics steps later
            Repaint();
        }

        private void RestorePart(AssemblablePart part)
        {
            if (part == null) return;
            part.ResetPart();
            Refresh();
        }

        private void RunAudit()
        {
            _auditIssues.Clear();
            _auditIssues.AddRange(AssemblyResetAudit.Run(Session));
            _auditRan = true;
            _showReset = true;
            Repaint();
        }

        /// <summary>
        /// Reset panel: which components are linked to the session reset, what the last reset did,
        /// and (on demand) the full audit of everything that failed to come back.
        /// </summary>
        private void DrawResetPanel()
        {
            if (!Application.isPlaying) return;
            var session = Session;
            if (session == null) return;

            _showReset = EditorGUILayout.Foldout(_showReset, "Reset — linked components & last result", true);
            if (!_showReset) return;

            EditorGUI.indentLevel++;

            var participants = session.ResetParticipants;
            var names = new List<string>(participants.Count);
            foreach (var p in participants) names.Add(p.GetType().Name);
            EditorGUILayout.LabelField("Linked participants",
                names.Count == 0 ? "none (sockets and parts are always reset)" : string.Join(", ", names));

            var last = session.LastReset;
            if (last == null)
            {
                EditorGUILayout.LabelField("Last reset", "not run yet — press Reset Session");
            }
            else
            {
                EditorGUILayout.LabelField("Last reset",
                    $"{last.Parts} part(s), {last.Sockets} socket(s), {last.Participants} participant(s)" +
                    (last.Verified ? (last.Clean ? "  ✓ verified" : "  ✗ issues found") : "  … verifying"));

                foreach (var failure in last.Failures)
                    EditorGUILayout.HelpBox(failure, MessageType.Error);
                foreach (var finding in last.Findings)
                    EditorGUILayout.HelpBox(finding.Message, finding.Severity == AuthoringSeverity.Error ? MessageType.Error : MessageType.Warning);
            }

            if (_auditRan)
            {
                EditorGUILayout.LabelField($"Full audit — {_auditIssues.Count} finding(s)", EditorStyles.boldLabel);
                if (_auditIssues.Count == 0)
                    EditorGUILayout.HelpBox("Every part, socket and reset-aware system is in order.", MessageType.Info);
                foreach (var issue in _auditIssues)
                    EditorGUILayout.HelpBox(issue.Message, issue.Severity == AuthoringSeverity.Error ? MessageType.Error : MessageType.Warning);
            }

            EditorGUI.indentLevel--;
        }

        // ── Data ───────────────────────────────────────────────────────────

        private void Refresh()
        {
            _lastRefresh = EditorApplication.timeSinceStartup;
            _partRows.Clear();
            _socketRows.Clear();
            _validationIssues.Clear();
            _validatedAssemblyID = string.Empty;

            var parts   = FindObjectsByType<AssemblablePart>(FindObjectsSortMode.None);
            var sockets = FindObjectsByType<AssemblySocket>(FindObjectsSortMode.None);

            var sessionManager = FindAnyObjectByType<AssemblySessionManager>();
            if (sessionManager != null && sessionManager.Definition != null)
            {
                _validatedAssemblyID = sessionManager.Definition.assemblyID;
                var result = AssemblyDefinitionValidator.Validate(sessionManager.Definition);
                _validationIssues.AddRange(result.Issues);
            }

            foreach (var part in parts)
            {
                string socketID = string.Empty;
                foreach (var s in sockets)
                {
                    if (s.IsOccupied && s.SocketData?.acceptsPartID == part.PartID)
                    {
                        socketID = s.SocketID;
                        break;
                    }
                }

                var info = Application.isPlaying ? part.GetResetInfo() : default;

                _partRows.Add(new PartRow
                {
                    Part            = part,
                    DistanceCm      = info.DistanceFromStart * 100f,
                    OffStart        = Application.isPlaying && info.State == AssemblyPartState.Idle
                                      && info.DistanceFromStart > 0.02f,
                    ScaleOff        = Application.isPlaying && info.ScaleError > AssemblyResetAudit.ScaleTolerance,
                    PartID          = part.PartID,
                    State           = Application.isPlaying ? part.CurrentState : AssemblyPartState.Idle,
                    IsLocked        = Application.isPlaying && part.IsLocked,
                    SnappedSocketID = socketID,
                    GameObject      = part.gameObject
                });
            }

            foreach (var s in sockets)
            {
                _socketRows.Add(new SocketRow
                {
                    SocketID   = s.SocketID,
                    IsOccupied = s.IsOccupied,
                    IsEnabled  = s.IsEnabled,
                    GameObject = s.gameObject
                });
            }

            Repaint();
        }

        private void CopySnapshot()
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("| Part ID | State | Socket | Locked | Δ start (cm) | Scale |");
            sb.AppendLine("|---------|-------|--------|--------|--------------|-------|");
            foreach (var r in _partRows)
                sb.AppendLine($"| {r.PartID} | {r.State} | {(string.IsNullOrEmpty(r.SnappedSocketID) ? "—" : r.SnappedSocketID)} | {(r.IsLocked ? "Yes" : "No")} | {r.DistanceCm:F1} | {(r.ScaleOff ? "differs" : "ok")} |");
            EditorGUIUtility.systemCopyBuffer = sb.ToString();
            SDKLog.Info("[VRAssemblySDK] Snapshot copied to clipboard.");
        }

        private static Color StateColor(AssemblyPartState state) => state switch
        {
            AssemblyPartState.Idle           => Color.gray,
            AssemblyPartState.Hovered        => Color.white,
            AssemblyPartState.Grabbed        => new Color(0.3f, 0.8f, 1f),
            AssemblyPartState.HoveringSocket => Color.yellow,
            AssemblyPartState.Snapping       => new Color(0.7f, 1f, 0.3f),
            AssemblyPartState.Snapped        => Color.green,
            AssemblyPartState.Locked         => new Color(0.5f, 0.5f, 0.5f),
            AssemblyPartState.Completed      => new Color(0f, 1f, 0.5f),
            _ => Color.white
        };

        // ── Nested types ───────────────────────────────────────────────────

        private struct PartRow
        {
            public AssemblablePart     Part;
            public float               DistanceCm;
            public bool                OffStart, ScaleOff;
            public string              PartID;
            public AssemblyPartState   State;
            public bool                IsLocked;
            public string              SnappedSocketID;
            public GameObject          GameObject;
        }

        private struct SocketRow
        {
            public string     SocketID;
            public bool       IsOccupied;
            public bool       IsEnabled;
            public GameObject GameObject;
        }
    }
}
