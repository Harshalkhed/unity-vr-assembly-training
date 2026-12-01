using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using VRAssemblySDK;
using VRAssemblySDK.Core;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.StateMachine;

namespace VRAssemblySDK.Tests
{
    /// <summary>
    /// Regression coverage for the reset button: parts must return with their authored parent, pose, SCALE
    /// and visibility (a part rescaled by snapping under a scaled CAD root looked like it vanished), every
    /// per-attempt component must be reset, and one failing component must not stop the rest.
    /// EditMode only — physics settling, XRI holds and real hand/desktop carrying need Play Mode.
    /// </summary>
    public class ResetTests
    {
        private readonly List<UnityEngine.Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T o) where T : UnityEngine.Object { _cleanup.Add(o); return o; }

        /// <summary>A cube part under a scaled "CAD root", the way imported assemblies are laid out.</summary>
        private AssemblablePart MakePart(out Transform root, float rootScale = 0.01f)
        {
            root = Track(new GameObject("CadRoot")).transform;
            root.position = new Vector3(2f, 0f, 3f);
            root.localScale = Vector3.one * rootScale;

            var go = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            go.name = "Bolt";
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(10f, 20f, 30f);   // metres × 1/rootScale
            go.transform.localRotation = Quaternion.Euler(0f, 45f, 0f);
            go.transform.localScale = Vector3.one * 5f;
            go.AddComponent<Rigidbody>().useGravity = false;

            var part = go.AddComponent<AssemblablePart>();
            // Make sure the start pose is captured whether or not Unity ran Awake for us in EditMode.
            typeof(AssemblablePart).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(part, null);
            return part;
        }

        // ── Part restore ──────────────────────────────────────────────────

        [Test]
        public void ResetPart_RestoresParentPoseAndScale_AfterBeingSnappedUnderAnotherParent()
        {
            var part = MakePart(out var root);
            Vector3 startWorld = part.transform.position;
            Vector3 startScale = part.transform.localScale;

            // What a snap does: re-parent under a socket with worldPositionStays (rewrites local scale/pos).
            var socket = Track(new GameObject("SnapTransform")).transform;
            socket.position = new Vector3(-5f, 1f, 0f);
            part.transform.SetParent(socket, worldPositionStays: true);
            part.transform.SetParent(null, worldPositionStays: true);   // …and the socket reset un-parents it
            Assert.Greater(Mathf.Abs(startScale.x - part.transform.localScale.x), 1e-3f, "Precondition: scale was rewritten.");

            part.ResetPart();

            Assert.AreSame(root, part.transform.parent);
            Assert.AreEqual(startScale.x, part.transform.localScale.x, 1e-4f, "Scale must return to its authored value.");
            Assert.AreEqual(0f, Vector3.Distance(startWorld, part.transform.position), 1e-3f);
            Assert.AreEqual(0f, part.GetResetInfo().ScaleError, 1e-4f);
        }

        [Test]
        public void ResetPart_RestoresVisibility_ForDeactivatedAndHiddenParts()
        {
            var part = MakePart(out _);
            var renderer = part.GetComponent<Renderer>();
            renderer.enabled = false;
            part.gameObject.SetActive(false);

            part.ResetPart();

            Assert.IsTrue(part.gameObject.activeSelf, "A part something deactivated must come back.");
            Assert.IsTrue(renderer.enabled, "A renderer switched off during the attempt must come back.");
        }

        [Test]
        public void ResetPart_KeepsInitiallyInactiveAndInitiallyHiddenThingsAsAuthored()
        {
            var go = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            go.AddComponent<Rigidbody>();
            go.GetComponent<Renderer>().enabled = false;   // authored hidden
            var part = go.AddComponent<AssemblablePart>();
            typeof(AssemblablePart).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(part, null);

            go.GetComponent<Renderer>().enabled = true;    // an attempt reveals it
            part.ResetPart();

            Assert.IsFalse(go.GetComponent<Renderer>().enabled, "Reset restores the START state, not 'everything visible'.");
        }

