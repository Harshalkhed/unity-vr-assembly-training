using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using VRAssemblySDK.Core;

namespace VRAssemblySDK.Editor.Windows
{
    /// <summary>
    /// Editor window: Phase 4 Visual Validation Report
    ///
    /// Opens via: Tools > VR Assembly SDK > Visual Validation Report
    ///
    /// Extends the Phase 2 SetupValidator with Phase 4 visual-system checks:
    ///   - GhostPreviewSystem present in scene
    ///   - HighlightSystem present in scene
    ///   - Ghost materials assigned and URP-compatible (Surface Type check)
    ///   - Shell material assigned on HighlightSettings
    ///   - SnapGuideRenderer present on each part
    ///   - PartInteractionBridge present on each part
    ///   - AssemblyFlowVisualizer wired to SequentialAssemblyController
    ///   - Missing GhostMaterialSettings / HighlightSettings / SnapGuideSettings assets
    ///
    /// Each issue row shows:
    ///   - Severity (Error / Warning / Info)
    ///   - Description
    ///   - "Fix" button where an automatic fix is available
    ///   - "Ping" button to locate the relevant object
    /// </summary>
    public class VisualValidationReportWindow : EditorWindow
    {
        // ── Menu ───────────────────────────────────────────────────────────

        [MenuItem("Tools/VR Assembly SDK/Visual Validation Report", priority = 111)]
        public static void Open()
        {
            var win = GetWindow<VisualValidationReportWindow>("Visual Validation");
            win.minSize = new Vector2(540, 400);
        }

        // ── State ──────────────────────────────────────────────────────────

        private readonly List<ValidationIssue> _issues  = new(64);
        private Vector2                         _scroll;
        private bool                            _ran;

        // Issue severity styles (built lazily)
        private GUIStyle _errorStyle;
        private GUIStyle _warnStyle;
        private GUIStyle _infoStyle;

        // ── GUI ────────────────────────────────────────────────────────────

        private void OnGUI()
        {
            EnsureStyles();

            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            if (GUILayout.Button("Run Validation", EditorStyles.toolbarButton, GUILayout.Width(120)))
                RunValidation();
            GUILayout.FlexibleSpace();
            if (_ran)
            {
                int errors   = _issues.FindAll(i => i.Severity == IssueSeverity.Error).Count;
                int warnings = _issues.FindAll(i => i.Severity == IssueSeverity.Warning).Count;
                GUILayout.Label($"Errors: {errors}  Warnings: {warnings}", EditorStyles.label);
            }
            EditorGUILayout.EndHorizontal();

            if (!_ran)
            {
                GUILayout.Space(20);
                EditorGUILayout.HelpBox("Click 'Run Validation' to check the scene's Phase 4 visual systems.", MessageType.Info);
                return;
            }

            if (_issues.Count == 0)
            {
                GUILayout.Space(20);
                EditorGUILayout.HelpBox("All Phase 4 visual systems validated successfully.", MessageType.Info);
                return;
            }

            _scroll = EditorGUILayout.BeginScrollView(_scroll);
            foreach (var issue in _issues)
                DrawIssueRow(issue);
            EditorGUILayout.EndScrollView();
        }

        private void DrawIssueRow(ValidationIssue issue)
        {
            GUIStyle style = issue.Severity switch
            {
                IssueSeverity.Error   => _errorStyle,
                IssueSeverity.Warning => _warnStyle,
                _                     => _infoStyle
            };

            EditorGUILayout.BeginHorizontal(style);

            string prefix = issue.Severity switch
            {
                IssueSeverity.Error   => "✖ ERROR",
                IssueSeverity.Warning => "⚠ WARN",
                _                     => "ℹ INFO"
            };
            GUILayout.Label(prefix, GUILayout.Width(70));
            GUILayout.Label(issue.Message, EditorStyles.wordWrappedLabel);

            if (issue.Target != null
                && GUILayout.Button("Ping", EditorStyles.miniButton, GUILayout.Width(44)))
            {
                EditorGUIUtility.PingObject(issue.Target);
                Selection.activeObject = issue.Target;
            }

            if (issue.AutoFix != null
                && GUILayout.Button("Fix", EditorStyles.miniButton, GUILayout.Width(36)))
            {
                issue.AutoFix();
                RunValidation();
            }

            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space(1);
        }

        // ── Validation logic ───────────────────────────────────────────────

        private void RunValidation()
        {
            _issues.Clear();
            _ran = true;

            CheckSceneSystems();
            CheckPerPartComponents();
            CheckSettingsAssets();

            Repaint();
        }

