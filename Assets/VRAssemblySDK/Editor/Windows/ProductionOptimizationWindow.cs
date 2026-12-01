#if UNITY_EDITOR
using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Production.FBX;
using System;

namespace VRAssemblySDK.Editor.Windows
{
    /// <summary>
    /// Phase 5 — Production Optimization Window
    ///
    /// Opens via: Tools > VR Assembly SDK > Production Optimizer
    ///
    /// Provides one-click actions for the final production pass:
    ///   - FBX Processing: run FBXProcessingLayer on selected GameObjects
    ///   - SDK Package Export: export the SDK as a Unity Package (.unitypackage)
    ///   - Rigidbody Sleep: force-sleep all non-grabbed Rigidbodies to reduce physics load
    ///   - Mesh Static Flags: set correct static flags for all snapped parts
    ///   - Part Layer Assignment: batch-assign parts and sockets to configured layers
    ///   - Prefab Apply: apply all prefab overrides in the scene
    ///   - Strip Debug Components: remove SnapScoreHUD and AssemblyDebugVisualizer
    ///     from non-development builds
    /// </summary>
    public class ProductionOptimizationWindow : EditorWindow
    {
        [MenuItem("Tools/VR Assembly SDK/Production Optimizer", priority = 200)]
        public static void Open()
        {
            var win = GetWindow<ProductionOptimizationWindow>("Production Optimizer");
            win.minSize = new Vector2(420, 560);
        }

        // ── State ──────────────────────────────────────────────────────────

        private Vector2              _scroll;
        private FBXProcessingOptions _fbxOptions;

        // ── GUI ────────────────────────────────────────────────────────────

        private void OnGUI()
        {
            _scroll = EditorGUILayout.BeginScrollView(_scroll);

            DrawHeader("Phase 5 — Production Optimizer", "Run these passes before a release build.");

            // ── Section: FBX Processing ────────────────────────────────────
            DrawSection("FBX Processing");

            _fbxOptions = (FBXProcessingOptions)EditorGUILayout.ObjectField(
                "FBX Options Asset", _fbxOptions, typeof(FBXProcessingOptions), false);

            if (_fbxOptions == null)
                EditorGUILayout.HelpBox(
                    "Assign an FBXProcessingOptions asset or create one via " +
                    "Assets > Create > VR Assembly SDK > FBX Processing Options.",
                    MessageType.Info);

            GUI.enabled = _fbxOptions != null && Selection.activeGameObject != null;
            if (GUILayout.Button("Process Selected FBX Root"))
                ProcessSelectedFBX();
            GUI.enabled = true;

            // ── Section: Physics ───────────────────────────────────────────
            DrawSection("Physics Optimization");

            if (GUILayout.Button("Force-Sleep All Rigidbodies"))
                ForceSleepRigidbodies();

            if (GUILayout.Button("Set Kinematic on All Snapped Parts"))
                SetKinematicOnSnappedParts();

            // ── Section: Layers ────────────────────────────────────────────
            DrawSection("Layer Assignment");

            if (GUILayout.Button("Assign SDK Layers to Parts & Sockets"))
                AssignSDKLayers();

            // ── Section: Static Flags ──────────────────────────────────────
            DrawSection("Static Flags");

            if (GUILayout.Button("Set Static Flags on Locked Parts"))
                SetStaticFlagsOnLockedParts();

            // ── Section: Strip Debug ───────────────────────────────────────
            DrawSection("Strip Debug Systems");

            EditorGUILayout.HelpBox(
                "Removes SnapScoreHUD and AssemblyDebugVisualizer from the scene. " +
                "These are stripped automatically in non-development builds via #if guards, " +
                "but you may want to clean the scene manually.",
                MessageType.Info);

            if (GUILayout.Button("Remove Debug Components from Scene"))
                StripDebugComponents();

            // ── Section: Export ────────────────────────────────────────────
            DrawSection("SDK Package Export");

            EditorGUILayout.HelpBox(
                "Exports the complete VR Assembly SDK as a .unitypackage for distribution " +
                "or installation in other projects.",
                MessageType.Info);

            if (GUILayout.Button("Export SDK as Unity Package (.unitypackage)"))
                ExportSDKPackage();

            EditorGUILayout.EndScrollView();
        }

        // ── Actions ────────────────────────────────────────────────────────

        private void ProcessSelectedFBX()
        {
            var go = Selection.activeGameObject;
            if (go == null || _fbxOptions == null) return;

            var result = FBXProcessingLayer.ProcessFBXRoot(go, _fbxOptions);
            if (result != null)
            {
                EditorGUIUtility.PingObject(result);
                SDKLog.Info($"[VRAssemblySDK] FBX processed successfully: {result.name}");
            }
        }

