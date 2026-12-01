using UnityEngine;
using UnityEditor;
using VRAssemblySDK.Core;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Custom Inspector for <see cref="AssemblablePart"/>.
    ///
    /// SELF-SOCKET WORKFLOW
    ///   The socket is now a SIBLING of the part (named "<PartName>_socket"),
    ///   NOT a child. The "Select Socket" button searches the parent's children.
    ///
    /// EDIT MODE
    ///   • Draws default serialized fields
    ///   • Quick-select buttons for AttachPoint child and the sibling socket GO
    ///   • "Open Setup Wizard" shortcut button
    ///   • Scale health-check: warns if world-space max dimension is suspicious
    ///
    /// PLAY MODE
    ///   • Live state machine readout (current state, assembled, locked)
    ///   • Debug action buttons (Force Unlock for testing)
    ///   • Auto-refreshes at 10 Hz via EditorApplication.update
    /// </summary>
    [CustomEditor(typeof(AssemblablePart))]
    public class AssemblablePartEditor : UnityEditor.Editor
    {
        private AssemblablePart _target;
        private double          _lastRepaintTime;

        private void OnEnable()
        {
            _target = (AssemblablePart)target;
            EditorApplication.update += OnEditorUpdate;
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
        }

        private void OnEditorUpdate()
        {
            if (!Application.isPlaying) return;
            if (EditorApplication.timeSinceStartup - _lastRepaintTime < 0.1) return;
            _lastRepaintTime = EditorApplication.timeSinceStartup;
            Repaint();
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            DrawDefaultInspector();

            EditorGUILayout.Space(6);

            if (Application.isPlaying)
                DrawPlayModePanel();
            else
                DrawEditModePanel();

            serializedObject.ApplyModifiedProperties();

            if (GUI.changed)
                EditorUtility.SetDirty(target);
        }

        // ── Edit-mode panel ───────────────────────────────────────────────────

        private void DrawEditModePanel()
        {
            DrawSectionHeader("Quick Navigation");

            EditorGUILayout.BeginHorizontal();

            // AttachPoint is a CHILD of the part
            if (GUILayout.Button("Select AttachPoint"))
                SelectChild("AttachPoint", "AttachPoint not found. Run Setup Wizard to generate it.");

            // Socket is a SIBLING of the part (named "<PartName>_socket")
            if (GUILayout.Button("Select Socket"))
                SelectSiblingSocket();

            EditorGUILayout.EndHorizontal();

            if (GUILayout.Button("Open Setup Wizard"))
                AssemblySetupWizard.OpenSetupWizard();

            EditorGUILayout.Space(4);
            DrawScaleHealthCheck();
        }

        private void DrawScaleHealthCheck()
        {
            var renderers = _target.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return;

            Bounds combined = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                combined.Encapsulate(renderers[i].bounds);

            float maxDim = Mathf.Max(combined.size.x, combined.size.y, combined.size.z);

            if (maxDim < 0.001f)
                EditorGUILayout.HelpBox(
                    $"Part is very small ({maxDim * 1000f:F2} mm max). " +
                    "CAD imports in millimetres need Scale Factor = 0.001.",
                    MessageType.Warning);
            else if (maxDim > 50f)
                EditorGUILayout.HelpBox(
                    $"Part is very large ({maxDim:F1} m max). " +
                    "Verify the model's import scale.",
                    MessageType.Warning);
        }

        // ── Play-mode panel ───────────────────────────────────────────────────

        private void DrawPlayModePanel()
        {
            DrawSectionHeader("Runtime State");

            EditorGUI.BeginDisabledGroup(true);
            EditorGUILayout.EnumPopup(
                new GUIContent("Current State", "Live state-machine state."),
                _target.CurrentState);
            EditorGUILayout.Toggle(
                new GUIContent("Is Assembled", "True once the part has snapped."),
                _target.IsAssembled);
            EditorGUILayout.Toggle(
                new GUIContent("Is Locked", "True when grab is disabled post-snap."),
                _target.IsLocked);
            EditorGUI.EndDisabledGroup();

            EditorGUILayout.Space(4);
            DrawSectionHeader("Debug Actions");

            using (new EditorGUI.DisabledGroupScope(!_target.IsLocked))
            {
                if (GUILayout.Button(new GUIContent(
                    "Force Unlock",
                    "Re-enables grabbing and sets Rigidbody non-kinematic. " +
                    "Useful for resetting during in-editor testing.")))
                {
                    _target.OnPartUnlocked();
                }
            }
        }

        // ── Navigation helpers ────────────────────────────────────────────────

        /// <summary>
        /// Selects a direct child of this part by name.
        /// </summary>
        private void SelectChild(string childName, string missingMessage)
        {
            Transform child = _target.transform.Find(childName);
            if (child != null)
            {
                Selection.activeGameObject = child.gameObject;
                EditorGUIUtility.PingObject(child.gameObject);
            }
            else
            {
                EditorUtility.DisplayDialog("VR Assembly SDK", missingMessage, "OK");
            }
        }

        /// <summary>
        /// Finds the self-socket sibling: a GameObject named "<PartName>_socket"
        /// that lives under the same parent as this part (the assembly root).
        /// </summary>
        private void SelectSiblingSocket()
        {
            string expectedName = _target.gameObject.name + "_socket";
            Transform parent    = _target.transform.parent;

            if (parent == null)
            {
                EditorUtility.DisplayDialog("VR Assembly SDK",
                    "This part has no parent — cannot locate sibling socket.", "OK");
                return;
            }

            Transform socketSibling = parent.Find(expectedName);
            if (socketSibling != null)
            {
                Selection.activeGameObject = socketSibling.gameObject;
                EditorGUIUtility.PingObject(socketSibling.gameObject);
            }
            else
            {
                EditorUtility.DisplayDialog("VR Assembly SDK",
                    $"Socket sibling '{expectedName}' not found under '{parent.name}'.\n" +
                    "Run the Setup Wizard to generate it.", "OK");
            }
        }

        private static void DrawSectionHeader(string label)
        {
            EditorGUILayout.Space(2);
            Rect r = EditorGUILayout.GetControlRect(false, 1);
            EditorGUI.DrawRect(r, new Color(0.4f, 0.4f, 0.4f, 0.4f));
            EditorGUILayout.Space(2);
            EditorGUILayout.LabelField(label, EditorStyles.miniBoldLabel);
        }
    }
}