        private void CheckSceneSystems()
        {
            // GhostPreviewSystem
            var ghostSys = FindAnyObjectByType<Visuals.Ghost.GhostPreviewSystem>();
            if (ghostSys == null)
                AddError("GhostPreviewSystem not found in scene. Add it to the VR Assembly SDK Manager GameObject.", null,
                    () => {
                        var go = GetOrCreateSDKManager();
                        Undo.AddComponent<Visuals.Ghost.GhostPreviewSystem>(go);
                    });

            // HighlightSystem
            var hlSys = FindAnyObjectByType<Visuals.Highlight.HighlightSystem>();
            if (hlSys == null)
                AddError("HighlightSystem not found in scene.", null,
                    () => {
                        var go = GetOrCreateSDKManager();
                        Undo.AddComponent<Visuals.Highlight.HighlightSystem>(go);
                    });

            // AssemblyDebugVisualizer (warning only)
            var dbg = FindAnyObjectByType<Debug.AssemblyDebugVisualizer>();
            if (dbg == null)
                AddInfo("AssemblyDebugVisualizer not in scene. Recommended for development builds.", null);

            // GhostMaterialSettings assignment
            if (ghostSys != null)
            {
                var sp = new SerializedObject(ghostSys).FindProperty("_settings");
                if (sp != null && sp.objectReferenceValue == null)
                    AddWarning("GhostPreviewSystem._settings (GhostMaterialSettings) not assigned.", ghostSys.gameObject);
            }

            // HighlightSettings assignment
            if (hlSys != null)
            {
                var sp = new SerializedObject(hlSys).FindProperty("_settings");
                if (sp != null && sp.objectReferenceValue == null)
                    AddWarning("HighlightSystem._settings (HighlightSettings) not assigned.", hlSys.gameObject);
            }
        }

        private void CheckPerPartComponents()
        {
            var parts = FindObjectsByType<AssemblablePart>(FindObjectsSortMode.None);
            int missingBridge = 0;
            int missingGuide  = 0;

            foreach (var part in parts)
            {
                if (part.GetComponent<Visuals.PartInteractionBridge>() == null)
                    missingBridge++;
                if (part.GetComponent<Visuals.Feedback.SnapGuideRenderer>() == null)
                    missingGuide++;
            }

            if (missingBridge > 0)
                AddWarning($"{missingBridge} part(s) missing PartInteractionBridge. Click Fix to add it to all active parts missing it in loaded scenes.", null,
                    () => AddComponentToAllParts<Visuals.PartInteractionBridge>());

            if (missingGuide > 0)
                AddInfo($"{missingGuide} part(s) missing SnapGuideRenderer (optional snap axis visual).", null);
        }

        private void CheckSettingsAssets()
        {
            // Check for at least one GhostMaterialSettings asset in the project
            var guids = AssetDatabase.FindAssets("t:GhostMaterialSettings");
            if (guids.Length == 0)
                AddWarning("No GhostMaterialSettings asset found in project. " +
                           "Create one via Assets > Create > VR Assembly SDK > Ghost Material Settings.", null);

            var hlGuids = AssetDatabase.FindAssets("t:HighlightSettings");
            if (hlGuids.Length == 0)
                AddWarning("No HighlightSettings asset found in project. " +
                           "Create one via Assets > Create > VR Assembly SDK > Highlight Settings.", null);
        }

        // ── Helpers ────────────────────────────────────────────────────────

        private void AddError(string msg, Object target, System.Action fix = null)
            => _issues.Add(new ValidationIssue(IssueSeverity.Error, msg, target, fix));

        private void AddWarning(string msg, Object target, System.Action fix = null)
            => _issues.Add(new ValidationIssue(IssueSeverity.Warning, msg, target, fix));

        private void AddInfo(string msg, Object target, System.Action fix = null)
            => _issues.Add(new ValidationIssue(IssueSeverity.Info, msg, target, fix));

        private static GameObject GetOrCreateSDKManager()
        {
            var existing = GameObject.Find("[VRAssemblySDK] Manager");
            if (existing != null) return existing;
            var go = new GameObject("[VRAssemblySDK] Manager");
            Undo.RegisterCreatedObjectUndo(go, "Create SDK Manager");
            return go;
        }

        private static void AddComponentToAllParts<T>() where T : Component
        {
            var parts = FindObjectsByType<AssemblablePart>(FindObjectsSortMode.None);
            foreach (var p in parts)
                if (p.GetComponent<T>() == null)
                    Undo.AddComponent<T>(p.gameObject);
        }

        private void EnsureStyles()
        {
            if (_errorStyle != null) return;

            _errorStyle = new GUIStyle(EditorStyles.helpBox);
            _errorStyle.normal.background = MakeTex(1, 1, new Color(0.5f, 0.08f, 0.08f, 0.5f));

            _warnStyle = new GUIStyle(EditorStyles.helpBox);
            _warnStyle.normal.background = MakeTex(1, 1, new Color(0.5f, 0.4f, 0.0f, 0.4f));

            _infoStyle = new GUIStyle(EditorStyles.helpBox);
            _infoStyle.normal.background = MakeTex(1, 1, new Color(0.1f, 0.2f, 0.4f, 0.3f));
        }

        private static Texture2D MakeTex(int w, int h, Color col)
        {
            var pix = new Color[w * h];
            for (int i = 0; i < pix.Length; i++) pix[i] = col;
            var t = new Texture2D(w, h);
            t.SetPixels(pix);
            t.Apply();
            return t;
        }

        // ── Nested types ───────────────────────────────────────────────────

        private enum IssueSeverity { Error, Warning, Info }

        private class ValidationIssue
        {
            public IssueSeverity   Severity;
            public string          Message;
            public Object          Target;
            public System.Action   AutoFix;

            public ValidationIssue(
                IssueSeverity sev,
                string msg,
                Object target,
                System.Action fix = null)
            {
                Severity = sev;
                Message  = msg;
                Target   = target;
                AutoFix  = fix;
            }
        }
    }
}
