using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using VRAssemblySDK.Core;
using VRAssemblySDK.Diagnostics;

namespace VRAssemblySDK.Editor
{
    /// <summary>
    /// Exports a plain-text snapshot of the SDK's state (and test results) into <c>&lt;project&gt;/SDKDiagnostics/</c>
    /// so it can be read without the Editor open or any screenshots: sockets, parts, sessions, ghost setup,
    /// audit findings, console problems, package versions, missing scripts, the Editor.log tail and the last
    /// test run. The newest report is always <c>sdk_diagnostics_latest.md</c>.
    ///
    /// Menu: <c>VR Assembly SDK &gt; Diagnostics</c>. "Auto-Export On Exit Play Mode" (on by default) writes a
    /// report each time you stop playing, so the data from a play-test is always waiting.
    /// </summary>
    [InitializeOnLoad]
    public static class DiagnosticsMenu
    {
        private const string AutoKey = "VRAssemblySDK.Diagnostics.AutoExport";
        private const string LatestName = "sdk_diagnostics_latest.md";
        private const string TestsName = "sdk_tests_latest.md";
        private const int KeepTimestamped = 10;

        static DiagnosticsMenu()
        {
            SDKLogBuffer.Install();                       // RuntimeInitializeOnLoad does not run in Edit mode
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static bool AutoOn
        {
            get => EditorPrefs.GetBool(AutoKey, true);
            set => EditorPrefs.SetBool(AutoKey, value);
        }

        private static void OnPlayModeChanged(PlayModeStateChange change)
        {
            // Objects are still alive in ExitingPlayMode, so the live session/parts/sockets are captured.
            if (change == PlayModeStateChange.ExitingPlayMode && AutoOn)
                Export("exiting Play mode", quiet: true);
        }

        public static string OutputFolder =>
            Path.Combine(Directory.GetParent(Application.dataPath).FullName, "SDKDiagnostics");

        // ── Menu ──────────────────────────────────────────────────────────

        [MenuItem("VR Assembly SDK/Diagnostics/Export SDK Diagnostics")]
        public static void ExportNow() => Export("manual export");

        [MenuItem("VR Assembly SDK/Diagnostics/Run SDK Tests And Export")]
        public static void RunTestsAndExport()
        {
            if (EditorApplication.isPlaying)
            {
                EditorUtility.DisplayDialog("Run SDK Tests", "EditMode tests cannot run while the Editor is in Play mode. Stop playing first.", "OK");
                return;
            }
            TestRun.Start();
        }

        [MenuItem("VR Assembly SDK/Diagnostics/Auto-Export On Exit Play Mode")]
        public static void ToggleAuto() => AutoOn = !AutoOn;

        [MenuItem("VR Assembly SDK/Diagnostics/Auto-Export On Exit Play Mode", validate = true)]
        public static bool ToggleAutoValidate()
        {
            Menu.SetChecked("VR Assembly SDK/Diagnostics/Auto-Export On Exit Play Mode", AutoOn);
            return true;
        }

        [MenuItem("VR Assembly SDK/Diagnostics/Open Diagnostics Folder")]
        public static void OpenFolder()
        {
            Directory.CreateDirectory(OutputFolder);
            EditorUtility.RevealInFinder(Path.Combine(OutputFolder, LatestName));
        }

        // ── Export ────────────────────────────────────────────────────────

        public static string Export(string reason, bool quiet = false)
        {
            string report;
            try
            {
                var sb = new StringBuilder(32 * 1024);
                sb.Append(SDKDiagnostics.Build());
                sb.AppendLine("## Editor");
                sb.AppendLine();
                AppendEditorSection(sb, reason);
                report = sb.ToString();
            }
            catch (Exception e)
            {
                report = $"# SDK Diagnostics\n\nReport generation failed: {e}\n";
            }

            Directory.CreateDirectory(OutputFolder);
            string latest = Path.Combine(OutputFolder, LatestName);
            File.WriteAllText(latest, report, new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(OutputFolder, $"sdk_diagnostics_{DateTime.Now:yyyyMMdd_HHmmss}.md"), report, new UTF8Encoding(false));
            Prune();

            if (!quiet) UnityEngine.Debug.Log($"[VRAssemblySDK] Diagnostics written to {latest}");
            return latest;
        }

        private static void Prune()
        {
            var old = new DirectoryInfo(OutputFolder).GetFiles("sdk_diagnostics_2*.md")
                .OrderByDescending(f => f.Name).Skip(KeepTimestamped);
            foreach (var f in old) { try { f.Delete(); } catch { /* best effort */ } }
        }

        // ── Editor-only facts ─────────────────────────────────────────────

        private static void AppendEditorSection(StringBuilder sb, string reason)
        {
            sb.AppendLine($"- reason: {reason}");
            sb.AppendLine($"- project: `{Directory.GetParent(Application.dataPath).FullName}`");
            sb.AppendLine($"- Unity Editor: {Application.unityVersion}; compile failed: {EditorUtility.scriptCompilationFailed}; compiling now: {EditorApplication.isCompiling}");

            var sdkPkg = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(AssemblySessionManager).Assembly);
            if (sdkPkg != null)
                sb.AppendLine($"- SDK package: {sdkPkg.name}@{sdkPkg.version} ({sdkPkg.source}) at `{sdkPkg.resolvedPath}`");
            else
                sb.AppendLine("- SDK package: not loaded from a package (embedded in Assets)");

            sb.AppendLine();
            sb.AppendLine("**Relevant packages**");
            string[] interesting = { "xr", "inputsystem", "render-pipelines", "test-framework", "ugui", "openxr", "meta", "vrassembly", "textmeshpro" };
            foreach (var p in UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages()
                         .Where(p => interesting.Any(k => p.name.Contains(k))).OrderBy(p => p.name))
                sb.AppendLine($"- {p.name}@{p.version}");

            sb.AppendLine();
            sb.AppendLine("**Open scenes** (the report reflects the live in-memory scene, including unsaved changes)");
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            {
                var sc = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                sb.AppendLine($"- `{sc.path}` — {(sc.isDirty ? "UNSAVED changes" : "saved")}");
            }

            sb.AppendLine();
            AppendMissingScripts(sb);

            sb.AppendLine();
            sb.AppendLine("**Last test run**");
            string tests = Path.Combine(OutputFolder, TestsName);
            if (File.Exists(tests))
                foreach (var line in File.ReadLines(tests).Take(40)) sb.AppendLine(line);
            else
                sb.AppendLine("none recorded — use VR Assembly SDK > Diagnostics > Run SDK Tests And Export");

            sb.AppendLine();
            AppendEditorLogTail(sb);
        }

