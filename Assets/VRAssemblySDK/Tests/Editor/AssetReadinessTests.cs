using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK;
using VRAssemblySDK.Core;
using VRAssemblySDK.Diagnostics;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.Readiness;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// Asset readiness (PRD 6.2). Each test breaks a clean primitive in exactly one way and checks that the right
    /// finding (stable code, severity, a repair hint) appears — and that a clean asset stays clean.
    /// </summary>
    public class AssetReadinessTests
    {
        private readonly List<UnityEngine.Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T o) where T : UnityEngine.Object { _cleanup.Add(o); return o; }

        /// <summary>A well-formed 10 cm part: mesh, collider, material, clean name.</summary>
        private GameObject CleanPart(string name = "Bolt")
        {
            var go = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            go.name = name;
            go.transform.localScale = Vector3.one * 0.1f;
            return go;
        }

        private AssetReadinessSettings Settings(Action<AssetReadinessSettings> tune = null)
        {
            var s = Track(ScriptableObject.CreateInstance<AssetReadinessSettings>());
            tune?.Invoke(s);
            return s;
        }

        private static AssetReadiness Analyze(GameObject go, AssetReadinessSettings s = null, HashSet<string> targets = null) =>
            AssetReadinessAnalyzer.AnalyzeAsset(go, s, targets);

        private static ReadinessFinding Find(AssetReadiness a, string code) => a.Findings.FirstOrDefault(f => f.Code == code);

        private static void AssertFinding(AssetReadiness a, string code, ValidationSeverity severity)
        {
            var f = Find(a, code);
            Assert.IsNotNull(f, $"Expected {code}; got: {string.Join(", ", a.Findings.Select(x => x.Code))}");
            Assert.AreEqual(severity, f.Severity, code);
            Assert.IsFalse(string.IsNullOrWhiteSpace(f.Message), code + " has a message");
        }

        // ── Baseline ──────────────────────────────────────────────────────

        [Test]
        public void CleanPart_IsReady_WithNoErrorsOrWarnings()
        {
            var a = Analyze(CleanPart());

            Assert.AreEqual(0, a.Errors, string.Join("; ", a.Findings.Select(f => $"{f.Code}: {f.Message}")));
            Assert.AreEqual(0, a.Warnings, string.Join("; ", a.Findings.Select(f => $"{f.Code}: {f.Message}")));
            Assert.AreEqual(ReadinessVerdict.Ready, a.Verdict);
            Assert.AreEqual(12, a.Metrics.Triangles, "A cube has 12 triangles.");
            Assert.AreEqual(0.1f, a.Metrics.Size.x, 1e-3f);
        }

        [Test]
        public void DefaultSettings_AreTheDocumentedQuestClassValues()
        {
            var d = AssetReadinessSettings.Resolve(null);

            Assert.AreEqual(20000, d.trianglesPerPartWarn);
            Assert.AreEqual(100000, d.trianglesPerPartError);
            Assert.AreEqual(150000, d.trianglesTotalWarn);
            Assert.AreEqual(400000, d.trianglesTotalError);
            Assert.AreEqual(2048, d.textureSizeWarn);
            Assert.AreEqual(4096, d.textureSizeError);
            Assert.AreSame(d, AssetReadinessSettings.Resolve(null), "The default is shared, not recreated.");
        }

        // ── Geometry & units ──────────────────────────────────────────────

        [Test]
        public void NoRenderer_IsNotReady()
        {
            var a = Analyze(Track(new GameObject("EmptyGroup")));

            AssertFinding(a, "AR-GEO-NONE", ValidationSeverity.Error);
            Assert.AreEqual(ReadinessVerdict.NotReady, a.Verdict);
        }

        [Test]
        public void ZeroSize_IsAnError()
        {
            var go = CleanPart();
            go.transform.localScale = Vector3.zero;

            AssertFinding(Analyze(go), "AR-GEO-ZERO", ValidationSeverity.Error);
        }

        [Test]
        public void SizeOutsideTheSaneRange_SuggestsAUnitMismatch()
        {
            var tiny = CleanPart("Tiny"); tiny.transform.localScale = Vector3.one * 0.001f;
            var huge = CleanPart("Huge"); huge.transform.localScale = Vector3.one * 20f;

            AssertFinding(Analyze(tiny), "AR-UNIT-SMALL", ValidationSeverity.Warning);
            AssertFinding(Analyze(huge), "AR-UNIT-LARGE", ValidationSeverity.Warning);
            StringAssert.Contains("Scale Factor", Find(Analyze(huge), "AR-UNIT-LARGE").Repair, "The finding says how to fix it.");
        }

        // ── Scale ─────────────────────────────────────────────────────────

        [Test]
        public void NonUniformScale_OnThePartOrAnAncestor_IsAWarning()
        {
            var own = CleanPart("Own"); own.transform.localScale = new Vector3(0.1f, 0.3f, 0.1f);
            AssertFinding(Analyze(own), "AR-SCALE-NONUNIFORM", ValidationSeverity.Warning);

            var parent = Track(new GameObject("StretchedTable"));
            parent.transform.localScale = new Vector3(1f, 3f, 1f);
            var child = CleanPart("Child"); child.transform.SetParent(parent.transform, false);
            var a = Analyze(child);
            AssertFinding(a, "AR-SCALE-NONUNIFORM", ValidationSeverity.Warning);
            StringAssert.Contains("StretchedTable", Find(a, "AR-SCALE-NONUNIFORM").Message, "It names the offending ancestor.");
        }

        [Test]
        public void NegativeScale_IsAnError()
        {
            var go = CleanPart(); go.transform.localScale = new Vector3(-0.1f, 0.1f, 0.1f);

            AssertFinding(Analyze(go), "AR-SCALE-NEGATIVE", ValidationSeverity.Error);
        }

        [Test]
        public void UniformNonUnitScale_IsOnlyInformation()
        {
            var parent = Track(new GameObject("CadRoot")); parent.transform.localScale = Vector3.one * 0.15f;
            var go = CleanPart(); go.transform.SetParent(parent.transform, false); go.transform.localScale = Vector3.one * 0.5f;

            var a = Analyze(go);

            AssertFinding(a, "AR-SCALE-NONUNIT", ValidationSeverity.Info);
            Assert.AreEqual(ReadinessVerdict.Ready, a.Verdict, "A scaled CAD root is normal and must not block readiness.");
        }

        // ── Pivot ─────────────────────────────────────────────────────────

        [Test]
        public void PivotFarFromGeometry_IsInfoWhenModerate_AndWarningWhenExtreme()
        {
            var moderate = Track(new GameObject("Moderate"));
            var m = CleanPart("Mesh"); m.transform.SetParent(moderate.transform, false); m.transform.localPosition = new Vector3(0.1f, 0f, 0f);   // 1× size
            AssertFinding(Analyze(moderate), "AR-PIVOT-OFFSET", ValidationSeverity.Info);

            var extreme = Track(new GameObject("Extreme"));
            var e = CleanPart("Mesh"); e.transform.SetParent(extreme.transform, false); e.transform.localPosition = new Vector3(2f, 0f, 0f);    // 20× size
            AssertFinding(Analyze(extreme), "AR-PIVOT-FAR", ValidationSeverity.Warning);
        }

        // ── Budgets ───────────────────────────────────────────────────────

        [Test]
        public void TriangleBudget_PerPart_WarnsThenErrors()
        {
            var sphere = Track(GameObject.CreatePrimitive(PrimitiveType.Sphere)); sphere.transform.localScale = Vector3.one * 0.1f;

            AssertFinding(Analyze(sphere, Settings(s => { s.trianglesPerPartWarn = 100; s.trianglesPerPartError = 100000; })), "AR-BUDGET-PART-TRIS", ValidationSeverity.Warning);
            AssertFinding(Analyze(sphere, Settings(s => { s.trianglesPerPartWarn = 100; s.trianglesPerPartError = 500; })), "AR-BUDGET-PART-TRIS", ValidationSeverity.Error);
        }

        [Test]
        public void TriangleBudget_Total_IsASetLevelFinding()
        {
            var a = Track(GameObject.CreatePrimitive(PrimitiveType.Sphere)); a.transform.localScale = Vector3.one * 0.1f;
            var b = Track(GameObject.CreatePrimitive(PrimitiveType.Sphere)); b.transform.localScale = Vector3.one * 0.1f;

            // Two spheres are ~1,920 triangles: between a 100 warn limit and a 100,000 error limit → Warning; above a 1,000 error limit → Error.
            var warn = AssetReadinessAnalyzer.Analyze(new[] { a, b }, Settings(s => { s.trianglesTotalWarn = 100; s.trianglesTotalError = 100000; }));
            var error = AssetReadinessAnalyzer.Analyze(new[] { a, b }, Settings(s => { s.trianglesTotalWarn = 100; s.trianglesTotalError = 1000; }));
            var report = warn;

            Assert.IsTrue(warn.SetFindings.Any(f => f.Code == "AR-BUDGET-TRIS" && f.Severity == ValidationSeverity.Warning));
            Assert.IsTrue(error.SetFindings.Any(f => f.Code == "AR-BUDGET-TRIS" && f.Severity == ValidationSeverity.Error));
            Assert.AreEqual(report.Assets.Sum(x => x.Metrics.Triangles), report.TotalTriangles);
        }

        // ── Materials & textures ──────────────────────────────────────────

        [Test]
        public void EmptyMaterialSlot_IsAnError()
        {
            var go = CleanPart();
            go.GetComponent<Renderer>().sharedMaterial = null;

            AssertFinding(Analyze(go), "AR-MAT-MISSING", ValidationSeverity.Error);
        }

        [Test]
        public void ErrorShader_IsAnError()
        {
            var shader = Shader.Find("Hidden/InternalErrorShader");
            if (shader == null) Assert.Ignore("The internal error shader is not available in this Unity version.");
            var go = CleanPart();
            go.GetComponent<Renderer>().sharedMaterial = Track(new Material(shader));

            AssertFinding(Analyze(go), "AR-MAT-SHADER", ValidationSeverity.Error);
        }

        [Test]
        public void TooManyMaterials_IsAWarning()
        {
            var go = CleanPart();
            var shader = Shader.Find("Sprites/Default");
            go.GetComponent<Renderer>().sharedMaterials = Enumerable.Range(0, 6).Select(_ => Track(new Material(shader))).ToArray();

            var a = Analyze(go);

            AssertFinding(a, "AR-MAT-COUNT", ValidationSeverity.Warning);
            Assert.AreEqual(6, a.Metrics.Materials);
        }

        [Test]
        public void LargeTextures_WarnThenError()
        {
            var go = CleanPart();
            var mat = Track(new Material(Shader.Find("Sprites/Default"))) ;
            mat.mainTexture = Track(new Texture2D(64, 64));
            go.GetComponent<Renderer>().sharedMaterial = mat;

            var warn = Analyze(go, Settings(s => { s.textureSizeWarn = 32; s.textureSizeError = 4096; }));
            var err = Analyze(go, Settings(s => { s.textureSizeWarn = 32; s.textureSizeError = 60; }));

            AssertFinding(warn, "AR-TEX-SIZE", ValidationSeverity.Warning);
            AssertFinding(err, "AR-TEX-SIZE", ValidationSeverity.Error);
            Assert.AreEqual(64, warn.Metrics.MaxTextureSize);
        }

        // ── Colliders ─────────────────────────────────────────────────────

        [Test]
        public void NoCollider_IsAWarning_WithTheWizardAsTheFix()
        {
            var go = CleanPart();
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());

            var f = Analyze(go).Findings.First(x => x.Code == "AR-COL-NONE");

            Assert.AreEqual(ValidationSeverity.Warning, f.Severity);
            StringAssert.Contains("Wizard", f.Repair);
        }

        [Test]
        public void TooManyColliders_IsAWarning()
        {
            var go = CleanPart();
            go.AddComponent<SphereCollider>();

            AssertFinding(Analyze(go, Settings(s => s.maxCollidersPerPart = 1)), "AR-COL-MANY", ValidationSeverity.Warning);
        }

        [Test]
        public void NonConvexMeshColliderOnADynamicBody_IsAnError()
        {
            var go = CleanPart();
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            var rb = go.AddComponent<Rigidbody>(); rb.isKinematic = false;
            var mc = go.AddComponent<MeshCollider>(); mc.convex = false;
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;   // Unity itself may log about this combination

            var a = Analyze(go);
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false;

            AssertFinding(a, "AR-COL-NONCONVEX", ValidationSeverity.Error);
        }

        // ── Naming & hierarchy ────────────────────────────────────────────

        [Test]
        public void NamingProblems_AreReported()
        {
            AssertFinding(Analyze(CleanPart("Part (1)")), "AR-NAME-COPY", ValidationSeverity.Warning);
            AssertFinding(Analyze(CleanPart("air filter")), "AR-NAME-SPACE", ValidationSeverity.Info);

            var parent = Track(new GameObject("Group"));
            var a = CleanPart("Same"); a.transform.SetParent(parent.transform, false);
            var b = CleanPart("Same"); b.transform.SetParent(parent.transform, false);
            AssertFinding(Analyze(a), "AR-NAME-DUP", ValidationSeverity.Warning);
        }

        [Test]
        public void DeepHierarchy_IsAWarning()
        {
            var root = Track(new GameObject("L0"));
            var t = root.transform;
            for (int i = 1; i <= 5; i++) { var c = new GameObject("L" + i).transform; c.SetParent(t, false); t = c; }
            var mesh = CleanPart("Leaf"); mesh.transform.SetParent(t, false);

            var a = Analyze(root, Settings(s => s.maxHierarchyDepth = 3));

            AssertFinding(a, "AR-HIER-DEEP", ValidationSeverity.Warning);
        }

        // ── SDK wiring ────────────────────────────────────────────────────

        private GameObject SdkPart(string name)
        {
            var go = CleanPart(name);
            go.AddComponent<Rigidbody>();
            var part = go.AddComponent<AssemblablePart>();
            typeof(AssemblablePart).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(part, null);
            return go;
        }

        [Test]
        public void PartWithoutDataGrabOrSocket_IsFlagged()
        {
            var a = Analyze(SdkPart("Lonely"), null, new HashSet<string> { "SomethingElse" });

            AssertFinding(a, "AR-SDK-NODATA", ValidationSeverity.Warning);
            AssertFinding(a, "AR-SDK-NOGRAB", ValidationSeverity.Warning);
            AssertFinding(a, "AR-SDK-NOSOCKET", ValidationSeverity.Warning);
        }

        private sealed class AnyBackend : MonoBehaviour, VRAssemblySDK.Interaction.Backend.IPartInteractor
        {
            public event System.Action Grabbed { add { } remove { } }
            public event System.Action Released { add { } remove { } }
            public event System.Action HoverEntered { add { } remove { } }
            public event System.Action HoverExited { add { } remove { } }
            public bool IsGrabbed => false;
            public bool GrabEnabled { get; set; } = true;
            public Component AsComponent => this;
        }

        [Test]
        public void PartWithANonXriBackend_IsNotFlaggedAsUngrabbable()
        {
            var go = CleanPart("MetaPart");   // e.g. ISDKPartBackend: an IPartInteractor, no XRGrabInteractable
            go.AddComponent<Rigidbody>();
            go.AddComponent<AnyBackend>();
            var part = go.AddComponent<AssemblablePart>();
            typeof(AssemblablePart).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(part, null);

            Assert.IsNull(Find(Analyze(go), "AR-SDK-NOGRAB"));
        }

        [Test]
        public void PartWithAnInstallSocket_IsNotFlaggedForIt_AndTheCheckIsSkippedWithoutTargets()
        {
            var go = SdkPart("Fitted");

            Assert.IsNull(Find(Analyze(go, null, new HashSet<string> { "Fitted" }), "AR-SDK-NOSOCKET"));
            Assert.IsNull(Find(Analyze(go, null, null), "AR-SDK-NOSOCKET"), "No target list means the check is not applicable.");
        }

        // ── Verdicts, sets, output ────────────────────────────────────────

        [Test]
        public void Verdict_FollowsTheWorstSeverity()
        {
            var warn = new AssetReadiness();
            warn.Findings.Add(new ReadinessFinding { Code = "W", Severity = ValidationSeverity.Warning });
            warn.Findings.Add(new ReadinessFinding { Code = "I", Severity = ValidationSeverity.Info });
            var err = new AssetReadiness();
            err.Findings.Add(new ReadinessFinding { Code = "E", Severity = ValidationSeverity.Error });
            err.Findings.Add(new ReadinessFinding { Code = "W", Severity = ValidationSeverity.Warning });

            Assert.AreEqual(ReadinessVerdict.ReadyWithWarnings, warn.Verdict);
            Assert.AreEqual(ReadinessVerdict.NotReady, err.Verdict);
            Assert.AreEqual(ReadinessVerdict.Ready, new AssetReadiness().Verdict);

            var report = new ReadinessReport();
            report.Assets.Add(warn); report.Assets.Add(err);
            Assert.AreEqual(ReadinessVerdict.NotReady, report.Verdict, "One failing asset makes the set not ready.");
            Assert.AreEqual(1, report.Errors);
            Assert.AreEqual(2, report.Warnings);
        }

        [Test]
        public void AnalyzeScene_WithNoParts_SaysSoInsteadOfPassingSilently()
        {
            var report = AssetReadinessAnalyzer.AnalyzeScene();

            Assert.IsTrue(report.SetFindings.Any(f => f.Code == "AR-SET-EMPTY"));
            Assert.AreEqual(ReadinessVerdict.ReadyWithWarnings, report.Verdict, "An empty analysis is a warning, never a clean pass.");
        }

        [Test]
        public void CollectAssetRoots_PrefersParts_ThenRendererChildren_ThenTheRoot()
        {
            var root = Track(new GameObject("Assembly"));
            var a = CleanPart("A"); a.transform.SetParent(root.transform, false);
            var b = CleanPart("B"); b.transform.SetParent(root.transform, false);
            Assert.AreEqual(2, AssetReadinessAnalyzer.CollectAssetRoots(root).Count, "Renderer-bearing children.");

            var solo = CleanPart("Solo");
            CollectionAssert.AreEqual(new[] { solo }, AssetReadinessAnalyzer.CollectAssetRoots(solo), "No children → the object itself.");

            var withPart = Track(new GameObject("WithPart"));
            var p = SdkPart("P"); p.transform.SetParent(withPart.transform, false);
            var other = CleanPart("Decor"); other.transform.SetParent(withPart.transform, false);
            CollectionAssert.AreEqual(new[] { p }, AssetReadinessAnalyzer.CollectAssetRoots(withPart), "AssemblableParts win over plain children.");
        }

        [Test]
        public void Markdown_HasVerdictTableCodesAndRepairHints()
        {
            var bad = CleanPart("Bad"); bad.transform.localScale = new Vector3(-0.1f, 0.1f, 0.1f);
            var report = AssetReadinessAnalyzer.Analyze(new[] { bad, CleanPart("Good") });

            string md = report.ToMarkdown("Test");

            StringAssert.Contains("NOT READY", md);
            StringAssert.Contains("| Bad |", md);
            StringAssert.Contains("| Good |", md);
            StringAssert.Contains("AR-SCALE-NEGATIVE", md);
            StringAssert.Contains("*Fix:*", md);
        }

        [Test]
        public void DiagnosticsReport_IncludesAnAssetReadinessSection()
        {
            CleanPart();   // not an AssemblablePart, so the scene analysis reports "nothing analysed" — the section must still appear

            string report = SDKDiagnostics.Build();

            StringAssert.Contains("## Asset readiness", report);
            StringAssert.Contains("Overall:", report);
        }
    }
}