        [Test]
        public void ResetPart_FallsBackToWorldPose_WhenAuthoredParentWasDestroyed()
        {
            var part = MakePart(out var root);
            Vector3 startWorld = part.transform.position;
            part.transform.SetParent(null, worldPositionStays: true);   // taken out (e.g. by a socket)
            UnityEngine.Object.DestroyImmediate(root.gameObject);       // …and its authored parent went away

            part.ResetPart();

            Assert.IsNull(part.transform.parent);
            Assert.AreEqual(0f, Vector3.Distance(startWorld, part.transform.position), 1e-3f, "Falls back to the start world position.");
            Assert.AreEqual(0.05f, part.transform.lossyScale.x, 1e-4f, "World size is restored too, not the (now meaningless) local value.");
            Assert.IsTrue(part.GetResetInfo().ParentLost);
        }

        // ── Audit ─────────────────────────────────────────────────────────

        private static List<ValidationIssue> Audit(AssemblablePart part, float tol = 0.02f)
        {
            var issues = new List<ValidationIssue>();
            AssemblyResetAudit.CheckParts(new[] { part }, tol, issues);
            return issues;
        }

        [Test]
        public void Audit_PartInStartCondition_HasNoFindings()
        {
            var part = MakePart(out _);

            Assert.IsEmpty(Audit(part));
        }

        [Test]
        public void Audit_FlagsRescaledPart_AsError_NamingTheCause()
        {
            var part = MakePart(out _);
            part.transform.localScale *= 0.01f;   // what an un-restored re-parent does

            var issues = Audit(part);

            Assert.IsTrue(issues.Any(i => i.Severity == ValidationSeverity.Error && i.Message.Contains("scale differs")), string.Join("; ", issues.Select(i => i.Message)));
        }

        [Test]
        public void Audit_DoesNotFlagASeatedPart_WhoseLocalScaleDiffersButWhoseWorldSizeIsUnchanged()
        {
            // Seen in a real diagnostics report: parts seated under a unit-scale SnapTransform have a different LOCAL
            // scale than under their scaled CAD root, yet look identical — that must not be reported as a scale error.
            var part = MakePart(out _);
            Vector3 worldBefore = part.transform.lossyScale;

            var snap = Track(new GameObject("SnapTransform")).transform;
            part.transform.SetParent(snap, worldPositionStays: true);   // what seating does

            Assert.Greater(Mathf.Abs(part.transform.localScale.x - 5f), 1f, "Precondition: local scale really changed.");
            Assert.AreEqual(worldBefore.x, part.transform.lossyScale.x, 1e-4f);
            Assert.AreEqual(0f, part.GetResetInfo().ScaleError, 1e-4f);
            Assert.IsFalse(Audit(part).Any(i => i.Message.Contains("scale differs")),
                string.Join("; ", Audit(part).Select(i => i.Message)));
        }

        [Test]
        public void Audit_DoesFlagAPartWhoseWorldSizeChanged_AndReportsItAsAPercentage()
        {
            var part = MakePart(out _);
            part.transform.localScale *= 0.15f;

            var issue = Audit(part).First(i => i.Message.Contains("scale differs"));

            StringAssert.Contains("85%", issue.Message);
        }

        [Test]
        public void Audit_FlagsDeactivatedHiddenAndDisplacedParts()
        {
            var part = MakePart(out _);
            part.transform.position += Vector3.up * 3f;                 // idle but 3 m from start
            part.GetComponent<Renderer>().enabled = false;
            var joint = part.gameObject.AddComponent<FixedJoint>();     // a joint can drag it back
            Assert.IsNotNull(joint);

            var messages = Audit(part).Select(i => i.Message).ToList();

            Assert.IsTrue(messages.Any(m => m.Contains("from its starting pose")));
            Assert.IsTrue(messages.Any(m => m.Contains("renderer(s) disabled")));
            Assert.IsTrue(messages.Any(m => m.Contains("Joint attached")));

            part.gameObject.SetActive(false);
            Assert.IsTrue(Audit(part).Any(i => i.Severity == ValidationSeverity.Error && i.Message.Contains("deactivated")));
        }

        [Test]
        public void Audit_DoesNotExpectHeldPartsToBeAtStart()
        {
            var part = MakePart(out _);
            part.OnPartGrabbed();                         // Idle → Grabbed
            Assert.AreEqual(AssemblyPartState.Grabbed, part.CurrentState);
            part.transform.position += Vector3.up * 3f;

            Assert.IsFalse(Audit(part).Any(i => i.Message.Contains("from its starting pose")));
        }

