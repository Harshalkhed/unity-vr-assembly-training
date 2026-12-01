#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using VRAssemblySDK.Production.FBX;

namespace VRAssemblySDK.Editor.Windows
{
    /// <summary>
    /// Phase 5 — FBX Processing Wizard
    ///
    /// Opens via: Tools > VR Assembly SDK > FBX Processor
    ///
    /// Step-by-step wizard for processing raw industrial FBX imports:
    ///   1. Select the FBX root GameObject in the scene.
    ///   2. Configure processing options.
    ///   3. Review the detected sub-assembly suggestions.
    ///   4. Run the processing pipeline.
    ///   5. Processed prefab is saved to Assets/VRAssemblySDK/Processed/.
    /// </summary>
    public class FBXProcessorWindow : EditorWindow
    {
        [MenuItem("Tools/VR Assembly SDK/FBX Processor", priority = 201)]
        public static void Open()
        {
            var win = GetWindow<FBXProcessorWindow>("FBX Processor");
            win.minSize = new Vector2(420, 480);
        }

        // ── State ──────────────────────────────────────────────────────────

        private GameObject           _selectedRoot;
        private FBXProcessingOptions _options;
        private Vector2              _scroll;
        private List<FBXProcessingLayer.SubAssemblySuggestion> _suggestions;
        private bool                 _suggestionsExpanded = true;

        // ── GUI ────────────────────────────────────────────────────────────

        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            EditorGUILayout.LabelField("FBX Processing Wizard", EditorStyles.boldLabel);
            EditorGUILayout.Space(6);

            // ── Step 1: Select source ──────────────────────────────────────
            EditorGUILayout.LabelField("Step 1 — Select FBX Root", EditorStyles.boldLabel);
            _selectedRoot = (GameObject)EditorGUILayout.ObjectField(
                "FBX Root (scene)", _selectedRoot, typeof(GameObject), true);

            if (Selection.activeGameObject != null && _selectedRoot == null)
                _selectedRoot = Selection.activeGameObject;

            EditorGUILayout.Space(8);

            // ── Step 2: Options ────────────────────────────────────────────
            EditorGUILayout.LabelField("Step 2 — Processing Options", EditorStyles.boldLabel);
            _options = (FBXProcessingOptions)EditorGUILayout.ObjectField(
                "Options Asset", _options, typeof(FBXProcessingOptions), false);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Create Options Asset", EditorStyles.miniButton))
            {
                _options = ScriptableObject.CreateInstance<FBXProcessingOptions>();
                AssetDatabase.CreateAsset(_options,
                    "Assets/VRAssemblySDK/Data/FBXProcessingOptions.asset");
                AssetDatabase.SaveAssets();
            }
            EditorGUILayout.EndHorizontal();

            if (_options != null)
            {
                EditorGUI.indentLevel++;
                var so = new SerializedObject(_options);
                so.Update();
                var prop = so.GetIterator();
                prop.NextVisible(true);
                while (prop.NextVisible(false))
                    EditorGUILayout.PropertyField(prop, true);
                so.ApplyModifiedProperties();
                EditorGUI.indentLevel--;
            }

            EditorGUILayout.Space(8);

            // ── Step 3: Sub-assembly detection ─────────────────────────────
            EditorGUILayout.LabelField("Step 3 — Analyse Sub-assemblies", EditorStyles.boldLabel);

            GUI.enabled = _selectedRoot != null && _options != null;
            if (GUILayout.Button("Detect Sub-assemblies"))
                DetectSubAssemblies();
            GUI.enabled = true;

            if (_suggestions != null && _suggestions.Count > 0)
            {
                _suggestionsExpanded = EditorGUILayout.Foldout(
                    _suggestionsExpanded,
                    $"{_suggestions.Count} sub-assembly group(s) detected");

                if (_suggestionsExpanded)
                {
                    EditorGUI.indentLevel++;
                    foreach (var s in _suggestions)
                    {
                        EditorGUILayout.BeginHorizontal();
                        EditorGUILayout.LabelField(s.GroupName, GUILayout.Width(160));
                        EditorGUILayout.LabelField($"{s.Members.Count} parts", EditorStyles.miniLabel);
                        EditorGUILayout.EndHorizontal();
                    }
                    EditorGUI.indentLevel--;
                }
            }

            EditorGUILayout.Space(8);

            // ── Step 4: Process ────────────────────────────────────────────
            EditorGUILayout.LabelField("Step 4 — Process FBX", EditorStyles.boldLabel);

            GUI.enabled = _selectedRoot != null && _options != null;
            if (GUILayout.Button("Run Full Processing Pipeline"))
                RunProcessing();
            GUI.enabled = true;

            EditorGUILayout.EndScrollView();
        }

        // ── Actions ────────────────────────────────────────────────────────

        private void DetectSubAssemblies()
        {
            if (_selectedRoot == null || _options == null) return;
            _suggestions = FBXProcessingLayer.DetectSubAssemblies(
                _selectedRoot.transform,
                _options.groupingDistanceM);
            Repaint();
        }

        private void RunProcessing()
        {
            if (_selectedRoot == null || _options == null) return;

            var result = FBXProcessingLayer.ProcessFBXRoot(_selectedRoot, _options);
            if (result != null)
            {
                EditorGUIUtility.PingObject(result);
                EditorUtility.DisplayDialog(
                    "FBX Processing Complete",
                    $"Processed prefab saved:\nAssets/VRAssemblySDK/Processed/{result.name}.prefab\n\n" +
                    "Run the Assembly Setup Wizard on this prefab to generate part and socket components.",
                    "OK");
            }
        }
    }
}
#endif