        private static void AppendMissingScripts(StringBuilder sb)
        {
            sb.AppendLine("**GameObjects with missing scripts**");
            var hits = new List<string>();
            foreach (var t in UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                int n = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
                if (n > 0) hits.Add($"- `{PathOf(t)}` — {n} missing");
            }
            if (hits.Count == 0) sb.AppendLine("- none");
            else
            {
                foreach (var h in hits.Take(40)) sb.AppendLine(h);
                if (hits.Count > 40) sb.AppendLine($"- … and {hits.Count - 40} more");
            }
        }

        private static string PathOf(Transform t)
        {
            var parts = new List<string>(6);
            for (var c = t; c != null && parts.Count < 8; c = c.parent) parts.Add(c.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        // The Editor.log keeps history across domain reloads that the in-memory console buffer loses.
        private static void AppendEditorLogTail(StringBuilder sb)
        {
            sb.AppendLine("**Editor.log — recent SDK / error lines**");
            try
            {
                string path = Application.consoleLogPath;
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) { sb.AppendLine("- Editor.log not found"); return; }

                string text;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long take = Math.Min(fs.Length, 400 * 1024);
                    fs.Seek(-take, SeekOrigin.End);
                    using var sr = new StreamReader(fs);
                    text = sr.ReadToEnd();
                }

                string[] keys = { "VRAssemblySDK", "error CS", "Exception", "NullReference", "Compilation failed", "Assertion failed" };
                var lines = text.Split('\n')
                    // Keep message lines; drop stack frames ("... (at path:line)"), "(Filename: …)" trailers and licensing noise.
                    .Where(l => keys.Any(k => l.Contains(k)) && !l.Contains("Licensing::") &&
                                !l.Contains(" (at ") && !l.TrimStart().StartsWith("(Filename:"))
                    .Select(l => l.Trim()).ToList();

                if (lines.Count == 0) { sb.AppendLine("- none"); return; }
                foreach (var l in lines.Skip(Math.Max(0, lines.Count - 60)))
                    sb.AppendLine("- " + (l.Length > 300 ? l.Substring(0, 300) + "…" : l));
            }
            catch (Exception e) { sb.AppendLine($"- could not read Editor.log: {e.Message}"); }
        }

        // ── Test run ──────────────────────────────────────────────────────

        private sealed class TestRun : ICallbacks
        {
            private static TestRunnerApi _api;
            private static TestRun _current;

            public static void Start()
            {
                if (_current != null) { UnityEngine.Debug.LogWarning("[VRAssemblySDK] A test run is already in progress."); return; }

                _api = ScriptableObject.CreateInstance<TestRunnerApi>();
                _current = new TestRun();
                _api.RegisterCallbacks(_current);
                UnityEngine.Debug.Log("[VRAssemblySDK] Running SDK EditMode tests…");
                _api.Execute(new ExecutionSettings(new Filter
                {
                    testMode = TestMode.EditMode,
                    // The Meta ISDK assembly only exists when that package is installed; naming it otherwise is harmless.
                    assemblyNames = new[] { "VRAssemblySDK.Tests.Editor", "VRAssemblySDK.Tests.MetaISDK" }
                }));
            }

