using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using VRAssemblySDK;
using VRAssemblySDK.Core;
using VRAssemblySDK.Interfaces;
using VRAssemblySDK.Safety;
using VRAssemblySDK.Validation;

namespace VRAssemblySDK.Tests
{
    /// <summary>Safety gates (step preconditions) and forbidden-part critical errors, as data (PRD 6.4/6.5).</summary>
    public class SafetyGateTests
    {
        private readonly System.Collections.Generic.List<Object> _cleanup = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _cleanup) if (o != null) Object.DestroyImmediate(o);
            _cleanup.Clear();
        }

        private T Track<T>(T o) where T : Object { _cleanup.Add(o); return o; }

        private (AssemblyDefinition def, AssemblySessionManager session) Build(System.Action<AssemblyDefinition> configure)
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1"; def.mode = AssemblyMode.Ordered;
            def.parts.Add(Track(ScriptableObject.CreateInstance<AssemblyPartData>()).Also(p => p.partID = "Bolt"));
            def.parts.Add(Track(ScriptableObject.CreateInstance<AssemblyPartData>()).Also(p => p.partID = "Cover"));
            configure(def);

            var go = Track(new GameObject("Session"));
            var session = go.AddComponent<AssemblySessionManager>();
            typeof(AssemblySessionManager).GetField("_definition", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(session, def);

            typeof(AssemblySessionManager).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(session, null);
            session.BeginSession();
            return (def, session);
        }

        [Test]
        public void Validator_FlagsUnknownGate_UnknownForbiddenPart_AndUselessGateFlag()
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1"; def.mode = AssemblyMode.Ordered;
            def.parts.Add(Track(ScriptableObject.CreateInstance<AssemblyPartData>()).Also(p => p.partID = "Bolt"));
            def.steps.Add(new AssemblyStepData { stepIndex = 0, requiredPartIDs = { "Bolt" }, requiredGateIDs = { "GATE-MISSING" }, forbiddenPartIDs = { "Ghost" } });
            def.steps.Add(new AssemblyStepData { stepIndex = 1, requiredPartIDs = { "Bolt" }, isSafetyGate = true });   // no gate required — useless

            var result = AssemblyDefinitionValidator.Validate(def);
            var messages = result.Issues.Select(i => i.Message).ToList();
            Assert.IsTrue(messages.Any(m => m.Contains("unknown safety gate") && m.Contains("GATE-MISSING")));
            Assert.IsTrue(messages.Any(m => m.Contains("forbids unknown part ID") && m.Contains("Ghost")));
            Assert.IsTrue(messages.Any(m => m.Contains("isSafetyGate but requires no gate")));
            Assert.IsFalse(result.IsValid);
        }

        [Test]
        public void Validator_AcceptsKnownGateAndForbiddenPart()
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1"; def.mode = AssemblyMode.Ordered;
            def.parts.Add(Track(ScriptableObject.CreateInstance<AssemblyPartData>()).Also(p => p.partID = "Bolt"));
            def.parts.Add(Track(ScriptableObject.CreateInstance<AssemblyPartData>()).Also(p => p.partID = "Cover"));
            def.safetyGates.Add(new SafetyGateData { gateID = "GATE-PPE", kind = SafetyGateKind.PpeConfirmation });
            def.steps.Add(new AssemblyStepData { stepIndex = 0, requiredPartIDs = { "Bolt" }, requiredGateIDs = { "GATE-PPE" }, forbiddenPartIDs = { "Cover" }, isSafetyGate = true });

            var result = AssemblyDefinitionValidator.Validate(def);
            Assert.IsTrue(result.IsValid, string.Join("; ", result.Issues.Select(i => i.Message)));
        }

        [Test]
        public void Validator_DuplicateGateID_IsAnError()
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1";
            def.safetyGates.Add(new SafetyGateData { gateID = "GATE-X" });
            def.safetyGates.Add(new SafetyGateData { gateID = "GATE-X" });

            var result = AssemblyDefinitionValidator.Validate(def);
            Assert.IsTrue(result.Issues.Any(i => i.Severity == ValidationSeverity.Error && i.Message.Contains("Duplicate safety gate")));
        }

        [Test]
        public void UngatedStep_SocketStaysDisabled_UntilConfirmed_ThenUnlocks()
        {
            var (_, session) = Build(def =>
            {
                def.safetyGates.Add(new SafetyGateData { gateID = "GATE-PPE" });
                def.steps.Add(new AssemblyStepData { stepIndex = 0, requiredPartIDs = { "Bolt" }, requiredGateIDs = { "GATE-PPE" }, isSafetyGate = true });
            });

            Assert.IsFalse(session.EvaluateSocketGate("S_Bolt", "Bolt"), "socket must stay locked until the gate is confirmed");
            Assert.IsFalse(session.IsGateConfirmed("GATE-PPE"));

            session.ConfirmGate("GATE-PPE");

            Assert.IsTrue(session.IsGateConfirmed("GATE-PPE"));
            Assert.IsTrue(session.EvaluateSocketGate("S_Bolt", "Bolt"), "socket unlocks once its gate is confirmed");
        }

        [Test]
        public void ConfirmGate_RaisesEventOnce_AndIsIdempotent()
        {
            var (_, session) = Build(def => def.steps.Add(new AssemblyStepData { stepIndex = 0, requiredPartIDs = { "Bolt" } }));
            int fired = 0;
            string lastID = null;
            session.OnSafetyGateConfirmed += id => { fired++; lastID = id; };

            session.ConfirmGate("GATE-A");
            session.ConfirmGate("GATE-A");   // already confirmed — no second event
            session.ConfirmGate(null);       // ignored

            Assert.AreEqual(1, fired);
            Assert.AreEqual("GATE-A", lastID);
        }

        [Test]
        public void Reset_ClearsConfirmedGates_NextAttemptIsLockedAgain()
        {
            var (_, session) = Build(def =>
            {
                def.safetyGates.Add(new SafetyGateData { gateID = "GATE-PPE" });
                def.steps.Add(new AssemblyStepData { stepIndex = 0, requiredPartIDs = { "Bolt" }, requiredGateIDs = { "GATE-PPE" } });
            });
            session.ConfirmGate("GATE-PPE");
            Assert.IsTrue(session.EvaluateSocketGate("S_Bolt", "Bolt"));

            session.BeginSession();   // new attempt, same as ResetSession ends with

            Assert.IsFalse(session.IsGateConfirmed("GATE-PPE"));
            Assert.IsFalse(session.EvaluateSocketGate("S_Bolt", "Bolt"), "a new attempt must not inherit the previous attempt's confirmations");
        }

        [Test]
        public void ForbiddenPart_SocketStaysLocked_EvenWithNoGateRequirement()
        {
            var (_, session) = Build(def =>
                def.steps.Add(new AssemblyStepData { stepIndex = 0, requiredPartIDs = { "Bolt" }, forbiddenPartIDs = { "Cover" } }));

            Assert.IsFalse(session.EvaluateSocketGate("S_Cover", "Cover"), "a forbidden part's socket must stay locked regardless of the step's own required parts");
            Assert.IsTrue(session.EvaluateSocketGate("S_Bolt", "Bolt"), "the step's own required part is unaffected");
        }

        [Test]
        public void ForbiddenAction_Backstop_RaisesCriticalOrWarning_BasedOnStepFlag()
        {
            var (_, session) = Build(def =>
                def.steps.Add(new AssemblyStepData { stepIndex = 0, requiredPartIDs = { "Bolt" }, forbiddenPartIDs = { "Cover" }, isCritical = true }));

            string capturedPart = null; string capturedStep = null; bool? capturedCritical = null;
            session.OnForbiddenActionAttempted += (p, s, c) => { capturedPart = p; capturedStep = s; capturedCritical = c; };
            LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("CRITICAL safety violation"));

            // Bypasses socket gating on purpose, to exercise the backstop (e.g. startAssembled / direct AcceptPart).
            session.NotifyPartSnapped("Cover", "S_Cover");

            Assert.AreEqual("Cover", capturedPart);
            Assert.AreEqual(true, capturedCritical);
            Assert.IsNotNull(capturedStep);
        }

        [Test]
        public void NonCriticalForbiddenAction_LogsWarning_NotError()
        {
            var (_, session) = Build(def =>
                def.steps.Add(new AssemblyStepData { stepIndex = 0, requiredPartIDs = { "Bolt" }, forbiddenPartIDs = { "Cover" }, isCritical = false }));

            bool? capturedCritical = null;
            session.OnForbiddenActionAttempted += (_, _, c) => capturedCritical = c;
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("forbids it"));

            session.NotifyPartSnapped("Cover", "S_Cover");

            Assert.AreEqual(false, capturedCritical);
        }

        [Test]
        public void FreeMode_IgnoresGatesAndForbiddenList_SocketsAlwaysAvailable()
        {
            var def = Track(ScriptableObject.CreateInstance<AssemblyDefinition>());
            def.assemblyID = "A1"; def.mode = AssemblyMode.Free;
            def.parts.Add(Track(ScriptableObject.CreateInstance<AssemblyPartData>()).Also(p => p.partID = "Bolt"));
            def.safetyGates.Add(new SafetyGateData { gateID = "GATE-PPE" });
            def.steps.Add(new AssemblyStepData { stepIndex = 0, requiredGateIDs = { "GATE-PPE" }, forbiddenPartIDs = { "Bolt" } });   // irrelevant in Free mode

            var go = Track(new GameObject("Session"));
            var session = go.AddComponent<AssemblySessionManager>();
            typeof(AssemblySessionManager).GetField("_definition", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(session, def);
            typeof(AssemblySessionManager).GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(session, null);
            session.BeginSession();

            Assert.IsTrue(session.EvaluateSocketGate("S_Bolt", "Bolt"), "Free mode does not evaluate step-scoped gates/forbidden lists");
        }
    }

    internal static class ScriptableObjectExtensions
    {
        public static T Also<T>(this T obj, System.Action<T> act) { act(obj); return obj; }
    }
}
