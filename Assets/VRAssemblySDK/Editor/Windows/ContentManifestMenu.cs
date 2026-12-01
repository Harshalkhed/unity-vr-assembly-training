using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using VRAssemblySDK.Content;
using VRAssemblySDK.Core;
using VRAssemblySDK.Devices;
using SdkSeverity = VRAssemblySDK.Interfaces.ValidationSeverity;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Content package manifest (<c>VR Assembly SDK &gt; Content</c>): pins the SOP revision, assembly definition, source
    /// model files, environment scene and device profiles of the open scene by SHA-256, writing
    /// <c>Assets/VRAssemblySDK/Data/Manifests/&lt;assemblyID&gt;.manifest.json</c> and assigns it to the session manager.
    /// <i>Verify</i> compares that file with the live content so a silent edit is caught before it reaches learners.
    /// </summary>
    public static class ContentManifestMenu
    {
        private const string Folder = "Assets/VRAssemblySDK/Data/Manifests";   // inside Assets so the session can reference it as a TextAsset

        [MenuItem("VR Assembly SDK/Content/Build Content Manifest (Open Scene)")]
        public static void Build()
        {
            if (!EnsureAssigned()) return;
            var manifest = Collect(out string error);
            if (manifest == null) { EditorUtility.DisplayDialog("Content Manifest", error, "OK"); return; }

            string file = PathFor(manifest.packageID);
            if (File.Exists(file))
            {
                var old = ContentManifest.FromJson(File.ReadAllText(file));
                if (old != null && old.packageHash == manifest.packageHash)
                {
                    UnityEngine.Debug.Log($"[VRAssemblySDK] Content manifest unchanged ({old.Reference}) — {file}");
                    return;
                }
                // A changed manifest never overwrites the pinned one: attempts may reference it. Keep it under its own hash.
                if (old != null && !string.IsNullOrEmpty(old.packageHash)) File.Move(file, file.Replace(".manifest.json", $".{old.packageHash.Substring(0, 12)}.manifest.json"));
            }

            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, manifest.ToJson(), new System.Text.UTF8Encoding(false));
            AssetDatabase.ImportAsset(ToAssetPath(file));
            Report("Built", manifest, manifest.Validate(), file);
        }

        // The session manager references the manifest as a TextAsset, so the scene (which is itself pinned) already holds
        // the reference BEFORE the hashes are taken — rewriting the manifest later never changes the scene file, because
        // the TextAsset's GUID stays the same. Done once, with the user's consent, since it saves the open scene.
        private static bool EnsureAssigned()
        {
            var session = Object.FindAnyObjectByType<AssemblySessionManager>();
            var def = session != null ? session.Definition : null;
            if (session == null || def == null || string.IsNullOrWhiteSpace(def.assemblyID)) return true;   // Collect reports what is missing

            var so = new SerializedObject(session);
            var prop = so.FindProperty("_contentManifest");
            if (prop == null || prop.objectReferenceValue != null) return true;

            var scene = session.gameObject.scene;
            if (string.IsNullOrEmpty(scene.path)) return true;   // unsaved scene: cannot be pinned anyway

            if (!EditorUtility.DisplayDialog("Content Manifest",
                    $"'{session.name}' has no content manifest assigned, so session records would be unpinned.\n\n" +
                    $"Assign one and SAVE scene '{scene.name}' now? (A placeholder manifest asset is created and filled in by this build.)",
                    "Assign and Save", "Build Without"))
                return true;

            string file = PathFor(def.assemblyID);
            if (!File.Exists(file))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllText(file, "{}", new System.Text.UTF8Encoding(false));
            }
            AssetDatabase.ImportAsset(ToAssetPath(file));

            Undo.RecordObject(session, "Assign Content Manifest");
            prop.objectReferenceValue = AssetDatabase.LoadAssetAtPath<TextAsset>(ToAssetPath(file));
            so.ApplyModifiedProperties();
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
            return UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
        }

        private static string ToAssetPath(string fullPath) =>
            "Assets" + Path.GetFullPath(fullPath).Substring(Path.GetFullPath(Application.dataPath).Length).Replace('\\', '/');

        [MenuItem("VR Assembly SDK/Content/Verify Content Against Manifest (Open Scene)")]
        public static void Verify()
        {
            var live = Collect(out string error);
            if (live == null) { EditorUtility.DisplayDialog("Content Manifest", error, "OK"); return; }

            string file = PathFor(live.packageID);
            var pinned = File.Exists(file) ? ContentManifest.FromJson(File.ReadAllText(file)) : null;
            if (pinned == null)
            {
                EditorUtility.DisplayDialog("Content Manifest", $"No readable manifest at {file}. Run 'Build Content Manifest' first.", "OK");
                return;
            }

            var issues = pinned.Validate();
            issues.AddRange(pinned.Compare(live));
            Report("Verified", pinned, issues, file);
        }

        // ── Collection ────────────────────────────────────────────────────

        private static ContentManifest Collect(out string error)
        {
            error = null;
            var session = Object.FindAnyObjectByType<AssemblySessionManager>();
            var def = session != null ? session.Definition : Selection.activeObject as AssemblyDefinition;
            if (def == null) { error = "Open a scene with an AssemblySessionManager (or select an AssemblyDefinition) first."; return null; }
            if (string.IsNullOrWhiteSpace(def.assemblyID)) { error = $"'{def.name}' has no assemblyID — it names the package."; return null; }

            var m = new ContentManifest { packageID = def.assemblyID, createdUtc = System.DateTime.UtcNow.ToString("o") };

            if (def.sop != null) Add(m, ContentKind.Sop, def.sop.VersionLabel, def.sop, def.sop.status.ToString());
            Add(m, ContentKind.Assembly, def.assemblyID, def);

            var scene = SceneManager.GetActiveScene();
            if (!string.IsNullOrEmpty(scene.path)) AddPath(m, ContentKind.Environment, scene.name, scene.path);

            foreach (string path in SourceAssetPaths()) AddPath(m, ContentKind.Asset, path, path);
            foreach (var guid in AssetDatabase.FindAssets("t:DeviceProfile"))
            {
                var p = AssetDatabase.LoadAssetAtPath<DeviceProfile>(AssetDatabase.GUIDToAssetPath(guid));
                if (p != null) Add(m, ContentKind.DeviceProfile, $"{p.deviceClass}", p);
            }
            return m.Seal();
        }

        // Distinct model/prefab files behind the scene's parts; built-in and procedural meshes have none and are skipped.
        private static IEnumerable<string> SourceAssetPaths()
        {
            var paths = new HashSet<string>();
            foreach (var part in Object.FindObjectsByType<AssemblablePart>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                foreach (var mf in part.GetComponentsInChildren<MeshFilter>(true)) paths.Add(AssetDatabase.GetAssetPath(mf.sharedMesh));
                foreach (var sk in part.GetComponentsInChildren<SkinnedMeshRenderer>(true)) paths.Add(AssetDatabase.GetAssetPath(sk.sharedMesh));
                var prefab = PrefabUtility.GetCorrespondingObjectFromOriginalSource(part.gameObject);
                if (prefab != null) paths.Add(AssetDatabase.GetAssetPath(prefab));
            }
            paths.RemoveWhere(p => string.IsNullOrEmpty(p) || !p.StartsWith("Assets/"));   // built-in resources have no file to hash
            return paths.OrderBy(p => p, System.StringComparer.Ordinal);
        }

        private static void Add(ContentManifest m, ContentKind kind, string id, Object asset, string note = null) =>
            AddPath(m, kind, id, AssetDatabase.GetAssetPath(asset), note);

        // Hashes the file's bytes, not Unity's dependency hash: the dependency hash differs per machine and import setting.
        private static void AddPath(ContentManifest m, ContentKind kind, string id, string assetPath, string note = null)
        {
            if (string.IsNullOrEmpty(assetPath)) return;
            string full = Path.GetFullPath(assetPath);
            if (!File.Exists(full)) return;

            m.entries.Add(new ContentEntry
            {
                kind = kind, id = id, path = assetPath, note = note,
                guid = AssetDatabase.AssetPathToGUID(assetPath),
                sha256 = ContentManifest.Sha256Hex(File.ReadAllBytes(full)),
            });
        }

        private static string PathFor(string packageID)
        {
            string name = string.Concat(packageID.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            return Path.Combine(Directory.GetParent(Application.dataPath).FullName, Folder, $"{name}.manifest.json");
        }

        private static void Report(string verb, ContentManifest m, List<Interfaces.ValidationIssue> issues, string file)
        {
            int errors = issues.Count(i => i.Severity == SdkSeverity.Error), warnings = issues.Count(i => i.Severity == SdkSeverity.Warning);
            string text = $"[VRAssemblySDK] Content manifest {verb} — {m.Reference}, {m.entries.Count} pinned item(s), {errors} error(s), {warnings} warning(s). {file}\n" +
                          string.Join("\n", issues.OrderByDescending(i => i.Severity).Select(i => $"  {i.Severity}: {i.Message}"));
            if (errors > 0) UnityEngine.Debug.LogError(text);
            else if (warnings > 0) UnityEngine.Debug.LogWarning(text);
            else UnityEngine.Debug.Log(text);
        }
    }
}
