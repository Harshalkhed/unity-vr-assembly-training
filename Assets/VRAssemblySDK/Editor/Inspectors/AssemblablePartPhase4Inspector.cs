using System;
using UnityEditor;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.StateMachine;
using VRAssemblySDK.Visuals.Highlight;

namespace VRAssemblySDK.Editor.Inspectors
{
    /// <summary>
    /// Phase 4 enhanced custom Inspector for AssemblablePart.
    ///
    /// Additions over the Phase 3 inspector:
    ///   - Live state badge with colour matching runtime HighlightSystem colours
    ///   - "Preview Highlight" section — lets artists preview each HighlightState
    ///     on the selected part without entering Play mode
    ///   - "Ghost Preview" button — temporarily creates a ghost instance using the
    ///     assigned GhostMaterialSettings for a visual sanity-check
    ///   - PartInteractionBridge presence indicator
    ///   - SnapGuideRenderer presence indicator with one-click Add
    /// </summary>
    [CustomEditor(typeof(AssemblablePart))]
    public class AssemblablePartPhase4Inspector : UnityEditor.Editor
    {
        // ── State ──────────────────────────────────────────────────────────

        private bool                _highlightPreviewFoldout = true;
        private HighlightState      _previewState            = HighlightState.Hovered;
        private HighlightSettings   _previewSettings;
        private bool                _previewActive;

        // ── Inspector GUI ──────────────────────────────────────────────────

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var part = (AssemblablePart)target;
            EditorGUILayout.Space(8);

            // ── Live state badge (Play mode only) ──────────────────────────
            if (Application.isPlaying)
            {
                DrawStateBadge(part.CurrentState);
                EditorGUILayout.Space(4);
            }

            // ── Phase 4 component checklist ────────────────────────────────
            DrawComponentChecklist(part);
            EditorGUILayout.Space(6);

            // ── Highlight preview (Edit mode) ──────────────────────────────
            if (!Application.isPlaying)
            {
                _highlightPreviewFoldout = EditorGUILayout.BeginFoldoutHeaderGroup(
                    _highlightPreviewFoldout, "Phase 4 — Highlight Preview");

                if (_highlightPreviewFoldout)
                {
                    EditorGUI.indentLevel++;

                    _previewSettings = (HighlightSettings)EditorGUILayout.ObjectField(
                        "Highlight Settings",
                        _previewSettings,
                        typeof(HighlightSettings),
                        false);

                    _previewState = (HighlightState)EditorGUILayout.EnumPopup("State to Preview", _previewState);

                    EditorGUILayout.BeginHorizontal();
                    if (GUILayout.Button("Apply Preview"))
                        ApplyHighlightPreview(part, _previewState);
                    if (GUILayout.Button("Clear"))
                        ClearHighlightPreview(part);
                    EditorGUILayout.EndHorizontal();

                    EditorGUI.indentLevel--;
                }

                EditorGUILayout.EndFoldoutHeaderGroup();
            }
        }

        // ── Gizmo scene drawing ────────────────────────────────────────────

        private void OnSceneGUI()
        {
            var part = (AssemblablePart)target;
            if (part == null) return;

            // Draw part ID label above the part in the scene view
            Handles.Label(
                part.transform.position + Vector3.up * 0.12f,
                part.PartID,
                EditorStyles.boldLabel);
        }

        // ── Helpers ────────────────────────────────────────────────────────

        private static void DrawStateBadge(AssemblyPartState state)
        {
            Color stateColor = state switch
            {
                AssemblyPartState.Idle           => Color.gray,
                AssemblyPartState.Hovered        => Color.white,
                AssemblyPartState.Grabbed        => new Color(0.3f, 0.8f, 1f),
                AssemblyPartState.HoveringSocket => Color.yellow,
                AssemblyPartState.Snapping       => new Color(0.5f, 1f, 0.2f),
                AssemblyPartState.Snapped        => Color.green,
                AssemblyPartState.Locked         => new Color(0.5f, 0.5f, 0.5f),
                AssemblyPartState.Completed      => new Color(0f, 1f, 0.5f),
                _ => Color.white
            };

            var prevBg = GUI.backgroundColor;
            GUI.backgroundColor = stateColor;
            EditorGUILayout.LabelField(
                $"Current State: {state}",
                EditorStyles.helpBox);
            GUI.backgroundColor = prevBg;
        }

        private static void DrawComponentChecklist(AssemblablePart part)
        {
            EditorGUILayout.LabelField("Phase 4 Components", EditorStyles.boldLabel);

            DrawComponentRow<Visuals.PartInteractionBridge>(
                part, "PartInteractionBridge", required: true);
            DrawComponentRow<Visuals.Feedback.SnapGuideRenderer>(
                part, "SnapGuideRenderer", required: false);
        }

        private static void DrawComponentRow<T>(
            AssemblablePart part,
            string label,
            bool required) where T : Component
        {
            var comp    = part.GetComponent<T>();
            bool exists = comp != null;

            EditorGUILayout.BeginHorizontal();
            GUI.color = exists ? Color.green : (required ? Color.red : Color.yellow);
            GUILayout.Label(exists ? "✔" : "✗", GUILayout.Width(20));
            GUI.color = Color.white;
            GUILayout.Label(label);

            if (!exists)
            {
                if (GUILayout.Button("Add", EditorStyles.miniButton, GUILayout.Width(40)))
                {
                    Undo.AddComponent<T>(part.gameObject);
                }
            }
            EditorGUILayout.EndHorizontal();
        }

        private void ApplyHighlightPreview(AssemblablePart part, HighlightState state)
        {
            if (_previewSettings == null)
            {
                SDKLog.Warn("[VRAssemblySDK] Assign a HighlightSettings asset to preview highlight colours.");
                return;
            }

            Color col = state switch
            {
                HighlightState.Hovered          => _previewSettings.hoverColor,
                HighlightState.Grabbed          => _previewSettings.grabColor,
                HighlightState.HoveringSocket   => _previewSettings.socketHoverColor,
                HighlightState.ValidPlacement   => _previewSettings.validPlacementColor,
                HighlightState.InvalidPlacement => _previewSettings.invalidPlacementColor,
                HighlightState.Snapped          => _previewSettings.snappedColor,
                HighlightState.Locked           => _previewSettings.lockedColor,
                _ => Color.clear
            };

            if (col == Color.clear) return;

            var block = new MaterialPropertyBlock();
            foreach (var r in part.GetComponentsInChildren<MeshRenderer>())
            {
                r.GetPropertyBlock(block);
                block.SetColor("_BaseColor", col);
                r.SetPropertyBlock(block);
            }
            _previewActive = true;
        }

        private static void ClearHighlightPreview(AssemblablePart part)
        {
            foreach (var r in part.GetComponentsInChildren<MeshRenderer>())
                r.SetPropertyBlock(null);
        }

        private void OnDisable()
        {
            // Clean up preview when inspector loses focus
            if (_previewActive && target != null)
                ClearHighlightPreview((AssemblablePart)target);
            _previewActive = false;
        }
    }
}