        // ── Session pipeline ──────────────────────────────────────────────

        private sealed class Counter : ISessionResettable { public int Calls; public void ResetForSession() => Calls++; }
        private sealed class Thrower : ISessionResettable { public void ResetForSession() => throw new InvalidOperationException("boom"); }

        private AssemblySessionManager StartSession()
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "reset.test";
            var partData = Track(ScriptableObject.CreateInstance<AssemblyPartData>());
            partData.partID = "part.a"; partData.displayName = "A";
            def.parts = new List<AssemblyPartData> { partData };
            def.steps = new List<AssemblyStepData>
            {
                new AssemblyStepData { stepIndex = 0, instruction = "x", requiredPartIDs = new List<string> { "part.a" } }
            };

            var session = Track(new GameObject("Session")).AddComponent<AssemblySessionManager>();
            typeof(AssemblySessionManager).GetField("_definition", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(session, def);
            typeof(AssemblySessionManager).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(session, null);
            session.BeginSession();
            return session;
        }

        [Test]
        public void Reset_CallsEveryRegisteredParticipant_Once()
        {
            var session = StartSession();
            var a = new Counter(); var b = new Counter();
            session.RegisterResettable(a); session.RegisterResettable(b);
            session.RegisterResettable(a);   // duplicate registration is ignored

            session.ResetSession();

            Assert.AreEqual(1, a.Calls);
            Assert.AreEqual(1, b.Calls);
            Assert.AreEqual(2, session.ResetParticipants.Count);
            Assert.AreEqual(2, session.LastReset.Participants);
        }

        [Test]
        public void Reset_OneFailingParticipant_DoesNotStopTheOthers_AndIsReported()
        {
            var session = StartSession();
            var after = new Counter();
            session.RegisterResettable(new Thrower());
            session.RegisterResettable(after);
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;   // the failure is logged as an error

            session.ResetSession();

            Assert.AreEqual(1, after.Calls, "Participants after the failing one must still be reset.");
            Assert.AreEqual(1, session.LastReset.Failures.Count);
            StringAssert.Contains("Thrower", session.LastReset.Failures[0]);
            Assert.IsFalse(session.LastReset.Clean);
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false;
        }

        [Test]
        public void Reset_RestartsTheSession_AndRaisesCompletion()
        {
            var session = StartSession();
            session.NotifyPartSnapped("part.a", "socket.a");
            Assert.IsTrue(session.IsComplete);

            int completed = 0;
            session.OnSessionResetCompleted += () => completed++;
            session.ResetSession();

            Assert.IsFalse(session.IsComplete);
            Assert.AreEqual(0, session.CurrentStepIndex);
            Assert.AreEqual(1, completed);
            Assert.IsFalse(session.IsResetting);
        }

        [Test]
        public void Reset_NestedResetRequestFromAParticipant_IsIgnored()
        {
            var session = StartSession();
            int calls = 0;
            session.RegisterResettable(new Reentrant(session, () => calls++));

            session.ResetSession();

            Assert.AreEqual(1, calls, "A participant asking for another reset mid-reset must not recurse.");
        }

        private sealed class Reentrant : ISessionResettable
        {
            private readonly AssemblySessionManager _s; private readonly Action _onCall;
            public Reentrant(AssemblySessionManager s, Action onCall) { _s = s; _onCall = onCall; }
            public void ResetForSession() { _onCall(); _s.ResetSession(); }
        }

        [Test]
        public void Reset_ThrowingOnSessionResetSubscriber_DoesNotAbortTheReset()
        {
            var session = StartSession();
            session.OnSessionReset += () => throw new InvalidOperationException("bad subscriber");
            int reached = 0;
            session.OnSessionReset += () => reached++;
            session.OnSessionResetCompleted += () => reached += 10;
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;

            session.ResetSession();

            Assert.AreEqual(11, reached, "Later subscribers and completion must still run.");
            Assert.AreEqual(1, session.LastReset.Failures.Count);
            UnityEngine.TestTools.LogAssert.ignoreFailingMessages = false;
        }
    }
}