            public void RunStarted(ITestAdaptor testsToRun) { }
            public void TestStarted(ITestAdaptor test) { }
            public void TestFinished(ITestResultAdaptor result) { }

            public void RunFinished(ITestResultAdaptor result)
            {
                try
                {
                    WriteResults(result);
                    // Deliberately NO scene export here: the test runner swaps to an empty scene while it runs, so a snapshot
                    // now would overwrite the last real scene report with nothing. Results live in sdk_tests_latest.md and are
                    // embedded in the next normal export.
                }
                finally
                {
                    _api.UnregisterCallbacks(this);
                    UnityEngine.Object.DestroyImmediate(_api);
                    _api = null; _current = null;
                }
            }

            private static void Leaves(ITestResultAdaptor r, List<ITestResultAdaptor> into)
            {
                if (!r.HasChildren) { into.Add(r); return; }
                foreach (var c in r.Children) Leaves(c, into);
            }

            private static void WriteResults(ITestResultAdaptor root)
            {
                var leaves = new List<ITestResultAdaptor>();
                Leaves(root, leaves);
                // A run that discovered nothing still "passes" with only the project/assembly node. Say so loudly:
                // a package's tests are only compiled when the package is listed under "testables" in manifest.json.
                leaves = leaves.Where(l => l.Test != null && !l.Test.IsSuite).ToList();
                if (leaves.Count == 0)
                {
                    const string none =
                        "- **NO TESTS WERE DISCOVERED** — this is not a pass.\n\n" +
                        "Likely causes:\n" +
                        "- the SDK package is not listed under `\"testables\"` in `Packages/manifest.json` " +
                        "(add `\"testables\": [\"com.yourcompany.vrassemblysdk\"]`), so Unity never compiles its tests;\n" +
                        "- the test assembly `VRAssemblySDK.Tests.Editor` has a compile error (see Editor.log below).\n";
                    Directory.CreateDirectory(OutputFolder);
                    File.WriteAllText(Path.Combine(OutputFolder, TestsName), none, new UTF8Encoding(false));
                    UnityEngine.Debug.LogWarning("[VRAssemblySDK] SDK tests: NO TESTS DISCOVERED (package not in manifest testables, or the test assembly does not compile). " +
                                                 $"See {Path.Combine(OutputFolder, TestsName)}");
                    return;
                }
                var failed = leaves.Where(l => l.TestStatus == TestStatus.Failed).ToList();
                var skipped = leaves.Where(l => l.TestStatus == TestStatus.Skipped || l.TestStatus == TestStatus.Inconclusive).ToList();
                int passed = leaves.Count(l => l.TestStatus == TestStatus.Passed);

                var sb = new StringBuilder();
                sb.AppendLine($"- finished {DateTime.Now:yyyy-MM-dd HH:mm:ss}: **{passed} passed, {failed.Count} failed, {skipped.Count} skipped** of {leaves.Count}");
                sb.AppendLine();

                if (failed.Count > 0)
                {
                    sb.AppendLine("### Failures");
                    foreach (var f in failed)
                    {
                        sb.AppendLine($"- `{f.FullName}`");
                        sb.AppendLine($"  - {Flat(f.Message, 500)}");
                        string firstStack = (f.StackTrace ?? "").Split('\n').FirstOrDefault(l => l.Trim().Length > 0);
                        if (!string.IsNullOrEmpty(firstStack)) sb.AppendLine($"  - at {Flat(firstStack, 300)}");
                    }
                    sb.AppendLine();
                }

                if (skipped.Count > 0)
                {
                    sb.AppendLine("### Skipped / inconclusive");
                    foreach (var s in skipped) sb.AppendLine($"- `{s.FullName}` — {Flat(s.Message, 200)}");
                    sb.AppendLine();
                }

                sb.AppendLine("### Passed");
                foreach (var p in leaves.Where(l => l.TestStatus == TestStatus.Passed)) sb.AppendLine($"- {p.FullName}");

                Directory.CreateDirectory(OutputFolder);
                File.WriteAllText(Path.Combine(OutputFolder, TestsName), sb.ToString(), new UTF8Encoding(false));
                UnityEngine.Debug.Log($"[VRAssemblySDK] SDK tests: {passed} passed, {failed.Count} failed, {skipped.Count} skipped. " +
                                      $"Results in {Path.Combine(OutputFolder, TestsName)}");
            }

            private static string Flat(string s, int max)
            {
                if (string.IsNullOrEmpty(s)) return "";
                s = s.Replace("\r", " ").Replace("\n", " ").Trim();
                return s.Length > max ? s.Substring(0, max) + "…" : s;
            }
        }
    }
}
