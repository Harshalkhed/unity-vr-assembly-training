using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK;
using VRAssemblySDK.Core;
using VRAssemblySDK.Diagnostics;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// The diagnostics report is how SDK state gets read without the Editor open, so it must be complete,
    /// honest about what it cannot know (Edit mode), and never throw.
    /// </summary>
    public class DiagnosticsTests
    {
        private readonly List<Object> _cleanup = new();

        [SetUp] public void SetUp() => SDKLogBuffer.Clear();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
            SDKLogBuffer.Clear();
        }

        private T Track<T>(T o) where T : Object { _cleanup.Add(o); return o; }

        private AssemblablePart MakePart(string name)
        {
            var go = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            go.name = name;
            go.AddComponent<Rigidbody>();
            var part = go.AddComponent<AssemblablePart>();
            typeof(AssemblablePart).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(part, null);
            return part;
        }

        private AssemblySocket MakeSocket(string socketID, string accepts, SocketRole role)
        {
            var go = Track(new GameObject("Socket_" + socketID));
            go.AddComponent<SphereCollider>().isTrigger = true;
            var socket = go.AddComponent<AssemblySocket>();
            var data = Track(ScriptableObject.CreateInstance<AssemblySocketData>());
            data.socketID = socketID; data.acceptsPartID = accepts; data.role = role;
            typeof(AssemblySocket).GetField("_socketData", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(socket, data);
            return socket;
        }

        // ── Report structure ──────────────────────────────────────────────

        [Test]
        public void Build_NeverThrows_AndHasEverySection_EvenInAnEmptyScene()
        {
            string report = null;
            Assert.DoesNotThrow(() => report = SDKDiagnostics.Build());

            foreach (var heading in new[] { "# SDK Diagnostics", "## Environment", "## Systems in the scene", "## Session", "## Parts",
                                            "## Sockets", "## Ghost system", "## Audit findings", "## Recent console" })
                StringAssert.Contains(heading, report);
            StringAssert.Contains("MISSING", report, "Absent systems must be flagged, not silently omitted.");
        }

        [Test]
        public void Build_StatesTheModeAndFormatVersion_SoAReaderKnowsWhatItCanTrust()
        {
            string report = SDKDiagnostics.Build();

            StringAssert.Contains($"report format: v{SDKDiagnostics.FormatVersion}", report);
            StringAssert.Contains("NOT playing", report);
        }

        [Test]
        public void Build_InEditMode_DoesNotInventStartPoseProblems()
        {
            var part = MakePart("part.edit");
            part.transform.position = new Vector3(40f, 0f, 0f);   // would look "displaced" if start poses were assumed

            string report = SDKDiagnostics.Build();

            StringAssert.Contains("part.edit", report);
            StringAssert.DoesNotContain("from its starting pose", report, "Start poses are only captured in Play mode.");
        }

        // ── Parts and sockets are reported with their real state ──────────

        [Test]
        public void Parts_AreListedWithPathScaleAndFlags_IncludingInactiveOnes()
        {
            var a = MakePart("part.alpha");
            var b = MakePart("part.beta");
            b.gameObject.SetActive(false);
            a.transform.localScale = new Vector3(2f, 3f, 4f);

            string report = SDKDiagnostics.Build();

            StringAssert.Contains("part.alpha", report);
            StringAssert.Contains("(2, 3, 4)", report, "World scale must be reported.");
            StringAssert.Contains("part.beta", report, "A deactivated part still has to appear.");
            StringAssert.Contains("INACTIVE", report);
            StringAssert.Contains("NO-GRAB", report, "A part with no interaction backend at all is flagged.");
        }

        // ── Backend-neutral: a Meta (or any non-XRI) part/socket is not reported as broken ──

        private sealed class OtherPartBackend : MonoBehaviour, VRAssemblySDK.Interaction.Backend.IPartInteractor
        {
            public event System.Action Grabbed { add { } remove { } }
            public event System.Action Released { add { } remove { } }
            public event System.Action HoverEntered { add { } remove { } }
            public event System.Action HoverExited { add { } remove { } }
            public bool IsGrabbed => false;
            public bool GrabEnabled { get; set; } = true;
            public Component AsComponent => this;
        }

        private sealed class OtherSocketBackend : MonoBehaviour, VRAssemblySDK.Interaction.Backend.ISocketBackend
        {
            public event System.Action<Component> PartEntered { add { } remove { } }
            public event System.Action<Component> PartExited { add { } remove { } }
            public event System.Action<Component> PartHoverEntered { add { } remove { } }
            public event System.Action<Component> PartHoverExited { add { } remove { } }
            public Transform AttachTransform { get; set; }
            public bool SocketEnabled { get; set; } = true;
            public void SetAcceptancePredicate(System.Func<Component, bool> canAccept) { }
            public Component AsComponent => this;
        }

        private static string RowOf(string report, string key) =>
            report.Split('\n').First(l => l.StartsWith("|") && l.Contains(key));

        [Test]
        public void Parts_WithANonXriBackend_NameTheBackend_AndAreNotFlaggedNoGrab()
        {
            var go = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            go.name = "part.meta";
            go.AddComponent<Rigidbody>();
            go.AddComponent<OtherPartBackend>();
            var part = go.AddComponent<AssemblablePart>();
            typeof(AssemblablePart).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(part, null);

            string row = RowOf(SDKDiagnostics.Build(), "part.meta");

            StringAssert.Contains(nameof(OtherPartBackend), row);
            StringAssert.DoesNotContain("NO-GRAB", row);
        }

        [Test]
        public void Sockets_WithANonXriBackend_NameTheBackend_AndDoNotDescribeTheInertXriSocket()
        {
            var socket = MakeSocket("s.meta", "part.a", SocketRole.Install);
            socket.gameObject.AddComponent<OtherSocketBackend>();

            string row = RowOf(SDKDiagnostics.Build(), "s.meta");

            StringAssert.Contains(nameof(OtherSocketBackend), row);
            StringAssert.DoesNotContain("snapRadius", row, "the XRSocketInteractor [RequireComponent] adds is not what's driving this socket");
            StringAssert.DoesNotContain("NO-BACKEND", row);
        }

        [Test]
        public void Systems_NoXrGrabInteractable_IsNotMissing_SinceMetaPartsDoNotUseOne()
        {
            StringAssert.DoesNotContain("MISSING", RowOf(SDKDiagnostics.Build(), "| XRGrabInteractable |"));
        }

        [Test]
        public void Sockets_ShowRoleAcceptsAndTheProblemFlags()
        {
            MakeSocket("s.install", "part.a", SocketRole.Install);
            MakeSocket("s.tray", "part.a", SocketRole.Staging);
            var open = MakeSocket("s.open", "", SocketRole.Install);
            open.transform.localScale = new Vector3(2f, 1f, 1f);

            string report = SDKDiagnostics.Build();

            StringAssert.Contains("s.install", report);
            StringAssert.Contains("tray", report);
            StringAssert.Contains("ACCEPTS-ANY", report, "A socket that accepts anything is flagged.");
            StringAssert.Contains("SCALE≠1", report, "A socket off world scale 1 is flagged.");
        }

        [Test]
        public void Sockets_ListPlainXriSocketsThatTheSdkDoesNotManage()
        {
            var go = Track(new GameObject("LeftoverXriSocket"));
            go.AddComponent<SphereCollider>().isTrigger = true;
            go.AddComponent<UnityEngine.XR.Interaction.Toolkit.Interactors.XRSocketInteractor>();

            string report = SDKDiagnostics.Build();

            StringAssert.Contains("no AssemblySocket", report);
            StringAssert.Contains("LeftoverXriSocket", report);
        }

        [Test]
        public void Session_ReportsStepsAndTheStateOfTheProcedure()
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "diag.assembly";
            var pd = Track(ScriptableObject.CreateInstance<AssemblyPartData>()); pd.partID = "part.a"; pd.displayName = "A";
            def.parts = new List<AssemblyPartData> { pd };
            def.steps = new List<AssemblyStepData>
            {
                new AssemblyStepData { stepIndex = 0, action = StepAction.Install, title = "Fit the cover", requiredPartIDs = new List<string> { "part.a" } }
            };
            var session = Track(new GameObject("Session")).AddComponent<AssemblySessionManager>();
            typeof(AssemblySessionManager).GetField("_definition", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(session, def);
            typeof(AssemblySessionManager).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(session, null);
            session.BeginSession();

            string report = SDKDiagnostics.Build();

            StringAssert.Contains("diag.assembly", report);
            StringAssert.Contains("Fit the cover", report);
            StringAssert.Contains("ACTIVE", report, "The current step is marked.");
            StringAssert.Contains("Definition validation", report);
        }

        // ── Console buffer ────────────────────────────────────────────────

        [Test]
        public void LogBuffer_KeepsWarningsErrorsAndSdkLines_ButNotPlainChatter()
        {
            SDKLogBuffer.AddForTest(LogType.Log, "unrelated message");
            SDKLogBuffer.AddForTest(LogType.Log, "[VRAssemblySDK] session started");
            SDKLogBuffer.AddForTest(LogType.Warning, "a warning");
            SDKLogBuffer.AddForTest(LogType.Error, "an error");

            var kept = SDKLogBuffer.Snapshot(problemsAndSdkOnly: true).Select(e => e.Message).ToList();

            CollectionAssert.AreEqual(new[] { "[VRAssemblySDK] session started", "a warning", "an error" }, kept);
            Assert.AreEqual(4, SDKLogBuffer.Snapshot(problemsAndSdkOnly: false).Count);
        }

        [Test]
        public void LogBuffer_WrapsAtCapacity_KeepingTheNewestInOrder()
        {
            int total = SDKLogBuffer.Capacity + 25;
            for (int i = 0; i < total; i++) SDKLogBuffer.AddForTest(LogType.Warning, "w" + i);

            var all = SDKLogBuffer.Snapshot();

            Assert.AreEqual(SDKLogBuffer.Capacity, all.Count);
            Assert.AreEqual("w25", all.First().Message, "Oldest 25 were overwritten.");
            Assert.AreEqual("w" + (total - 1), all.Last().Message);
        }

        [Test]
        public void Report_IncludesRecentProblemsFromTheConsole()
        {
            SDKLogBuffer.AddForTest(LogType.Warning, "[VRAssemblySDK] socket 'x' cannot reach world scale");

            string report = SDKDiagnostics.Build();

            StringAssert.Contains("cannot reach world scale", report);
        }

        [Test]
        public void Report_HonoursTheMaxLogEntriesOption()
        {
            for (int i = 0; i < 30; i++) SDKLogBuffer.AddForTest(LogType.Warning, "w" + i);

            string report = SDKDiagnostics.Build(new SDKDiagnostics.Options { MaxLogEntries = 5 });

            StringAssert.Contains("w29", report);
            StringAssert.DoesNotContain("w10", report);
            StringAssert.Contains("showing the newest 5", report);
        }
    }
}