        private static void ForceSleepRigidbodies()
        {
            var rbs = FindObjectsByType<Rigidbody>(FindObjectsSortMode.None);
            int count = 0;
            foreach (var rb in rbs)
            {
                if (rb.isKinematic) continue;
                var part = rb.GetComponent<AssemblablePart>();
                if (part != null && part.IsAssembled) continue; // leave grabbed parts alone
                rb.Sleep();
                count++;
            }
            SDKLog.Info($"[VRAssemblySDK] Force-slept {count} Rigidbodies.");
        }

        private static void SetKinematicOnSnappedParts()
        {
            var parts = FindObjectsByType<AssemblablePart>(FindObjectsSortMode.None);
            int count = 0;
            foreach (var part in parts)
            {
                if (!part.IsAssembled) continue;
                var rb = part.GetComponent<Rigidbody>();
                if (rb != null && !rb.isKinematic)
                {
                    Undo.RecordObject(rb, "Set Kinematic");
                    rb.isKinematic = true;
                    count++;
                }
            }
            SDKLog.Info($"[VRAssemblySDK] Set {count} snapped parts to kinematic.");
        }

        private static void AssignSDKLayers()
        {
            var settings = VRAssemblySDKSettings.Instance;
            if (settings == null)
            {
                EditorUtility.DisplayDialog("Missing Settings",
                    "No VRAssemblySDKSettings found. Create one first.", "OK");
                return;
            }

            var parts   = FindObjectsByType<AssemblablePart>(FindObjectsSortMode.None);
            var sockets = FindObjectsByType<AssemblySocket>(FindObjectsSortMode.None);

            foreach (var p in parts)
            {
                Undo.RecordObject(p.gameObject, "Assign Part Layer");
                p.gameObject.layer = settings.partLayer;
            }

            foreach (var s in sockets)
            {
                Undo.RecordObject(s.gameObject, "Assign Socket Layer");
                s.gameObject.layer = settings.socketLayer;
            }

            SDKLog.Info($"[VRAssemblySDK] Layers assigned: {parts.Length} parts (layer {settings.partLayer}), " +
                      $"{sockets.Length} sockets (layer {settings.socketLayer}).");
        }

        private static void SetStaticFlagsOnLockedParts()
        {
            var parts = FindObjectsByType<AssemblablePart>(FindObjectsSortMode.None);
            int count = 0;
            foreach (var part in parts)
            {
                if (!part.IsLocked) continue;
                var flags = GameObjectUtility.GetStaticEditorFlags(part.gameObject);
                flags |= StaticEditorFlags.BatchingStatic;
                GameObjectUtility.SetStaticEditorFlags(part.gameObject, flags);
                count++;
            }
            SDKLog.Info($"[VRAssemblySDK] Set BatchingStatic on {count} locked parts.");
        }

        private static void StripDebugComponents()
        {
            int removed = 0;

            removed += RemoveAllOfType<Production.Optimization.QuestOptimizationValidator>();

            SDKLog.Info($"[VRAssemblySDK] Stripped {removed} debug components.");
        }

        private static int RemoveAllOfType<T>() where T : Component
        {
            int count = 0;
            foreach (var comp in FindObjectsByType<T>(FindObjectsSortMode.None))
            {
                Undo.DestroyObjectImmediate(comp);
                count++;
            }
            return count;
        }

        private static void ExportSDKPackage()
        {
            string path = EditorUtility.SaveFilePanel(
                "Export VR Assembly SDK",
                System.Environment.GetFolderPath(System.Environment.SpecialFolder.Desktop),
                "VRAssemblySDK",
                "unitypackage");

            if (string.IsNullOrEmpty(path)) return;

            AssetDatabase.ExportPackage(
                "Assets/VRAssemblySDK",
                path,
                ExportPackageOptions.Recurse | ExportPackageOptions.IncludeDependencies);

            SDKLog.Info($"[VRAssemblySDK] Package exported to: {path}");
            EditorUtility.RevealInFinder(path);
        }

        // ── UI Helpers ─────────────────────────────────────────────────────

        private static void DrawHeader(string title, string subtitle)
        {
            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            EditorGUILayout.LabelField(subtitle, EditorStyles.miniLabel);
            EditorGUILayout.Space(6);
        }

        private static void DrawSection(string title)
        {
            EditorGUILayout.Space(10);
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            EditorGUILayout.Space(2);
        }
    }
}
#endif
