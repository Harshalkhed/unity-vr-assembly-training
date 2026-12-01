using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRAssemblySDK.UI.ProcedureBoard;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Builds the Procedure Board into the open scene as ordinary, editable Unity
    /// UI objects (Canvas, Images, Texts, Buttons) — select and restyle them like
    /// any hand-made UI. Placement is left to you: move/rotate the
    /// "Procedure Board" root wherever you like.
    ///
    /// The rounded-corner look needs a real sprite asset to serialise, so this
    /// saves one (and an editable style asset) under Assets/VRAssemblySDK/Data/UI/.
    /// Idempotent: re-running selects the existing board, or builds one that was
    /// added as a bare controller.
    /// </summary>
    public static class ProcedureBoardMenu
    {
        private const string Folder     = "Assets/VRAssemblySDK/Data/UI";
        private const string SpritePath = Folder + "/ProcedureBoardRounded.png";
        private const string StylePath  = Folder + "/ProcedureBoardStyle.asset";

        [MenuItem("VR Assembly SDK/UI/Add Procedure Board")]
        public static void AddProcedureBoard()
        {
            var controller = Object.FindAnyObjectByType<ProcedureBoardController>();

            if (controller == null)
            {
                var go = new GameObject("Procedure Board");
                go.transform.position = new Vector3(0f, 1.4f, 1.5f);   // placeholder — move it yourself
                controller = go.AddComponent<ProcedureBoardController>();
                Undo.RegisterCreatedObjectUndo(go, "Add Procedure Board");
            }
            else if (controller.View != null)
            {
                Select(controller);
                UnityEngine.Debug.Log("[VRAssemblySDK] A built Procedure Board already exists in this scene — selected it.", controller);
                return;
            }
            else
            {
                Undo.RegisterFullObjectHierarchyUndo(controller.gameObject, "Build Procedure Board");
            }

            BuildPersistent(controller);
            controller.PreviewSample();
            Finish(controller);
        }

        [MenuItem("VR Assembly SDK/UI/Preview Board With Sample Steps")]
        public static void PreviewSample()
        {
            var controller = Object.FindAnyObjectByType<ProcedureBoardController>();
            if (controller == null) { AddProcedureBoard(); return; }

            Undo.RegisterFullObjectHierarchyUndo(controller.gameObject, "Preview Procedure Board");
            if (controller.View == null) BuildPersistent(controller);
            controller.PreviewSample();
            Finish(controller);
        }

        /// <summary>
        /// Replaces the board's generated UI with a fresh build (use after an SDK update, e.g. a
        /// layout fix). The controller object — its position, station anchor and settings — is kept.
        /// Manual restyling of the old generated objects is discarded.
        /// </summary>
        [MenuItem("VR Assembly SDK/UI/Rebuild Procedure Board")]
        public static void Rebuild()
        {
            var controller = Object.FindAnyObjectByType<ProcedureBoardController>();
            if (controller == null) { AddProcedureBoard(); return; }

            if (!EditorUtility.DisplayDialog("Rebuild Procedure Board",
                    "This deletes the board's generated UI objects (Canvas and children) and builds them again. " +
                    "Position, anchor and controller settings are kept; manual edits to the generated UI are lost.",
                    "Rebuild", "Cancel"))
                return;

            Undo.RegisterFullObjectHierarchyUndo(controller.gameObject, "Rebuild Procedure Board");

            var canvas = controller.transform.Find("Canvas");
            if (canvas != null) Undo.DestroyObjectImmediate(canvas.gameObject);

            var so = new SerializedObject(controller);
            foreach (var field in new[] { "_view", "_tileList", "_detail", "_actions" })
                so.FindProperty(field).objectReferenceValue = null;
            so.ApplyModifiedPropertiesWithoutUndo();

            BuildPersistent(controller);
            controller.PreviewSample();
            Finish(controller);
        }

        [MenuItem("VR Assembly SDK/UI/Clear Board Preview")]
        public static void ClearPreview()
        {
            var controller = Object.FindAnyObjectByType<ProcedureBoardController>();
            if (controller == null || controller.View == null) return;

            Undo.RegisterFullObjectHierarchyUndo(controller.gameObject, "Clear Procedure Board Preview");
            controller.ClearPreview();
            Finish(controller);
        }

        // ── Helpers ───────────────────────────────────────────────────────

        private static void BuildPersistent(ProcedureBoardController controller)
        {
            var style  = EnsureStyle();
            var sprite = EnsureRoundedSprite();

            // Assign the (private) style field before building so the hierarchy picks it up.
            var so = new SerializedObject(controller);
            so.FindProperty("_style").objectReferenceValue = style;
            so.ApplyModifiedPropertiesWithoutUndo();

            ProcedureBoardBuilder.SetRoundedSpriteOverride(sprite);
            try { controller.EnsureBuilt(); }
            finally { ProcedureBoardBuilder.SetRoundedSpriteOverride(null); }
        }

        private static void Finish(ProcedureBoardController controller)
        {
            EditorUtility.SetDirty(controller);
            EditorSceneManager.MarkSceneDirty(controller.gameObject.scene);
            Select(controller);
        }

        private static void Select(ProcedureBoardController controller)
        {
            Selection.activeObject = controller.gameObject;
            EditorGUIUtility.PingObject(controller.gameObject);
        }

        private static ProcedureBoardStyleSettings EnsureStyle()
        {
            var style = AssetDatabase.LoadAssetAtPath<ProcedureBoardStyleSettings>(StylePath);
            if (style != null) return style;

            EnsureFolder(Folder);
            style = ScriptableObject.CreateInstance<ProcedureBoardStyleSettings>();
            AssetDatabase.CreateAsset(style, StylePath);
            AssetDatabase.SaveAssets();
            return style;
        }

        private static Sprite EnsureRoundedSprite()
        {
            var existing = AssetDatabase.LoadAssetAtPath<Sprite>(SpritePath);
            if (existing != null) return existing;

            EnsureFolder(Folder);
            var tex = ProcedureBoardBuilder.CreateRoundedTexture();
            File.WriteAllBytes(Path.GetFullPath(SpritePath), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(SpritePath, ImportAssetOptions.ForceSynchronousImport);

            var importer = (TextureImporter)AssetImporter.GetAtPath(SpritePath);
            importer.textureType         = TextureImporterType.Sprite;
            importer.spriteImportMode    = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 100f;
            int r = ProcedureBoardBuilder.RoundedBorderPixels;
            importer.spriteBorder        = new Vector4(r, r, r, r);   // 9-slice: corners stay round at any size
            importer.mipmapEnabled       = false;
            importer.alphaIsTransparency = true;
            importer.filterMode          = FilterMode.Bilinear;
            importer.textureCompression  = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();

            return AssetDatabase.LoadAssetAtPath<Sprite>(SpritePath);
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
