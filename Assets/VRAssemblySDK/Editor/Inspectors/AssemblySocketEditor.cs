using UnityEngine;
using UnityEditor;
using VRAssemblySDK.Core;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Custom Inspector for <see cref="AssemblySocket"/>.
    ///
    /// SELF-SOCKET WORKFLOW
    ///   The socket is a SIBLING of its associated part (same parent = assembly root).
    ///   "Select Owner Part" now searches the parent's children for the matching
    ///   AssemblablePart (by stripping the "_socket" suffix from this GO's name).
    ///
    /// EDIT MODE
    ///   • Default field display
    ///   • Inline summary of socket ID and accepted part ID
    ///   • One-click navigation to SnapTransform child and owner part sibling
    ///
    /// PLAY MODE
    ///   • Live occupancy and enable state readout (auto-refreshes at 10 Hz)
    ///   • Debug actions: Force Release, Enable / Disable Socket
    /// </summary>
    [CustomEditor(typeof(AssemblySocket))]
    public class AssemblySocketEditor : UnityEditor.Editor
    {
        private AssemblySocket _target;
        private double         _lastRepaintTime;

        private void OnEnable()
        {
            _target = (AssemblySocket)target;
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
            if (_target.SocketData != null)
            {
                string accepts = string.IsNullOrEmpty(_target.AcceptsPartID)
                               ? "(any part)"
                               : _target.AcceptsPartID;

                EditorGUILayout.HelpBox(
                    $"Socket ID:   {_target.SocketID}\n" +
                    $"Accepts:     {accepts}",
                    MessageType.Info);
            }
            else
            {
                EditorGUILayout.HelpBox(
                    "No AssemblySocketData assigned. " +
                    "Run the Setup Wizard to auto-generate socket data.",
                    MessageType.Warning);
            }

            DrawSectionHeader("Navigation");

            EditorGUILayout.BeginHorizontal();

            if (GUILayout.Button("Select SnapTransform"))
            {
                if (_target.SnapTransform != null)
                {
                    Selection.activeGameObject = _target.SnapTransform.gameObject;
                    EditorGUIUtility.PingObject(_target.SnapTransform.gameObject);
                }
                else
                {
                    EditorUtility.DisplayDialog("VR Assembly SDK",
                        "SnapTransform is not assigned. Run Setup Wizard to generate it.", "OK");
                }
            }

            if (GUILayout.Button("Select Owner Part"))
                SelectOwnerPartSibling();

            EditorGUILayout.EndHorizontal();
        }

        // ── Play-mode panel ───────────────────────────────────────────────────

        private void DrawPlayModePanel()
        {
            DrawSectionHeader("Runtime State");

            EditorGUI.BeginDisabledGroup(true);
            EditorGUILayout.Toggle(
                new GUIContent("Is Occupied", "True when a part has been snapped into this socket."),
                _target.IsOccupied);
            EditorGUILayout.Toggle(
                new GUIContent("Is Enabled", "False when gated by the AssemblySessionManager."),
                _target.IsEnabled);
            EditorGUI.EndDisabledGroup();

            EditorGUILayout.Space(4);
            DrawSectionHeader("Debug Actions");

            EditorGUILayout.BeginHorizontal();

            using (new EditorGUI.DisabledGroupScope(!_target.IsOccupied))
            {
                if (GUILayout.Button(new GUIContent(
                    "Force Release",
                    "Detaches the currently snapped part and re-enables it for grabbing.")))
                {
                    _target.ReleasePart();
                }
            }

            using (new EditorGUI.DisabledGroupScope(_target.IsEnabled))
            {
                if (GUILayout.Button(new GUIContent("Enable",
                    "Manually enables this socket, overriding session gating.")))
                {
                    _target.SetEnabled(true);
                }
            }

            using (new EditorGUI.DisabledGroupScope(!_target.IsEnabled))
            {
                if (GUILayout.Button(new GUIContent("Disable",
                    "Manually disables this socket so it cannot accept parts.")))
                {
                    _target.SetEnabled(false);
                }
            }

            EditorGUILayout.EndHorizontal();
        }

        // ── Scene gizmo in Edit mode ──────────────────────────────────────────

        private void OnSceneGUI()
        {
            if (Application.isPlaying) return;
            if (_target.SnapTransform == null) return;

            Handles.color = new Color(0.2f, 0.8f, 1f, 0.5f);
            Handles.DrawWireDisc(
                _target.SnapTransform.position,
                _target.SnapTransform.forward,
                _target.SocketData != null ? _target.SocketData.snapDistance : 0.05f);

            Handles.Label(
                _target.SnapTransform.position + Vector3.up * 0.06f,
                _target.SocketID,
                EditorStyles.miniLabel);
        }

        // ── Navigation helpers ────────────────────────────────────────────────

        /// <summary>
        /// The socket is a sibling named "{PartName}_socket".
        /// The owner part is therefore the sibling named "{PartName}" —
        /// i.e. this GO's name with "_socket" stripped.
        /// We search the parent's immediate children for an AssemblablePart
        /// whose gameObject.name matches.
        /// </summary>
        private void SelectOwnerPartSibling()
        {
            Transform parent = _target.transform.parent;
            if (parent == null)
            {
                EditorUtility.DisplayDialog("VR Assembly SDK",
                    "This socket has no parent — cannot locate the owner part.", "OK");
                return;
            }

            // Strip "_socket" suffix to get the expected part name
            string socketName = _target.gameObject.name;
            string expectedPartName = socketName.EndsWith("_socket")
                ? socketName.Substring(0, socketName.Length - "_socket".Length)
                : socketName;   // fallback: same name

            // Search siblings for an AssemblablePart with that name
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform sibling = parent.GetChild(i);
                if (sibling == _target.transform) continue;
                if (sibling.gameObject.name != expectedPartName) continue;

                var part = sibling.GetComponent<AssemblablePart>();
                if (part != null)
                {
                    Selection.activeGameObject = part.gameObject;
                    EditorGUIUtility.PingObject(part.gameObject);
                    return;
                }
            }

            // Fallback: any sibling with AssemblablePart
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform sibling = parent.GetChild(i);
                if (sibling == _target.transform) continue;

                var part = sibling.GetComponent<AssemblablePart>();
                if (part != null)
                {
                    Selection.activeGameObject = part.gameObject;
                    EditorGUIUtility.PingObject(part.gameObject);
                    return;
                }
            }

            EditorUtility.DisplayDialog("VR Assembly SDK",
                $"Could not find owner part '{expectedPartName}' under '{parent.name}'.", "OK");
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
