using System.IO;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using System;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Main entry point for the VR Assembly SDK Editor automation pipeline.
    ///
    /// ACCESS
    ///   Tools > VR Assembly SDK > Setup Selected Model
    ///
    /// PIPELINE (self-socket workflow — 5 stages, all undoable)
    ///   1  HierarchyParser          Discovers step parts under the selected root
    ///   2  ColliderGenerator        Adds physical collider to part + creates self-socket GO
    ///                               (invisible duplicate at same transform, trigger collider)
    ///   3  AssemblyDefinitionBuilder Writes SO assets; wires grab (Meta Hands or XRI) + AttachPoint
    ///                               on part; wires AssemblySocket + SnapTransform (+ backend snap) on socket GO
    ///   4  SetupValidator           Reports errors / warnings
    ///
    /// SELF-SOCKET WORKFLOW
    ///   For each step in the hierarchy the tool:
    ///     • Adds BoxCollider (non-trigger) + Rigidbody (kinematic) + the grab component for
    ///       the chosen Interaction Backend (Meta Hands: Grabbable + hand grab + SnapInteractor +
    ///       ISDKPartBackend; XRI: XRGrabInteractable, layer mask Default | Steps) to the step GO.
    ///     • Creates "<StepName>_socket" sibling GO at the SAME world transform.
    ///       No materials (invisible). Trigger BoxCollider. Layer = Steps only.
    ///       Has AssemblySocket + SnapTransform child wired to accept only this step.
    ///     • Creates "AttachPoint" empty child on the step GO (grab/snap alignment point).
    ///
    /// LAYER SETUP (must be done ONCE in Project Settings > Tags and Layers)
    ///   Create a layer named "Steps" (or whatever you set in StepsLayerName below).
    ///   In the Physics Layer Collision Matrix:
    ///     • Default  ↔ Steps : enabled   (parts can be detected by sockets)
    ///     • Steps    ↔ Steps : disabled  (sockets don't trigger each other)
    /// </summary>
    public class AssemblySetupWizard : EditorWindow
    {
        [MenuItem("Tools/VR Assembly SDK/Setup Selected Model %#s", priority = 100)]
        public static void OpenSetupWizard()
        {
            var win     = GetWindow<AssemblySetupWizard>(false, "VR Assembly Setup");
            win.minSize = new Vector2(440, 580);
            win.Show();
        }

        [MenuItem("Tools/VR Assembly SDK/Setup Selected Model %#s", validate = true)]
        private static bool CanOpenWizard() => true;

        [MenuItem("Tools/VR Assembly SDK/Validate Scene", priority = 101)]
        public static void ValidateOnly()
        {
            var go = Selection.activeGameObject;
            if (go == null)
            {
                EditorUtility.DisplayDialog("VR Assembly SDK",
                    "Select a model root in the Hierarchy first.", "OK");
                return;
            }

            var ctx = CreateContext(go, new SetupSettings { AssemblyID = SanitiseName(go.name) });
            HierarchyParser.Parse(ctx);
            SetupValidator.Validate(ctx);
            ValidationReportWindow.Open(ctx.Issues, ctx.Log);
        }

        // ── Window state ──────────────────────────────────────────────────────

        private SetupSettings _settings   = new();
        private SetupContext  _lastContext;
        private Vector2       _mainScroll;
        private bool          _showAdvanced;
        private bool          _showLog;

        private bool HasSelection => Selection.activeGameObject != null;

        private void OnEnable()
        {
            if (Selection.activeGameObject != null && string.IsNullOrEmpty(_settings.AssemblyID))
                _settings.AssemblyID = SanitiseName(Selection.activeGameObject.name);
        }

        private void OnSelectionChange()
        {
            if (Selection.activeGameObject != null)
                _settings.AssemblyID = SanitiseName(Selection.activeGameObject.name);
            Repaint();
        }

        // ── OnGUI ─────────────────────────────────────────────────────────────

        private void OnGUI()
        {
            _mainScroll = EditorGUILayout.BeginScrollView(_mainScroll);

            DrawBanner();
            DrawSelectionRow();
            DrawDivider();
            DrawCoreSettings();
            DrawDivider();
            DrawAdvancedSettings();
            DrawDivider();
            DrawLayerHelp();
            DrawDivider();
            DrawActionButtons();

            if (_lastContext != null)
            {
                DrawDivider();
                DrawRunSummary();
            }

            EditorGUILayout.EndScrollView();
        }

        // ── Sections ──────────────────────────────────────────────────────────

        private void DrawBanner()
        {
            EditorGUILayout.Space(6);
            var titleStyle = new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize  = 14,
                alignment = TextAnchor.MiddleCenter
            };
            EditorGUILayout.LabelField("⚙  VR Assembly SDK", titleStyle);
            EditorGUILayout.LabelField(
                "Self-socket workflow — each step gets its own snap socket",
                EditorStyles.centeredGreyMiniLabel);
            EditorGUILayout.Space(4);
        }

        private void DrawSelectionRow()
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Selected Root:", EditorStyles.boldLabel, GUILayout.Width(102));

            var go = Selection.activeGameObject;
            if (go == null)
                EditorGUILayout.LabelField("— select a model root in the Hierarchy —", EditorStyles.helpBox);
            else
            {
                EditorGUILayout.LabelField(go.name, EditorStyles.boldLabel);
                if (GUILayout.Button("Ping", GUILayout.Width(42)))
                    EditorGUIUtility.PingObject(go);
            }
            EditorGUILayout.EndHorizontal();
        }

        private void DrawCoreSettings()
        {
            EditorGUILayout.LabelField("Assembly Settings", EditorStyles.boldLabel);
            EditorGUI.indentLevel++;

            _settings.AssemblyID = EditorGUILayout.TextField(
                new GUIContent("Assembly ID", "Unique key for asset file names and runtime lookups."),
                _settings.AssemblyID);

            _settings.DisplayName = EditorGUILayout.TextField(
                new GUIContent("Display Name", "Human-readable label shown in UI and Inspector."),
                _settings.DisplayName);

            _settings.AssemblyMode = (AssemblyMode)EditorGUILayout.EnumPopup(
                new GUIContent("Mode",
                    "Ordered: parts must be placed in step sequence.\n" +
                    "Free: any part can be placed in any order."),
                _settings.AssemblyMode);

            _settings.SnapDistance = EditorGUILayout.Slider(
                new GUIContent("Snap Distance", "Radius (metres) within which a part snaps to its socket."),
                _settings.SnapDistance, 0.005f, 0.25f);

            _settings.OutputFolderPath = EditorGUILayout.TextField(
                new GUIContent("Output Folder", "Root folder for generated ScriptableObject assets."),
                _settings.OutputFolderPath);

            EditorGUI.indentLevel--;
        }

        private void DrawAdvancedSettings()
        {
            _showAdvanced = EditorGUILayout.Foldout(_showAdvanced, "Advanced Settings",
                toggleOnLabelClick: true, EditorStyles.foldoutHeader);

            if (!_showAdvanced) return;

            EditorGUI.indentLevel++;

            EditorGUILayout.Space(2);
            EditorGUILayout.LabelField("Colliders", EditorStyles.miniBoldLabel);

            _settings.ColliderMode = (ColliderGenerationMode)EditorGUILayout.EnumPopup(
                new GUIContent("Generation Mode", "Auto selects the best fit based on mesh aspect ratios."),
                _settings.ColliderMode);

            _settings.GenerateTriggerColliders = EditorGUILayout.Toggle(
                new GUIContent("Generate Sockets",
                    "Creates an invisible self-socket sibling for each part at the same world position."),
                _settings.GenerateTriggerColliders);

            EditorGUILayout.Space(2);
            EditorGUILayout.LabelField("Rigidbody", EditorStyles.miniBoldLabel);

            _settings.StartKinematic = EditorGUILayout.Toggle(
                new GUIContent("Start Kinematic",
                    "Rigidbody.isKinematic = true at setup time. Required for stable VR grabbing.\n" +
                    "The SDK sets isKinematic = false when the part is grabbed, and true again when snapped."),
                _settings.StartKinematic);

            EditorGUILayout.Space(2);
            EditorGUILayout.LabelField("Interaction Layers", EditorStyles.miniBoldLabel);

            _settings.StepsLayerName = EditorGUILayout.TextField(
                new GUIContent("Steps Layer Name",
                    "Name of the Unity physics layer used for step parts.\n" +
                    "Parts use Default | Steps. Sockets use Steps only.\n" +
                    "Create this layer in Project Settings > Tags and Layers first."),
                _settings.StepsLayerName);

            EditorGUILayout.Space(2);
            EditorGUILayout.LabelField("Assembly Behaviour", EditorStyles.miniBoldLabel);

            _settings.LockOnSnap = EditorGUILayout.Toggle(
                new GUIContent("Lock On Snap",
                    "When ticked (default), a snapped part is permanently fixed in place: " +
                    "grab disabled, physics frozen, parented to the socket. " +
                    "Untick only if parts must be removable after placement."),
                _settings.LockOnSnap);

            _settings.GenerateMaintenanceProcedure = EditorGUILayout.Toggle(
                new GUIContent("Maintenance Procedure",
                    "Start assembled; generate Remove steps (reverse order) then " +
                    "Install steps (forward order) — disassemble, service, reassemble. " +
                    "E.g. air-filter change: remove bolt/cover/filter, refit filter/cover/bolt."),
                _settings.GenerateMaintenanceProcedure);

            _settings.AddXRComponents = EditorGUILayout.Toggle(
                new GUIContent("Add XR Components",
                    "Adds the grab components (on parts) and snap components (on sockets) for the " +
                    "interaction backend below, and wires AttachPoint on each part."),
                _settings.AddXRComponents);

            using (new EditorGUI.DisabledScope(!_settings.AddXRComponents))
            {
                _settings.InteractionBackend = (InteractionBackendKind)EditorGUILayout.EnumPopup(
                    new GUIContent("Interaction Backend",
                        "Meta Hands: Meta Interaction SDK hand tracking, no controllers (the default when the " +
                        "Meta SDK is installed). XRI: XR Interaction Toolkit."),
                    _settings.InteractionBackend);

                if (_settings.AddXRComponents &&
                    _settings.InteractionBackend == InteractionBackendKind.MetaHands &&
                    !InteractionSetup.MetaHandsAvailable)
                    EditorGUILayout.HelpBox("Meta Hands needs the Meta Interaction SDK " +
                                            "(com.meta.xr.sdk.interaction.ovr). Install it or choose XRI.",
                                            MessageType.Error);
            }

            EditorGUI.indentLevel--;
        }

        private void DrawLayerHelp()
        {
            EditorGUILayout.HelpBox(
                "Layer setup (once per project):\n" +
                "1. Project Settings > Tags and Layers → add \"Steps\" layer.\n" +
                "2. Edit > Project Settings > Physics > Layer Collision Matrix:\n" +
                "   • Default ↔ Steps : ON   (part trigger detected by socket)\n" +
                "   • Steps   ↔ Steps : OFF  (sockets don't trigger each other)\n" +
                "3. On each XRGrabInteractable:\n" +
                "   Interaction Layer Mask = Default | Steps\n" +
                "   (already set automatically by this tool)\n" +
                "On each socket's XRSimpleInteractable or collider:\n" +
                "   Interaction Layer Mask = Steps only\n" +
                "   (also set automatically)",
                MessageType.Info);
        }

        private void DrawActionButtons()
        {
            if (!HasSelection)
            {
                EditorGUILayout.HelpBox("Select the root GameObject of your model in the Hierarchy.",
                    MessageType.Warning);
                return;
            }

            EditorGUILayout.BeginHorizontal();

            if (GUILayout.Button("Analyze Only", GUILayout.Height(32)))
                RunAnalysis();

            var oldColor = GUI.backgroundColor;
            GUI.backgroundColor = new Color(0.4f, 0.8f, 0.4f);

            if (GUILayout.Button("Run Full Setup", GUILayout.Height(32)))
                RunFullSetup();

            GUI.backgroundColor = oldColor;

            EditorGUILayout.EndHorizontal();
        }

        private void DrawRunSummary()
        {
            var ctx = _lastContext;

            EditorGUILayout.LabelField("Last Run", EditorStyles.boldLabel);

            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField($"Parts: {ctx.Parts.Count}", GUILayout.Width(90));
            EditorGUILayout.LabelField($"Self-sockets: {ctx.Parts.Count}", GUILayout.Width(150));
            EditorGUILayout.EndHorizontal();

            int errors   = CountBySeverity(ctx, ValidationIssue.Severity.Error);
            int warnings = CountBySeverity(ctx, ValidationIssue.Severity.Warning);

            if (errors > 0)
                EditorGUILayout.HelpBox(
                    $"{errors} error(s), {warnings} warning(s) — open Validation Report.",
                    MessageType.Error);
            else if (warnings > 0)
                EditorGUILayout.HelpBox(
                    $"Setup complete — {warnings} warning(s). Review recommended.",
                    MessageType.Warning);
            else if (ctx.CreatedDefinition != null)
                EditorGUILayout.HelpBox("Setup complete — no issues.", MessageType.Info);

            EditorGUILayout.BeginHorizontal();

            if (GUILayout.Button("Validation Report"))
                ValidationReportWindow.Open(ctx.Issues, ctx.Log);

            if (ctx.CreatedDefinition != null && GUILayout.Button("Ping Definition"))
                EditorGUIUtility.PingObject(ctx.CreatedDefinition);

            EditorGUILayout.EndHorizontal();

            _showLog = EditorGUILayout.Foldout(
                _showLog, $"Pipeline Log ({ctx.Log.Count} lines)", toggleOnLabelClick: true);

            if (_showLog)
            {
                var mono = new GUIStyle(EditorStyles.miniLabel) { wordWrap = true };
                var errStyle = new GUIStyle(mono)
                    { normal = { textColor = new Color(0.9f, 0.3f, 0.3f) } };

                using var sv = new EditorGUILayout.ScrollViewScope(Vector2.zero, GUILayout.MaxHeight(180));

                foreach (var line in ctx.Log)
                    EditorGUILayout.LabelField(line, mono);
                foreach (var err in ctx.Errors)
                    EditorGUILayout.LabelField(err, errStyle);
            }
        }

        // ── Pipeline execution ────────────────────────────────────────────────

        private void RunAnalysis()
        {
            var go = Selection.activeGameObject;
            if (!CheckPreconditions(go)) return;

            var ctx = CreateContext(go, _settings);
            HierarchyParser.Parse(ctx);
            _lastContext = ctx;

            ctx.AddLog($"Analysis complete: {ctx.Parts.Count} part(s) detected. No scene changes made.");
            Repaint();
        }

        private void RunFullSetup()
        {
            var go = Selection.activeGameObject;
            if (!CheckPreconditions(go)) return;
            if (!EnsureOutputFolder())    return;

            var ctx = CreateContext(go, _settings);
            _lastContext = ctx;

            bool success = false;
            try
            {
                // Stage 1: parse hierarchy
                Step(ctx, "Parsing hierarchy…",      0.00f, () => HierarchyParser.Parse(ctx));
                // Stage 2: physical colliders + self-socket GOs created
                Step(ctx, "Generating colliders…",   0.25f, () => ColliderGenerator.Generate(ctx));
                // Stage 3: wire everything (XRGrab, AttachPoint, AssemblySocket, SnapTransform)
                Step(ctx, "Building definition…",    0.60f, () => AssemblyDefinitionBuilder.Build(ctx));
                // Stage 4: validate
                Step(ctx, "Validating setup…",       0.90f, () => SetupValidator.Validate(ctx));
                success = true;
            }
            catch (Exception ex)
            {
                ctx.AddError($"Pipeline exception: {ex.Message}\n{ex.StackTrace}");
                SDKLog.Exception(ex);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            if (success)
            {
                EditorSceneManager.MarkSceneDirty(go.scene);
                ctx.AddLog("Full setup complete.");
            }

            Repaint();

            if (ctx.HasErrors)
                ValidationReportWindow.Open(ctx.Issues, ctx.Log);
        }

        private static void Step(SetupContext ctx, string label, float progress, Action action)
        {
            EditorUtility.DisplayProgressBar("VR Assembly SDK", label, progress);
            action();
        }

        // ── Guards ────────────────────────────────────────────────────────────

        private bool CheckPreconditions(GameObject go)
        {
            if (go == null)
            {
                EditorUtility.DisplayDialog("VR Assembly SDK",
                    "No GameObject selected. Select the root of your model.", "OK");
                return false;
            }
            if (string.IsNullOrWhiteSpace(_settings.AssemblyID))
            {
                EditorUtility.DisplayDialog("VR Assembly SDK",
                    "Assembly ID cannot be empty.", "OK");
                return false;
            }
            return true;
        }

        private bool EnsureOutputFolder()
        {
            if (AssetDatabase.IsValidFolder(_settings.OutputFolderPath)) return true;

            bool create = EditorUtility.DisplayDialog(
                "VR Assembly SDK",
                $"Output folder '{_settings.OutputFolderPath}' does not exist.\nCreate it?",
                "Create", "Cancel");

            if (!create) return false;

            Directory.CreateDirectory(_settings.OutputFolderPath);
            AssetDatabase.Refresh();
            return true;
        }

        // ── Utilities ─────────────────────────────────────────────────────────

        private static SetupContext CreateContext(GameObject go, SetupSettings settings) =>
            new SetupContext { RootObject = go, Settings = settings };

        private static int CountBySeverity(SetupContext ctx, ValidationIssue.Severity level)
        {
            int n = 0;
            foreach (var i in ctx.Issues)
                if (i.Level == level) n++;
            return n;
        }

        private static string SanitiseName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "Assembly_001";
            var sb = new System.Text.StringBuilder(raw.Length);
            foreach (char c in raw)
                sb.Append(char.IsLetterOrDigit(c) ? c : '_');
            return sb.ToString().Trim('_');
        }

        private static void DrawDivider()
        {
            EditorGUILayout.Space(3);
            Rect r = EditorGUILayout.GetControlRect(false, 1);
            EditorGUI.DrawRect(r, new Color(0.35f, 0.35f, 0.35f, 0.55f));
            EditorGUILayout.Space(3);
        }
    }
}
