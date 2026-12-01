using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK;
using VRAssemblySDK.Core;
using VRAssemblySDK.Devices;
using VRAssemblySDK.Diagnostics;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.Readiness;
using VRAssemblySDK.UI.ProcedureBoard;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// Environment validation (PRD 6.3). The rules are pure functions over <see cref="EnvironmentMetrics"/>, so most tests build
    /// metrics by hand and judge them against a profile; a second group builds real scene objects to check the measurer
    /// counts what it should. Visual cost on a headset is not measured here — these are static budgets.
    /// </summary>
    public class EnvironmentTests
    {
        private readonly List<Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T o) where T : Object { _cleanup.Add(o); return o; }

        private static DeviceProfile Quest2() => DeviceProfile.CreateDefault(DeviceClass.Quest2);

        /// <summary>A scene that is fine on every device: one camera, one interaction manager, nothing heavy.</summary>
        private static EnvironmentMetrics Clean() => new EnvironmentMetrics
        {
            HasPlayer = true, ActiveCameras = 1, InteractionManagers = 1, Msaa = 2, RenderScale = 1f, ShadowDistance = 15f
        };

        private static ReadinessFinding Find(EnvironmentReport r, string code) => r.Findings.FirstOrDefault(f => f.Code == code);

        private static void Expect(EnvironmentReport r, string code, ValidationSeverity sev)
        {
            var f = Find(r, code);
            Assert.IsNotNull(f, $"Expected {code}; got: {string.Join(", ", r.Findings.Select(x => x.Code))}");
            Assert.AreEqual(sev, f.Severity, code);
        }

        // ── Profiles ──────────────────────────────────────────────────────

        [Test]
        public void DefaultProfiles_AreOrderedFromStrictestToMostGenerous()
        {
            var p = DeviceProfile.CreateAllDefaults();

            Assert.AreEqual(new[] { DeviceClass.Quest2, DeviceClass.Quest3, DeviceClass.PCVR, DeviceClass.Desktop }, p.Select(x => x.deviceClass).ToArray());
            for (int i = 1; i < p.Length; i++)
            {
                Assert.Greater(p[i].trianglesBudget, p[i - 1].trianglesBudget, p[i].displayName + " triangles");
                Assert.Greater(p[i].drawCallsBudget, p[i - 1].drawCallsBudget, p[i].displayName + " draw calls");
                Assert.GreaterOrEqual(p[i].textureMemoryBudgetMB, p[i - 1].textureMemoryBudgetMB, p[i].displayName + " texture memory");
            }
            Assert.AreEqual(72, p[0].targetFps);
            Assert.AreEqual(90, p[1].targetFps, "PRD: 72 FPS on Quest 2, 90 on Quest 3 / PCVR.");
            Assert.AreEqual(90, p[2].targetFps);
        }

        // ── Baseline & severity rule ──────────────────────────────────────

        [Test]
        public void CleanScene_IsReadyOnEveryDevice()
        {
            foreach (var profile in DeviceProfile.CreateAllDefaults())
            {
                var r = EnvironmentValidator.Evaluate(Clean(), profile);
                Assert.AreEqual(ReadinessVerdict.Ready, r.Verdict, profile.displayName + ": " + string.Join("; ", r.Findings.Select(f => f.Code)));
            }
        }

        [Test]
        public void Budget_AtTheLimitIsFine_AboveIsAWarning_AndBeyondTheErrorFactorIsAnError()
        {
            var q = Quest2();   // 250k triangles, errorFactor 2
            var m = Clean();

            m.Triangles = q.trianglesBudget;
            Assert.IsNull(Find(EnvironmentValidator.Evaluate(m, q), "ENV-GEO-TRIS"));

            m.Triangles = q.trianglesBudget + 1;
            Expect(EnvironmentValidator.Evaluate(m, q), "ENV-GEO-TRIS", ValidationSeverity.Warning);

            m.Triangles = (long)(q.trianglesBudget * 2f) + 10;
            Expect(EnvironmentValidator.Evaluate(m, q), "ENV-GEO-TRIS", ValidationSeverity.Error);
        }

        [Test]
        public void TheSameScene_CanFailQuest2_AndPassPcVr()
        {
            var m = Clean(); m.Triangles = 400000; m.MaterialSlots = 300;

            Assert.AreNotEqual(ReadinessVerdict.Ready, EnvironmentValidator.Evaluate(m, DeviceProfile.CreateDefault(DeviceClass.Quest2)).Verdict);
            Assert.AreEqual(ReadinessVerdict.Ready, EnvironmentValidator.Evaluate(m, DeviceProfile.CreateDefault(DeviceClass.PCVR)).Verdict);
        }

        [Test]
        public void MessagesNameTheDeviceTheBudgetAndHowManyTimesOver()
        {
            var m = Clean(); m.Triangles = 500000;

            string msg = Find(EnvironmentValidator.Evaluate(m, Quest2()), "ENV-GEO-TRIS").Message;

            StringAssert.Contains("Meta Quest 2", msg);
            StringAssert.Contains("250,000", msg);
            StringAssert.Contains("2.0×", msg);
        }

        // ── Individual budgets ────────────────────────────────────────────

        [Test]
        public void DrawCalls_Rigidbodies_AndMeshColliders_AreBudgeted()
        {
            var m = Clean(); m.MaterialSlots = 200; m.DynamicRigidbodies = 150; m.NonConvexMeshColliders = 9;

            var r = EnvironmentValidator.Evaluate(m, Quest2());

            Expect(r, "ENV-DRAW-CALLS", ValidationSeverity.Warning);
            Expect(r, "ENV-PHYS-RB", ValidationSeverity.Warning);
            Expect(r, "ENV-PHYS-MESHCOL", ValidationSeverity.Warning);
        }

        [Test]
        public void ShadowedAdditionalLights_ExplainTheUrpShadowMapWarning()
        {
            var m = Clean(); m.RealtimeAdditionalLights = 30; m.ShadowedAdditionalLights = 30;

            var r = EnvironmentValidator.Evaluate(m, Quest2());

            Expect(r, "ENV-LIGHT-REALTIME", ValidationSeverity.Error);
            Expect(r, "ENV-LIGHT-SHADOWS", ValidationSeverity.Error);
            StringAssert.Contains("punctual lights shadows", Find(r, "ENV-LIGHT-SHADOWS").Repair);
        }

        [Test]
        public void AnyRealtimeReflectionProbe_IsAnErrorOnQuest_ButAllowedOnPcVr()
        {
            var m = Clean(); m.RealtimeReflectionProbes = 1;

            Expect(EnvironmentValidator.Evaluate(m, Quest2()), "ENV-REFLECT-REALTIME", ValidationSeverity.Error);
            Assert.IsNull(Find(EnvironmentValidator.Evaluate(m, DeviceProfile.CreateDefault(DeviceClass.PCVR)), "ENV-REFLECT-REALTIME"));
        }

        [Test]
        public void TextureMemoryAndSize_AreBudgeted_AndTheWorstOffendersAreNamed()
        {
            var m = Clean(); m.TextureMemoryMB = 300f;
            m.TextureSizes.Add(new KeyValuePair<string, int>("small", 512));
            m.TextureSizes.Add(new KeyValuePair<string, int>("body_albedo", 4096));
            m.TextureSizes.Add(new KeyValuePair<string, int>("normal", 8192));

            var r = EnvironmentValidator.Evaluate(m, Quest2());

            Expect(r, "ENV-TEX-MEMORY", ValidationSeverity.Warning);
            Expect(r, "ENV-TEX-SIZE", ValidationSeverity.Error);   // 8192 > 2 × 2048
            StringAssert.Contains("normal (8192px)", Find(r, "ENV-TEX-SIZE").Message);
            StringAssert.DoesNotContain("small", Find(r, "ENV-TEX-SIZE").Message);
        }

        [Test]
        public void RenderSettings_ShadowDistanceMsaaAndRenderScale_AreChecked()
        {
            var m = Clean(); m.ShadowDistance = 80f; m.Msaa = 8; m.RenderScale = 1.5f;

            var r = EnvironmentValidator.Evaluate(m, Quest2());

            Expect(r, "ENV-SHADOW-DISTANCE", ValidationSeverity.Warning);
            Expect(r, "ENV-MSAA", ValidationSeverity.Warning);
            Expect(r, "ENV-RENDERSCALE", ValidationSeverity.Warning);
        }

        // ── Scene wiring ──────────────────────────────────────────────────

        [Test]
        public void NoCamera_IsAnError_AndReachIsReportedAsSkippedNotInvented()
        {
            var m = Clean(); m.HasPlayer = false;

            var r = EnvironmentValidator.Evaluate(m, Quest2());

            Expect(r, "ENV-CAM-NONE", ValidationSeverity.Error);
            Expect(r, "ENV-REACH-SKIPPED", ValidationSeverity.Info);
        }

        [Test]
        public void ExtraCameras_AndInteractionManagers_AreFlagged()
        {
            var m = Clean(); m.ActiveCameras = 3; m.InteractionManagers = 2;
            var r = EnvironmentValidator.Evaluate(m, Quest2());
            Expect(r, "ENV-CAM-MULTI", ValidationSeverity.Warning);
            Expect(r, "ENV-XRI-MULTIPLE", ValidationSeverity.Warning);

            m.InteractionManagers = 0;
            Expect(EnvironmentValidator.Evaluate(m, Quest2()), "ENV-XRI-NOMANAGER", ValidationSeverity.Error);
            Expect(EnvironmentValidator.Evaluate(m, DeviceProfile.CreateDefault(DeviceClass.Desktop)), "ENV-XRI-NOMANAGER", ValidationSeverity.Info);
        }

        [Test]
        public void MissingReferences_AreErrors()
        {
            var m = Clean(); m.MissingMaterialSlots = 3; m.MissingMeshes = 1;
            for (int i = 0; i < 12; i++) m.MissingReferences.Add($"1 missing script(s) on 'Obj{i}'.");

            var r = EnvironmentValidator.Evaluate(m, Quest2());

            Expect(r, "ENV-REF-MATERIAL", ValidationSeverity.Error);
            Expect(r, "ENV-REF-MESH", ValidationSeverity.Error);
            Assert.AreEqual(10, r.Findings.Count(f => f.Code == "ENV-REF-MISSING"), "Capped so one broken scene cannot bury the report.");
        }

        // ── Reach ─────────────────────────────────────────────────────────

        private static EnvironmentTarget Target(string name, TargetKind kind, Vector3 pos) => new EnvironmentTarget { Name = name, Kind = kind, Position = pos };

        [Test]
        public void TargetsFarFromTheStartPosition_AreWarnedAboutByName()
        {
            var m = Clean();
            m.Targets.Add(Target("Socket_Bolt", TargetKind.InstallSocket, new Vector3(1f, 1f, 1f)));
            m.Targets.Add(Target("tray.Cover", TargetKind.TraySlot, new Vector3(0f, 1f, -7f)));

            var f = Find(EnvironmentValidator.Evaluate(m, Quest2()), "ENV-REACH-FAR");

            Assert.IsNotNull(f);
            StringAssert.Contains("tray.Cover (7 m)", f.Message);
            StringAssert.DoesNotContain("Socket_Bolt", f.Message);
        }

        [Test]
        public void TargetsOutsideTheComfortableHeightBand_AreWarnedAboutRelativeToTheFloor()
        {
            var m = Clean(); m.FloorY = 0.5f;
            m.Targets.Add(Target("low", TargetKind.Part, new Vector3(0.5f, 0.6f, 0f)));      // 0.1 m above the floor
            m.Targets.Add(Target("high", TargetKind.Part, new Vector3(0.5f, 3.0f, 0f)));     // 2.5 m above the floor
            m.Targets.Add(Target("fine", TargetKind.Part, new Vector3(0.5f, 1.5f, 0f)));     // 1.0 m above the floor

            var msg = Find(EnvironmentValidator.Evaluate(m, Quest2()), "ENV-REACH-HEIGHT").Message;

            StringAssert.Contains("low", msg);
            StringAssert.Contains("high", msg);
            StringAssert.DoesNotContain("fine", msg);
        }

        [Test]
        public void ATrayFarFromWhereThePartIsRemoved_IsALongCarry()
        {
            var m = Clean();
            m.Targets.Add(new EnvironmentTarget { Name = "tray.Bolt", Kind = TargetKind.TraySlot, Position = new Vector3(0f, 1f, 6.5f), HasPair = true, PairedPosition = Vector3.up, PairedWith = "Bolt" });

            var f = Find(EnvironmentValidator.Evaluate(m, Quest2()), "ENV-TRAY-FAR");

            Assert.IsNotNull(f);
            StringAssert.Contains("Bolt: 6.5 m", f.Message);
        }

        [Test]
        public void ABoardTooCloseOrTooFar_IsFlagged_AndOneInRangeIsNot()
        {
            var m = Clean();
            m.Targets.Add(Target("InRange", TargetKind.Board, new Vector3(0f, 1.5f, 1.5f)));
            Assert.IsNull(Find(EnvironmentValidator.Evaluate(m, Quest2()), "ENV-BOARD-DISTANCE"));

            m.Targets.Clear();
            m.Targets.Add(Target("TooFar", TargetKind.Board, new Vector3(0f, 1.5f, 6f)));
            Expect(EnvironmentValidator.Evaluate(m, Quest2()), "ENV-BOARD-DISTANCE", ValidationSeverity.Warning);
        }

        // ── Markdown ──────────────────────────────────────────────────────

        [Test]
        public void Markdown_ListsMeasuredValuesPerDeviceVerdictsAndRepairHints()
        {
            var m = Clean(); m.Triangles = 600000;
            var set = new EnvironmentSet { Metrics = m };
            foreach (var p in DeviceProfile.CreateAllDefaults()) set.Reports.Add(EnvironmentValidator.Evaluate(m, p));

            string md = set.ToMarkdown("Test");

            StringAssert.Contains("## Measured", md);
            StringAssert.Contains("| Meta Quest 2 |", md);
            StringAssert.Contains("NOT READY", md);
            StringAssert.Contains("READY", md);
            StringAssert.Contains("ENV-GEO-TRIS", md);
            StringAssert.Contains("*Fix:*", md);
        }

        // ── The measurer (real scene objects) ─────────────────────────────

        private static long TrisOf(GameObject go) => go.GetComponent<MeshFilter>().sharedMesh.GetIndexCount(0) / 3;

        [Test]
        public void Measurer_CountsTrianglesOfEnabledRenderers_AndIgnoresDisabledOnes()
        {
            var a = Track(GameObject.CreatePrimitive(PrimitiveType.Sphere));
            var b = Track(GameObject.CreatePrimitive(PrimitiveType.Sphere));
            var off = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            off.GetComponent<Renderer>().enabled = false;
            var baseline = EnvironmentMeasurer.Measure();

            Assert.GreaterOrEqual(baseline.Triangles, TrisOf(a) + TrisOf(b));
            Assert.AreEqual(baseline.Renderers, EnvironmentMeasurer.Measure().Renderers);

            off.GetComponent<Renderer>().enabled = true;
            Assert.AreEqual(baseline.Triangles + TrisOf(off), EnvironmentMeasurer.Measure().Triangles, "Enabling the cube adds exactly its triangles.");
        }

        [Test]
        public void Measurer_CountsEmptyMaterialSlots()
        {
            var go = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            int before = EnvironmentMeasurer.Measure().MissingMaterialSlots;
            go.GetComponent<Renderer>().sharedMaterial = null;

            Assert.AreEqual(before + 1, EnvironmentMeasurer.Measure().MissingMaterialSlots);
        }

        [Test]
        public void Measurer_CountsOnlyRealtimeAdditionalLights_AndTheOnesThatCastShadows()
        {
            var before = EnvironmentMeasurer.Measure();

            Light Make(LightType t, LightShadows s, bool baked = false)
            {
                var l = Track(new GameObject("L")).AddComponent<Light>();
                l.type = t; l.shadows = s;
                if (baked) l.bakingOutput = new LightBakingOutput { isBaked = true, lightmapBakeType = LightmapBakeType.Baked };
                return l;
            }
            Make(LightType.Directional, LightShadows.Soft);              // main light: not an "additional" light
            Make(LightType.Point, LightShadows.None);                    // realtime, no shadows
            Make(LightType.Spot, LightShadows.Hard);                     // realtime + shadows
            Make(LightType.Point, LightShadows.Soft, baked: true);       // baked: costs nothing at runtime

            var m = EnvironmentMeasurer.Measure();

            Assert.AreEqual(before.TotalLights + 4, m.TotalLights);
            Assert.AreEqual(before.RealtimeAdditionalLights + 2, m.RealtimeAdditionalLights);
            Assert.AreEqual(before.ShadowedAdditionalLights + 1, m.ShadowedAdditionalLights);
        }

        [Test]
        public void Measurer_EstimatesTextureMemory_AndRecordsSizes()
        {
            var go = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            var mat = Track(new Material(Shader.Find("Sprites/Default")));
            mat.mainTexture = Track(new Texture2D(64, 64));          // RGBA32 with mips ≈ 64×64×4×4/3 bytes
            go.GetComponent<Renderer>().sharedMaterial = mat;

            var m = EnvironmentMeasurer.Measure();

            Assert.IsTrue(m.TextureSizes.Any(t => t.Value == 64));
            Assert.Greater(m.TextureMemoryMB, 0.015f);
        }

        [Test]
        public void Measurer_FindsThePlayer_TargetsAndTrayPairs()
        {
            // The test runner's default scene already has a Main Camera (at y = 1), and Camera.main may return it.
            // Silence every other camera for the duration so the test measures the one it created.
            var others = Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None).Where(c => c.enabled).ToList();
            foreach (var c in others) c.enabled = false;
            try { PlayerAndTargets(); }
            finally { foreach (var c in others) if (c != null) c.enabled = true; }
        }

        private void PlayerAndTargets()
        {
            var cam = Track(new GameObject("Cam")); cam.tag = "MainCamera";
            cam.AddComponent<Camera>(); cam.transform.position = new Vector3(0f, 1.6f, 0f);

            AssemblySocket Socket(string id, string accepts, SocketRole role, Vector3 pos)
            {
                var go = Track(new GameObject(id)); go.transform.position = pos;
                go.AddComponent<SphereCollider>().isTrigger = true;
                var s = go.AddComponent<AssemblySocket>();
                var data = Track(ScriptableObject.CreateInstance<AssemblySocketData>());
                data.socketID = id; data.acceptsPartID = accepts; data.role = role;
                typeof(AssemblySocket).GetField("_socketData", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(s, data);
                return s;
            }
            Socket("Socket_Bolt", "Bolt", SocketRole.Install, new Vector3(1f, 1f, 1f));
            Socket("tray.Bolt", "Bolt", SocketRole.Staging, new Vector3(0f, 1f, 6f));
            Track(new GameObject("Board")).AddComponent<ProcedureBoardController>();

            var m = EnvironmentMeasurer.Measure();

            Assert.IsTrue(m.HasPlayer);
            Assert.AreEqual(1.6f, m.PlayerPosition.y, 1e-3f);
            Assert.IsTrue(m.Targets.Any(t => t.Name == "Socket_Bolt" && t.Kind == TargetKind.InstallSocket));
            var tray = m.Targets.Single(t => t.Name == "tray.Bolt");
            Assert.AreEqual(TargetKind.TraySlot, tray.Kind);
            Assert.IsTrue(tray.HasPair, "The tray slot is paired with the install socket of the same part.");
            Assert.AreEqual("Bolt", tray.PairedWith);
            Assert.IsTrue(m.Targets.Any(t => t.Kind == TargetKind.Board));
        }

        // ── "Where is it?" — offender lists ───────────────────────────────

        [Test]
        public void Measurer_GroupsGeometryByTheFirstTwoHierarchyLevels_LargestFirst()
        {
            GameObject Sphere(string parent, string child, string name)
            {
                var root = GameObject.Find(parent) ?? Track(new GameObject(parent));
                var mid = root.transform.Find(child)?.gameObject;
                if (mid == null) { mid = Track(new GameObject(child)); mid.transform.SetParent(root.transform, false); }
                var s = Track(GameObject.CreatePrimitive(PrimitiveType.Sphere)); s.name = name; s.transform.SetParent(mid.transform, false);
                return s;
            }
            for (int i = 0; i < 3; i++) Sphere("BigMachine", "Engine", "Piston" + i);
            Sphere("Decor", "Lamp", "Bulb");
            long sphere = 960;   // Unity's sphere primitive

            var m = EnvironmentMeasurer.Measure();

            Assert.AreEqual("BigMachine/Engine", m.HeaviestGeometry[0].Key);
            Assert.AreEqual(3 * TrisOfPrimitive(PrimitiveType.Sphere), m.HeaviestGeometry[0].Value);
            Assert.IsTrue(m.HeaviestGeometry.Any(g => g.Key == "Decor/Lamp"));
            Assert.GreaterOrEqual(m.HeaviestGeometry[0].Value, m.HeaviestGeometry[1].Value, "Largest first.");
            Assert.Greater(sphere, 0);
        }

        private long TrisOfPrimitive(PrimitiveType t)
        {
            var go = Track(GameObject.CreatePrimitive(t));
            return go.GetComponent<MeshFilter>().sharedMesh.GetIndexCount(0) / 3;
        }

        [Test]
        public void Measurer_NamesTheObjectsWithEmptyMaterialSlotsOrNoMesh()
        {
            var broken = Track(GameObject.CreatePrimitive(PrimitiveType.Cube)); broken.name = "BrokenThing";
            broken.GetComponent<Renderer>().sharedMaterial = null;
            var noMesh = Track(new GameObject("Hollow")); noMesh.AddComponent<MeshFilter>(); noMesh.AddComponent<MeshRenderer>();

            var m = EnvironmentMeasurer.Measure();

            Assert.IsTrue(m.MissingMaterialObjects.Any(p => p.Contains("BrokenThing")));
            Assert.IsTrue(m.MissingMeshObjects.Any(p => p.Contains("Hollow")));
        }

        [Test]
        public void Measurer_GroupsShadowedLightsByWhereTheyLive()
        {
            var parent = Track(new GameObject("Lights")); var spots = Track(new GameObject("Spots")); spots.transform.SetParent(parent.transform, false);
            for (int i = 0; i < 2; i++)
            {
                var l = Track(new GameObject("S" + i)).AddComponent<Light>();
                l.transform.SetParent(spots.transform, false); l.type = LightType.Spot; l.shadows = LightShadows.Hard;
            }

            var m = EnvironmentMeasurer.Measure();

            Assert.IsTrue(m.ShadowedLightGroups.Any(g => g.Key == "Lights/Spots" && g.Value == 2));
        }

        [Test]
        public void Findings_SayWhereTheCostIs()
        {
            var m = Clean(); m.Triangles = 8546536; m.ShadowedAdditionalLights = 39; m.MissingMaterialSlots = 1; m.MissingMeshes = 1;
            m.HeaviestGeometry.Add(new KeyValuePair<string, long>("Generator/Engine", 6100000));
            m.HeaviestGeometry.Add(new KeyValuePair<string, long>("Room/Walls", 800));
            m.ShadowedLightGroups.Add(new KeyValuePair<string, long>("Lights/Spots", 30));
            m.MissingMaterialObjects.Add("Root/Broken"); m.MissingMeshObjects.Add("Root/Hollow");

            var r = EnvironmentValidator.Evaluate(m, Quest2());

            StringAssert.Contains("Heaviest: Generator/Engine (6.1M), Room/Walls (800)", Find(r, "ENV-GEO-TRIS").Message);
            StringAssert.Contains("Most are under: Lights/Spots (30)", Find(r, "ENV-LIGHT-SHADOWS").Message);
            StringAssert.Contains("Found at: Root/Broken", Find(r, "ENV-REF-MATERIAL").Message);
            StringAssert.Contains("Found at: Root/Hollow", Find(r, "ENV-REF-MESH").Message);
        }

        // ── Locale ────────────────────────────────────────────────────────

        [Test]
        public void NumbersAreGroupedTheSameWay_WhateverTheMachineLocale()
        {
            var saved = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo india;
                try { india = new System.Globalization.CultureInfo("en-IN"); }
                catch (System.Globalization.CultureNotFoundException) { Assert.Ignore("en-IN is not available here."); return; }
                System.Threading.Thread.CurrentThread.CurrentCulture = india;

                var m = Clean(); m.Triangles = 8546536;
                var set = new EnvironmentSet { Metrics = m };
                set.Reports.Add(EnvironmentValidator.Evaluate(m, Quest2()));
                string md = set.ToMarkdown();

                StringAssert.Contains("8,546,536 triangles", md, "The 'Measured' line must not use en-IN grouping (85,46,536).");
                StringAssert.DoesNotContain("85,46,536", md);
                Assert.AreEqual("8,546,536", NumberFormat.N0(8546536));
            }
            finally { System.Threading.Thread.CurrentThread.CurrentCulture = saved; }
        }

        [Test]
        public void ValidateScene_ReturnsAReportPerDefaultDevice_AndDiagnosticsShowsThem()
        {
            Track(GameObject.CreatePrimitive(PrimitiveType.Cube));

            var set = EnvironmentValidator.ValidateScene();
            string report = SDKDiagnostics.Build();

            Assert.AreEqual(4, set.Reports.Count);
            StringAssert.Contains("## Environment vs device profiles", report);
            StringAssert.Contains("Meta Quest 2", report);
            StringAssert.Contains("PC VR", report);
        }
    }
}
